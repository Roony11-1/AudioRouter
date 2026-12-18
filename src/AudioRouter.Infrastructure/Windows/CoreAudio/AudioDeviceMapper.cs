using System.Diagnostics;
using AudioRouter.Core.Domain.Models;
using NAudio.CoreAudioApi;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

public static class AudioDeviceMapper
{
    public static AudioOutputDevice OutputToDomain(MMDevice device)
    {
        return new AudioOutputDevice(device.ID, device.FriendlyName, AudioDeviceStateFactory.Create(device.State), SessionsToDomain(device));
    }

    public static AudioInputDevice InputToDomain(MMDevice device)
    {
        return new AudioInputDevice(device.ID, device.FriendlyName, AudioDeviceStateFactory.Create(device.State), SessionsToDomain(device));
    }

    private static List<AudioSession> SessionsToDomain(MMDevice device)
    {
        try
        {
            AudioSessionManager? manager = device.AudioSessionManager;
            var sessions = manager?.Sessions;

            if (sessions is null || sessions.Count == 0)
                return [];

            var result = new List<AudioSession>(sessions.Count);

            for (int i = 0; i < sessions.Count; i++)
            {
                // Cada acceso crea un AudioSessionControl nuevo: liberarlo
                // tras leerlo para no fugar wrappers COM en cada snapshot.
                using var control = sessions[i];

                var processId = unchecked((int)control.GetProcessID);
                var processName = processId > 0 ? GetProcessName(processId) : "System Sounds";
                var isSystem = processId == 0;
                var state = AudioSessionStateFactory.Create(control.State);
                var volume = control.SimpleAudioVolume?.Volume ?? 0f;
                var isMuted = control.SimpleAudioVolume?.Mute ?? false;

                result.Add(new AudioSession(processName, processId, state, volume, isSystem, isMuted));
            }

            return result;
        }
        catch (Exception)
        {
            // Dispositivo no presente/deshabilitado o sin session manager
            return [];
        }
    }

    private static string GetProcessName(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            // El proceso ya no existe (sesión huérfana)
            return "Unknown";
        }
    }
}