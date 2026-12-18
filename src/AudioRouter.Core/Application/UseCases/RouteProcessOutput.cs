using AudioRouter.Core.Application.Interfaces;

namespace AudioRouter.Core.Application.UseCases;

/// <summary>Enruta un proceso al dispositivo de salida indicado (o lo restaura).</summary>
public sealed class RouteProcessOutput(IAudioOutputRouter router) : IDisposable
{
    private readonly IAudioOutputRouter _router = router;

    public Task<RouteResult> ExecuteAsync(
        int processId,
        string targetOutputDeviceId,
        CancellationToken cancellationToken = default)
        => _router.RouteAsync(processId, targetOutputDeviceId, cancellationToken);

    public Task<RouteResult> RestoreAsync(
        int processId,
        CancellationToken cancellationToken = default)
        => _router.RestoreAsync(processId, cancellationToken);

    public bool IsRouted(int processId) => _router.IsRouted(processId);

    public void Dispose() => _router.Dispose();
}
