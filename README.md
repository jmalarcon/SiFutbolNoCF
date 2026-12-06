![Logo de SiFutbolNoCF](imgs/SiFutbolNoCF_small.webp)

**SiFutbolNoCF** es una herramienta para mitigar de forma inteligente **los bloqueos dinámicos** impuestos por proveedores de servicios de Internet (ISP) y **La Liga** a Cloudflare en España cada vez que hay fútbol emitido en plataformas de pago.

> [!NOTE]
> Este proyecto está inspirado en el trabajo de [JoseManuelPedraja/cffootballbypass-docker](https://github.com/JoseManuelPedraja/cffootballbypass-docker), pero ha sido reescrito en .NET 10 y modernizado para ofrecer mayor flexibilidad, soporte multiplataforma, notificaciones en tiempo real y múltiples formas de ejecución.

## Para qué sirve SiFutbolNoCF

En España, los ISP aplican bloqueos dinámicos en tiempo real a dominios que transmiten contenido deportivo no autorizado. A menudo, estos bloqueos se basan en identificar la dirección IP del servidor final de Cloudflare (cuando el _proxy_ o "nube naranja" está activo) y bloquearla a nivel de red para todos los usuarios de dicho ISP. Esto provoca que, **cuando hay fútbol** emitido por canales de pago en España, **decenas de miles de sitios web legítimos que utilizan Cloudflare** como CDN (_Content Delivery Network_) se vean afectados por estos bloqueos y sus clientes y usuarios no puedan acceder a estos sitios 🤦🏻‍♂️

Puedes **leer los detalles [aquí](https://hayahora.futbol/#sobre-los-bloqueos)**.

Este programa consulta a intervalos "inteligentes" el _endpoint_ oficial de estado facilitado por https://hayahora.futbol/ (`https://hayahora.futbol/estado/data.json`) para conocer qué direcciones IP están siendo bloqueadas por los operadores en España. A continuación, resuelve por DNS las IPs asignadas a cada dominio configurado (registros A, AAAA o CNAME). En caso de detectarse que alguna de las IPs de Cloudflare del dominio está bloqueada, la aplicación interactúa de manera inmediata con la API de Cloudflare para **desactivar el _proxy_ (queda la "nube gris")**, exponiendo directamente la dirección IP original del servidor y evitando el bloqueo. Una vez finalizado el bloqueo (se termina el fútbol 🙄 y la IP queda libre en el listado), la aplicación **reactiva el _proxy_ (vuelve la "nube naranja")** para restaurar la protección de origen, CDN y HTTPS. Además, almacena localmente en disco una caché temporal de las IPs de Cloudflare exclusivamente durante el bloqueo para mantener la persistencia ante reinicios inesperados o cortes de suministro eléctrico, eliminándola en cuanto el _proxy_ vuelve a restaurarse.

## Características

- 🚀 **Compilado en .NET 10**: altamente optimizado, moderno y eficiente, y sin dependencias externas.
- 🐧💻🍏 **Multiplataforma**: ejecutables independientes de un solo archivo (*single-file*) compilados nativamente para Windows, macOS y Linux (x64 y ARM64).
- 🔄 **Doble modo de ejecución**:
  - **Modo Demonio**: ejecución periódica continua en bucle leyendo la configuración de archivos de configuración (`appsettings.json`, `appsettings.local.json` o variables de entorno). Permite también ejecutar una única iteración del bucle (`-1` / `--once`).
  - **Modo Ejecución Única (One-off)**: control total desde línea de comandos al proporcionar 6 argumentos para ejecuciones manuales rápidas.
- 📱 **Notificaciones en tiempo real por Telegram**: alertas instantáneas formateadas cada vez que un dominio desactiva o reactiva su _proxy_ de Cloudflare. Para evitar saturación, agrupa todos los cambios de un ciclo en un único mensaje consolidado.
- 🔑 **Precedencia inteligente de configuración**: resuelve parámetros desde archivos locales (`appsettings.local.json`, para desarrollo y que no vaya nada fuera del repo si haces un _fork_), `appsettings.json` y variables de entorno de forma segura para evitar subir credenciales a repositorios públicos.
- 🔍 **Auto-detección de Zonas de Cloudflare**: si no especificas el `CfZoneId`, el sistema lo buscará de manera autónoma utilizando la API de zonas de Cloudflare (para lo cual necesitarás un token de cuenta en vez de un token de perfil).
- 🌐 **Resolución DNS independiente mediante DoH (RFC 8484)**: consulta en paralelo los servidores públicos de Google (`8.8.8.8`), Cloudflare (`1.1.1.1`) y Quad9 (`9.9.9.9`) sobre HTTPS para evitar bloqueos o manipulaciones del DNS del operador, deduplicando las IPs obtenidas y usando el DNS del sistema solo como respaldo si fallan los tres. Sin esto, al usar por defecto el DNS del ISP, el programa podría recibir IPs no bloqueadas y no detectar el problema.
- 🗄️ **Caché temporal y resiliente de IPs de Cloudflare**: persiste en disco las IPs únicamente durante incidentes de bloqueo para tolerar reinicios del proceso, y se destruye automáticamente al reactivar el _proxy_.
- 🎨 **Interfaz de Consola Clara y Jerárquica**: salida estructurada y legible con sangrado en 2 niveles y emojis descriptivos para que se adapte al color nativo de cualquier terminal (macOS, PowerShell, Linux, personalizados...) sin problemas de contraste.

## Cómo ponerlo en marcha

Antes de arrancarlo hay que establecer los parámetros de funcionamiento: token de la API de Cloudflare (para poder poner y quitar el proxy), nombres de los dominios a controlar y sus zonas, etc...

### Parámetros de configuración

La aplicación busca y fusiona la configuración de varias fuentes con el siguiente orden de precedencia: **`appsettings.local.json` > `appsettings.json` > Variables de Entorno**.

El archivo `appsettings.local.json` es solo para desarrollo. Normalmente utilizarás `appsettings.json` o, si quieres ejecutarlo en un servidor en la nube o en un contenedor Docker, puede que te interese utilizar las variables de entorno.

### Opciones de configuración globales:

El programa dispone de las siguientes opciones globales establecidas bien en el archivo de configuración o como variables de entorno:

| Opción                            | Tipo     | Descripción                                                  | Variable de Entorno  | Valor por defecto                                  |
| --------------------------------- | -------- | ------------------------------------------------------------ | -------------------- | -------------------------------------------------- |
| `CfApiToken`                      | String   | Token de autenticación de Cloudflare (tipo portador / *Bearer*). | `CF_API_TOKEN`       | *(Requerido. Se explica más abajo cómo obtenerlo)* |
| `IntervalSeconds`                 | Entero   | Tiempo en segundos de espera base entre ciclos en el modo continuo *daemon*. | `INTERVAL_SECONDS`   | `300`                                              |
| `AdaptiveInterval`                | Booleano | Ajusta inteligentemente el tiempo de espera según la hora y la duración de partidos para reducir comprobaciones innecesarias (ver detalles más abajo). | `ADAPTIVE_INTERVAL`  | `true`                                             |
| `Verbosity`                       | String   | Nivel de detalle de los mensajes por consola en modo daemon: `ChangesOnly` (muestra ciclo inicial y luego solo cambios o errores) o `Full` (muestra todos los detalles en cada ciclo). | `VERBOSITY`          | `ChangesOnly`                                      |
| `Debug`                           | Booleano | Guarda en la subcarpeta `debug/` el JSON descargado de `StatusUrl` con fecha y hora en el nombre del archivo. | `DEBUG`              | `false`                                            |
| `StatusUrl`                       | String   | Endpoint de consulta del estado de bloqueo de IPs. Si cambiase en el futuro se podría modificar aquí. No es necesario ponerlo por defecto. | `STATUS_URL`         | `https://hayahora.futbol/estado/data.json`         |
| `Notifications:Telegram:Enabled`  | Booleano | Habilita o deshabilita el envío de alertas por Telegram.     | `TELEGRAM_ENABLED`   | `false`                                            |
| `Notifications:Telegram:BotToken` | String   | Token del bot de Telegram facilitado por @BotFather.         | `TELEGRAM_BOT_TOKEN` | `""` (Sin efecto)                                  |
| `Notifications:Telegram:ChatId`   | String   | Identificador numérico del chat de Telegram destino.         | `TELEGRAM_CHAT_ID`   | `""` (Sin efecto)                                  |
| `Notifications:Telegram:Silent`   | Booleano | Envía los mensajes a Telegram en modo silencio (sin sonido en destino). | `TELEGRAM_SILENT`    | `false`                                            |
| `Domains`                         | Lista    | Array de objetos de dominios a monitorear y conmutar.        | *(Solo en JSON)*     | `[]`                                               |



### Estructura de cada dominio bajo `Domains`:

Los dominios se configuran **siempre** en `appsettings.json` o `appsettings.local.json` (no es posible configurar dominios desde variables de entorno porque son estructuras complejas) y se hace mediante un array de objetos JSON con la siguiente estructura (los nombres son _case insensitive_):

- `name`: dominio raíz en Cloudflare (ej. `midominio.com`).
- `record`: subdominio o registro DNS que se modificará (ej. `www`, `api`, o `@` para indicar el dominio raíz).
- `type`: tipo de registro en la tabla DNS de Cloudflare (ej. `A`, `CNAME`, `AAAA`).
- `CfZoneId` _(Opcional)_: el ID de zona asignado por Cloudflare (lo puedes ver en la portada de tu dominio, a la derecha, abajo del todo). Si se deja vacío, el programa intentará resolverlo automáticamente consumiendo la API de zonas de Cloudflare, si has configurado una API de cuenta (pero si lo añades a mano te ahorras una llamada innecesaria a la API).

#### Ejemplo completo de `appsettings.json`:

```json
{
  "CfApiToken": "TU_CLOUDFLARE_API_TOKEN",
  "IntervalSeconds": 300,
  "AdaptiveInterval": true,
  "Verbosity": "ChangesOnly",
  "Debug": false,
  "StatusUrl": "https://hayahora.futbol/estado/data.json",
  "Notifications": {
    "Telegram": {
      "Enabled": false,
      "BotToken": "TU_TELEGRAM_BOT_TOKEN",
      "ChatId": "TU_TELEGRAM_CHAT_ID",
      "Silent": false
    }
  },
  "Domains": [
    {
      "name": "midominio.com",
      "record": "@",
      "type": "A",
      "CfZoneId": "opcional_zone_id_aqui"
    },
    {
      "name": "midominio.com",
      "record": "www",
      "type": "CNAME"
    }
  ]
}
```

Se incluye un archivo `appsettings.json` de ejemplo del que partir.

>[!IMPORTANT]
>Si en CloudEflare tienes configurados tanto el dominio principal (`midominio.com`) como el subdominio (`www.midominio.com`), debes **añadir ambos** a la monitorización si quieres que se desbloqueen adecuadamente.

> [!WARNING]
> **Sobre la propagación y la caché DNS local**: los cambios en Cloudflare se aplican de forma inmediata en sus servidores autoritativos. Sin embargo, cualquier dispositivo que haya consultado tu dominio recientemente (por ejemplo, tu propio navegador, tu sistema operativo o el router de tu ISP) guardará la dirección IP anterior en su **caché DNS local** durante el tiempo de vida del registro (TTL, que suele ser de 300 segundos / 5 minutos).
>
> Por este motivo, si estabas navegando por tu web justo antes del cambio, **tu ordenador puede tardar unos minutos en ver la nueva IP**. En cambio, **los visitantes nuevos o quienes no hayan entrado recientemente resolverán la IP actualizada de inmediato**. Para forzar la actualización instantánea en tu equipo de pruebas local, limpia la caché DNS de tu sistema operativo (`ipconfig /flushdns` en Windows, `sudo dscacheutil -flushcache; sudo killall -HUP mDNSResponder` en macOS, o `resolvectl flush-caches` en Linux) o prueba desde una red distinta (por ejemplo, desde el móvil con datos móviles).

> [!IMPORTANT]
> Si tu servidor web **no** tiene un certificado HTTPS propio asociado al dominio y solamente utiliza el de Cloudflare (usas Cloudflare [en modo "Flexible"](https://developers.cloudflare.com/ssl/origin-configuration/ssl-modes/flexible/), sin certificado en tu servidor) , **esto no te servirá** porque los navegadores modernos bloquean el acceso a sitios sin HTTPS válido. En este caso, configura un certificado SSL gratuito de Let's Encrypt o similar en tu servidor para que los usuarios puedan acceder sin problemas cuando el _proxy_ esté desactivado.

### Funcionamiento del Modo Adaptativo (`AdaptiveInterval`):

Cuando `AdaptiveInterval` está activo (valor por defecto `true`), la aplicación optimiza dinámicamente las pausas entre comprobaciones:

1. **Franja Valle (01:00 a 13:30 hora local)**: Debido a la ausencia de partidos en directo durante madrugadas y mañanas, la aplicación realiza una pausa continua directa hasta las 13:30 (media hora antes del inicio habitual de los primeros partidos para anticipar los bloqueos previos) sin realizar comprobaciones intermedias.
2. **Franja Activa (13:30 a 01:00 hora local)**: Periodo con emisión habitual de partidos y bloqueos previos. Comprueba el estado con la frecuencia estándar configurada en `IntervalSeconds` (por defecto **5 minutos** / 300 s).
3. **Bloqueo Activo (partido en curso)**: Al detectarse un bloqueo y desactivar el _proxy_, el servidor expone su IP de origen y la web continúa funcionando con normalidad. Como un partido dura más de 105 minutos (90 min + descanso), la aplicación aplica una pausa inicial de **100 minutos** sin peticiones innecesarias. Transcurridos esos 100 minutos, vuelve a comprobar con frecuencia corta para restaurar el _proxy_ de Cloudflare en cuanto finalice el partido.

Si se desactiva (`AdaptiveInterval: false`), la aplicación utilizará siempre el valor fijo de `IntervalSeconds`.

>[!WARNING]
>Debido a estas optimizaciones, dependientes de la zona horaria de España, es **muy importante** que el programa se ejecute en un **ordenador que esté en la zona horaria de España**.

## Cómo obtener el token de Cloudflare

Puedes utilizar dos tipos de tókenes en Cloudflare: uno más sencillo y uno avanzado.

### 1. Obtener token de API de tipo Perfil (Específico de Zona) en Cloudflare

Si prefieres restringir los permisos de tu API Token en Cloudflare por seguridad, puedes crear un token limitado a una sola zona específica.
- Ve a tu consola de `Cloudflare > My Profile > API Tokens` ([enlace directo](https://dash.cloudflare.com/profile/api-tokens)).
- Crea un token personalizado con el permiso `Zone - DNS - Edit`.
- En `Zone Resources`, selecciona `Specific zone` y elige el dominio o dominios deseados.

> [!IMPORTANT]
> Dado que este tipo de token no tiene privilegios de cuenta globales, no puede consultar la API de zonas para auto-descubrir IDs. **Implica obligatoriamente configurar el parámetro `CfZoneId`** para cada dominio en el archivo de configuración. El Id de zona lo puede ver en la portada del dominio en Cloudflare, en la zona de la derecha, muy abajo. No tiene pérdida.

### 2. Configurar token de API de tipo Cuenta (Auto-descubrimiento de Zonas)

Si deseas que la herramienta detecte automáticamente los IDs de zona de tus dominios sin tener que buscarlos e introducirlos a mano:
- En Cloudflare, ve a `Manage Accounts > Account API Tokens` (no hay acceso directo porque es distinto para cada cuenta).
- Crea un nuevo token personalizado con cualquier nombre (por ejemplo `SiFutbolNoCF`) y los siguientes permisos en el apartado `DNS & Zones`:
  - `DNS - Read/Edit` (para actualizar los registros).
  - `Zone - Read` (para buscar las zonas de la cuenta).
  
  Este sería su aspecto:

  ![Los ajustes de permisos para el token](imgs/cloudflare-token-permisos.png)

- En el desplegable de la parte superior (debajo de `Edit policy`) selecciona `All domains`
- Con este token, puedes dejar el campo `CfZoneId` vacío en la configuración y el programa se encargará de resolverlo en su primera ejecución.

## Ejemplo de log generado por la aplicación

El siguiente ejemplo muestra la salida estructurada de la consola cubriendo los diferentes estados posibles durante el ciclo de comprobación (detección de configuración, dominios sin cambios, activaciones/desactivaciones conmutadas con éxito, notificaciones enviadas, errores de Cloudflare y advertencias de conectividad):

```text
[2026-06-09 17:05:00] 🔍 CONFIG │ Auto-detectando ID de zona para midominio.com...
[2026-06-09 17:05:01] ✅ CONFIG │ ID de zona detectado para midominio.com: 9a5b7d6d5e4u3g2z1i0j

[2026-06-09 17:05:03] Consultando el estado de los dominios...

   ├─ 👀 midominio.com (tipo: A)
   ├─── ✅ Estado: no bloqueado. Estado proxy deseado: ACTIVAR.
   ├─── ℹ️ Sin cambios │ Ya está 🔒 ON (IP origen: 192.0.2.1)

   ├─ 👀 tiendaonline.es (tipo: A)
   ├─── 🔴 Estado: BLOQUEADO. Estado proxy deseado: DESACTIVAR.
   ├─── ✅ Actualizado │ 🔒 ON → 🔓 OFF (IP origen: 198.51.100.24)

   ├─ 👀 blog.midominio.com (tipo: CNAME)
   ├─── ✅ Estado: no bloqueado. Estado proxy deseado: ACTIVAR.
   ├─── ✅ Actualizado │ 🔓 OFF → 🔒 ON (IP origen: midominio.com)

   ├─── 📱 Alerta enviada por Telegram (2 dominios)

   ├─ 👀 errortest.com (tipo: A)
   ├─── ❌ Error al actualizar Cloudflare para errortest.com: Registro no encontrado.

   ├─ 👀 servicio-caido.com (tipo: A)
   ├─── ⚠️ Error al obtener el estado, se omitirá en este ciclo.

[2026-06-09 17:05:05] ✅ Ciclo completado
[2026-06-09 17:05:05] ⏳ Esperando 300 segundos antes de volver a comprobar │ Franja activa
```

## Configurar Notificaciones por Telegram (Opcional)

Si deseas recibir alertas inmediatas en tu teléfono móvil cada vez que la aplicación desactive o reactive el _proxy_ de Cloudflare de alguno de tus dominios, puedes configurar un bot de Telegram en menos de dos minutos:

1. **Crear el Bot con BotFather**:
   - Abre Telegram y busca el usuario oficial `@BotFather`.
   - Inicia la conversación y envía el comando `/newbot`.
   - Asigna un nombre visible y un nombre de usuario (este último debe terminar en `bot`, ej. `MiMonitorCF_bot`).
   - BotFather te proporcionará un **Token de acceso HTTP API** (ej. `123456789:ABCdefGhIJKlmNoPQRsTUVwxyZ`). Cópialo; este será tu `BotToken`.

2. **Iniciar conversación con tu Bot**:
   - Busca en Telegram tu nuevo bot por su nombre de usuario y pulsa **Iniciar** (o envía `/start`).

> [!IMPORTANT]
> El bot no puede enviarte mensajes si antes no has pulsado *Iniciar* con él.

3. **Averiguar tu ID de Chat (`ChatId`)**:
   
   - Puedes usar un bot auxiliar como `@userinfobot` o `@getmyid_bot` (inicia conversación con ellos y te devolverán tu `Id` numérico personal).
   - O bien, tras enviarle un mensaje cualquiera a tu nuevo bot, abre esta URL en tu navegador:
     ```text
     https://api.telegram.org/bot<TU_BOT_TOKEN>/getUpdates
     ```
     Busca el campo `"chat":{"id":123456789}` y anota ese número.
   
4. **Configurar SiFutbolNoCF**:
   - Introduce los valores en `appsettings.json` o `appsettings.local.json`:
     ```json
     "Notifications": {
       "Telegram": {
         "Enabled": true,
         "BotToken": "123456789:ABCdefGhIJKlmNoPQRsTUVwxyZ",
         "ChatId": "123456789"
       }
     }
     ```
   - O define las variables de entorno `TELEGRAM_ENABLED=true`, `TELEGRAM_BOT_TOKEN`, `TELEGRAM_CHAT_ID` (y opcionalmente `TELEGRAM_SILENT=true` para notificaciones silenciosas).

Recibirás notificaciones instantáneas como estas:

![Ejemplo de notificación](imgs/notif_telegram.png) 

> [!TIP]
> **Consolidación de alertas por ciclo**: Si tienes múltiples dominios configurados y varios cambian de estado a la vez, SiFutbolNoCF enviará **un único mensaje agrupado** detallando todos los cambios ocurridos para no saturar tu chat.

## Redirigir logs a un archivo en disco (Modo Daemon)

Si estás ejecutando la aplicación en modo demonio permanente (por ejemplo, en un servidor Linux o mediante Systemd) y deseas almacenar toda la salida por consola en un archivo de log físico en disco para auditorías, puedes redirigir los flujos estándar de salida a un archivo y dejar los errores directamente a la terminal para detectarlos con facilidad:

**En Linux / macOS:**

```bash
./SiFutbolNoCF >> ./sifutbolnocf.log 2> /dev/tty &
```

> [!NOTE]
> El operador `>>` añade los logs al final del archivo, `2> /dev/tty` envía errores a la terminal, y el `&` final envía el proceso a segundo plano. Te devuelve el PID del proceso para matarlo más tarde con `kill <PID>`. Si cierras la terminal, el sistema finaliza el proceso. Si deseas mantener el proceso tras cerrar la terminal, usa `nohup ./SiFutbolNoCF >> /var/log/sifutbolnocf.log 2>&1 &`.

> [!IMPORTANT]
> Para poder ejecutarlo **en Mac** tendrás que otorgarle **permisos de ejecución** con `chmod +x SiFutbolNoCF`. Además, **la primera vez** que lo ejecutes, al ser un programa descargado de internet, tendrás que **autorizar su ejecución** desde los ajustes de seguridad del sistema:
>
>![El ajuste que debes marcar](imgs/macos-ajustes-seguridad.webp)

**En Windows (PowerShell):**

```powershell
Start-Process -FilePath ".\SiFutbolNoCF.exe" -RedirectStandardOutput "sifutbolnocf.log" -RedirectStandardError "sifutbolnocf.err.log"
```

> [!NOTE]
> - **Cerrar la terminal**: `Start-Process` crea un proceso independiente. Si cierras la ventana de Terminal o PowerShell, el programa **sigue ejecutándose en segundo plano**.
> - **Comprobar y detener**: puedes consultar si está activo con `Get-Process SiFutbolNoCF` y detenerlo con `Stop-Process -Name SiFutbolNoCF`.
> - **Modo oculto**: añade el parámetro `-WindowStyle Hidden` para no abrir pestañas en Windows Terminal.
>   - *Ventaja*: El proceso no muestra ninguna ventana en pantalla.
>   - *Inconveniente*: Debes recordar que sigue en ejecución y detenerlo a mano con `Stop-Process` cuando quieras pararlo (pero si lo pones en modo "daemon" no querrás detenerlo nunca. Puedes preparar una tarea programada para que se ejecute solo ante cualquier reinicio del sistema).

![Aspecto del terminal en Windows con los comandos explicados](imgs/windows-terminal.png)

## Setup Alternativo (Evitar tener el PC encendido)

### A. Configuración en Azure WebJobs

Para ejecutar esta herramienta de forma continua en la nube sin costo adicional o dentro del plan gratuito de App Services:

1. Descarga (o compila) la aplicación para `win-x64`.
2. Ve al directorio de salida de publicación y comprime en un archivo `.zip` los archivos (incluyendo el ejecutable `SiFutbolNoCF.exe` y tu archivo `appsettings.json`).
3. Ve a tu recurso **App Service** en Azure Portal.
4. En el menú lateral, busca `WebJobs` y haz clic en `Add`.
5. Rellena los datos:
   - `Name`: `si-futbol-no-cf`
   - `File Upload`: sube tu archivo `.zip`.
   - `Type`: selecciona `Continuous` (para modo demonio continuo) o `Triggered` (programado mediante una expresión CRON si usas el modo único `-1`).
   - `Scale`: `Single Instance`.
6. Haz clic en `OK`. Azure ejecutará tu binario de forma ininterrumpida y mantendrá un log del proceso.

### B. Ejecución programada con GitHub Actions

Si prefieres no depender de ningún servidor propio o Azure App Service, puedes configurar un flujo de trabajo programado (_workflow schedule_) en GitHub:

1. Añade tus credenciales de Cloudflare a los _Secrets_ del repositorio de GitHub (ej. `CF_API_TOKEN` y `CF_ZONE_ID`).
2. Si deseas alertas, añade también los secretos `TELEGRAM_ENABLED`, `TELEGRAM_BOT_TOKEN` y `TELEGRAM_CHAT_ID`.
3. Crea un archivo en tu repositorio bajo `.github/workflows/check-dns.yml` con una ejecución por ejemplo cada 5 minutos:

```yaml
name: SiFutbolNoCF
on:
  schedule:
    - cron: '*/5 * * * *' # Cada 5 minutos
  workflow_dispatch: # Permite ejecutar manualmente

jobs:
  run-switch:
    runs-on: ubuntu-latest
    steps:
      - name: Descargar repositorio
        uses: actions/checkout@v4
      - name: Configurar .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0.x'
      - name: Ejecutar app (modo daemon pero una única vez)
        run: dotnet run --project SiFutbolNoCF.csproj -- -1
        env:
          CF_API_TOKEN: ${{ secrets.CF_API_TOKEN }}
          TELEGRAM_ENABLED: "true"
          TELEGRAM_BOT_TOKEN: ${{ secrets.TELEGRAM_BOT_TOKEN }}
          TELEGRAM_CHAT_ID: ${{ secrets.TELEGRAM_CHAT_ID }}
          #OPCIONAL
          #TELEGRAM_SILENT: "true"
          STATUS_URL: "https://hayahora.futbol/estado/data.json"
```

## Preguntas frecuentes

### ¿Por qué lo necesito?
Si tu sitio web es legítimo y se ve afectado colateralmente por bloqueos de rangos de IPs de Cloudflare en determinados ISP durante eventos deportivos, este _script_ permite alternar de forma autónoma entre la protección de _proxy_ de Cloudflare y la conexión directa para saltarse las restricciones de ruta del ISP. Básicamente desactiva Cloudflare en tu dominio mientras dura el fútbol y lo vuelve a activar después, sin que tengas que hacer nada manualmente.

### ¿Es legal?
Sí. El programa únicamente interactúa con tu propia cuenta de Cloudflare a través de su API pública para modificar registros de DNS que te pertenecen legalmente. No ataca ni modifica sistemas ajenos. Solo te evita un problema.

### ¿Puedo monitorizar varios dominios?
Sí. La sección `Domains` de la configuración admite un número ilimitado de dominios y subdominios. Cada uno será evaluado de forma individual contra el servicio de estado y actualizado de forma independiente. Eso sí, dado que la clave de API es para una cuenta de Cloudflare determinada, todos los dominios deberían estar bajo esa misma cuenta (o al menos la API debería tener permisos para gestionarlos).

### ¿Qué pasa si se cae hayahora.futbol?
Si el _endpoint_ del estado de bloqueo no responde o devuelve un JSON no válido, el programa mostrará una advertencia en la consola omitiendo el dominio problemático y continuará procesando el resto de la lista. En el siguiente ciclo volverá a reintentar la conexión.

### ¿Cómo puedo probar si funciona?
1. Puedes forzar la conmutación manual utilizando el modo de ejecución única (*one-off*) pasando los 6 argumentos necesarios. Por ejemplo, desactivando el _proxy_:
   ```bash
   SiFutbolNoCF.exe miweb.com @ A false mi-api-token mi-zone-id
   ```
2. Revisa tu panel de DNS en Cloudflare para constatar si la nube del registro correspondiente ha cambiado a color gris.

## Apoya el proyecto / Donaciones

¡Toda ayuda es bienvenida! Si esta aplicación te soluciona un problema gordo (tu web no disponible y no puedes facturar o atender a tus clientes), puedes apoyarme con una donación para mantener este y otros proyectos de código abierto:

- [**Mecenazgo en GitHub (Sponsor)**](https://github.com/sponsors/jmalarcon)
- [**Donar en PayPal**](https://www.paypal.me/jmalarcon)

También puedes apoyar dándole una ⭐ estrella al repositorio y compartiéndolo con otras personas a quienes les pueda resultar útil.

## Arquitectura y Detalles Técnicos

El proyecto sigue una arquitectura modular y desacoplada construida sobre .NET 10 bajo la filosofía **Zero-Dependencies** (empleando exclusivamente la BCL de .NET):

```mermaid
graph TD
    Program[Program.cs - CLI / Presentación] --> ProxySyncService[ProxySyncService]
    Program --> ConfigurationManager[ConfigurationManager]
    ProxySyncService --> FootballStatusService[FootballStatusService]
    ProxySyncService --> CloudflareService[CloudflareService]
    ProxySyncService --> DnsResolverService[DnsResolverService]
    ProxySyncService --> IpCacheService[IpCacheService]
    ProxySyncService --> NotificationService[NotificationService]
```

### Componentes Principales

- **`Program.cs`**: Punto de entrada, procesamiento de argumentos de línea de comandos y renderizado jerárquico de la interfaz en consola.
- **`ProxySyncService`**: Servicio estático especializado que orquesta la evaluación de bloqueos, conmutación inteligente del proxy en Cloudflare, persistencia de IPs en caché y cálculo de intervalos adaptativos.
- **`FootballStatusService`**: Cliente HTTP de alto rendimiento que descarga y parsea el archivo `data.json` del endpoint oficial mediante `JsonDocument` para extraer las IPs bloqueadas en tiempo real.
- **`CloudflareService`**: Comunicación con la API REST v4 de Cloudflare para consultar y modificar el estado de los registros DNS y resolver IDs de zonas.
- **`DnsResolverService`**: Resolución DNS nativa multiplataforma mediante `System.Net.Dns.GetHostAddressesAsync` para obtener las IPs públicas asignadas al dominio.
- **`IpCacheService`**: Gestión de la caché temporal en disco (`.sifutbolnocf.cache.json`) que almacena las IPs conocidas de Cloudflare durante el bloqueo para tolerar reinicios del proceso.
- **`NotificationService`**: Fachada extensible de notificaciones que coordina los canales configurados (Telegram) para enviar alertas consolidadas por ciclo.

## Cómo compilar desde el código fuente

Si prefieres compilar la aplicación por tu cuenta o realizar modificaciones en el código fuente:

### Requisitos previos
- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) instalado en tu sistema.

### 1. Compilación estándar y ejecución local
Para compilar y ejecutar directamente el proyecto en modo desarrollo:

```bash
# Compilar el proyecto
dotnet build

# Ejecutar una comprobación única
dotnet run -- --once

# Ejecutar en modo demonio continuo
dotnet run
```

### 2. Generar ejecutables autónomos (Single-File Self-Contained)
El proyecto está configurado para generar binarios independientes que no requieren tener instalado el runtime de .NET 10 en la máquina de destino:

- **En Windows**: ejecuta el script por lotes incluido en la raíz para compilar todas las plataformas de golpe:
  ```cmd
  build.bat
  ```

- **En Linux / macOS**: concede permisos de ejecución (solo la primera vez) y lanza el script bash:
  ```bash
  chmod +x build.sh
  ./build.sh
  ```
  Los binarios generados se guardarán organizados en la carpeta `./build/` para cada arquitectura (`SiFutbolNoCF_win-x64`, `SiFutbolNoCF_win-arm64`, `SiFutbolNoCF_osx-x64`, `SiFutbolNoCF_osx-arm64`, `SiFutbolNoCF_linux-x64`, `SiFutbolNoCF_linux-arm64`).

- **Mediante el CLI de .NET** para una plataforma específica:
  ```bash
  # Para Windows (x64)
  dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o ./dist/SiFutbolNoCF_win-x64
  
  # Para Linux (x64)
  dotnet publish -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o ./dist/SiFutbolNoCF_linux-x64
  
  # Para macOS con procesadores Apple Silicon (ARM64)
  dotnet publish -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=true -o ./dist/SiFutbolNoCF_osx-arm64
  ```

## Cómo contribuir

¡Toda ayuda es bienvenida! Si quieres mejorar el proyecto:

- **Reporta Bugs o sugiere ideas**: abre una [Issue](https://github.com/jmalarcon/SiFutbolNoCF/issues) describiendo la situación.
- **Envía mejoras de código**: haz un _Fork_ del proyecto, realiza tus cambios en una rama específica y abre un _Pull Request_.

## Posibles mejoras futuras

- Añadir soporte para especificar clave de API y zona directamente en `appsettings.json` **para cada dominio individual**, permitiendo gestionar dominios de diferentes cuentas de Cloudflare. Ahora solo se permite la gestión de dominios bajo la misma cuenta de Cloudflare (misma clave de API).
- Nuevas vías de notificación: soporte para canales adicionales como correo electrónico (vía servidor SMTP), Discord, Slack o Webhooks HTTP genéricos si existe interés por parte de la comunidad.

## Licencia

Este proyecto está bajo la Licencia **Apache 2.0**. Consulta el archivo `LICENSE` adjunto para obtener más información.
