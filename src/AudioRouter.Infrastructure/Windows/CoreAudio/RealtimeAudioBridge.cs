using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

/// <summary>
/// Puente en tiempo real entre el callback de captura (productor) y el hilo
/// de reproducción de WASAPI (consumidor). Usa un ring buffer SPSC de tramas
/// float sin bloqueos, con pre-roll inicial, histéresis de rebuffering,
/// fade-in/out cortos y un ASRC lento basado en el nivel del buffer para
/// absorber la deriva de reloj entre dispositivos.
/// </summary>
internal sealed class RealtimeAudioBridge : IWaveProvider
{
    // El pre-roll y la histéresis deben superar con holgura el bloque que pide
    // el reproductor en cada llamada a Read (latencia de WasapiOut), o el
    // primer Read drena el buffer y provoca underrun en bucle.
    private const double PreRollMs = 110.0;
    private const double ResumeMs = 80.0;
    private const double TargetBufferMs = 110.0;
    private const double FadeMs = 3.0;
    private const double DriftGain = 0.002;
    private const double MaxDriftRatio = 0.005;

    private readonly int _inChannels;
    private readonly int _outChannels;
    private readonly int _inSampleRate;
    private readonly int _outSampleRate;
    private readonly double _nominalStep;
    private readonly float _inputGain;
    private readonly int _capacityFrames;
    private readonly int _capacityMask;
    private readonly float[] _ring;
    private readonly int _preRollFrames;
    private readonly int _resumeFrames;
    private readonly int _targetFrames;
    private readonly int _fadeInFrames;

    // Productor: escribe _ring y publica _writeFrame.
    // Consumidor: lee _ring, avanza _readPos y publica _releasedFrame.
    private long _writeFrame;
    private long _releasedFrame;

    // Estado exclusivo del consumidor.
    private double _readPos;
    private double _step;
    private bool _playing;
    private bool _everPlayed;
    private float _fadeGain;
    private int _fadeInRemaining;
    private float _muteGain = 1f;

    // 1 = audible, 0 = silenciado. Lo escribe cualquier hilo (UI vía router),
    // lo lee el consumidor con rampa corta para evitar clics al mutear.
    private int _muteTarget = 1;

    public RealtimeAudioBridge(WaveFormat inputFormat, WaveFormat outputFormat, float inputGain)
    {
        if (inputFormat.BitsPerSample != 32
            || inputFormat.Encoding is not (WaveFormatEncoding.IeeeFloat or WaveFormatEncoding.Extensible))
        {
            throw new NotSupportedException($"Unsupported capture format: {inputFormat}.");
        }

        WaveFormat = outputFormat;
        _inChannels = Math.Max(1, inputFormat.Channels);
        _outChannels = Math.Max(1, outputFormat.Channels);
        _inSampleRate = inputFormat.SampleRate;
        _outSampleRate = outputFormat.SampleRate;
        _nominalStep = (double)_inSampleRate / Math.Max(1, _outSampleRate);
        _step = _nominalStep;
        _inputGain = inputGain;

        var desiredCapacity = Math.Max((int)(_inSampleRate * 0.75), 4096);
        var capacity = 1;
        while (capacity < desiredCapacity) capacity <<= 1;
        _capacityFrames = capacity;
        _capacityMask = capacity - 1;
        _ring = new float[capacity * _outChannels];

        _preRollFrames = FramesForMs(_inSampleRate, PreRollMs);
        _resumeFrames = FramesForMs(_inSampleRate, ResumeMs);
        _targetFrames = FramesForMs(_inSampleRate, TargetBufferMs);
        _fadeInFrames = FramesForMs(_outSampleRate, FadeMs);
    }

    public WaveFormat WaveFormat { get; }

    private static int FramesForMs(int sampleRate, double ms)
        => Math.Max(1, (int)Math.Ceiling(sampleRate * ms / 1000.0));

    /// <summary>Silencia/restaura la salida del puente con una rampa de ~3 ms.</summary>
    public void SetMuted(bool muted)
        => Volatile.Write(ref _muteTarget, muted ? 0 : 1);

    /// <summary>
    /// Empuja un bloque de muestras intercaladas del formato de captura
    /// (float32). Se invoca únicamente desde el hilo de captura.
    /// </summary>
    public void Push(ReadOnlySpan<float> interleavedInput)
    {
        var inCh = _inChannels;
        var outCh = _outChannels;
        var frames = interleavedInput.Length / inCh;
        if (frames <= 0) return;

        var write = Volatile.Read(ref _writeFrame);
        var released = Volatile.Read(ref _releasedFrame);
        var free = _capacityFrames - (int)(write - released);

        if (free <= 0) return;

        var toWrite = Math.Min(frames, free);
        var gain = _inputGain;
        for (var f = 0; f < toWrite; f++)
        {
            var srcBase = f * inCh;
            var dstBase = (int)((write + f) & _capacityMask) * outCh;

            if (inCh == outCh)
            {
                for (var c = 0; c < outCh; c++)
                    _ring[dstBase + c] = interleavedInput[srcBase + c] * gain;
            }
            else
            {
                for (var c = 0; c < outCh; c++)
                {
                    float sample;
                    if (c < inCh) sample = interleavedInput[srcBase + c];
                    else if (inCh == 1) sample = interleavedInput[srcBase];
                    else sample = 0f;
                    _ring[dstBase + c] = sample * gain;
                }
            }
        }

        Volatile.Write(ref _writeFrame, write + toWrite);
    }

