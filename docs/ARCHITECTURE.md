# Arquitectura técnica — AudioRouter

Documento de ingeniería: cómo funciona el enrutado en vivo, el bridge de audio, las escalas de volumen, el render de líneas y las decisiones no obvias. Complementa al [README](../README.md) (uso) y al [ROADMAP](ROADMAP.md) (futuro).

---

## 1. Capas y flujo de datos

```text
Windows Core Audio (NAudio)
  │  snapshots + eventos (dispositivos y sesiones)
  ▼
NAudioDeviceProvider : IAudioDeviceProvider        (Infrastructure)
  │  IObservable<IReadOnlyList<AudioOutputDevice|AudioInputDevice>>
  │  throttle 100 ms → Snapshot()
  ▼
GetOutputDevices / GetInputDevices                  (Core, casos de uso)
  ▼
MainViewModel                                       (Desktop)
  · normaliza/deduplica dispositivos y sesiones
  · reconcilia colecciones reutilizando ítems por clave (sin Clear+Add)
  · deriva ProcessItemViewModel + RoutingConnection (grafo)
  · overlay _desiredRoutes para rutas en vivo
  ▼
MainWindow (code-behind)                            (Desktop)
  · drag & drop · canvas de líneas · WM_GETMINMAXINFO
```

- **Core** no conoce Windows: modelos (`AudioDevice`, `AudioSession` con `Volume` lineal 0–1 e `IsMuted`, estados) e interfaces (`IAudioDeviceProvider`, `IAudioOutputRouter`, `IAudioVolumeController`, `RouteProcessOutput`).
- **Infrastructure** traduce `MMDevice`/`AudioSessionControl` al dominio y ejecuta el enrutado WASAPI.
- **Desktop** es MVVM “clásico” con callbacks (`Action<…>` inyectados a los ítems) en vez de comandos por ítem; la lógica de volúmenes/mute vive en los ViewModels de ítem y el router solo recibe valores lineales ya convertidos.

### Notificadores (Infrastructure)

- `AudioDeviceChangeNotifier`: `IMMNotificationClient` (alta/baja/cambio de dispositivo).
- `AudioSessionChangeNotifier`: registra un `AudioSessionEventsHandler` por sesión real (clave compuesta endpoint + session id + instance id), escucha `OnSessionCreated` por endpoint, se re-sincroniza ante cambios de dispositivo y **poda** sesiones muertas aunque no llegue `OnSessionDisconnected`. Orden de locks documentado en el código: `_syncGate → _gate`, COM siempre fuera de `_gate`.
- `NAudioDeviceProvider` fusiona ambos eventos con `Throttle(100 ms)` para agrupar ráfagas de volumen en una sola emisión.

---

## 2. Enrutado de salida por proceso (loopback en vivo)

Windows no permite reasignar una sesión existente a otro endpoint. El mecanismo actual (`WindowsAudioOutputRouter` + `ProcessLoopbackRoutingEngine`):

1. **Localizar fuentes**: todos los endpoints render activos con sesión del proceso (`FindDevicesWithProcess`). Las sesiones fuera del destino son *fuentes*; una sesión nativa ya en el destino **no se toca**.
2. **Atenuar cada fuente**: `TrySilenceSession` guarda volumen/mute originales y multiplica el volumen de sesión por `SessionSilenceScale = 0,001`. El origen se vuelve inaudible (≈−120 dB de amplitud), pero como la captura process-loopback es **post-volumen de sesión** y trabaja en float32, la señal sigue siendo recuperable. El mute de origen se fuerza a `false` por el mismo motivo (con mute, la captura sería silencio); el estado deseado vive en la ruta.
3. **Capturar** con `WasapiRecorder.WithProcessLoopback(includeTargetProcessTree)` en el endpoint origen, en el formato mix convertido a float32 si hace falta.
4. **Reproducir** en el destino con `WasapiOut` compartido alimentado por `RealtimeAudioBridge` con ganancia de compensación `1000×` inverso de la escala de atenuación. Resultado neto: nivel completo en destino, silencio en origen.
5. **Arranque acotado**: timeout de 10 s para el arranque total y exigencia de buffers capturados en ≤1 s; si falla, **rollback** (restaura volumen/mute de todas las fuentes ya tocadas y dispone los engines).
6. **Restaurar** al deshacer la ruta, al fallar una nueva ruta, si un engine muere inesperadamente (solo se retira esa fuente; el resto de la ruta sigue) y al cerrar la app (`TryRestoreSessionVolume` incluso con el proceso vivo).

