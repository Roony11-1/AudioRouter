using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reactive.Linq;
using AudioRouter.Core.Application.UseCases;
using AudioRouter.Core.Domain.Models;

namespace AudioRouter.Desktop.ViewModel;

public sealed class MainViewModel : IDisposable
{
    private readonly IDisposable _outputSubscription;
    private readonly IDisposable _inputSubscription;

    public ObservableCollection<AudioOutputDevice> OutputDevices { get; } = [];

    public ObservableCollection<AudioInputDevice> InputDevices { get; } = [];

    public MainViewModel(
        GetOutputDevices getOutputDevices,
        GetInputDevices getInputDevices)
    {
        _outputSubscription = getOutputDevices
            .Execute()
            .ObserveOnDispatcher()
            .Subscribe(ReplaceOutputDevices, ex => Debug.WriteLine(ex));

        _inputSubscription = getInputDevices
            .Execute()
            .ObserveOnDispatcher()
            .Subscribe(ReplaceInputDevices, ex => Debug.WriteLine(ex));
    }

    private void ReplaceOutputDevices(IReadOnlyList<AudioOutputDevice> devices)
    {
        OutputDevices.Clear();
        foreach (var device in NormalizeDevices(devices,
            static (id, name, state, sessions) => new AudioOutputDevice(id, name, state, sessions)))
            OutputDevices.Add(device);
    }

    private void ReplaceInputDevices(IReadOnlyList<AudioInputDevice> devices)
    {
        InputDevices.Clear();
        foreach (var device in NormalizeDevices(devices,
            static (id, name, state, sessions) => new AudioInputDevice(id, name, state, sessions)))
            InputDevices.Add(device);
    }

    /// <summary>
    /// Garantiza que la vista nunca muestre duplicados: agrupa dispositivos por
    /// <see cref="AudioDevice.Id"/> (conservando el orden de primera aparición),
    /// conserva el de mejor estado y normaliza sus sesiones. Solo reconstruye
    /// el dispositivo cuando hay algo que normalizar.
    /// </summary>
    private static IReadOnlyList<TDevice> NormalizeDevices<TDevice>(
        IReadOnlyList<TDevice> devices,
        Func<string, string, AudioDeviceState, IReadOnlyList<AudioSession>, TDevice> factory)
        where TDevice : AudioDevice
    {
        if (devices.Count == 0) return devices;

        var order = new List<string>();
        var groups = new Dictionary<string, List<TDevice>>(StringComparer.Ordinal);

        foreach (var device in devices)
        {
            if (device is null) continue;

            if (!groups.TryGetValue(device.Id, out var group))
            {
                group = [];
                groups[device.Id] = group;
                order.Add(device.Id);
            }

            group.Add(device);
        }

        var result = new List<TDevice>(groups.Count);

        foreach (var id in order)
        {
            var group = groups[id];

            var best = group[0];
            var bestRank = DeviceStateRank(best.State);
            for (var i = 1; i < group.Count; i++)
            {
                var rank = DeviceStateRank(group[i].State);
                if (rank < bestRank)
                {
                    best = group[i];
                    bestRank = rank;
                }
            }

            // Unión de sesiones de todos los duplicados (sin perder las que
            // solo aparezcan en una copia descartada), normalizadas.
            var allSessions = new List<AudioSession>();
            foreach (var device in group)
                allSessions.AddRange(device.Sessions);

            var normalizedSessions = NormalizeSessions(allSessions, out var sessionsChanged);

            if (group.Count == 1 && !sessionsChanged)
            {
                result.Add(best);
            }
            else
            {
                result.Add(factory(best.Id, best.FriendlyName, best.State, normalizedSessions));
            }
        }

        return result;
    }

    /// <summary>
    /// Deduplica sesiones por identidad visible (PID, nombre y marca de sistema),
    /// conservando el orden de primera aparición y quedándose con el mejor
    /// estado. Si no hay duplicados devuelve la lista original.
    /// </summary>
    private static IReadOnlyList<AudioSession> NormalizeSessions(
        IReadOnlyList<AudioSession> sessions,
        out bool changed)
    {
        changed = false;
        if (sessions.Count == 0) return sessions;

        var order = new List<(int ProcessId, bool IsSystem, string ProcessName)>();
        var groups = new Dictionary<(int ProcessId, bool IsSystem, string ProcessName), List<AudioSession>>();

        foreach (var session in sessions)
        {
            if (session is null) continue;

            var key = (session.ProcessId, session.IsSystem, session.ProcessName);
            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups[key] = group;
                order.Add(key);
            }

            group.Add(session);
        }

        var result = new List<AudioSession>(groups.Count);

        foreach (var key in order)
        {
            var group = groups[key];
            if (group.Count > 1) changed = true;

            var best = group[0];
            var bestRank = SessionStateRank(best.State);
            for (var i = 1; i < group.Count; i++)
            {
                var rank = SessionStateRank(group[i].State);
                if (rank < bestRank)
                {
                    best = group[i];
                    bestRank = rank;
                }
            }

            result.Add(best);
        }

        return changed ? result : sessions;
    }

    private static int DeviceStateRank(AudioDeviceState state) => state switch
    {
        AudioDeviceState.Active => 0,
        AudioDeviceState.Unplugged => 1,
        AudioDeviceState.NotPresent => 2,
        AudioDeviceState.Disabled => 3,
        _ => 4
    };

    private static int SessionStateRank(AudioSessionState state) => state switch
    {
        AudioSessionState.Active => 0,
        AudioSessionState.Inactive => 1,
        AudioSessionState.Expired => 2,
        _ => 3
    };

    public void Dispose()
    {
        _outputSubscription.Dispose();
        _inputSubscription.Dispose();
    }
}
