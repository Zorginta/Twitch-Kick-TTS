# TTS

Aplicación de escritorio para Windows que lee mensajes de Twitch y Kick en voz alta. Elegí entre Amazon Polly, las voces instaladas de Windows, Fish Audio, ElevenLabs o TTS.Monster, y controlá la salida de audio y la cola desde una interfaz gráfica.

## Funciones

- Lectura del chat de Twitch con un comando configurable, filtros y cooldown por usuario.
- Recompensa de Channel Points opcional, con texto ingresado por el espectador y opciones de cooldown.
- Conexión opcional a Kick mediante el relay compartido configurado por el proyecto.
- Cinco motores: Amazon Polly, Windows local, Fish Audio, ElevenLabs y TTS.Monster.
- Selección de voces y opciones específicas de cada proveedor.
- Proveedores de respaldo opcionales cuando el motor principal informa que se agotó la cuota. Un respaldo cloud puede generar cargos.
- Cola con controles para probar, pausar, saltar y limpiar mensajes.
- Selección de salida de audio de Windows.
- Registro local de uso y consulta manual de los saldos que informan algunas APIs.
- Tema claro y oscuro.

## Descarga y ejecución

Descargá el ZIP para Windows x64 desde [Releases](https://github.com/Zorginta/Twitch-Kick-TTS/releases), extraé toda la carpeta y ejecutá `TTS.exe`. No muevas el ejecutable fuera de la carpeta: necesita los archivos que vienen junto con él.

El paquete de release debería ser autocontenido, por lo que no requiere instalar el SDK de .NET. La aplicación no tiene instalador; para quitarla, cerrala y eliminá la carpeta extraída. La configuración personal se guarda por separado en `%AppData%\TTS`.

La aplicación no está firmada digitalmente. Windows o algunos antivirus podrían mostrar advertencias para un ejecutable descargado. Descargá los paquetes solo desde **Releases** de este repositorio.

## Configuración inicial

1. Abrí **Conexiones** y vinculá tu cuenta de Twitch. Cada usuario autoriza su propia cuenta; la aplicación incluye un Client ID público y no necesita que configures un Client Secret.
2. En **Twitch**, escribí el nombre del canal, elegí el comando y ajustá el cooldown. El comando predeterminado es `!tts`.
3. En **Motor TTS**, seleccioná el proveedor. Agregá las credenciales requeridas por ese proveedor, elegí voz y modelo, y guardá la configuración.
4. En **Audio**, elegí la salida de Windows en la que querés escuchar las voces.
5. Usá **Probar voz** o enviá un mensaje al chat con el comando configurado.

Para que el stream escuche la voz, configurá OBS para capturar la salida de audio seleccionada. La app no configura automáticamente las fuentes de audio de OBS.

### Twitch Channel Points

La recompensa es opcional. Para crearla y administrar sus canjes, la cuenta vinculada debe ser dueña del canal y tener acceso a Channel Points. Activá la opción en **Twitch**, volvé a vincular la cuenta para conceder el permiso adicional y usá **Crear recompensa TTS**. La aplicación solo administra automáticamente una recompensa que ella misma creó.

### Kick

La conexión a Kick depende de que el relay compartido del proyecto esté disponible. El usuario autoriza su cuenta desde la aplicación; no necesita instalar `cloudflared`, abrir puertos ni desplegar su propio relay.

## Motores, credenciales y costos

- **Amazon Polly:** requiere credenciales de AWS y una región. El uso puede generar cargos; consultá los precios y las condiciones de tu cuenta antes de usarlo.
- **Windows local:** usa las voces instaladas en Windows. No necesita cuenta ni API key y no genera cargos de proveedor.
- **Fish Audio:** requiere una API key. El modelo predeterminado es `s3-pro-free`, ofrecido por Fish Audio a costo cero bajo sus límites de uso razonable. La facturación de la API y los planes del sitio de Fish Audio son conceptos separados. Revisá las [tarifas y condiciones actuales](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits/).
- **ElevenLabs:** requiere una API key; el consumo depende de la cuenta y del modelo elegido.
- **TTS.Monster:** requiere un token; revisá los límites y condiciones actuales del proveedor. La app limita el texto por solicitud según las restricciones que aplica su integración.

Los precios, modelos gratuitos y límites de los proveedores pueden cambiar. El contador de caracteres de la app es una estadística local y no necesariamente coincide con bytes, créditos, minutos o facturación del proveedor. Los límites mensuales configurados en **Consumo** son orientativos: no detienen el TTS ni bloquean solicitudes.

## Privacidad y almacenamiento

- La configuración y las estadísticas se guardan en `%AppData%\TTS` (`config.json` y `usage.json`).
- Las claves y tokens se almacenan localmente protegidos con DPAPI de Windows. Esa protección está vinculada al usuario de Windows; copiar los archivos protegidos a otra cuenta o PC no es un método para transferir credenciales.
- Los mensajes enviados a un motor cloud se transmiten al proveedor seleccionado para generar el audio. Revisá sus políticas de privacidad y condiciones.
- La interfaz local se sirve únicamente en `localhost`; no está pensada para exponerse a Internet.
- No subas `config.json`, `aws.protected`, archivos de uso ni credenciales a GitHub.

Para conservar tus ajustes al actualizar, cerrá TTS antes de reemplazar la carpeta de la aplicación y no borres `%AppData%\TTS`.

## Compilar desde el código fuente

Requiere Windows y el SDK de .NET correspondiente al `TargetFramework` del proyecto. Desde la raíz del repositorio:

```powershell
dotnet build .\src\TwitchTtsGui\TwitchTtsGui.csproj -c Release
```

Para generar un paquete autocontenido de Windows x64:

```powershell
dotnet publish .\src\TwitchTtsGui\TwitchTtsGui.csproj -c Release -r win-x64 --self-contained true -o .\publish\TTS-win-x64
```

Comprimí **todo** el contenido de `publish\TTS-win-x64` para adjuntarlo a un release; no distribuyas solo `TTS.exe`.

## Reportar problemas

Antes de abrir un issue, indicá la versión de TTS, la versión de Windows, los pasos para reproducirlo y el mensaje de error. No adjuntes API keys, tokens, `aws.protected` ni un `config.json` sin revisar y quitar cualquier dato personal.

## Licencia

Este repositorio no incluye una licencia de software. No se concede permiso explícito para reutilizar o redistribuir el código.
