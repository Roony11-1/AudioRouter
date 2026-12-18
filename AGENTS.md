# AGENTS.md — AudioRouter

Guía operativa para agentes de código que retomen este repo. Léela junto a
[README.md](README.md), [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) y
[docs/ROADMAP.md](docs/ROADMAP.md).

## Qué es

App WPF de Windows (.NET 10) que enruta audio por proceso en vivo: captura el
audio de un proceso con **process loopback WASAPI** y lo reproduce en otro
endpoint de salida. Sin drivers propios, sin inyección en otros procesos.
También: volúmenes/mute de dispositivos y procesos, grafo de 3 columnas
(entradas → procesos → salidas) con líneas de conexión, y puente a micrófono
virtual tipo VB-CABLE.

## Comandos

```powershell
dotnet build AudioRouter.slnx                                   # compilar (debe dar 0 advertencias)
dotnet run --project src\AudioRouter.Desktop\AudioRouter.Desktop.csproj
dotnet run --project tools\AudioRouter.Discovery\AudioRouter.Discovery.csproj  # diagnóstico consola
```

- Si el build falla por `AudioRouter.Desktop.exe` en uso: mata el proceso
  `AudioRouter.Desktop` y recompila.
- No hay tests automatizados (`tests/` vacío a propósito por ahora). Verificar
  = build limpio + prueba manual/UI Automation de la app (abajo).

## Arquitectura (no romper)

`Desktop → Infrastructure → Core`. El Core no conoce Windows.

- **Core** (`src/AudioRouter.Core`): modelos de dominio e interfaces
  (`IAudioDeviceProvider`, `IAudioOutputRouter`, `IAudioVolumeController`) y
  casos de uso. Evitar cambiar firmas públicas; `AudioSession.IsMuted` es un
  parámetro opcional al final del ctor primario (compatible).
- **Infrastructure** (`src/AudioRouter.Infrastructure/Windows/CoreAudio`):
  NAudio/Core Audio. Piezas clave: `NAudioDeviceProvider` (Rx, throttle 100 ms),
  `AudioSessionChangeNotifier` (resync + poda; locks `_syncGate → _gate`, COM
  fuera de `_gate`), `WindowsAudioOutputRouter` (rutas), `ProcessLoopbackRoutingEngine`,
  `RealtimeAudioBridge` (ring SPSC, ASRC, fade/mute ramp).
- **Desktop** (`src/AudioRouter.Desktop`): MVVM. `MainViewModel` deriva el
  grafo (procesos + `RoutingConnection`) reconciliando por clave **sin**
  `Clear+Add` (los contenedores visuales anclan las líneas). Code-behind
  (`MainWindows.xaml.cs`) hace drag&drop y dibuja el canvas.

## Invariantes críticas (no regresionar)

1. **Enrutado multi-origen**: un proceso puede tener sesiones en varios
   dispositivos. Al enrutar al destino T: se capturan **todas** las sesiones
   fuera de T (un engine por fuente, instancia propia de `MMDevice` destino
   por engine); la sesión nativa en T no se toca. Si una fuente falla en el
   arranque → **rollback total** (restaura volumen+mute de todas).
2. **Origen atenuado, no muteado**: la sesión origen de una ruta viva va con
   volumen ×0,001 y `Mute=false` (la captura loopback es post-volumen y
   post-mute: con mute llegaría silencio). El bridge compensa ×1000. El mute
   deseado de un proceso enrutado vive en la ruta/bridge y se restaura a la
   sesión al deshacer la ruta.
3. **Overlay `_desiredRoutes`** en `MainViewModel`: mientras hay loopback, la
   UI muestra destino/volumen/mute *deseados*, no el snapshot atenuado.
   Solo se descarta si el resultado **no** es loopback, si el proceso
   desaparece, o si la ruta falló (el rollback ya restauró el origen).
4. **No-op de drop**: solo si el proceso suena **únicamente** en el destino
   (todas sus salidas reales == destino) y no hay ruta viva. Nada de bloquear
   porque “ya tiene una sesión ahí” (eso obligaba a usar un intermediario).
