namespace Gravador.Nucleo;

public enum TipoOrigem
{
    /// <summary>O microfone que o programa estiver usando; sem programa, o padrão do Windows.</summary>
    MicrofoneDoPrograma,
    /// <summary>Só o som do programa; sem programa, a saída padrão do Windows.</summary>
    SomDoPrograma,
    Microfone,
    Saida,
}

public sealed record OrigemAudio(TipoOrigem Tipo, string? DispositivoId = null, string? Nome = null);

public sealed record ProgramaAlvo(string Id, string Nome);

/// <param name="estereo">Amostras intercaladas em 48 kHz, válidas só durante a chamada.</param>
/// <param name="instante">Momento da primeira amostra no relógio do Windows.</param>
public delegate void BlocoRecebido(ReadOnlySpan<float> estereo, TimeSpan instante);

public interface IFonteAudio : IAsyncDisposable
{
    event BlocoRecebido? Bloco;
    event Action<Exception?>? Interrompida;
    void Iniciar();
}

public interface IFabricaFontes
{
    /// <summary>Identifica o dispositivo que a origem usa agora. Nulo é "não sei" e não provoca troca.</summary>
    string? Chave(OrigemAudio origem, ProgramaAlvo? alvo);
    string Nome(OrigemAudio origem, ProgramaAlvo? alvo);
    /// <summary>Quanto esperar por um dispositivo que caiu antes de avisar.</summary>
    TimeSpan Tolerancia(OrigemAudio origem, ProgramaAlvo? alvo);
    Task<IFonteAudio> CriarAsync(OrigemAudio origem, ProgramaAlvo? alvo);
}
