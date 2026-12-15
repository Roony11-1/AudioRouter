
using NAudio.CoreAudioApi;

using var enumerator = new MMDeviceEnumerator();

Console.OutputEncoding = System.Text.Encoding.UTF8;

Console.ForegroundColor = ConsoleColor.Cyan;
Console.WriteLine("╔══════════════════════════════════════════════════╗");
Console.WriteLine("║                  AUDIO ROUTER                    ║");
Console.WriteLine("║                  DEVICE SCAN                     ║");
Console.WriteLine("╚══════════════════════════════════════════════════╝");
Console.ResetColor();

using var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);

Console.WriteLine();
Console.ForegroundColor = ConsoleColor.DarkGray;
Console.Write("  DEFAULT OUTPUT  ");
Console.ResetColor();
Console.ForegroundColor = ConsoleColor.Green;
Console.WriteLine($"● {defaultDevice.FriendlyName}");
Console.ResetColor();

Console.WriteLine();
Console.ForegroundColor = ConsoleColor.DarkGray;
Console.WriteLine("  AUDIO ENDPOINTS");
Console.WriteLine("  ──────────────────────────────────────────────────");
Console.ResetColor();

using var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.All);

devices
    .GroupBy(device => device.State)
    .OrderBy(group => group.Key switch
    {
        DeviceState.Active => 0,
        DeviceState.Unplugged => 1,
        DeviceState.NotPresent => 2,
        _ => 3
    })
    .ToList()
    .ForEach(group =>
    {
        PrintGroupHeader(group.Key, group.Count());

        group.ToList().ForEach(PrintDeviceInfo);
        Console.WriteLine();
    });

Console.ForegroundColor = ConsoleColor.DarkGray;
Console.WriteLine("  ──────────────────────────────────────────────────");
Console.WriteLine($"  Total endpoints: {devices.Count}");
Console.ResetColor();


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


static void PrintDeviceInfo(MMDevice device)
{
    Console.ForegroundColor = ConsoleColor.White;
    Console.WriteLine($"  ├─ {device.FriendlyName}");

    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine($"  │  ID: {device.ID}");

    Console.ResetColor();
}