### Multi-origen

Un proceso puede tener sesiones simultáneas en varios endpoints (p. ej. Firefox: activa en audífonos USB + inactiva en altavoces Realtek). `ActiveRoute` contiene una lista de `SourceRoute` (un engine por fuente), cada uno con su instancia propia de `MMDevice` destino — porque cada engine dispone los `MMDevice` que recibe al parar.

- Arrastrar a un destino que ya tiene una sesión nativa del proceso **no es no-op**: se capturan las demás fuentes hacia ese destino.
- El no-op de UI (`alreadyThere`) solo aplica si el proceso suena **únicamente** en el destino (todas sus salidas reales son ese destino) y no hay ruta viva.
- Caso límite que motivó el diseño: sin esto, USB↔Realtek solo era posible pasando por un tercer dispositivo (el Monitor) para “limpiar” artificialmente la lista de salidas.

### Overlay de rutas deseadas (ViewModel)

Mientras hay loopback vivo, la sesión real sigue enumerada en su endpoint origen (con volumen ínfimo). Para que la UI no parpadee a 0 % ni muestre el origen como destino, `MainViewModel._desiredRoutes[(key)] = (Id, Name, Volume, IsMuted)`:

- `RebuildGraph` reemplaza las salidas mostradas por la deseada y restaura volumen/mute deseados sobre el snapshot atenuado.
- `SetProcessVolume`/`SetProcessMuted` actualizan el overlay **y** el router (que persiste `OriginalVolume`/`IsMuted` por fuente para la restauración).
- El overlay solo se descarta cuando el resultado **no** es loopback (el audio quedó nativo en el destino), cuando el proceso desaparece, o al fallar la ruta (rollback del router ya dejó el audio en su origen nativo).

### Volumen/mute con ruta activa

- `SetProcessVolume`: actualiza el volumen a restaurar de cada fuente y reaplica `volumen × 0,001` solo en las fuentes de la ruta; el resto de sesiones del proceso recibe el volumen directo.
- `SetProcessMuted`: **no** mutea las sesiones origen (mataría la captura); aplica rampa de ganancia en el bridge de cada engine y guarda el estado deseado por fuente para restaurarlo al deshacer la ruta. Las sesiones no-origen sí se mutean en Windows.
- Dispositivos: `Get/Set{Output,Input}DeviceVolume/Muted` sobre `AudioEndpointVolume` del endpoint (mismo scalar que modifican Fn+↑/↓).

---

## 3. Bridge en tiempo real (`RealtimeAudioBridge`)

Puente SPSC sin locks entre el hilo de captura (productor) y el `Read` de reproducción (consumidor):

- Ring buffer de float en potencia de dos, capacidad ≈0,75 s de frames de entrada.
- **Pre-roll** 110 ms antes de primer sonido, **reanudar** tras underrun a los 80 ms, objetivo de buffer 110 ms; fade-in/out de 3 ms en los bordes para evitar clics.
- **ASRC lento**: ajusta la tasa de lectura ±0,5 % según el nivel del buffer para absorber deriva de reloj entre dispositivos (p. ej. origen 48 kHz → destino 44,1 kHz; el paso nominal `inRate/outRate` ya convierte la tasa y se interpola linealmente).
- Mapeo de canales: copia/min (trunca canales sobrantes), duplica mono si el destino es estéreo.
- **Mute con rampa**: ganancia de mute/unmute de ~3 ms aplicada por frame en el consumidor (sin clics), además del fade de arranque.

---

## 4. Escalas de volumen (`VolumeScale`)

| Superficie | Escala | Conversión | Referencia visual |
|---|---|---|---|
| Dispositivos entrada/salida | **Lineal** = scalar de Windows | `percent = 100 × amplitud` | `0% · 50% · 100%` |
| Procesos | **Log suave −24…0 dB** | `dB = 20·log10(amp)`; `percent = 100 + dB·(100/24)` | `-24 · -16 · -8 · 0 dB` |

