namespace Gravador.Nucleo;

public enum AcaoPrograma { SoAbrir, GravarETranscrever }

/// <summary>O que indica o fim. <see cref="MicrofoneESom"/> serve a programas que soltam o microfone no mudo.</summary>
public enum SinalDeFim { Microfone, MicrofoneESom }

/// <param name="Id">Executável em minúsculas, por exemplo <c>ms-teams.exe</c>.</param>
public sealed record ProgramaMonitorado(string Id, string Nome, AcaoPrograma Acao, SinalDeFim Sinal);

public readonly record struct UsoDeAudio(string ProgramaId, bool Microfone, bool Som);

public abstract record Comando
{
    public sealed record Abrir(string ProgramaId) : Comando;
    public sealed record Gravar(string ProgramaId) : Comando;
    public sealed record Encerrando(TimeSpan Marcado) : Comando;
    public sealed record Continuar : Comando;
    public sealed record Finalizar(TimeSpan Marcado) : Comando;
}

/// <summary>Decide quando abrir, gravar e encerrar. Olha o estado atual, não só as mudanças.</summary>
public sealed class RegraReuniao(IReadOnlyList<ProgramaMonitorado> programas, TimeSpan espera)
{
    private IReadOnlyList<ProgramaMonitorado> _programas = programas;
    private TimeSpan _espera = espera;

    // Programas cuja ação já foi executada no uso atual do microfone.
    private readonly HashSet<string> _atendidos = [];
    private bool _gravando;
    private ProgramaMonitorado? _dono; // nulo em gravação manual
    private ProgramaMonitorado? _parado; // o usuário parou a gravação dele com a reunião talvez ainda aberta
    private TimeSpan? _marcado;

    public IReadOnlyList<Comando> Atualizar(TimeSpan agora, IReadOnlyCollection<UsoDeAudio> usos, bool janelaFechada = false)
    {
        var comandos = new List<Comando>();
        // No mudo, a reunião parada pelo usuário continua aberta: sair do mudo não pode recomeçar a gravação.
        if (_parado is { } p && !UsaMicrofone(usos, p.Id) && !EmMudo(usos, p)) _parado = null;
        _atendidos.RemoveWhere(id => id != _dono?.Id && id != _parado?.Id && !UsaMicrofone(usos, id));

        if (_dono is not null) AvaliarFim(agora, usos, janelaFechada, comandos);
        if (_gravando) return comandos;

        foreach (var programa in _programas)
        {
            if (!UsaMicrofone(usos, programa.Id) || !_atendidos.Add(programa.Id)) continue;
            if (programa.Acao == AcaoPrograma.SoAbrir)
            {
                comandos.Add(new Comando.Abrir(programa.Id));
                continue;
            }
            _gravando = true;
            _dono = programa;
            comandos.Add(new Comando.Gravar(programa.Id));
            break;
        }
        return comandos;
    }

    /// <summary>Vale na hora, sem esquecer o que está em andamento.</summary>
    public void Configurar(IReadOnlyList<ProgramaMonitorado> programas, TimeSpan espera) => (_programas, _espera) = (programas, espera);

    public void GravacaoManualIniciada() => _gravando = true;

    /// <summary>O usuário parou ou descartou. O programa só dispara de novo após soltar o microfone.</summary>
    public void GravacaoParada()
    {
        if (_dono is not null) _parado = _dono;
        Encerrar();
    }

    private void Encerrar()
    {
        _gravando = false;
        _dono = null;
        _marcado = null;
    }

    private void AvaliarFim(TimeSpan agora, IReadOnlyCollection<UsoDeAudio> usos, bool janelaFechada, List<Comando> comandos)
    {
        var dono = _dono!;
        if (UsaMicrofone(usos, dono.Id))
        {
            if (_marcado is null) return;
            _marcado = null;
            comandos.Add(new Comando.Continuar());
            return;
        }

        if (_marcado is not { } marcado)
        {
            if (!janelaFechada && EmMudo(usos, dono)) return;
            _marcado = agora;
            comandos.Add(new Comando.Encerrando(agora));
        }
        else if (agora - marcado >= _espera)
        {
            comandos.Add(new Comando.Finalizar(marcado));
            _atendidos.Remove(dono.Id);
            Encerrar();
        }
    }

    private static bool EmMudo(IReadOnlyCollection<UsoDeAudio> usos, ProgramaMonitorado p) =>
        p.Sinal == SinalDeFim.MicrofoneESom && usos.Any(u => u.ProgramaId == p.Id && u.Som);

    private static bool UsaMicrofone(IReadOnlyCollection<UsoDeAudio> usos, string id) => usos.Any(u => u.ProgramaId == id && u.Microfone);
}
