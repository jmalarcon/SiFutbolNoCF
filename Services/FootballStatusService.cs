using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using SiFutbolNoCF.Models;

namespace SiFutbolNoCF.Services
{
	/// <summary>
	/// Servicio estático encargado de consultar el endpoint oficial de estado de fútbol y procesar las IPs bloqueadas.
	/// </summary>
	/// <remarks>
	/// Descarga el archivo JSON completo y utiliza <see cref="JsonDocument"/> para extraer en memoria
	/// un conjunto <see cref="HashSet{T}"/> de IPs bloqueadas evaluando el último estado registrado.
	/// Está completamente desacoplado de la interfaz de usuario / consola.
	/// </remarks>
	public static class FootballStatusService
	{
		// Instancia estática y única de HttpClient reutilizada para optimizar sockets TCP
		private static readonly HttpClient _httpClient = new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(15)
		};

		/// <summary>
		/// Descarga el archivo JSON desde la URL del servicio, guarda una copia en disco si se solicita y extrae las IPs bloqueadas.
		/// </summary>
		/// <param name="statusUrl">URL del endpoint de estado (ej. 'https://hayahora.futbol/estado/data.json').</param>
		/// <param name="saveDebugCopy">Indica si se debe guardar en disco el JSON descargado para depuración.</param>
		/// <returns>Resultado con las IPs bloqueadas y la ruta del archivo de depuración si aplica.</returns>
		public static async Task<StatusFetchResult> FetchBlockedIpsAsync(string statusUrl, bool saveDebugCopy = false)
		{
			// 1. Descargar el contenido en bytes del endpoint oficial
			byte[] jsonBytes = await FetchStatusDataAsync(statusUrl);

			var result = new StatusFetchResult
			{
				// 2. Extraer el conjunto de IPs bloqueadas evaluando los últimos cambios de estado
				BlockedIps = ExtractBlockedIps(jsonBytes)
			};

			// 3. Guardar copia exacta en disco si el modo depuración está activado
			if (saveDebugCopy && jsonBytes != null)
			{
				try
				{
					string debugDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug");
					Directory.CreateDirectory(debugDir);

					// Anteponer fecha y hora al nombre para conservar múltiples capturas sin sobrescribir
					string fileName = $"{DateTime.Now:yyyyMMdd_HHmmss}_status_debug.json";
					string filePath = Path.Combine(debugDir, fileName);

					await File.WriteAllBytesAsync(filePath, jsonBytes);
					result.DebugFilePath = filePath;
				}
				catch (Exception ex)
				{
					// Registrar el fallo sin interrumpir la evaluación del ciclo
					result.DebugSaveError = ex.Message;
				}
			}

			return result;
		}

		/// <summary>
		/// Descarga los bytes del archivo JSON desde el endpoint remoto.
		/// </summary>
		/// <param name="url">URL completa del endpoint.</param>
		/// <returns>Array de bytes con la respuesta.</returns>
		private static async Task<byte[]> FetchStatusDataAsync(string url)
		{
			// Ejecutar petición HTTP GET asíncrona hacia el endpoint
			var response = await _httpClient.GetAsync(url);

			// Verificar si el servidor devolvió código 200 OK
			if (response.StatusCode == HttpStatusCode.OK)
			{
				// Leer los bytes directamente para parsear con JsonDocument sin conversiones intermedias a string
				return await response.Content.ReadAsByteArrayAsync();
			}

			// Lanzar excepción informativa en caso de respuesta no satisfactoria
			throw new HttpRequestException($"HTTP {(int)response.StatusCode} al consultar el servicio de estado");
		}

		/// <summary>
		/// Analiza el documento JSON y extrae las direcciones IP cuyo último evento en 'stateChanges' indica bloqueo ('state': true).
		/// </summary>
		/// <param name="jsonBytes">Bytes del archivo data.json descargado.</param>
		/// <returns>Conjunto de IPs con comparación de cadenas case-insensitive.</returns>
		public static HashSet<string> ExtractBlockedIps(byte[] jsonBytes)
		{
			// Inicializar el conjunto con comparador case-insensitive para búsquedas rápidas O(1)
			var blockedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

			// Si el payload es nulo o está vacío, retornar conjunto vacío
			if (jsonBytes == null || jsonBytes.Length == 0)
			{
				return blockedSet;
			}

			// Parsear el payload JSON en modo de solo lectura de alto rendimiento sin asignar objetos POCO
			using var doc = JsonDocument.Parse(jsonBytes);

			// Obtener el array principal 'data'
			if (doc.RootElement.TryGetProperty("data", out var dataElem) && dataElem.ValueKind == JsonValueKind.Array)
			{
				// Iterar cada entrada de monitorización (IP + ISP)
				foreach (var entry in dataElem.EnumerateArray())
				{
					// Extraer la dirección IP
					if (entry.TryGetProperty("ip", out var ipElem))
					{
						string ip = ipElem.GetString();

						// Si la IP es válida y aún no ha sido marcada como bloqueada
						if (!string.IsNullOrEmpty(ip) && !blockedSet.Contains(ip))
						{
							// Verificar la lista de cambios de estado históricos
							if (entry.TryGetProperty("stateChanges", out var changesElem) && changesElem.ValueKind == JsonValueKind.Array)
							{
								int count = changesElem.GetArrayLength();
								if (count > 0)
								{
									// El último elemento cronológico representa el estado actual de este ISP
									var lastChange = changesElem[count - 1];

									// Si 'state' es true, la IP está bloqueada activamente por este operador
									if (lastChange.TryGetProperty("state", out var stateElem) && stateElem.GetBoolean())
									{
										blockedSet.Add(ip);
									}
								}
							}
						}
					}
				}
			}

			return blockedSet;
		}
	}
}