- Detrás de escena Windows/motor siempre reciben amplitud lineal 0–1; solo cambia la posición del slider y el % mostrado.
- Motivo del −24 dB (antes −60 dB): con −60 dB, el 50 % del slider era −30 dB ≈ 3 % de amplitud (“recién al 70 % se escucha”). Con −24 dB: 50 % → −12 dB (25 %), 70 % → −7,2 dB (44 %).
- La etiqueta dB de la derecha muestra el nivel real (`20·log10`, suelo visual −60 dB, `−∞ dB` si amplitud 0) o `Muted`.

---

## 5. Render de líneas y selección

`MainWindows.xaml.cs:RedrawConnections` (redibujo coalescido en prioridad Background, con firma anti-bucle de layout):

- **Todas** las `RoutingConnection` con sesión **activa** se dibujan:
  - focus (seleccionado/arrastrado/preview): gruesa + puntos de extremo;
  - resto: fina/tenue, sin puntos.
- Sesiones inactivas/expiradas: **sin línea** (decisión de producto: una línea débil parecía ruta viva; el destino se lee en los chips).
- Preview punteada hacia `DropTargetOutput` durante el arrastre, sin duplicar si ya existe la conexión focus a ese destino.
- Anclas: borde derecho de la tarjeta origen → borde izquierdo de la tarjeta destino, transformadas al canvas (`TransformToVisual`). Si una tarjeta está fuera del viewport de su columna (scroll), su línea se oculta.
- **Anti-fantasma**: tras cada `RebuildGraph`, si el proceso seleccionado/arrastrado ya no está en ninguna colección (o cambió de instancia por moverse entre lista activa/oculta), MainViewModel lo remapea por clave o limpia la selección; la vista además descarta dibujar para instancias fuera de las colecciones.

## 6. Ventana y maximizado

- `WindowStyle=None` + `WindowChrome` (caption 58, resize border 6) con título propio; esquinas redondeadas y modo oscuro vía DWM (`DwmSetWindowAttribute` 20/33) en `SourceInitialized`.
- Con WindowChrome personalizado, el maximizado podía invadir la barra de tareas. Hook `WM_GETMINMAXINFO` con `MonitorFromWindow`/`GetMonitorInfo`: `ptMaxSize/ptMaxPosition` = `rcWork` del monitor. Verificado: maximizado 1920×1032 sobre pantalla 1920×1080 (barra de 48 px libre).

## 7. Micrófono virtual (puente implementado)

- Detección por convención de nombres (VB-CABLE y clones): captura `"{base} Output"` ↔ reproducción `"{base} Input"` (`MainViewModel.FindVirtualMicPlayback`).
- Drop sobre la tarjeta de entrada emparejada → `AssignOutput(proceso, reproducciónEmparejada)`. Durante el drag se resaltan ambos lados y la línea punteada apunta a la reproducción. Toast especial: *“now plays into virtual microphone …”*.
- Sin par detectado, el drop sobre entradas devuelve `DragDropEffects.None` (el SO ni siquiera dispara `Drop`): un micrófono físico no es destino de audio de un proceso.
- **No** hay mic bus todavía (micrófono físico capturado → cable), ver ROADMAP. Y no se puede crear el endpoint virtual desde la app: requiere driver kernel firmado (ver ROADMAP, sección driver propio).

## 8. Decisiones y límites conocidos

- Sesiones de sistema (`PID 0`) y expiradas: informativas; `CanRoute` = no sistema, `PID > 0`, estado `Active|Inactive`.
- Una sesión Windows por proceso/endpoint es la unidad de atenuación; si un proceso tuviera varios streams en el mismo endpoint, se atenúan/restauran todos, quedando como volumen de referencia el de la primera sesión.
- No se inyecta código en otros procesos ni se modifican sus streams de captura: todo el enrutado es captura loopback (lectura) + reproducción propia.
- Sin tests automatizados todavía (`tests/` vacío): la verificación histórica fue manual + UI Automation + un harness temporal fuera del repo (eliminado). Pendiente: suite con fakes de `IAudioVolumeController`/`IAudioOutputRouter` para VM y router con devices falsos.
