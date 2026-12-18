using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

/// <summary>
/// Pipeline en vivo para un proceso: captura su audio (process loopback WASAPI)
/// en el dispositivo de salida donde suena originalmente y lo reproduce en el
/// dispositivo destino. La sesión original se atenúa en el router a un volumen
/// positivo ínfimo (inaudible) mientras el engine está activo, porque el
/// process loopback de Windows captura después del volumen de sesión.
/// </summary>
internal sealed class ProcessLoopbackRoutingEngine(
    MMDevice sourceDevice,
    MMDevice targetDevice,
    int processId) : IDisposable
{
    /// <summary>
    /// Escala aplicada al volumen original de la sesión origen mientras está
    /// enrutada. El resultado (~-120 dB) es inaudible en el dispositivo
    /// original, pero la señal capturada en float32 sigue siendo recuperable
    /// multiplicándola por <see cref="CaptureCompensationGain"/>.
    /// </summary>
    internal const float SessionSilenceScale = 0.001f;

    /// <summary>
    /// La captura process loopback es lineal con el volumen de sesión (la
    /// amplitud se escala por <see cref="SessionSilenceScale"/>), así que se
    /// compensa con el inverso para recuperar el nivel completo en destino.
    /// </summary>
    internal const float CaptureCompensationGain = 1f / SessionSilenceScale;

    private WasapiRecorder? _recorder;
#pragma warning disable CS0618 // WasapiOut sigue siendo el reproductor estable de NAudio 3.3 para este pipeline.
    private WasapiOut? _player;
#pragma warning restore CS0618
    private RealtimeAudioBridge? _bridge;
    private bool _stopRequested;
    private bool _disposed;
    private long _bytesCaptured;
    private int _muted;

    public MMDevice SourceDevice { get; } = sourceDevice;
    public MMDevice TargetDevice { get; } = targetDevice;
    public int ProcessId { get; } = processId;

    public long BytesCaptured => Interlocked.Read(ref _bytesCaptured);

    /// <summary>
    /// Silencia/restaura la reproducción en destino sin tocar la sesión origen
    /// (su Mute detendría la señal capturada). Seguro desde cualquier hilo.
    /// </summary>
    public void SetMuted(bool muted)
    {
        Volatile.Write(ref _muted, muted ? 1 : 0);
        try { _bridge?.SetMuted(muted); } catch { }
    }

    /// <summary>Se dispara si la captura se detiene sin petición nuestra (p. ej. el proceso terminó).</summary>
    public event Action? StoppedUnexpectedly;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        // Process loopback requiere Windows 10 (build 19041) o superior.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            throw new PlatformNotSupportedException("Process loopback requires Windows 10 build 19041 or newer.");

        var outputFormat = GetPlaybackFormat(TargetDevice);
        var recorder = await BuildRecorderAsync(SourceDevice, cancellationToken).ConfigureAwait(false);
        var captureFormat = recorder.WaveFormat;

        if (!IsFloat32(captureFormat))
        {
            recorder.Dispose();
            throw new NotSupportedException("Process loopback capture did not provide 32-bit float samples.");
        }

        var bridge = new RealtimeAudioBridge(captureFormat, outputFormat, CaptureCompensationGain);
        bridge.SetMuted(Volatile.Read(ref _muted) != 0);
        _recorder = recorder;
        _bridge = bridge;

        _recorder.DataAvailable += OnDataAvailable;
        _recorder.RecordingStopped += OnRecordingStopped;

#pragma warning disable CS0618
        _player = new WasapiOut(TargetDevice, AudioClientShareMode.Shared, false, 60);
#pragma warning restore CS0618
        _player.Init(bridge);

        // La captura arranca primero; el reproductor emite silencio mientras el
        // bridge acumula el pre-roll y luego reproduce de forma continua.
        _recorder.StartRecording();
        _player.Play();

        // No dar por arrancada la ruta hasta que la captura entrega buffers.
        var deadline = DateTime.UtcNow.AddSeconds(1);
        while (BytesCaptured == 0 && DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        }

        if (BytesCaptured == 0)
            throw new InvalidOperationException("No audio buffers were captured from the process.");
    }

    private static WaveFormat GetPlaybackFormat(MMDevice device)
    {
        using var client = device.CreateAudioClient();
        var mix = client.MixFormat;
        return WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, mix.Channels);
    }

    private async Task<WasapiRecorder> BuildRecorderAsync(MMDevice device, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        WaveFormat requestFormat;
        using (var client = device.CreateAudioClient())
        {
            var mix = client.MixFormat;
            requestFormat = IsFloat32(mix)
                ? mix
                : WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, mix.Channels);
        }

#pragma warning disable CA1416 // Comprobado en tiempo de ejecución al inicio de StartAsync.
        return await new WasapiRecorderBuilder()
            .WithDevice(device)
            .WithSharedMode()
            .WithFormat(requestFormat)
            .WithMmcssThreadPriority("Pro Audio")
            .WithProcessLoopback((uint)ProcessId, ProcessLoopbackMode.IncludeTargetProcessTree)
            .BuildAsync()
            .ConfigureAwait(false);
#pragma warning restore CA1416
    }

    private static bool IsFloat32(WaveFormat format)
        => format.BitsPerSample == 32
        && format.Encoding is WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible;

    private void OnDataAvailable(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags, long devicePosition, long qpcPosition)
    {
        if (_stopRequested || buffer.IsEmpty) return;

        Interlocked.Add(ref _bytesCaptured, buffer.Length);

        var bridge = _bridge;
        if (bridge is null) return;

        bridge.Push(MemoryMarshal.Cast<byte, float>(buffer));
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (!_stopRequested && !_disposed)
        {
            try { StoppedUnexpectedly?.Invoke(); } catch { }
        }
    }

    public void Stop()
    {
        _stopRequested = true;

        try { _recorder?.StopRecording(); } catch { }
        try { _player?.Stop(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stopRequested = true;

        try
        {
            if (_recorder is not null)
            {
                _recorder.DataAvailable -= OnDataAvailable;
                _recorder.RecordingStopped -= OnRecordingStopped;
            }
        }
        catch { }

        try { _recorder?.StopRecording(); } catch { }
        try { _player?.Stop(); } catch { }

        try { _player?.Dispose(); } catch { }
        try { _recorder?.Dispose(); } catch { }
        try { SourceDevice.Dispose(); } catch { }
        try { TargetDevice.Dispose(); } catch { }

        _player = null;
        _recorder = null;
        _bridge = null;
    }
}
