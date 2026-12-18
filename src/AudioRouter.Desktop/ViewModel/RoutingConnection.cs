namespace AudioRouter.Desktop.ViewModel;

public enum RoutingConnectionKind
{
    InputToProcess,
    ProcessToOutput
}

/// <summary>
/// Línea del grafo entre un dispositivo y un proceso que tiene una sesión en
/// él. Conserva referencias vivas a los ítems de ambos extremos (reutilizados
/// entre snapshots) para que la vista pueda anclar la línea a sus tarjetas.
/// </summary>
public sealed class RoutingConnection(
    RoutingConnectionKind kind,
    string key,
    object sourceItem,
    object targetItem,
    string processKey,
    string deviceId,
    bool isActive)
{
    public RoutingConnectionKind Kind { get; } = kind;

    public string Key { get; } = key;

    /// <summary>Ítem de origen: dispositivo de entrada o proceso.</summary>
    public object SourceItem { get; private set; } = sourceItem;

    /// <summary>Ítem de destino: proceso o dispositivo de salida.</summary>
    public object TargetItem { get; private set; } = targetItem;

    public string ProcessKey { get; } = processKey;

    public string DeviceId { get; } = deviceId;

    public bool IsOutput => Kind == RoutingConnectionKind.ProcessToOutput;

    /// <summary>La sesión en ese dispositivo está activa (la vista la resalta).</summary>
    public bool IsActive { get; private set; } = isActive;

    internal void UpdateEndpoints(object sourceItem, object targetItem, bool isActive)
    {
        SourceItem = sourceItem;
        TargetItem = targetItem;
        IsActive = isActive;
    }
}
