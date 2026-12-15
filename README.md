# AudioRouter

Aplicación de escritorio para Windows orientada a la administración y enrutamiento de dispositivos de audio.

El objetivo de AudioRouter es permitir gestionar las salidas de audio del sistema y, progresivamente, controlar qué dispositivo utiliza cada aplicación.

Actualmente el proyecto se encuentra en desarrollo, comenzando por la integración con Windows Core Audio y el descubrimiento de dispositivos de salida.

## Características

### Implementadas

- Descubrimiento de dispositivos de audio mediante NAudio.
- Enumeración de endpoints de salida.
- Identificación del nombre, identificador y estado de cada dispositivo.
- Clasificación de dispositivos según su estado.
- Interfaz gráfica inicial utilizando WPF.
- Separación entre dominio, infraestructura y presentación.

### Planificadas

- Actualización dinámica de dispositivos.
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
| XAML | Definición de interfaces |
| MVVM | Separación entre presentación y lógica de interfaz |

## Arquitectura

El proyecto utiliza una separación por responsabilidades, manteniendo las dependencias orientadas hacia el núcleo de la aplicación.

```text
AudioRouter/
├── src/
│   ├── AudioRouter.Core/
│   │   ├── Domain/
│   │   ├── Application/
│   │   └── AudioRouter.Core.csproj
│   │
│   ├── AudioRouter.Infrastructure/
│   │   ├── Windows/
│   │   │   └── CoreAudio/
│   │   └── AudioRouter.Infrastructure.csproj
│   │
│   └── AudioRouter.Desktop/
│       ├── Views/
│       ├── ViewModels/
│       ├── App.xaml
│       └── AudioRouter.Desktop.csproj
│
├── tools/
│   └── AudioRouter.Discovery/
│
└── AudioRouter.slnx
```

### Core

Contiene el dominio y los casos de uso de la aplicación.

Responsabilidades:
- Modelos de dominio.
- Estados de dispositivos.
- Contratos de acceso a dispositivos.
- Casos de uso de la aplicación.

No depende de WPF ni de NAudio.

### Infrastructure

Contiene las implementaciones de los contratos definidos en Core.

Responsabilidades:
- Integración con Windows Core Audio.
- Acceso a dispositivos mediante NAudio.
- Adaptación de modelos externos al dominio.

### Desktop

Contiene la aplicación de escritorio desarrollada con WPF.

Responsabilidades:
- Interfaces XAML.
- ViewModels.
- Presentación de dispositivos.
- Composition Root e inicialización de dependencias.

### Discovery

Herramienta independiente para experimentar con la enumeración y diagnóstico de dispositivos de audio.

## Requisitos

- Windows.
- .NET 10 SDK.
- Visual Studio Code o Visual Studio.
- Extensión de C# para VS Code (si utilizas ese editor).

## Ejecución

Clona el repositorio:

```bash
git clone <repository-url>
cd AudioRouter
```

Restaura las dependencias:

```bash
dotnet restore
```

Compila la solución:

```bash
dotnet build
```

Ejecuta la aplicación de escritorio:

```bash
dotnet run --project src/AudioRouter.Desktop
```

Para ejecutar la herramienta de descubrimiento:

```bash
dotnet run --project tools/AudioRouter.Discovery
```

## Estado del proyecto

<badge color="success">En desarrollo</badge>

AudioRouter se encuentra en una etapa inicial de desarrollo. La prioridad actual es establecer una integración sólida con los servicios de audio de Windows y construir una base extensible para implementar el enrutamiento por aplicación.

Las funcionalidades planificadas todavía no están implementadas.

## Licencia

Por definir.