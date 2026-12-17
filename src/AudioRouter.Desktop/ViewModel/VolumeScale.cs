namespace AudioRouter.Desktop.ViewModel;

/// <summary>
/// Escala perceptual (logarítmica) para los sliders de volumen.
/// La UI trabaja con una posición 0-100 equiparable a decibelios entre
/// <see cref="FloorDecibels"/> (-60 dB) y 0 dB (amplitud lineal 1), mientras
/// que el motor y Windows reciben la amplitud lineal 0-1.
/// </summary>
public static class VolumeScale
{
    /// <summary>Fondo de escala: -60 dB equivale a la posición 0 %.</summary>
    public const double FloorDecibels = -60d;

    /// <summary>Amplitud lineal (0-1) → posición perceptual del slider (0-100).</summary>
    public static double ToPercent(double amplitude)
    {
        if (double.IsNaN(amplitude) || amplitude <= 0d) return 0d;
        if (amplitude >= 1d) return 100d;

        var decibels = 20d * Math.Log10(amplitude);
        var percent = 100d + decibels * (100d / -FloorDecibels);
        return Math.Clamp(percent, 0d, 100d);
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