5. **Líneas**: se dibujan solo sesiones `Active`. Focus (seleccionado/
   arrastrado) fuerte con puntos; resto de activas finas/tenues sin puntos;
   inactivas **sin línea** (su destino va en los chips `IN`/`OUT`). Preview
   punteada durante el drag. Si el proceso seleccionado desaparece, la
   selección se remapea por clave o se limpia: nunca dejar líneas fantasma.
6. **Escalas de volumen** (`VolumeScale`): dispositivos = **lineal** igual al
   scalar de Windows (Fn+↑/↓, 50 % = −6 dB); procesos = **log suave −24…0 dB**
   (50 % = −12 dB). Windows/motor siempre reciben amplitud lineal 0–1.
   No volver a −60 dB (el audio recién se escuchaba al ~70 % del slider).
7. **Maximizado**: no quitar el hook `WM_GETMINMAXINFO` (acota al área de
   trabajo; sin él la ventana invade la barra de tareas).
8. **Sin dependencias nuevas** salvo decisión explícita: stack fijado =
   NAudio 3.3.0, System.Reactive 7.0.0, System.Reactive.Wpf 7.0.0.

## Micrófono virtual (estado honesto)

- Soportado por convención de nombres: captura `"{base} Output"` ↔
  reproducción `"{base} Input"` (VB-CABLE). Soltar un proceso sobre la entrada
  virtual lo enruta a su reproducción emparejada (`FindVirtualMicPlayback`).
- **No probado E2E con cable real** (no hay ninguno instalado en el PC de
  desarrollo). No afirmar que “Discord ya escucha” sin instalar VB-CABLE y
  comprobarlo.
- Un endpoint de captura virtual **no** se puede crear en user-mode: requiere
  driver kernel firmado. No intentar atajos de inyección/hooks en Discord.
- Pendiente: mic bus (micrófono físico capturado → reproducción del cable) y
  prueba E2E del cable. Ver `docs/ROADMAP.md`.

## Convenciones del repo

- **Idioma**: documentación y comentarios de código en **español**; textos de
  UI en inglés (como está el XAML actual). Responder al usuario en español.
- Comentarios concisos, sin chain-of-thought. Código con el estilo existente
  (file-scoped namespaces, `Lock`, colecciones `[]`, primary constructors).
- No commitear salvo que el usuario lo pida; al entregar, dejar `git status`
  claro (qué quedó modificado/sin trackear).
- No crear archivos temporales dentro del repo para pruebas (harnesses van en
  `%TEMP%/opencode/` y se borran).

## Verificación en este PC (Windows, DPI variable)

- Dispositivos típicos: audífonos **USB 48 kHz** (a veces desconectados),
  **Realtek 48 kHz** (altavoces del notebook), **Monitor VG279Q5A 44,1 kHz**;
  entradas: micrófono Realtek y micrófono USB.
- Capturas de UI fiables: `PrintWindow` sobre el `hwnd` (CopyFromScreen falla
  si otra ventana está al frente; `SetForegroundWindow` puede ser denegado —
  truco que funciona: `AttachThreadInput` + `BringWindowToTop` +
  `SetWindowPos` TOPMOST).
- Para forzar una sesión activa de prueba: proceso `pwsh` oculto con
  `System.Media.SoundPlayer` en loop sobre un WAV temporal. Ojo: esas sesiones
  pwsh a veces nacen con volumen 0/mute (artefacto del entorno), no es bug de
  la app si el mapper/discovery también reporta 0 %.
- UI Automation: los botones mute (ToggleButton) aparecen como
  `ControlType.Button` con `TogglePattern`; los sliders exponen
  `RangeValuePattern` (valores ya en la escala de su superficie).
- Comprobar siempre: build 0/0 → lanzar → la ventana sigue viva tras unos
  segundos → revisión visual de la captura.

## Estado al documentar (17-12-2026)

- Rama `feature/audio-sessions`. Commits: `1e1eefa` micrófono virtual,
  `9e7154a` mute/ventana, `11d2070` escala de volumen + icono, `69fe8c1` enrutado.
- Proyecto pausado “en buen pie”: documentación en `README.md`,
  `docs/ARCHITECTURE.md`, `docs/ROADMAP.md` y este `AGENTS.md`.
- Siguiente paso natural: instalar VB-CABLE → prueba E2E del micrófono virtual
  → implementar mic bus. Detalle en `docs/ROADMAP.md`.
