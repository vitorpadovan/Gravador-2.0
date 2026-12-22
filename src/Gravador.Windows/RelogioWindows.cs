using System.Diagnostics;

namespace Gravador.Windows;

/// <summary>O mesmo relógio (QPC) que o Windows usa para marcar o áudio capturado.</summary>
public static class RelogioWindows
{
    public static TimeSpan Agora() => Stopwatch.GetElapsedTime(0);
}
