using Gravador.Nucleo;

namespace Gravador.Windows;

public sealed class AmbienteWindows : IAmbiente
{
    private readonly VigiaAudio _vigia;

    public AmbienteWindows(VigiaAudio vigia)
    {
        _vigia = vigia;
        _vigia.Mudou += () => Mudou?.Invoke();
    }

    public event Action? Mudou;
    public IReadOnlySet<string> Programas { get => _vigia.Programas; set => _vigia.Programas = value; }

    public IReadOnlyList<UsoDeAudio> Usos() =>
        [.. _vigia.Sessoes.Where(s => s.Ativa && s.ProgramaId is not null).GroupBy(s => s.ProgramaId!)
            .Select(g => new UsoDeAudio(g.Key, g.Any(s => s.Fluxo == Fluxo.Microfone), g.Any(s => s.Fluxo == Fluxo.Som)))];

    public IReadOnlyList<JanelaAberta> Janelas() => Windows.Janelas.Listar(_vigia.Programas);
    public bool JanelaExiste(JanelaAberta janela) => Windows.Janelas.Existe(janela);
    public TimeSpan Agora() => RelogioWindows.Agora();
}
