using System.Diagnostics;
using System.Text;
using Gravador.Nucleo;

namespace Gravador.Transcricao.Tests;

/// <summary>
/// Usa um modelo de verdade: defina GRAVADOR_MODELOS com a pasta que tem ggml-small.bin e o detector de fala,
/// como %LOCALAPPDATA%\Gravador2\modelos. Sem ela, o teste é ignorado. A fala vem da voz em português do Windows.
/// </summary>
public sealed class MotorTests : IDisposable
{
    private readonly PastaTemporaria _pasta = new();
    public void Dispose() => _pasta.Dispose();

    [Theory]
    [InlineData("pt")]
    [InlineData(null)]
    public async Task Transcreve_fala_em_portugues_e_marca_o_horario(string? idioma)
    {
        var modelos = Environment.GetEnvironmentVariable("GRAVADOR_MODELOS") ?? "";
        var modelo = Path.Combine(modelos, "ggml-small.bin");
        Assert.SkipUnless(File.Exists(modelo), "Defina GRAVADOR_MODELOS para testar com um modelo de verdade.");
        Falar("A entrega do relatório ficou marcada para sexta-feira.", _pasta.Em("fala.wav"));
        // 15 segundos de silêncio antes da fala; a outra faixa nunca tem som.
        Converter("-i", _pasta.Em("fala.wav"), "-af", "aresample=48000,adelay=15000:all=1,apad=pad_dur=10", "-ac", "2", _pasta.Em("teams.flac"));
        Converter("-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=30", _pasta.Em("microfone.flac"));

        var progresso = new List<int>();
        await Motor.TranscreverAsync(new PedidoTranscricao
        {
            Pasta = _pasta.Caminho, Faixas = [new("Microfone", "microfone.flac"), new("Teams", "teams.flac")],
            Modelo = modelo, Detector = Path.Combine(modelos, ModelosWhisper.Detector.Nome), Idioma = idioma,
        }, Ffmpeg.Caminho, progresso.Add);

        var texto = await File.ReadAllTextAsync(_pasta.Em("transcricao.txt"), TestContext.Current.CancellationToken);
        Assert.Matches(@"^\[00:00:1[3-6]\] Teams: ", texto);
        Assert.Contains("sexta", texto, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Microfone", texto);
        Assert.Equal(100, progresso[^1]);
        Assert.False(File.Exists(_pasta.Em("transcricao.txt.novo")));
    }

    private static void Falar(string texto, string arquivo) => Rodar("powershell.exe", "-NoProfile", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(
        $"Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; $s.SelectVoice('Microsoft Maria Desktop'); $s.SetOutputToWaveFile('{arquivo}'); $s.Speak('{texto}'); $s.Dispose()")));

    private static void Converter(params string[] argumentos) => Rodar(Ffmpeg.Caminho, ["-hide_banner", "-loglevel", "error", "-nostdin", .. argumentos]);

    private static void Rodar(string programa, params string[] argumentos)
    {
        using var p = Process.Start(new ProcessStartInfo(programa, argumentos) { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }
}
