namespace Gravador.Nucleo;

public sealed class Faixa
{
    internal readonly Lock Trava = new();
    internal readonly Trilha Trilha;
    internal IFonteAudio? Fonte;
    internal string? Chave;
    internal TimeSpan? CaidaEm;
    internal bool Avisada;
    private float _pico;

    internal Faixa(OrigemAudio origem, string nome, Trilha trilha) => (Origem, Nome, Trilha) = (origem, nome, trilha);

    public OrigemAudio Origem { get; }
    public string Nome { get; }
    public bool Marcada { get; internal set; } = true;

    /// <summary>Maior nível desde a última leitura, de 0 a 1.</summary>
    public float LerPico() => Interlocked.Exchange(ref _pico, 0);

    internal void Medir(ReadOnlySpan<float> bloco)
    {
        var pico = Medidor.Pico(bloco);
        if (pico > Volatile.Read(ref _pico)) Interlocked.Exchange(ref _pico, pico);
    }
}

public static class Medidor
{
    public static float Pico(ReadOnlySpan<float> bloco)
    {
        var pico = 0f;
        foreach (var v in bloco) pico = Math.Max(pico, float.IsNaN(v) ? 0 : Math.Abs(v));
        return Math.Min(pico, 1);
    }
}

/// <summary>Uma gravação em andamento. Trocar ou perder uma fonte nunca interrompe as demais.</summary>
public sealed class Gravacao(SessaoEmDisco sessao, IFabricaFontes fabrica, ProgramaAlvo? alvo, Func<TimeSpan> agora) : IAsyncDisposable
{
    private static readonly TimeSpan EsperaPrimeiroSom = TimeSpan.FromSeconds(1.5);

    private readonly RelogioGravacao _relogio = new();
    private readonly SemaphoreSlim _ordem = new(1);
    private volatile List<Faixa> _faixas = [];
    private bool _encerrada;
    private int _falhou;

    public event Action<string>? Aviso;
    /// <summary>Não foi possível escrever em disco. Ocorre no máximo uma vez.</summary>
    public event Action<Exception>? Falha;

    public SessaoEmDisco Sessao => sessao;
    public ProgramaAlvo? Alvo => alvo;
    public IReadOnlyList<Faixa> Faixas => _faixas;
    public TimeSpan Decorrido => Pcm.Duracao(_relogio.QuadroEm(agora()));

    public Task IniciarAsync(IEnumerable<OrigemAudio> origens) => EmOrdemAsync(async () =>
    {
        _relogio.Iniciar(agora());
        var novas = origens.Distinct().Select(CriarFaixa).ToList();
        _faixas = novas;
        await Task.WhenAll(novas.Select(f => ConectarAsync(f)));
    });

    public Task MarcarAsync(OrigemAudio origem) => EmOrdemAsync(async () =>
    {
        var faixa = _faixas.Find(f => f.Origem == origem);
        if (faixa is null) _faixas = [.. _faixas, faixa = CriarFaixa(origem)];
        else if (faixa.Marcada) return;
        faixa.Marcada = true;
        await ConectarAsync(faixa);
    });

    public Task DesmarcarAsync(OrigemAudio origem) => EmOrdemAsync(async () =>
    {
        if (_faixas.Find(f => f.Origem == origem) is not { Marcada: true } faixa) return;
        faixa.Marcada = false;
        await SoltarAsync(faixa);
    });

    /// <summary>Segue o programa quando ele muda de dispositivo e reabre o que caiu.</summary>
    public Task AtualizarFontesAsync() => EmOrdemAsync(async () =>
    {
        foreach (var faixa in _faixas.Where(f => f.Marcada))
        {
            var caiu = faixa.Fonte is null || faixa.CaidaEm is not null;
            var chave = fabrica.Chave(faixa.Origem, alvo);
            if (caiu || chave is not null && chave != faixa.Chave) await ConectarAsync(faixa);

            if (faixa.CaidaEm is { } desde && !faixa.Avisada && agora() - desde > fabrica.Tolerancia(faixa.Origem, alvo))
            {
                faixa.Avisada = true;
                Aviso?.Invoke($"{faixa.Nome}: sem captura. As outras faixas continuam gravando.");
            }
        }
        try
        {
            foreach (var faixa in _faixas) lock (faixa.Trava) faixa.Trilha.Descarregar();
            await Task.Run(() => { foreach (var faixa in _faixas) faixa.Trilha.SincronizarDisco(); });
        }
        catch (IOException e) { AvisarFalha(e); }
    });

    public void Pausar() => _relogio.Pausar(agora());
    public void Retomar() => _relogio.Retomar(agora());

