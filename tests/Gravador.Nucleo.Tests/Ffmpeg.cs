using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Gravador.Nucleo.Tests;

/// <summary>Lê os arquivos gerados com o mesmo FFmpeg que vai no aplicativo.</summary>
public static partial class Ffmpeg
{
    public static string Caminho { get; } = Localizar();

    private static string Localizar()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var exe = Path.Combine(d.FullName, "ferramentas", "ffmpeg", "ffmpeg.exe");
            if (File.Exists(exe)) return exe;
        }
        throw new FileNotFoundException("Execute ferramentas/obter-ffmpeg.ps1 antes dos testes.");
    }

    public static IReadOnlyList<string> TitulosDasTracks(string arquivo)
    {
        var (_, texto) = Executar("-i", arquivo);
        return TracksDeAudio().Matches(texto).Select(m => m.Groups[1].Value.Trim()).ToList();
    }

    /// <summary>Canal esquerdo da track, em 48 kHz.</summary>
    public static float[] Decodificar(string arquivo, int track = 0)
    {
        var (bytes, _) = Executar("-i", arquivo, "-map", $"0:a:{track}", "-f", "f32le", "-ac", "2", "-ar", "48000", "-");
        var amostras = new float[bytes.Length / 8];
        for (var i = 0; i < amostras.Length; i++) amostras[i] = BitConverter.ToSingle(bytes, i * 8);
        return amostras;
    }

    private static (byte[] Saida, string Texto) Executar(params string[] argumentos)
    {
        var inicio = new ProcessStartInfo(Caminho, ["-hide_banner", "-nostdin", .. argumentos])
        { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = System.Text.Encoding.UTF8 };
        using var p = Process.Start(inicio)!;
        var texto = p.StandardError.ReadToEndAsync();
        using var saida = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(saida);
        p.WaitForExit();
        return (saida.ToArray(), texto.Result);
    }

    [GeneratedRegex(@"Stream #0:\d+.*?: Audio:.*?\n\s+Metadata:\s*\n\s+title\s+: (.*?)\r?\n", RegexOptions.Singleline)]
    private static partial Regex TracksDeAudio();
}
