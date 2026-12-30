namespace Gravador.Nucleo;

public enum EstadoGravador { Esperando, Gravando, Pausado, Encerrando }

/// <summary>O que o coordenador precisa saber do Windows.</summary>
public interface IAmbiente
{
    event Action? Mudou;
    IReadOnlySet<string> Programas { get; set; }
    IReadOnlyList<UsoDeAudio> Usos();
    IReadOnlyList<JanelaAberta> Janelas();
    bool JanelaExiste(JanelaAberta janela);
    TimeSpan Agora();
}

/// <summary>Junta regra, gravação, janela e montagem. Executa um comando por vez.</summary>
public sealed class Coordenador : IAsyncDisposable
{
    private readonly Configuracao _config;
    private readonly IAmbiente _ambiente;
    private readonly IFabricaFontes _fabrica;
    private readonly Func<SessaoEmDisco, Task<string>> _montar;
    private readonly string _raiz;
    private readonly Registro _registro;
    private readonly Func<bool> _modeloPronto;
    private readonly RegraReuniao _regra;
    private readonly SemaphoreSlim _ordem = new(1), _montagem = new(1);
    private readonly Lock _travaMontagens = new();
    private readonly HashSet<Task> _montagens = [];

    private volatile Gravacao? _gravacao;
    private volatile bool _pausado, _dormindo;
    private bool _encerrando, _janelaDoUsuario, _janelaDeduzida, _automatica, _fechado;
    private ProgramaAlvo? _sugerido;

    public Coordenador(Configuracao config, IAmbiente ambiente, IFabricaFontes fabrica, Func<SessaoEmDisco, Task<string>> montar, string raiz, Registro registro, Func<bool>? modeloPronto = null)
    {
        (_config, _ambiente, _fabrica, _montar, _raiz, _registro) = (config, ambiente, fabrica, montar, raiz, registro);
        _modeloPronto = modeloPronto ?? (() => true);
        _regra = new RegraReuniao([], default);
        Configurar();
    }

    /// <summary>Algo que a tela mostra mudou. Pode chegar em qualquer thread, como os demais eventos.</summary>
    public event Action? Mudou;
    public event Action? AbrirTela;
    public event Action<string>? Aviso;
    /// <summary>Uma gravação ficou pronta na pasta informada.</summary>
    public event Action<string>? Salva;

    public EstadoGravador Estado { get; private set; }
    public JanelaAberta? Janela { get; private set; }
    public ProgramaAlvo? Programa => _gravacao?.Alvo;
    public IReadOnlyList<Faixa> Faixas => _gravacao?.Faixas ?? [];
    public TimeSpan Decorrido => _gravacao?.Decorrido ?? TimeSpan.Zero;
    /// <summary>Se a gravação atual será transcrita; sem gravação, a escolha para a próxima manual.</summary>
    public bool Transcrever => _gravacao?.Sessao.Dados.Transcrever ?? _config.Transcrever;
    public int Montando { get { lock (_travaMontagens) return _montagens.Count; } }

