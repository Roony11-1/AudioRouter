namespace AudioRouter.Core.Application.Interfaces;

/// <summary>
/// Control de volumen de dispositivos (salida y entrada) y de procesos. El
/// volumen de un proceso es relativo a la aplicación (volumen de sesión) y se
/// conserva aunque el proceso se enrute a otro dispositivo; el de un
/// dispositivo es el volumen maestro de su endpoint.
/// </summary>
public interface IAudioVolumeController
{
    float? GetOutputDeviceVolume(string outputDeviceId);

    bool SetOutputDeviceVolume(string outputDeviceId, float volume);

    float? GetInputDeviceVolume(string inputDeviceId);

    bool SetInputDeviceVolume(string inputDeviceId, float volume);

    bool SetProcessVolume(int processId, float volume);
}
