using NAudio.CoreAudioApi.Interfaces;

namespace AudioRouter.Infrastructure.Windows.CoreAudio;

/// <summary>
/// Puente entre los callbacks COM de <see cref="IAudioSessionEventsHandler"/> y el
/// notifier de sesiones. Todos los callbacks pueden llegar desde hilos COM del
/// sistema, por lo que el estado se protege con un <see cref="Lock"/> y los
/// suscriptores se invocan fuera del lock (y de forma protegida, para que ninguna
/// excepción cruce la frontera nativa).
/// </summary>
internal sealed class AudioSessionEventsHandler : IAudioSessionEventsHandler
{
    private readonly Lock _gate = new();
    private Action? _changed;
    private Action? _sessionEnded;
    private bool _disposed;

    /// <summary>Se dispara ante cambios de volumen, estado o desconexión de la sesión.</summary>
    public event Action? Changed
    {
        add
        {
            lock (_gate)
            {
                if (_disposed) return;
                _changed += value;
            }
        }
        remove
        {
            lock (_gate)
            {
                _changed -= value;
            }
        }
    }

    /// <summary>
    /// Se dispara únicamente cuando la sesión se desconecta. Lo usa el notifier
    /// para retirar y liberar el registro de la sesión terminada.
    /// </summary>
    internal event Action? SessionEnded
    {
        add
        {
            lock (_gate)
            {
                if (_disposed) return;
                _sessionEnded += value;
            }
        }
        remove
        {
            lock (_gate)
            {
                _sessionEnded -= value;
            }
        }
    }

    public void OnVolumeChanged(float volume, bool isMuted) => Raise();

    public void OnStateChanged(AudioSessionState state) => Raise();

    public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason)
    {
        Raise();
        RaiseSessionEnded();
    }

    public void OnChannelVolumeChanged(uint channelCount, IntPtr newVolumes, uint channelIndex)
    {
    }

    public void OnDisplayNameChanged(string displayName)
    {
    }

    public void OnGroupingParamChanged(ref Guid groupingId)
    {
    }

    public void OnIconPathChanged(string iconPath)
    {
    }

    /// <summary>
    /// Marca el handler como terminado y limpia los suscriptores, de modo que
    /// cualquier callback COM tardío se ignore. Idempotente.
    /// </summary>
    public void Detach()
    {
        lock (_gate)
        {
            _disposed = true;
            _changed = null;
            _sessionEnded = null;
        }
    }

    private void Raise()
    {
        Action? handler;
        lock (_gate)
        {
            if (_disposed) return;
            handler = _changed;
        }

        try
        {
            handler?.Invoke();
        }
        catch
        {
            // Nunca propagar excepciones hacia el callback COM.
        }
    }

    private void RaiseSessionEnded()
    {
        Action? handler;
        lock (_gate)
        {
            if (_disposed) return;
            handler = _sessionEnded;
        }

        try
        {
            handler?.Invoke();
        }
        catch
        {
            // Nunca propagar excepciones hacia el callback COM.
        }
    }
}
