# AudioRouter

Aplicación de escritorio para Windows orientada a la administración y enrutamiento de dispositivos de audio.

El objetivo de AudioRouter es permitir gestionar las salidas de audio del sistema y, progresivamente, controlar qué dispositivo utiliza cada aplicación.

Actualmente el proyecto se encuentra en desarrollo, comenzando por la integración con Windows Core Audio y el descubrimiento de dispositivos de salida.

## Características

### Implementadas

- Descubrimiento de dispositivos de audio mediante NAudio.
- Enumeración de endpoints de salida.
- Identificación del nombre, identificador y estado de cada dispositivo.
- Clasificación de dispositivos según su estado (activos, desconectados, no presentes).
- Actualización dinámica de dispositivos mediante notificaciones del sistema (`IMMNotificationClient`).
- Exposición reactiva del catálogo de dispositivos (`IObservable<IReadOnlyList<AudioDevice>>`).
- Ordenamiento de dispositivos por estado en la capa de aplicación.
- Interfaz gráfica inicial utilizando WPF.
- Separación entre dominio, aplicación, infraestructura y presentación.

### Planificadas

- Selección de dispositivos de salida.
- Enrutamiento de audio por aplicación.
- Administración de sesiones de audio.
- Indicadores visuales según el estado de los dispositivos.
- Configuración de perfiles de audio.
- Reglas personalizadas de enrutamiento.

## Tecnologías

| Tecnología | Uso |
|---|---|
| C# | Lenguaje principal |
| .NET 10 | Plataforma de desarrollo |
| WPF | Interfaz de escritorio |
| NAudio 3.3.0 | Integración con Windows Core Audio |
| System.Reactive 7.0.0 | Flujo reactivo de dispositivos |
| System.Reactive.Wpf 7.0.0 | Marshalling al hilo de UI (`ObserveOnDispatcher`) |
| XAML | Definición de interfaces |
| MVVM | Separación entre presentación y lógica de interfaz |

## Arquitectura

El proyecto utiliza una separación por responsabilidades, manteniendo las dependencias orientadas hacia el núcleo de la aplicación.

```text
AudioRouter/
├── src/
│   ├── AudioRouter.Core/
│   │   ├── Domain/
│   │   │   ├── AudioDevice.cs
│   │   │   └── AudioDeviceState.cs
│   │   ├── Application/
│   │   │   ├── Interfaces/
│   │   │   │   └── IAudioDeviceProvider.cs
│   │   │   └── UseCases/
│   │   │       ├── GetOutputDevices.cs
│   │   │       └── AudioDeviceOrdering.cs
│   │   └── AudioRouter.Core.csproj
│   │
│   ├── AudioRouter.Infrastructure/
│   │   ├── Windows/
│   │   │   └── CoreAudio/
│   │   │       ├── AudioDeviceEnumerator.cs
│   │   │       ├── AudioDeviceChangeNotifier.cs
│   │   │       ├── AudioDeviceMapper.cs
│   │   │       └── NAudioDeviceProvider.cs
│   │   └── AudioRouter.Infrastructure.csproj
│   │
│   └── AudioRouter.Desktop/
│       ├── Views/
│       │   └── MainWindow.xaml
│       ├── ViewModel/
│       │   └── MainViewModel.cs
│       ├── App.xaml
│       ├── App.xaml.cs
│       └── AudioRouter.Desktop.csproj
│
├── tools/
│   └── AudioRouter.Discovery/
│
└── AudioRouter.slnx