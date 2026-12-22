using Gravador.Nucleo;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using static Gravador.Windows.Tests.Simulador;

namespace Gravador.Windows.Tests;

/// <summary>Usam os dispositivos de som deste PC. Nenhum áudio é guardado.</summary>
public class ProgramaRealTests
{
    private static readonly ProgramaAlvo Alvo = new(Exe, "Simulador");

    private static double Nivel(List<float> s, double hz)
    {
        double c = 0, q = 0;
        for (var i = 0; i < s.Count; i++) { var w = 2 * Math.PI * hz * i / 48000; c += s[i] * Math.Cos(w); q += s[i] * Math.Sin(w); }
        return 2 * Math.Sqrt(c * c + q * q) / Math.Max(1, s.Count);
    }

    private static IDisposable TocarNesteProcesso(double hz)
    {
        var bytes = new byte[48000 * 6 * 4];
        for (var i = 0; i < bytes.Length / 2; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), (short)(300 * Math.Sin(2 * Math.PI * hz * (i / 2) / 48000)));
#pragma warning disable CS0618 // basta para o teste
        var saida = new WasapiOut(AudioClientShareMode.Shared, 100);
#pragma warning restore CS0618
        saida.Init(new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(48000, 16, 2)));
        saida.Play();
        return saida;
    }

    [Fact]
    public async Task Capta_so_o_som_do_programa_alvo()
    {
        using var vigia = new VigiaAudio { Programas = new HashSet<string> { Exe } };
        if (!vigia.TemSaida) Assert.Skip("Sem saída de som neste PC.");
        var fabrica = new FabricaFontes(vigia);
        using var alvo = Simular("6", "tom:440");
        using var outro = TocarNesteProcesso(1000);
        Assert.True(await Ate(() => vigia.Sessoes.Any(s => s.ProgramaId == Exe && s.Ativa), 4), "o vigia não viu o programa");

        Assert.StartsWith("app:", fabrica.Chave(new(TipoOrigem.SomDoPrograma), Alvo));
        await using var fonte = await fabrica.CriarAsync(new(TipoOrigem.SomDoPrograma), Alvo);
        var som = new List<float>();
        var instantes = new List<TimeSpan>();
        fonte.Bloco += (b, t) => { lock (som) { instantes.Add(t); for (var i = 0; i < b.Length; i += 2) som.Add(b[i]); } };
        var inicio = RelogioWindows.Agora();
        fonte.Iniciar();
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        var fim = RelogioWindows.Agora();
        await fonte.DisposeAsync();

        Assert.InRange(som.Count, 48000, 48000 * 1.7);
        Assert.InRange(Nivel(som, 440), 0.004, 0.02);
        Assert.InRange(Nivel(som, 1000), 0, 0.0005);
        Assert.InRange(instantes[0], inicio - TimeSpan.FromSeconds(0.2), fim);
        Assert.InRange(instantes[^1], inicio, fim + TimeSpan.FromSeconds(0.1));
    }

    [Fact]
    public async Task Avisa_quando_outro_processo_abre_e_solta_o_microfone()
    {
        using var vigia = new VigiaAudio { Programas = new HashSet<string> { Exe } };
        if (!vigia.TemMicrofone) Assert.Skip("Sem microfone neste PC.");
        var avisos = 0;
        vigia.Mudou += () => Interlocked.Increment(ref avisos);
        bool Usando() => vigia.Sessoes.Any(s => s.ProgramaId == Exe && s.Fluxo == Fluxo.Microfone && s.Ativa);

        using var programa = Simular("2", "mic");
        Assert.True(await Ate(Usando, 3), "não percebeu o início em 3 s");
        Assert.NotNull(new FabricaFontes(vigia).Chave(new(TipoOrigem.MicrofoneDoPrograma), Alvo));
        await programa.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.True(await Ate(() => !Usando(), 2), "não percebeu o fim em 2 s");
        Assert.True(avisos >= 2);
    }
}

public class MicrofoneRealTests
{
    [Fact]
    public async Task Microfone_entrega_blocos_com_horario()
    {
        using var vigia = new VigiaAudio();
        if (!vigia.TemMicrofone) Assert.Skip("Sem microfone neste PC.");
        await using var fonte = await new FabricaFontes(vigia).CriarAsync(new(TipoOrigem.MicrofoneDoPrograma), null);
        long quadros = 0;
        TimeSpan primeiro = default, ultimo = default;
        fonte.Bloco += (b, t) => { if (quadros == 0) primeiro = t; ultimo = t; quadros += b.Length / 2; };
        fonte.Iniciar();
        // O microfone leva até cerca de 1 s para entregar o primeiro bloco depois de aberto.
        Assert.True(await Ate(() => Interlocked.Read(ref quadros) > 48000, 4), "o microfone não entregou 1 s de som em 4 s");
        await fonte.DisposeAsync();
        Assert.InRange((ultimo - primeiro).TotalSeconds, quadros / 48000.0 - 0.1, quadros / 48000.0 + 0.1);
    }
}

public class JanelaRealTests
{
    [Fact]
    public async Task Lista_a_janela_do_programa_e_percebe_quando_fecha()
    {
        using var programa = Simular("2", "janela:Reunião de teste");
        JanelaAberta? janela = null;
        Assert.True(await Ate(() => (janela = Janelas.Listar().FirstOrDefault(j => j.Titulo == "Reunião de teste")) is not null, 4));
        Assert.Equal(Simulador.Exe, janela!.ProgramaId);
        Assert.True(Janelas.Existe(janela));
        await programa.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.False(Janelas.Existe(janela));
    }
}
