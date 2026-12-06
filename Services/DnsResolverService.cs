using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace SiFutbolNoCF.Services
{
	/// <summary>
	/// Servicio estático responsable de la resolución de nombres DNS para dominios y subdominios.
	/// </summary>
	/// <remarks>
	/// Consulta en paralelo servidores DNS sobre HTTPS (DoH) públicos mediante el estándar RFC 8484
	/// (Google, Cloudflare y Quad9) para obtener registros A y AAAA sin depender del DNS del operador local,
	/// deduplicando todas las IPs devueltas. Si los tres servidores DoH fallan, utiliza el DNS del sistema como respaldo.
	/// Está completamente desacoplado de la interfaz de usuario / consola.
	/// </remarks>
	public static class DnsResolverService
	{
		// Instancia estática y única de HttpClient reutilizada para optimizar sockets TCP y conexiones HTTP/2
		private static readonly HttpClient _httpClient = CreateHttpClient();

		// Endpoints DoH estándar RFC 8484 con IP directa sobre puerto 443 (sin depender del DNS local)
		private static readonly string[] _dohEndpoints =
		[
			"https://8.8.8.8/dns-query",
			"https://1.1.1.1/dns-query",
			"https://9.9.9.9/dns-query"
		];

		// Códigos numéricos estándar RFC 1035 / RFC 3596 para registros A (IPv4) y AAAA (IPv6)
		private const ushort DnsTypeA = 1;
		private const ushort DnsTypeAaaa = 28;
		private static readonly ushort[] _recordTypes = [DnsTypeA, DnsTypeAaaa];

		// Tipo MIME oficial para mensajes binarios DoH según RFC 8484
		private const string DohMediaType = "application/dns-message";

		// Conversor IDN para transformar dominios con caracteres internacionales a formato Punycode ASCII
		private static readonly IdnMapping _idnMapping = new();

		/// <summary>
		/// Inicializa y configura el cliente HTTP compartido para consultas DoH RFC 8484 sobre HTTP/2.
		/// </summary>
		private static HttpClient CreateHttpClient()
		{
			var client = new HttpClient
			{
				// Timeout corto para evitar retrasos cuando un proveedor DoH esté bloqueado o lento
				Timeout = TimeSpan.FromSeconds(5),
				// Usar HTTP/2 por defecto (requerido por Quad9) con degradación automática si algún servidor usa HTTP/1.1
				DefaultRequestVersion = HttpVersion.Version20,
				DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
			};

			client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(DohMediaType));
			return client;
		}

		/// <summary>
		/// Resuelve las direcciones IP públicas asociadas a un nombre de host consultando los servidores DoH configurados.
		/// </summary>
		/// <param name="host">Nombre de host o dominio completo a resolver (ej. 'ejemplo.com' o 'www.ejemplo.com').</param>
		/// <returns>Lista de direcciones IP únicas en formato cadena.</returns>
		public static async Task<List<string>> ResolveHostIpsAsync(string host)
		{
			// Validar que el nombre de host no sea nulo ni esté en blanco para evitar peticiones innecesarias
			if (string.IsNullOrWhiteSpace(host))
			{
				return [];
			}

			string cleanHost = host.Trim();

			// Construir una sola vez los paquetes binarios DNS para A y AAAA y reutilizarlos en los tres servidores
			var queryPackets = new List<byte[]>(_recordTypes.Length);
			foreach (ushort recordType in _recordTypes)
			{
				byte[] packet = BuildDnsQueryPacket(cleanHost, recordType);
				if (packet.Length > 0)
				{
					queryPackets.Add(packet);
				}
			}

			if (queryPackets.Count == 0)
			{
				return await ResolveWithSystemDnsAsync(cleanHost);
			}

			// Lanzar en paralelo las consultas A y AAAA contra Google, Cloudflare y Quad9
			var queryTasks = new List<Task<List<string>>>(_dohEndpoints.Length * queryPackets.Count);
			foreach (string endpoint in _dohEndpoints)
			{
				foreach (byte[] packet in queryPackets)
				{
					queryTasks.Add(QueryDohEndpointAsync(endpoint, packet));
				}
			}

			// Esperar a que todas las consultas terminen o agoten su tiempo límite
			List<string>[] results = await Task.WhenAll(queryTasks);

			// Combinar y deduplicar todas las IPs válidas obtenidas de los servidores que respondieron
			var uniqueIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var ipList in results)
			{
				foreach (string ip in ipList)
				{
					uniqueIps.Add(ip);
				}
			}

			if (uniqueIps.Count > 0)
			{
				return [.. uniqueIps];
			}

			// Respaldo: si los tres servidores DoH fallaron o no devolvieron IPs, consultar el DNS del sistema operativo
			return await ResolveWithSystemDnsAsync(cleanHost);
		}

		/// <summary>
		/// Envía un paquete binario DNS mediante HTTP POST (RFC 8484) a un servidor DoH y extrae las IPs de la respuesta.
		/// </summary>
		/// <param name="endpoint">URL del servidor DoH.</param>
		/// <param name="queryPacket">Paquete binario DNS de consulta.</param>
		/// <returns>Lista de IPs resueltas por este servidor, o lista vacía si ocurre algún fallo.</returns>
		private static async Task<List<string>> QueryDohEndpointAsync(string endpoint, byte[] queryPacket)
		{
			try
			{
				using var content = new ByteArrayContent(queryPacket);
				content.Headers.ContentType = new MediaTypeHeaderValue(DohMediaType);

				using var response = await _httpClient.PostAsync(endpoint, content);
				if (!response.IsSuccessStatusCode)
				{
					return [];
				}

				byte[] responseBytes = await response.Content.ReadAsByteArrayAsync();
				return ParseDnsResponseIps(responseBytes);
			}
			catch
			{
				// Ignorar fallos individuales de red, timeout o TLS para permitir que los demás servidores DoH respondan
				return [];
			}
		}

		/// <summary>
		/// Construye un paquete binario de consulta DNS estándar (RFC 1035) con recursión activada.
		/// </summary>
		/// <param name="host">Nombre de dominio a resolver.</param>
		/// <param name="queryType">Tipo de registro solicitado (1 para A, 28 para AAAA).</param>
		/// <returns>Array de bytes con la petición DNS, o array vacío si el dominio no es válido.</returns>
		private static byte[] BuildDnsQueryPacket(string host, ushort queryType)
		{
			string asciiHost;
			try
			{
				// Convertir dominios internacionales (IDN) a formato ASCII válido para DNS
				asciiHost = _idnMapping.GetAscii(host.TrimEnd('.'));
			}
			catch
			{
				return [];
			}

			string[] labels = asciiHost.Split('.', StringSplitOptions.RemoveEmptyEntries);
			if (labels.Length == 0)
			{
				return [];
			}

			var packet = new List<byte>(64)
			{
				// ID = 0x0000 (recomendado por RFC 8484 para DoH)
				0x00, 0x00,
				// Flags = 0x0100 (consulta estándar con bit RD=1 de recursión deseada)
				0x01, 0x00,
				// QDCOUNT = 1 pregunta
				0x00, 0x01,
				// ANCOUNT = 0, NSCOUNT = 0, ARCOUNT = 0
				0x00, 0x00,
				0x00, 0x00,
				0x00, 0x00
			};

			// Codificar cada etiqueta del dominio precedida por su longitud en un byte
			foreach (string label in labels)
			{
				byte[] labelBytes = Encoding.ASCII.GetBytes(label);
				if (labelBytes.Length is 0 or > 63)
				{
					return [];
				}

				packet.Add((byte)labelBytes.Length);
				packet.AddRange(labelBytes);
			}

			// Byte nulo final del nombre de dominio
			packet.Add(0x00);

			// QTYPE en formato big-endian (2 bytes)
			packet.Add((byte)(queryType >> 8));
			packet.Add((byte)(queryType & 0xFF));

			// QCLASS = 1 (IN - Internet) en formato big-endian
			packet.Add(0x00);
			packet.Add(0x01);

			return [.. packet];
		}

		/// <summary>
		/// Analiza un paquete binario de respuesta DNS (RFC 1035) y extrae todas las direcciones IP de registros A y AAAA.
		/// </summary>
		/// <param name="response">Bytes de la respuesta DNS devuelta por el servidor DoH.</param>
		/// <returns>Lista de direcciones IP normalizadas.</returns>
		private static List<string> ParseDnsResponseIps(byte[] response)
		{
			var ips = new List<string>();

			// La cabecera DNS tiene siempre un tamaño fijo de 12 bytes
			if (response is null || response.Length < 12)
			{
				return ips;
			}

			// Comprobar código de respuesta RCODE (4 bits bajos del byte 3): 0 indica NOERROR
			int rcode = response[3] & 0x0F;
			if (rcode != 0)
			{
				return ips;
			}

			ushort questionCount = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(4, 2));
			ushort answerCount = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(6, 2));
			if (answerCount == 0)
			{
				return ips;
			}

			int offset = 12;

			// Saltar la sección de preguntas reflejada por el servidor
			for (int i = 0; i < questionCount; i++)
			{
				if (!SkipDnsName(response, ref offset) || offset + 4 > response.Length)
				{
					return ips;
				}

				// Saltar QTYPE (2 bytes) y QCLASS (2 bytes)
				offset += 4;
			}

			// Recorrer todos los registros de la sección de respuestas (el servidor recursivo ya resuelve CNAMEs)
			for (int i = 0; i < answerCount; i++)
			{
				if (!SkipDnsName(response, ref offset) || offset + 10 > response.Length)
				{
					break;
				}

				ushort recordType = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(offset, 2));
				ushort rdLength = BinaryPrimitives.ReadUInt16BigEndian(response.AsSpan(offset + 8, 2));
				offset += 10;

				if (offset + rdLength > response.Length)
				{
					break;
				}

				// Extraer solo direcciones IPv4 (A = 4 bytes) e IPv6 (AAAA = 16 bytes), ignorando CNAMEs u otros registros
				if ((recordType == DnsTypeA && rdLength == 4) || (recordType == DnsTypeAaaa && rdLength == 16))
				{
					var ip = new IPAddress(response.AsSpan(offset, rdLength));
					ips.Add(ip.ToString());
				}

				offset += rdLength;
			}

			return ips;
		}

		/// <summary>
		/// Avanza el puntero de lectura sobre un nombre DNS codificado, soportando punteros de compresión RFC 1035.
		/// </summary>
		/// <param name="buffer">Paquete DNS completo.</param>
		/// <param name="offset">Posición actual de lectura, actualizada al primer byte tras el nombre.</param>
		/// <returns>True si el nombre es válido; false si el paquete está truncado o corrupto.</returns>
		private static bool SkipDnsName(byte[] buffer, ref int offset)
		{
			while (offset < buffer.Length)
			{
				byte length = buffer[offset];

				// Etiqueta nula: fin del nombre
				if (length == 0)
				{
					offset++;
					return true;
				}

				// Puntero de compresión (dos bits más altos en 11): ocupa exactamente 2 bytes y termina el nombre
				if ((length & 0xC0) == 0xC0)
				{
					if (offset + 2 > buffer.Length)
					{
						return false;
					}

					offset += 2;
					return true;
				}

				// Cualquier otra combinación en los dos bits altos es inválida en RFC 1035
				if ((length & 0xC0) != 0)
				{
					return false;
				}

				// Etiqueta normal: avanzar 1 byte de longitud más el contenido de la etiqueta
				offset += 1 + length;
				if (offset > buffer.Length)
				{
					return false;
				}
			}

			return false;
		}

		/// <summary>
		/// Resuelve las direcciones IP usando el resolver DNS nativo del sistema operativo como respaldo.
		/// </summary>
		/// <param name="host">Nombre de host o dominio completo a resolver.</param>
		/// <returns>Lista de direcciones IP únicas, o lista vacía si la resolución falla.</returns>
		private static async Task<List<string>> ResolveWithSystemDnsAsync(string host)
		{
			try
			{
				// Consultar la resolución DNS nativa del sistema operativo
				IPAddress[] addresses = await Dns.GetHostAddressesAsync(host);

				// Normalizar cada IP a cadena de texto y eliminar posibles duplicados
				return addresses
					.Select(a => a.ToString())
					.Distinct(StringComparer.OrdinalIgnoreCase)
					.ToList();
			}
			catch (SocketException)
			{
				// Capturar fallo de socket cuando el host no existe en DNS o no responde, retornando lista vacía controlada
				return [];
			}
		}
	}
}
