using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

using var enumerator = new MMDeviceEnumerator();

Console.OutputEncoding = System.Text.Encoding.UTF8;

Console.ForegroundColor = ConsoleColor.Cyan;
Console.WriteLine("╔══════════════════════════════════════════════════╗");
Console.WriteLine("║                  AUDIO ROUTER                    ║");
Console.WriteLine("║        DEVICE + SESSION SCAN (RENDER/CAPTURE)    ║");
Console.WriteLine("╚══════════════════════════════════════════════════╝");
Console.ResetColor();

PrintDefault(enumerator, DataFlow.Render, "DEFAULT OUTPUT");
PrintDefault(enumerator, DataFlow.Capture, "DEFAULT INPUT");

PrintFlow(enumerator, DataFlow.Render, "AUDIO ENDPOINTS — OUTPUT (RENDER)");
PrintFlow(enumerator, DataFlow.Capture, "AUDIO ENDPOINTS — INPUT (CAPTURE)");


static void PrintDefault(MMDeviceEnumerator enumerator, DataFlow flow, string label)
{
    Console.WriteLine();
    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.Write($"  {label}  ");
    Console.ResetColor();

    try
    {
        using var device = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"● {device.FriendlyName}");
    }
    catch (Exception ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"⚠ {ex.Message}");
    }
    Console.ResetColor();
}


static void PrintFlow(MMDeviceEnumerator enumerator, DataFlow flow, string title)
{
    Console.WriteLine();
    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine($"  {title}");
    Console.WriteLine("  ──────────────────────────────────────────────────");
    Console.ResetColor();

    using var devices = enumerator.EnumerateAudioEndPoints(flow, DeviceState.All);

    var grouped = devices
        .GroupBy(device => device.State)
        .OrderBy(group => group.Key switch
        {
            DeviceState.Active => 0,
            DeviceState.Unplugged => 1,
            DeviceState.NotPresent => 2,
            _ => 3
        })
        .ToList();

    foreach (var group in grouped)
    {
        PrintGroupHeader(group.Key, group.Count());

        foreach (var device in group)
            PrintDeviceInfo(device, printSessions: group.Key == DeviceState.Active);

        Console.WriteLine();
    }

    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine("  ──────────────────────────────────────────────────");
    Console.WriteLine($"  Total endpoints: {devices.Count}");
    Console.ResetColor();
}


static void PrintGroupHeader(DeviceState state, int count)
{
    Console.ForegroundColor = state switch
    {
        DeviceState.Active => ConsoleColor.Green,
        DeviceState.Unplugged => ConsoleColor.Yellow,
        DeviceState.NotPresent => ConsoleColor.DarkGray,
        _ => ConsoleColor.White
    };

    Console.WriteLine($"  ● {state.ToString().ToUpper()} ({count})");
    Console.ResetColor();
}


static void PrintDeviceInfo(MMDevice device, bool printSessions)
{
    Console.ForegroundColor = ConsoleColor.White;
    Console.WriteLine($"  ├─ {device.FriendlyName}");

    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine($"  │  ID: {device.ID}");

    if (printSessions)
        PrintSessions(device);

    Console.ResetColor();
}


static void PrintSessions(MMDevice device)
{
    AudioSessionManager manager;
    try
    {
        manager = device.AudioSessionManager;
    }
    catch (Exception ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"  │  ⚠ No se pudieron leer sesiones: {ex.Message}");
        Console.ResetColor();
        return;
    }

    var sessions = manager.Sessions;
    if (sessions is null || sessions.Count == 0)
    {
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine("  │  (sin sesiones)");
        Console.ResetColor();
        return;
    }

    for (var i = 0; i < sessions.Count; i++)
    {
        var session = sessions[i];
        PrintSession(session, isLast: i == sessions.Count - 1);
    }
}


static void PrintSession(AudioSessionControl session, bool isLast)
{
    var branch = isLast ? "└─" : "├─";
    var indent = isLast ? "     " : "  │  ";

    string processName;
    uint pid;
    try
    {
        pid = session.GetProcessID;
        processName = pid == 0
            ? "System Sounds"
            : Process.GetProcessById((int)pid).ProcessName;
    }
    catch
    {
        pid = session.GetProcessID;
        processName = $"PID {pid}";
    }

    var stateColor = session.State switch
    {
        AudioSessionState.AudioSessionStateActive => ConsoleColor.Green,
        AudioSessionState.AudioSessionStateInactive => ConsoleColor.Yellow,
        AudioSessionState.AudioSessionStateExpired => ConsoleColor.DarkGray,
        _ => ConsoleColor.White
    };

    var stateLabel = session.State switch
    {
        AudioSessionState.AudioSessionStateActive => "ACTIVE",
        AudioSessionState.AudioSessionStateInactive => "INACTIVE",
        AudioSessionState.AudioSessionStateExpired => "EXPIRED",
        _ => session.State.ToString()
    };

    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.Write($"  │  {branch} ");

    Console.ForegroundColor = ConsoleColor.White;
    Console.Write(processName);

    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.Write($"  PID {pid}  ");

    Console.ForegroundColor = stateColor;
    Console.Write(stateLabel);

    if (session.IsSystemSoundsSession)
    {
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.Write("  [system]");
    }

    Console.WriteLine();

    try
    {
        var volume = session.SimpleAudioVolume;
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.Write($"  │  {indent}");
        Console.ForegroundColor = volume.Mute ? ConsoleColor.Red : ConsoleColor.DarkGray;
        Console.Write($"vol {volume.Volume * 100:0}%");
        if (volume.Mute)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Write("  MUTED");
        }
        Console.WriteLine();
    }
    catch
    {
        // Algunas sesiones no exponen SimpleAudioVolume
    }

    Console.ResetColor();
}