    /// <summary>Relê o estado do Windows. Chamar a cada aviso e, durante a gravação, a cada segundo ou dois.</summary>
    public Task AtualizarAsync() => EmOrdemAsync(async () =>
    {
        var fechou = Janela is { } janela && !_ambiente.JanelaExiste(janela);
        // A janela deduzida pode não ser a da reunião; com outra do programa aberta, fechá-la não prova o fim.
        if (fechou && _janelaDeduzida && _gravacao?.Alvo is { } dono && _ambiente.Janelas().Any(j => j.ProgramaId == dono.Id)) fechou = false;
        var usos = _ambiente.Usos();
        if (_sugerido is { } s && !usos.Any(u => u.ProgramaId == s.Id && u.Microfone)) _sugerido = null;

        foreach (var comando in _regra.Atualizar(_ambiente.Agora(), usos, fechou))
        {
            switch (comando)
            {
                case Comando.Abrir(var id):
                    _registro.Escrever($"Microfone em uso por {id}: abrir.");
                    _sugerido = Alvo(id);
                    AbrirTela?.Invoke();
                    break;
                case Comando.Gravar(var id):
                    _registro.Escrever($"Microfone em uso por {id}: gravar.");
                    await IniciarAsync(Alvo(id), automatica: true);
                    AbrirTela?.Invoke();
                    break;
                case Comando.Encerrando:
                    _registro.Escrever("Fim da reunião percebido; aguardando confirmação.");
                    _encerrando = true;
                    break;
                case Comando.Continuar:
                    _registro.Escrever("A reunião continuou.");
                    _encerrando = false;
                    break;
                case Comando.Finalizar(var marcado):
                    await EncerrarAsync(marcado);
                    break;
            }
        }

        if (_gravacao is { } gravacao)
        {
            EscolherJanelaSozinho(gravacao);
            if (!_dormindo) await gravacao.AtualizarFontesAsync();
        }
        AtualizarEstado();
    });

    public Task GravarAsync() => EmOrdemAsync(async () =>
    {
        if (_gravacao is not null) return;
        _registro.Escrever("Gravação iniciada pelo usuário.");
        _regra.GravacaoManualIniciada();
        await IniciarAsync(_sugerido ?? (Janela is { } j ? Alvo(j.ProgramaId) : null), automatica: false);
        AtualizarEstado();
    });

    public Task PausarOuContinuarAsync() => EmOrdemAsync(() =>
    {
        if (_gravacao is not { } gravacao) return Task.CompletedTask;
        if (_pausado) gravacao.Retomar(); else gravacao.Pausar();
        _pausado = !_pausado;
        AtualizarEstado();
        return Task.CompletedTask;
    });

    public Task PararAsync() => EmOrdemAsync(async () =>
    {
        if (_gravacao is null) return;
        _registro.Escrever("Gravação parada pelo usuário.");
        _regra.GravacaoParada();
        await EncerrarAsync(null);
        AtualizarEstado();
    });

    public Task DescartarAsync() => EmOrdemAsync(async () =>
    {
        if (_gravacao is not { } gravacao) return;
        _regra.GravacaoParada();
        await gravacao.EncerrarAsync(null);
        LimparGravacao();
        AtualizarEstado();
        gravacao.Sessao.Excluir();
        _registro.Escrever("Gravação descartada pelo usuário.");
    });

    public Task EscolherJanelaAsync(JanelaAberta? janela) => EmOrdemAsync(() =>
    {
        _janelaDoUsuario = janela is not null;
        DefinirJanela(janela);
        AtualizarEstado();
        return Task.CompletedTask;
    });

    /// <summary>Marca ou desmarca um item de áudio agora e nas próximas gravações.</summary>
    public Task MarcarItemAsync(OrigemAudio item, bool marcado) => EmOrdemAsync(async () =>
    {
        if (!marcado) _config.Itens.Remove(item);
        else if (!_config.Itens.Contains(item)) _config.Itens.Add(item);
        SalvarConfiguracao();
        if (_gravacao is { } gravacao) await (marcado ? gravacao.MarcarAsync(item) : gravacao.DesmarcarAsync(item));
        AtualizarEstado();
    });

    /// <summary>Vale para a gravação atual inteira. Só vira a escolha lembrada fora das gravações automáticas.</summary>
    public Task MarcarTranscreverAsync(bool ligado) => EmOrdemAsync(() =>
    {
        if (_gravacao is null || !_automatica)
        {
            _config.Transcrever = ligado;
            SalvarConfiguracao();
        }
        if (_gravacao is { } gravacao)
        {
            gravacao.Sessao.Dados.Transcrever = ligado;
            gravacao.Sessao.Salvar();
        }
        if (ligado) AvisarSemModelo();
        AtualizarEstado();
        return Task.CompletedTask;
    });

