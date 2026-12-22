namespace Gravador.Nucleo;

/// <summary>Formato interno do áudio: 48 kHz, estéreo, 24 bits inteiros.</summary>
public static class Pcm
{
    public const int Taxa = 48000;
    public const int Canais = 2;
    public const int BytesPorQuadro = 6;

    public static TimeSpan Duracao(long quadros) => TimeSpan.FromTicks(quadros * TimeSpan.TicksPerSecond / Taxa);
    public static long Quadros(TimeSpan duracao) => (long)Math.Round(duracao.TotalSeconds * Taxa);
}
