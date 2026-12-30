using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Gravador.Nucleo;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Gravador.Transcricao;

/// <summary>Transcreve as faixas de uma gravação com o Whisper. Roda em processo próprio: veja <see cref="ProcessoTranscricao"/>.</summary>
public static class Motor
{
    private const int Taxa = 16000; // a que o Whisper espera

    /// <summary>Grava o texto na pasta só depois de tudo pronto.</summary>
    /// <param name="progresso">De 0 a 100.</param>
    public static async Task TranscreverAsync(PedidoTranscricao pedido, string ffmpeg, Action<int> progresso)
    {
        RuntimeOptions.RuntimeLibraryOrder = pedido.SoProcessador ? [RuntimeLibrary.Cpu] : [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu];
        using var detectores = WhisperVadFactory.FromPath(pedido.Detector);
        using var detector = detectores.CreateBuilder().WithUseGpu(false).WithMaxSpeechDuration(Nucleo.Transcricao.Maximo).Build();
        using var modelo = WhisperFactory.FromPath(pedido.Modelo, new WhisperFactoryOptions { UseGpu = !pedido.SoProcessador });
        await using var whisper = modelo.CreateBuilder()
            .WithLanguage(pedido.Idioma ?? "pt")
            .WithThreads(Math.Max(1, Environment.ProcessorCount / 2))
            .Build();

        var falas = new List<Fala>();
        for (var i = 0; i < pedido.Faixas.Count; i++)
        {
            var faixa = i;
            falas.AddRange(await TranscreverFaixaAsync(pedido, pedido.Faixas[i], ffmpeg, detector, whisper,
                parte => progresso((int)((faixa + parte) / pedido.Faixas.Count * 100))));
        }

        var destino = Path.Combine(pedido.Pasta, Nucleo.Transcricao.Arquivo);
        await File.WriteAllTextAsync(destino + ".novo", Nucleo.Transcricao.Montar(falas));
        File.Move(destino + ".novo", destino, overwrite: true);
    }

    private static async Task<IEnumerable<Fala>> TranscreverFaixaAsync(PedidoTranscricao pedido, FaixaPronta faixa, string ffmpeg,
        WhisperVadProcessor detector, WhisperProcessor whisper, Action<double> progresso)
    {
        var audio = await LerAsync(Path.Combine(pedido.Pasta, faixa.Arquivo), ffmpeg);
        var trechos = Nucleo.Transcricao.Juntar(detector.DetectSpeech(audio).Select(s => new Trecho(s.Start, s.End)));
        if (trechos.Count == 0) return [];

        // O idioma vale para a faixa toda; em trechos curtos, o Whisper erra mais.
        if (pedido.Idioma is null && whisper.DetectLanguage(Recortar(audio, trechos.MaxBy(t => t.Fim - t.Inicio)!).ToArray()) is { } idioma)
            whisper.ChangeLanguage(idioma);

        var falas = new List<Fala>();
        for (var i = 0; i < trechos.Count; i++)
        {
            await foreach (var s in whisper.ProcessAsync(Recortar(audio, trechos[i])))
                falas.Add(new(trechos[i].Inicio + s.Start, faixa.Nome, s.Text));
            progresso((i + 1.0) / trechos.Count);
        }
        return Nucleo.Transcricao.SemRepeticoes(falas);
    }

    private static ReadOnlyMemory<float> Recortar(float[] audio, Trecho trecho)
    {
        var inicio = Math.Clamp((int)(trecho.Inicio.TotalSeconds * Taxa), 0, audio.Length);
        var fim = Math.Clamp((int)(trecho.Fim.TotalSeconds * Taxa), inicio, audio.Length);
        return audio.AsMemory(inicio, fim - inicio);
    }

    private static async Task<float[]> LerAsync(string arquivo, string ffmpeg)
    {
        var inicio = new ProcessStartInfo(ffmpeg, ["-hide_banner", "-loglevel", "error", "-nostdin", "-i", arquivo, "-ac", "1", "-ar", $"{Taxa}", "-f", "f32le", "-"])
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        try
        {
            using var processo = Process.Start(inicio) ?? throw new IOException("Não foi possível iniciar o FFmpeg.");
            using var bytes = new MemoryStream();
            await processo.StandardOutput.BaseStream.CopyToAsync(bytes);
            await processo.WaitForExitAsync();
            if (processo.ExitCode != 0) throw new IOException("O FFmpeg não conseguiu ler a faixa.");
            return MemoryMarshal.Cast<byte, float>(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)).ToArray();
        }
        catch (Win32Exception e) { throw new IOException("O FFmpeg não foi encontrado.", e); }
    }
}