    public Task AplicarConfiguracaoAsync() => EmOrdemAsync(() =>
    {
        Configurar();
        SalvarConfiguracao();
        return Task.CompletedTask;
    });

    public Task SuspenderAsync() => EmOrdemAsync(() =>
    {
        if (_gravacao is not { } gravacao || _dormindo) return Task.CompletedTask;
        _dormindo = true;
        if (!_pausado) gravacao.Pausar();
        _registro.Escrever("O PC vai suspender; gravação em pausa.");
        return Task.CompletedTask;
    });

    public Task AcordarAsync() => EmOrdemAsync(() =>
    {
        if (_gravacao is not { } gravacao || !_dormindo) return Task.CompletedTask;
        _dormindo = false;
        if (!_pausado) gravacao.Retomar();
        _registro.Escrever("O PC voltou; gravação continua.");
        return Task.CompletedTask;
    });

    /// <summary>Entrega gravações que uma queda ou falha deixou para trás. Chamar ao abrir.</summary>
    public Task RecuperarAsync() => EmOrdemAsync(() =>
    {
        foreach (var sessao in SessaoEmDisco.Pendentes(_raiz).Where(s => s.Pasta != _gravacao?.Sessao.Pasta))
        {
            _registro.Escrever("Recuperando gravação pendente.");
            Montar(sessao, recuperada: true);
        }
        return Task.CompletedTask;
    });