    public int Read(byte[] buffer, int offset, int count)
        => Read(buffer.AsSpan(offset, count));

    public int Read(Span<byte> buffer)
    {
        var frameBytes = _outChannels * sizeof(float);
        var framesRequested = buffer.Length / frameBytes;
        if (framesRequested <= 0)
        {
            buffer.Clear();
            return buffer.Length;
        }

        var floats = MemoryMarshal.Cast<byte, float>(buffer[..(framesRequested * frameBytes)]);
        if (framesRequested * frameBytes < buffer.Length)
            buffer[(framesRequested * frameBytes)..].Clear();

        var write = Volatile.Read(ref _writeFrame);
        var available = write - (long)Math.Floor(_readPos);

        if (!_playing)
        {
            var threshold = _everPlayed ? _resumeFrames : _preRollFrames;
            if (available < threshold + 1)
            {
                floats.Clear();
                PublishReleased();
                return buffer.Length;
            }

            _playing = true;
            _everPlayed = true;
            _fadeGain = 0f;
            _fadeInRemaining = _fadeInFrames;
            _step = _nominalStep;
        }

        var channels = _outChannels;
        var fadeStep = 1f / _fadeInFrames;
        var outIndex = 0;

        while (outIndex < framesRequested)
        {
            write = Volatile.Read(ref _writeFrame);
            var floor = (long)Math.Floor(_readPos);
            if (floor + 1 >= write)
            {
                // Sin datos suficientes: fade-out de lo último escrito, silencio
                // para el resto y esperar al pre-roll/histéresis para reanudar.
                ApplyFadeOut(floats[..(outIndex * channels)], outIndex);
                floats[(outIndex * channels)..].Clear();
                _playing = false;
                break;
            }

            var baseIndex = (int)(floor & _capacityMask) * channels;
            var nextIndex = (int)((floor + 1) & _capacityMask) * channels;
            var frac = (float)(_readPos - floor);
            var inverse = 1f - frac;
            var dst = outIndex * channels;

            var frameGain = 1f;
            if (_fadeInRemaining > 0)
            {
                _fadeGain += fadeStep;
                if (_fadeGain > 1f) _fadeGain = 1f;
                _fadeInRemaining--;
                frameGain = _fadeGain;
            }

            // Rampa de mute/unmute (~FadeMs): evita clics al conmutar.
            var muteTarget = Volatile.Read(ref _muteTarget);
            if (muteTarget == 0)
            {
                _muteGain -= fadeStep;
                if (_muteGain < 0f) _muteGain = 0f;
            }
            else if (_muteGain < 1f)
            {
                _muteGain += fadeStep;
                if (_muteGain > 1f) _muteGain = 1f;
            }

            frameGain *= _muteGain;

            for (var c = 0; c < channels; c++)
            {
                var a = _ring[baseIndex + c];
                var b = _ring[nextIndex + c];
                floats[dst + c] = (a * inverse + b * frac) * frameGain;
            }

            _readPos += _step;
            outIndex++;
        }

        PublishReleased();

        if (_playing)
        {
            write = Volatile.Read(ref _writeFrame);
            var buffered = write - (long)Math.Floor(_readPos);
            var error = (buffered - _targetFrames) / (double)_targetFrames;
            var adjust = Math.Clamp(error * DriftGain, -MaxDriftRatio, MaxDriftRatio);
            _step = _nominalStep * (1.0 + adjust);
        }

        return buffer.Length;
    }

    private void PublishReleased()
    {
        var released = (long)Math.Floor(_readPos);
        if (released > Volatile.Read(ref _releasedFrame))
            Volatile.Write(ref _releasedFrame, released);
    }

    private void ApplyFadeOut(Span<float> frames, int frameCount)
    {
        if (frameCount <= 0) return;

        var fadeLength = Math.Min(frameCount, _fadeInFrames);
        var start = frameCount - fadeLength;
        var channels = _outChannels;

        for (var f = 0; f < fadeLength; f++)
        {
            var gain = 1f - (f + 1f) / (fadeLength + 1f);
            var offset = (start + f) * channels;
            for (var c = 0; c < channels; c++)
                frames[offset + c] *= gain;
        }
    }
}
