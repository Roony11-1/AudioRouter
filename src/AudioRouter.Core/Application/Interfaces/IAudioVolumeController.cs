namespace AudioRouter.Core.Application.Interfaces;

/// <summary>
/// Control de volumen de salidas y de procesos. El volumen de un proceso es
/// relativo a la aplicación (volumen de sesión) y se conserva aunque el
/// proceso se enrute a otro dispositivo; el de un dispositivo es el volumen
/// maestro del endpoint.
/// </summary>
public interface IAudioVolumeController
{
    float? GetOutputDeviceVolume(string outputDeviceId);

    bool SetOutputDeviceVolume(string outputDeviceId, float volume);

    bool SetProcessVolume(int processId, float volume);
}