    /// <param name="marcado">Instante real do fim; o que veio depois é descartado.</param>
    public Task EncerrarAsync(TimeSpan? marcado)
    {
        var fim = marcado ?? agora();
        return EmOrdemAsync(async () =>
        {
            _encerrada = true;
            await Task.WhenAll(_faixas.Select(SoltarAsync));
            var quadros = _relogio.QuadroEm(fim);
            foreach (var faixa in _faixas)
            {
                lock (faixa.Trava)
                {
                    // Com o disco cheio, a montagem iguala as durações depois.
                    try { faixa.Trilha.Finalizar(quadros); }
                    catch (IOException e) { AvisarFalha(e); }
                    finally { try { faixa.Trilha.Dispose(); } catch (IOException) { } }
                }
            }
        });
    }

    public async ValueTask DisposeAsync() => await EncerrarAsync(null);

    private Faixa CriarFaixa(OrigemAudio origem)
    {
        var nome = fabrica.Nome(origem, alvo);
        return new Faixa(origem, nome, new Trilha(sessao.NovaFaixa(nome)));
    }

    private async Task ConectarAsync(Faixa faixa)
    {
        var chave = fabrica.Chave(faixa.Origem, alvo);
        IFonteAudio? nova = null;
        IFonteAudio? anterior;
        bool anteriorViva;
        lock (faixa.Trava) (anterior, anteriorViva) = (faixa.Fonte, faixa.Fonte is not null && faixa.CaidaEm is null);
        try
        {
            nova = await fabrica.CriarAsync(faixa.Origem, alvo);
            var fonte = nova;
            var assumiu = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var caiu = false; // pode cair antes mesmo de assumir a faixa

            void Assumir()
            {
                lock (faixa.Trava)
                {
                    if (faixa.Fonte == fonte) return;
                    faixa.Fonte = fonte;
                    faixa.Chave = chave;
                    faixa.CaidaEm = caiu ? agora() : null;
                    faixa.Avisada = false;
                }
                assumiu.TrySetResult();
            }

            fonte.Bloco += (bloco, instante) =>
            {
                if (!assumiu.Task.IsCompleted) Assumir();
                Receber(faixa, fonte, bloco, instante);
            };
            fonte.Interrompida += _ =>
            {
                lock (faixa.Trava)
                {
                    caiu = true;
                    if (faixa.Fonte == fonte) faixa.CaidaEm ??= agora();
                }
            };
            fonte.Iniciar();
            // Um microfone leva até 1 s para entregar som; até lá, o anterior continua gravando.
            if (anteriorViva) await Task.WhenAny(assumiu.Task, Task.Delay(EsperaPrimeiroSom));
            if (!assumiu.Task.IsCompleted) Assumir();
        }
        catch (Exception)
        {
            // A fonte anterior, se ainda funcionar, continua valendo. Há nova tentativa na próxima atualização.
            if (nova is not null) await DescartarFonteAsync(nova);
            lock (faixa.Trava) if (faixa.Fonte is null) faixa.CaidaEm ??= agora();
            return;
        }
        if (anterior is not null) await DescartarFonteAsync(anterior);
    }

    private void Receber(Faixa faixa, IFonteAudio fonte, ReadOnlySpan<float> bloco, TimeSpan instante)
    {
        lock (faixa.Trava)
        {
            if (faixa.Fonte != fonte) return;
            faixa.Medir(bloco);
            if (_falhou != 0 || !_relogio.Gravando(instante)) return;
            try { faixa.Trilha.Escrever(bloco, _relogio.QuadroEm(instante)); }
            catch (IOException e) { AvisarFalha(e); }
        }
    }

    private void AvisarFalha(Exception e)
    {
        if (Interlocked.Exchange(ref _falhou, 1) == 0) Task.Run(() => Falha?.Invoke(e));
    }

    private static async Task SoltarAsync(Faixa faixa)
    {
        IFonteAudio? fonte;
        lock (faixa.Trava)
        {
            fonte = faixa.Fonte;
            faixa.Fonte = null;
            faixa.Chave = null;
            faixa.CaidaEm = null;
        }
        if (fonte is not null) await DescartarFonteAsync(fonte);
    }

    private static async Task DescartarFonteAsync(IFonteAudio fonte)
    {
        try { await fonte.DisposeAsync(); } catch (Exception) { /* o dispositivo pode já ter sumido */ }
    }

    private async Task EmOrdemAsync(Func<Task> acao)
    {
        await _ordem.WaitAsync();
        try { if (!_encerrada) await acao(); }
        finally { _ordem.Release(); }
    }
}
