# Roadmap y visión — AudioRouter

Estado al 17-12-2026. Este documento separa lo **hecho y verificado**, lo **pendiente cercano** y la **visión de largo plazo**, para que el proyecto se pueda retomar sin releer todo el código.

---

## Hecho y verificado

- Descubrimiento reactivo de dispositivos de **entrada y salida** con sus sesiones, estados (activo/no disponible agrupados) y procesos inactivos/ocultos controlables.
- **Enrutado en vivo por proceso** (loopback WASAPI) arrastrando tarjetas: directo entre cualquier par de salidas, **multi-origen** (varias sesiones del mismo proceso), con rollback, preview punteada, toast de estado y overlay de ruta deseada.
- Volúmenes: dispositivos **lineales como Windows/Fn+↑↓**, procesos **log suave −24 dB**; mute real de endpoint y de sesión (con mute por bridge en rutas vivas).
- Grafo con focus fuerte, sesiones activas no-focus en líneas tenues, inactivas sin línea (chips informan), y selección que se limpia si la sesión desaparece.
- Ventana custom oscura con icono en el `.exe`, maximizado respetando la barra de tareas (`WM_GETMINMAXINFO`).
- **Puente a micrófono virtual implementado por código**: drop sobre el lado captura de un cable virtual (`X Output`) enruta al lado reproducción emparejado (`X Input`). Falta la prueba E2E con cable real (ver abajo).

## Pendiente cercano (siguiente sesión natural)

1. **Probar E2E con VB-CABLE instalado**: instalar (admin + reinicio), arrastrar Firefox → `CABLE Input`, poner `CABLE Output` como micrófono en Discord y comprobar nivel de entrada. Ajustar si los nombres reales difieren de la convención asumida.
2. **Mic bus — cambiar de micrófono físico sin tocar Discord**: capturar el micrófono elegido (WASAPI capture compartida, sin loopback de proceso) y reproducirlo en `CABLE Input` reusando `RealtimeAudioBridge`. En UI sería arrastrar la tarjeta de entrada deseada sobre el cable (o sobre el proceso que escucha, p. ej. Discord, y decidir semántica). Sin atenuar nada: la captura compartida no afecta a otras apps que usen el mismo mic.
   - Dificultad estimada: media. Riesgos: latencia acumulada (captura → bridge → cable → Discord), niveles (la captura WASAPI no pasa por volumen de endpoint igual que la reproducción; calibrar ganancia 1:1 y dejar el mute de endpoint como control).
3. **Tests automatizados**: poblar `tests/` con fakes de `IAudioVolumeController`/`IAudioDeviceProvider` para `MainViewModel` (overlay multi-origen, limpieza de selección, escalas) y tests puros de `VolumeScale`/`RealtimeAudioBridge` (conversión de tasas, rampa de mute). Hoy la verificación es manual + UI Automation ad-hoc.
4. **Duplicar a dos destinos** (escuchar por audífonos *y* mandar al cable a la vez): requiere fan-out del bridge (un productor, N consumidores) en el engine. Hoy enrutar reemplaza.

## Visión de largo plazo (dejada para después a propósito)

La idea original del proyecto, aún no iniciada:

- **Servicio en segundo plano** siempre activo (tray/Windows service) que mantenga las rutas aunque se cierre la ventana.
- **Atajos estilo Xbox Game Bar** (overlay con Win+G o similar) para cambiar salidas/volúmenes sin abrir la app completa.
- **Host de apps hijas**: que AudioRouter aloje/puente procesos hijos y pueda inyectarles audio de forma controlada (sin esto, solo podemos leer su salida vía loopback, no escribir en su captura).

### ¿Un driver virtual propio, estilo DAEMON Tools?

Pregunta frecuente al retomar: *“¿no podría AudioRouter crear sus propios micrófonos virtuales sin cosas externas?”*

Respuesta corta: **sí, pero es otro proyecto (un driver kernel), no una feature de la app.**

- DAEMON Tools crea drives virtuales con un driver de almacenamiento firmado. Equivalente en audio: un driver **PortCls/WDM** que publique un par reproducción/captura unidos por un buffer circular en kernel, con un servicio user-mode que escribe ahí el audio capturado.
- Windows **no** permite crear endpoints de captura en user-mode (`IAudioEndpoint` no crea endpoints; el Audio Engine enumera solo dispositivos kernel). Toda herramienta seria termina instalando un driver existente (VB-CABLE, VoiceMeeter) por esto.
- Camino prototipo en un solo PC: fork del sample `SimpleAudioSample`/`SYSVAD` de Microsoft + firma de prueba (`testsigning`, Secure Boot puede bloquearlo) + INF propio. Este equipo ya tiene Visual Studio/Windows Kits, así que el prototipo es evaluable.
- Camino producto: certificado **EV** + cuenta Microsoft Partner Center + envío **attestation** (y WHQL/HLK si se distribuye por Windows Update). Costos recurrentes, mantenimiento por versión de Windows, y todo bug es pantalla azul.
- Alternativas descartadas: inyectar hooks en Discord/otros procesos (frágil, anticheat/updates lo rompen, no es el espíritu del proyecto); “Stereo Mix” como micrófono (captura todo el sistema, no por proceso).

Decisión tomada por ahora: seguir con cable firmado de terceros y dejar el driver propio como opción explícita solo si el proyecto se distribuye a terceros usuarios.

## Criterios para retomar

- Si hay VB-CABLE instalado: empezar por el punto E2E (1) y luego mic bus (2).
- Si no: lo primero es decidir driver externo (instalar VB-CABLE) vs. prototipo de driver propio con test-signing.
- Antes de tocar el router: releer `docs/ARCHITECTURE.md` §2 (multi-origen y rollback) — es la zona con más invariantes.
