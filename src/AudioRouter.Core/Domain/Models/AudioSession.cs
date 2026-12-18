namespace AudioRouter.Core.Domain.Models;

public sealed class AudioSession(
    string processName,
    int processId,
    AudioSessionState state,
    float volume,
    bool isSystem,
    bool isMuted = false)
{
    public string ProcessName { get; } = processName;
    public int ProcessId { get; } = processId;
    public AudioSessionState State { get; } = state;
    public float Volume { get; } = volume;
    public bool IsSystem { get; } = isSystem;
    public bool IsMuted { get; } = isMuted;
}