    public async Task AguardarMontagensAsync()
    {
        while (true)
        {
            Task[] tarefas;
            lock (_travaMontagens) tarefas = [.. _montagens];
            if (tarefas.Length == 0) return;
            await Task.WhenAll(tarefas);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await PararAsync();
        await EmOrdemAsync(() => { _fechado = true; return Task.CompletedTask; });
        await AguardarMontagensAsync();
    }

    private async Task IniciarAsync(ProgramaAlvo? alvo, bool automatica)
    {
        SessaoEmDisco sessao;
        try { sessao = SessaoEmDisco.Criar(_raiz, DateTimeOffset.Now, _config.PastaBase); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _registro.Escrever("Falha ao começar a gravação.", e);
            _regra.GravacaoParada();
            Aviso?.Invoke("Não foi possível começar a gravar. Verifique o espaço em disco.");
            return;
        }
        sessao.Dados.Programa = alvo?.Nome;
        sessao.Dados.Transcrever = automatica || _config.Transcrever;
        _automatica = automatica;
        var gravacao = new Gravacao(sessao, _fabrica, alvo, _ambiente.Agora);
        gravacao.Aviso += a => Aviso?.Invoke(a);
        gravacao.Falha += e =>
        {
            _registro.Escrever("Falha ao escrever em disco; gravação encerrada.", e);
            Aviso?.Invoke("Não foi possível continuar escrevendo no disco. A gravação foi encerrada e o que já existia será salvo.");
            _ = PararAsync();
        };
        (_pausado, _dormindo, _encerrando) = (false, false, false);
        _gravacao = gravacao;
        if (Janela is { } janela) DefinirJanela(janela);
        if (_config.Itens.Count == 0) Aviso?.Invoke("Nenhum áudio está marcado. Marque o microfone ou o som do programa para gravar.");
        if (sessao.Dados.Transcrever) AvisarSemModelo();
        try { await gravacao.IniciarAsync(_config.Itens); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _registro.Escrever("Falha ao criar as faixas da gravação.", e);
            _regra.GravacaoParada();
            Aviso?.Invoke("Não foi possível começar a gravar. Verifique o espaço em disco.");
            await EncerrarAsync(null);
        }
    }

    private async Task EncerrarAsync(TimeSpan? marcado)
    {
        if (_gravacao is not { } gravacao) return;
        await gravacao.EncerrarAsync(marcado);
        LimparGravacao();
        _registro.Escrever("Gravação encerrada; montando os arquivos.");
        Montar(gravacao.Sessao);
    }

    private void AvisarSemModelo()
    {
        if (!_modeloPronto()) Aviso?.Invoke("Sem um modelo do Whisper, a gravação não será transcrita. Baixe um em Configurações.");
    }

    private void LimparGravacao()
    {
        _gravacao = null;
        Janela = null;
        (_pausado, _dormindo, _encerrando, _janelaDoUsuario, _janelaDeduzida) = (false, false, false, false, false);
    }

    // Uma montagem por vez, sem segurar a próxima reunião.
    private void Montar(SessaoEmDisco sessao, bool recuperada = false)
    {
        var tarefa = Task.Run(async () =>
        {
            await _montagem.WaitAsync();
            try
            {
                var pasta = await _montar(sessao);
                _registro.Escrever("Gravação salva.");
                if (recuperada) Aviso?.Invoke("Uma gravação interrompida foi recuperada em " + pasta);
                Salva?.Invoke(pasta);
            }
            catch (GravacaoVaziaException) { _registro.Escrever("Gravação sem nenhum som; nada foi salvo."); }
            catch (Exception e)
            {
                _registro.Escrever("Falha ao salvar a gravação; ela continua guardada.", e);
                Aviso?.Invoke("Não foi possível salvar a gravação. Ela está guardada e será tentada de novo ao abrir o Gravador.\n" + sessao.Pasta);
            }
            finally { _montagem.Release(); }
        });
        lock (_travaMontagens) _montagens.Add(tarefa);
        _ = tarefa.ContinueWith(t =>
        {
            lock (_travaMontagens) _montagens.Remove(t);
            Mudou?.Invoke();
        }, TaskScheduler.Default);
    }

    private void EscolherJanelaSozinho(Gravacao gravacao)
    {
        if (_janelaDoUsuario) return;
        var janelas = _ambiente.Janelas().Where(j => NomePasta.LimparTitulo(j.Titulo).Length > 0).ToList();
        var cadastrada = janelas.Find(j => _config.TitulosAutomaticos.Exists(t => t.Trim().Length > 0 && j.Titulo.Contains(t.Trim(), StringComparison.CurrentCultureIgnoreCase)));
        if (cadastrada is not null)
        {
            if (cadastrada.Id != Janela?.Id) DefinirJanela(cadastrada);
            return;
        }
        if (Janela is not null || gravacao.Alvo is not { } alvo) return;
        if (janelas.Where(j => j.ProgramaId == alvo.Id).ToList() is not [var unica]) return;
        DefinirJanela(unica);
        _janelaDeduzida = true;
    }

    private void DefinirJanela(JanelaAberta? janela)
    {
        Janela = janela;
        _janelaDeduzida = false;
        if (_gravacao is not { } gravacao) return;
        gravacao.Sessao.Dados.Titulo = janela?.Titulo;
        gravacao.Sessao.Salvar();
    }

    private ProgramaAlvo Alvo(string id) =>
        new(id, _config.Programas.Find(p => p.Id == id)?.Nome ?? Path.GetFileNameWithoutExtension(id));

    private void Configurar()
    {
        _regra.Configurar([.. _config.Programas], TimeSpan.FromSeconds(_config.EsperaFimSegundos));
        _ambiente.Programas = _config.Programas.Select(p => p.Id).ToHashSet();
    }

    private void SalvarConfiguracao()
    {
        try { _config.Salvar(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _registro.Escrever("Falha ao salvar a configuração.", e);
            Aviso?.Invoke("Não foi possível salvar as configurações.");
        }
    }

    private void AtualizarEstado()
    {
        Estado = _gravacao is null ? EstadoGravador.Esperando
            : _encerrando ? EstadoGravador.Encerrando
            : _pausado ? EstadoGravador.Pausado : EstadoGravador.Gravando;
        Mudou?.Invoke();
    }

    private async Task EmOrdemAsync(Func<Task> acao)
    {
        await _ordem.WaitAsync();
        try { if (!_fechado) await acao(); }
        finally { _ordem.Release(); }
    }
}
