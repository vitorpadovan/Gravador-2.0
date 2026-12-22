using System.Collections.Concurrent;

namespace Gravador.Nucleo.Tests;

public sealed class FonteSimulada(string chave) : IFonteAudio
{
    public string Chave { get; } = chave;
    public bool Iniciada { get; private set; }
    public bool Descartada { get; private set; }
    public bool FalharAoIniciar { get; init; }
    public bool CairAoIniciar { get; init; }
    public event BlocoRecebido? Bloco;
    public event Action<Exception?>? Interrompida;

    public void Iniciar()
    {
        if (FalharAoIniciar) throw new InvalidOperationException("não abriu");
        Iniciada = true;
        if (CairAoIniciar) Cair();
    }

    public void Som(double segundo, double duracao, float valor)
    {
        var b = new float[(int)(duracao * 48000) * 2];
        Array.Fill(b, valor);
        Bloco?.Invoke(b, TimeSpan.FromSeconds(segundo));
    }

    public void Cair() => Interrompida?.Invoke(new IOException("desconectado"));
    public ValueTask DisposeAsync() { Descartada = true; return ValueTask.CompletedTask; }
}

public sealed class FabricaSimulada : IFabricaFontes
{
    public ConcurrentDictionary<OrigemAudio, string?> Chaves { get; } = new();
    public HashSet<string> Indisponiveis { get; } = [];
    public HashSet<string> FalhamAoIniciar { get; } = [];
    public HashSet<string> CaemAoIniciar { get; } = [];
    public ConcurrentQueue<FonteSimulada> Criadas { get; } = new();
    public TimeSpan ToleranciaPadrao { get; set; } = TimeSpan.FromSeconds(3);

    public string? Chave(OrigemAudio o, ProgramaAlvo? alvo) => Chaves.GetValueOrDefault(o, o.DispositivoId ?? o.Tipo.ToString());
    public string Nome(OrigemAudio o, ProgramaAlvo? alvo) => o.Tipo switch
    {
        TipoOrigem.MicrofoneDoPrograma => "Microfone",
        TipoOrigem.SomDoPrograma => alvo?.Nome ?? "Computador",
        _ => o.Nome ?? "Dispositivo",
    };
    public TimeSpan Tolerancia(OrigemAudio o, ProgramaAlvo? alvo) => ToleranciaPadrao;

    public Task<IFonteAudio> CriarAsync(OrigemAudio o, ProgramaAlvo? alvo)
    {
        var chave = Chave(o, alvo) ?? "padrao";
        if (Indisponiveis.Contains(chave)) throw new IOException("indisponível");
        var fonte = new FonteSimulada(chave) { FalharAoIniciar = FalhamAoIniciar.Contains(chave), CairAoIniciar = CaemAoIniciar.Contains(chave) };
        Criadas.Enqueue(fonte);
        return Task.FromResult<IFonteAudio>(fonte);
    }

    public FonteSimulada Ultima(string chave) => Criadas.Last(f => f.Chave == chave);
}
