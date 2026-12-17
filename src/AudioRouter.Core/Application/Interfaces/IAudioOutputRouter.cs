namespace AudioRouter.Core.Application.Interfaces;

/// <summary>
/// Resultado de intentar enrutar un proceso a un dispositivo de salida.
/// </summary>
public sealed record RouteResult(bool Success, string? ErrorMessage, bool IsLoopbackRoute)
{
    public static RouteResult Ok(bool isLoopbackRoute = false) => new(true, null, isLoopbackRoute);

    public static RouteResult Fail(string errorMessage) => new(false, errorMessage, false);
}

/// <summary>
/// Cambia el dispositivo de salida en el que suena un proceso.
///
/// Windows no ofrece una API pública para reasignar una sesión existente, por
/// lo que la implementación puede recurrir a captura/enrutado en vivo
/// (<see cref="RouteResult.IsLoopbackRoute"/> = true) cuando la política de
/// endpoint no mueve el stream por sí sola.
/// </summary>
public interface IAudioOutputRouter : IDisposable
{
    Task<RouteResult> RouteAsync(int processId, string targetOutputDeviceId, CancellationToken cancellationToken = default);

    Task<RouteResult> RestoreAsync(int processId, CancellationToken cancellationToken = default);

    bool IsRouted(int processId);
}
