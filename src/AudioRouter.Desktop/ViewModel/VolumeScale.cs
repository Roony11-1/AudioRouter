namespace AudioRouter.Desktop.ViewModel;

/// <summary>
/// Escalas de volumen de la UI.
/// Procesos: perceptual (logarítmica suave) entre <see cref="FloorDecibels"/>
/// (-24 dB) y 0 dB —un log de -60 dB dejaba el slider casi mudo hasta el 70 %—.
/// Dispositivos: lineal 1:1 con el scalar de Windows, igual que las teclas
/// Fn+↑/↓ del notebook (50 % aquí = 50 % en el flyout de Windows).
/// En ambos casos Windows/motor reciben la amplitud lineal 0-1.
/// </summary>
public static class VolumeScale
{
    /// <summary>Fondo de la escala logarítmica de proceso: -24 dB = posición 0 %.</summary>
    public const double FloorDecibels = -24d;

    /// <summary>Amplitud lineal (0-1) → posición lineal del slider (0-100), como Windows.</summary>
    public static double ToPercentLinear(double amplitude)
        => double.IsNaN(amplitude) ? 0d : Math.Clamp(amplitude, 0d, 1d) * 100d;

    /// <summary>Posición lineal del slider (0-100) → amplitud lineal (0-1).</summary>
    public static float ToAmplitudeLinear(double percent)
        => double.IsNaN(percent) ? 0f : (float)Math.Clamp(percent / 100d, 0d, 1d);

    /// <summary>Porcentaje lineal ("39%") o "Muted" si está silenciado.</summary>
    public static string FormatPercentLinear(double amplitude, bool muted)
        => muted ? "Muted" : $"{ToPercentLinear(amplitude):0}%";

    /// <summary>Amplitud lineal (0-1) → posición perceptual del slider (0-100).</summary>
    public static double ToPercent(double amplitude)
    {
        if (double.IsNaN(amplitude) || amplitude <= 0d) return 0d;
        if (amplitude >= 1d) return 100d;

        var decibels = 20d * Math.Log10(amplitude);
        var percent = 100d + decibels * (100d / -FloorDecibels);
        return Math.Clamp(percent, 0d, 100d);
    }

    /// <summary>Texto del porcentaje perceptual ("90%") o "Muted" si está silenciado.</summary>
    public static string FormatPercent(double amplitude, bool muted)
        => muted ? "Muted" : $"{ToPercent(amplitude):0}%";

    /// <summary>Texto en decibelios ("-6 dB", "-∞ dB", "0 dB") o "Muted".</summary>
    public static string FormatDecibels(double amplitude, bool muted)
    {
        if (muted) return "Muted";
        if (double.IsNaN(amplitude) || amplitude <= 0d) return "-∞ dB";
        if (amplitude >= 1d) return "0 dB";

        // Etiqueta informativa: muestra el dB real (con suelo visual en -60),
        // aunque el slider logarítmico de proceso tenga suelo en -24 dB.
        var decibels = Math.Max(-60d, 20d * Math.Log10(amplitude));
        return $"{decibels:0} dB";
    }

    /// <summary>Posición perceptual del slider (0-100) → amplitud lineal (0-1).</summary>
    public static float ToAmplitude(double percent)
    {
        if (double.IsNaN(percent) || percent <= 0d) return 0f;
        if (percent >= 100d) return 1f;

        var decibels = (percent / 100d - 1d) * -FloorDecibels;
        return (float)Math.Pow(10d, decibels / 20d);
    }
}
