# AudioRouter

Aplicación de escritorio para Windows que permite **ver y controlar el audio del sistema como un grafo**: dispositivos de entrada, procesos/sonidos y dispositivos de salida, con líneas de conexión en vivo.

Permite, entre otras cosas:

- Mover el sonido de una aplicación (Firefox, un juego, Discord…) de una salida a otra **arrastrando su tarjeta**, sin cambiar la salida por defecto de Windows.
- Ajustar el volumen maestro de cada dispositivo de entrada/salida y el volumen/mute de cada proceso.
- Ver en qué dispositivos tiene sesión cada proceso, también los que están inactivos/ocultos.
- Enviar el audio de un proceso a un **micrófono virtual** (p. ej. VB-CABLE) para que otra app lo escuche como si fuera tu voz.

> Estado al 17-12-2026 · Rama `feature/audio-sessions` · Último commit: `1e1eefa` (virtual microphone routing) · Ver [Estado del proyecto](#estado-del-proyecto) y [docs/ROADMAP.md](docs/ROADMAP.md).

---

## Requisitos

| Requisito | Motivo |
|---|---|
| Windows 10 build **19041** o superior (idealmente Windows 11) | Process loopback de WASAPI (`WasapiRecorder.WithProcessLoopback`) |
| .NET 10 SDK | Compilar el proyecto (`net10.0-windows`) |
| Permisos normales de usuario | El enrutado en vivo es user-mode; no requiere admin ni drivers propios |

## Compilar y ejecutar

```powershell
# Compilar toda la solución
dotnet build AudioRouter.slnx

# Ejecutar la app (WPF)
dotnet run --project src\AudioRouter.Desktop\AudioRouter.Desktop.csproj

# O lanzar el binario ya compilado
src\AudioRouter.Desktop\bin\Debug\net10.0-windows\AudioRouter.Desktop.exe
```

> Si `dotnet build` falla con *“The process cannot access … AudioRouter.Desktop.exe because it is being used by another process”*, cierra la app abierta antes de compilar.

Herramienta de diagnóstico por consola (escanea dispositivos y sesiones render/capture sin UI):

```powershell
dotnet run --project tools\AudioRouter.Discovery\AudioRouter.Discovery.csproj
```

---

## Guía rápida de la interfaz

![Icono de AudioRouter](src/AudioRouter.Desktop/Assets/AudioRouter.png)

La ventana tiene tres columnas y un canvas de líneas conectándolas:

| Columna | Contenido | Acciones |
|---|---|---|
| **Input devices** (izquierda, cian) | Micrófonos / endpoints de captura con su volumen maestro | Slider de nivel (lineal, como Windows) y botón mute |
| **Processes** (centro, violeta) | Procesos con sesiones de audio, con chips `IN`/`OUT` por dispositivo | Slider de volumen de la app (log suave), mute, y **arrastrar la tarjeta sobre una salida** para mover su sonido |
| **Output devices** (derecha, esmeralda) | Altavoces, audífonos USB, monitor, cables virtuales… | Slider de nivel (lineal, como Windows) y mute; son destinos de drop |

### Las líneas del grafo

| Apariencia | Significado |
|---|---|
| **Gruesa con puntos** | Proceso seleccionado o en arrastre (focus) |
| **Delgada y tenue** | Sesión **activa** de otro proceso (visible sin seleccionarlo) |
| **Punteada** | Destino bajo el cursor mientras arrastras |
| **Sin línea** | Sesión inactiva/expirada (no está sonando): su destino igual se ve en los chips `IN`/`OUT` de la tarjeta |

Si la sesión seleccionada desaparece (el proceso cierra su audio), la selección se limpia y **no queda ninguna línea flotando**.

### Grupos plegados (abajo de cada columna)

- `Unavailable inputs/outputs (N)`: dispositivos desconectados/deshabilitados/no presentes. Solo informativos.
- `Hidden processes (N) · view & control`: procesos inactivos/expirados. Al expandirlos ves su destino actual, puedes ajustar su volumen/mute y **arrastrarlos para re-enrutarlos** (excepto sistema/expirados, que son solo informativos).

### Arrastrar = mover el sonido

1. Arrastra la tarjeta de un proceso (p. ej. Firefox) sobre la salida destino (p. ej. tus audífonos USB).
2. El destino se ilumina (`Drop here`), hay una línea punteada de preview y al soltar el audio suena en el nuevo dispositivo a nivel completo; deja de sonar en el origen.
3. El volumen **del proceso se conserva** al moverlo; el volumen maestro de cada dispositivo es independiente.
4. Un proceso puede tener sesiones en **varios dispositivos a la vez** (multi-origen): al soltarlo en un destino se capturan todas las sesiones que están fuera de ese destino, sin necesidad de pasar por un “intermediario”.

---

## Volúmenes y mute

- **Dispositivos (entrada y salida)**: escala **lineal 1:1 con el scalar de Windows** — el mismo % que muestra el flyout de Windows y que cambian las teclas **Fn+↑/↓** del notebook. 50 % aquí = 50 % en Windows = −6 dB. Referencia bajo el slider: `0% · 50% · 100%`.
- **Procesos**: escala **logarítmica suave** de **−24 a 0 dB** a la derecha se muestra dB real + % perceptual. Referencia bajo el slider: `-24 · -16 · -8 · 0 dB`.
  - 50 % → −12 dB (≈25 % de amplitud) · 70 % → −7,2 dB (≈44 %) · 100 % → 0 dB.
  - (Antes era −60 dB y el audio casi no se escuchaba hasta el ~70 % del slider; por eso se suavizó.)
- **Botón mute** junto a cada slider: altavoz ↔ altavoz tachado en rojo; el texto pasa a `Muted` y el volumen subyacente se conserva. Actúa sobre:
  - el endpoint (volumen maestro de Windows) en dispositivos;
  - la sesión de Windows en procesos;
  - si el proceso está enrutado, sobre el **puente de audio** hacia el destino (rampa de ~3 ms anti-clics), sin mutear la sesión origen — mutear el origen detendría la captura loopback. Al deshacer la ruta, el mute deseado se restaura en la sesión.

---

## Micrófono virtual (que Discord escuche YouTube o el juego)

Windows **no permite** que una app normal cree un micrófono virtual ni inyecte audio en el stream de captura de otra app: los endpoints de captura los publica un **driver kernel firmado**. La vía estándar es instalar una sola vez un cable virtual firmado, por ejemplo **VB-CABLE** (gratuito):

1. Instala VB-CABLE (como administrador) y reinicia. Aparecen dos dispositivos:
   - `CABLE Input` — lado de **reproducción** (columna de salidas en AudioRouter).
   - `CABLE Output` — lado de **captura** (columna de entradas; es el “micrófono” que elegirás en Discord).
2. En AudioRouter, arrastra el proceso que quieres “hablar” (Firefox/YouTube, el juego) sobre **`CABLE Input`**… o directamente sobre **`CABLE Output`** en la columna de entradas: AudioRouter detecta el par emparejado y enruta al lado de reproducción, con el aviso *“now plays into virtual microphone ‘CABLE Output’”*.
3. En **Discord**, elige como micrófono `CABLE Output`. Discord escuchará ese proceso en vez de tu micrófono físico, y cambiar de fuente es arrastrar en AudioRouter, sin tocar Discord otra vez.

Notas honestas:

- Este puente por convención de nombres (`X Output` captura ↔ `X Input` reproducción) está **implementado, pero pendiente de prueba E2E con un cable real instalado** — en el equipo de desarrollo no había ninguno al momento de documentar.
- Enrutar a un cable **mueve** el sonido ahí (deja de salir por tus audífonos). Hoy no hay “duplicar a dos destinos”.
- ¿Y crear los dispositivos virtuales dentro de AudioRouter al estilo DAEMON Tools (driver propio)? Técnicamente posible, pero es otro proyecto: driver kernel con firma EV + attestation de Microsoft, riesgo de pantallas azules y mantenimiento por versión de Windows. Detalle y roadmap en [docs/ROADMAP.md](docs/ROADMAP.md).

---

## Arquitectura

```text
AudioRouter/
├── AudioRouter.slnx
├── README.md                  ← este archivo
├── docs/
│   ├── ARCHITECTURE.md        ← motor de enrutado, bridge, escalas, decisiones
│   └── ROADMAP.md             ← mic bus, driver propio, visión futura
├── src/
│   ├── AudioRouter.Core/                  # Dominio + aplicación (sin Windows)
│   │   ├── Domain/Models/                 # AudioDevice, AudioSession, estados…
│   │   ├── Application/Interfaces/        # IAudioDeviceProvider, IAudioOutputRouter,
│   │   │                                  # IAudioVolumeController
│   │   └── Application/UseCases/          # GetOutputDevices, GetInputDevices,
│   │                                      # RouteProcessOutput, AudioDeviceOrdering
│   ├── AudioRouter.Infrastructure/        # Windows Core Audio (NAudio)
│   │   └── Windows/CoreAudio/
│   │       ├── NAudioDeviceProvider.cs            # IObservable de dispositivos (Rx)
│   │       ├── AudioDeviceEnumerator.cs           # snapshots render/capture
│   │       ├── AudioDeviceMapper.cs               # MMDevice → dominio (+ mute de sesión)
│   │       ├── AudioDeviceChangeNotifier.cs       # IMMNotificationClient
│   │       ├── AudioSessionChangeNotifier.cs      # sesiones por endpoint (resync/poda)
│   │       ├── AudioSessionEventsHandler.cs       # callbacks COM → Changed
│   │       ├── WindowsAudioOutputRouter.cs        # rutas loopback multi-origen + vol/mute
│   │       ├── ProcessLoopbackRoutingEngine.cs    # captura proceso → reproducción destino
│   │       └── RealtimeAudioBridge.cs             # ring SPSC, ASRC, fade/mute ramp
│   └── AudioRouter.Desktop/               # WPF + MVVM
│       ├── App.xaml(.cs)                  # DI manual y arranque
│       ├── Assets/AudioRouter.ico|png     # icono del ejecutable y ventana
│       ├── ViewModel/
│       │   ├── MainViewModel.cs           # colecciones, grafo, overlay de rutas, callbacks
│       │   ├── AudioDeviceItemViewModel.cs# volumen/mute de endpoint (lineal Windows)
│       │   ├── Input/OutputDeviceItemViewModel.cs
│       │   ├── ProcessItemViewModel.cs    # volumen log −24 dB, mute, CanRoute
│       │   ├── RoutingConnection.cs       # línea dispositivo↔proceso (IsActive = suena)
│       │   ├── VolumeScale.cs             # escalas lineal/log y formato %·dB
│       │   └── ViewModelBase.cs
│       └── Views/
│           ├── MainWindows.xaml           # UI completa (tema oscuro, plantillas, sliders)
│           └── MainWindows.xaml.cs        # drag&drop, líneas canvas, maximizado/taskbar
├── tools/
│   └── AudioRouter.Discovery/             # CLI de diagnóstico de dispositivos/sesiones
└── tests/                                 # (reservado; hoy sin tests automatizados)
```

Capas y dependencias: `Desktop → Infrastructure → Core`. El Core no conoce Windows; Infrastructure traduce Core Audio a los modelos del dominio; Desktop solo consume interfaces.

El detalle técnico del motor (por qué la sesión origen se atenúa a 0,001 y se compensa ×1000, rollback multi-origen, bridge en tiempo real, overlay de rutas deseadas, render de líneas, `WM_GETMINMAXINFO` para la barra de tareas) está en **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

## Tecnologías

| Tecnología | Uso |
|---|---|
| C# / .NET 10 (`net10.0-windows`) | Plataforma |
| WPF + XAML | UI de escritorio |
| NAudio 3.3.0 | Core Audio: endpoints, sesiones, WASAPI loopback/render |
| System.Reactive 7.0.0 + System.Reactive.Wpf | Streams de dispositivos `IObservable`, `ObserveOnDispatcher` |

## Solución de problemas

- **“Recién al 70 % lo escucho”** — ya no debería pasar: dispositivos son lineales como Windows y procesos usan log suave (−24 dB). Si un proceso suena bajísimo, revisa que no esté en `Muted` y que su volumen en el Mixer de Windows no esté en 0.
- **No aparece una línea** — las líneas solo se dibujan para sesiones **activas** (que suenan). Una sesión inactiva se ve en los chips `IN`/`OUT` de la tarjeta.
- **El toast dice “Could not route …”** — el router hace rollback y restaura el audio a su dispositivo original. Causas típicas: el proceso ya no tiene sesión de salida activa, el destino se desconectó, o la captura no entregó buffers al arrancar.
- **Discord no escucha el cable** — casi siempre es el nombre invertido: se **reproduce** en `CABLE Input` y se **selecciona como mic** `CABLE Output`. Revisa también que el cable no esté como salida por defecto del sistema si no quieres que todo suene ahí.
- **La ventana maximizada tapaba la barra de tareas** — corregido con `WM_GETMINMAXINFO` (el maximizado se acota al área de trabajo del monitor).
- **Build bloqueado por el .exe abierto** — cierra AudioRouter y recompila.

## Estado del proyecto

- Rama `feature/audio-sessions`; árbol limpio al documentar (17-12-2026).
- Commits recientes: `1e1eefa` micrófono virtual + drop en entradas · `9e7154a` mute y ventana · `11d2070` escala de volumen + icono · `69fe8c1` enrutado de procesos.
- **Verificado** (compilación 0 advertencias/0 errores y pruebas manuales/UI Automation en el equipo de desarrollo): enrutado directo y multi-origen entre USB (48 kHz), Realtek (48 kHz) y Monitor (44,1 kHz); arrastre en UI con preview/toast; volúmenes y mute de dispositivos y procesos; líneas focus/tenues/sin línea inactiva; maximizado respetando la barra de tareas; limpieza de selección al desaparecer una sesión.
- **Pendiente/no verificable todavía**: prueba E2E con VB-CABLE real instalado; “mic bus” (micrófono físico → cable) para cambiar de mic sin tocar Discord; tests automatizados (la carpeta `tests/` está reservada y vacía).

El proyecto queda en buen pie y pausado aquí. Los siguientes pasos sugeridos están en [docs/ROADMAP.md](docs/ROADMAP.md).
