namespace Gravador.Windows.Tests;

public class ArvoreProcessosTests
{
    private static readonly HashSet<string> Programas = ["ms-teams.exe", "zoom.exe"];

    private static ArvoreProcessos Arvore(params (uint Pid, uint Pai, string Exe, long Inicio)[] p) =>
        new(p.ToDictionary(x => x.Pid, x => new Processo(x.Pid, x.Pai, x.Exe)), pid => p.First(x => x.Pid == pid).Inicio);

    [Fact]
    public void Resolve_processo_filho_para_o_programa_da_lista()
    {
        var a = Arvore((1, 0, "explorer.exe", 1), (10, 1, "MS-Teams.exe", 2), (20, 10, "msedgewebview2.exe", 3), (30, 20, "msedgewebview2.exe", 4));
        Assert.Equal("ms-teams.exe", a.Resolver(30, Programas));
        Assert.Equal("ms-teams.exe", a.Resolver(10, Programas));
        Assert.Null(a.Resolver(1, Programas));
        Assert.Null(a.Resolver(999, Programas));
    }

    [Fact]
    public void Raiz_e_o_processo_mais_alto_do_programa()
    {
        var a = Arvore((1, 0, "explorer.exe", 1), (10, 1, "ms-teams.exe", 2), (11, 10, "ms-teams.exe", 3), (20, 11, "msedgewebview2.exe", 4));
        Assert.Equal(10u, a.Raiz(20, "ms-teams.exe"));
        Assert.Null(a.Raiz(20, "zoom.exe"));
    }

    [Fact]
    public void Nao_entra_em_ciclo_de_processos()
    {
        var a = Arvore((5, 6, "a.exe", 1), (6, 5, "b.exe", 1));
        Assert.Null(a.Resolver(5, Programas));
        Assert.Null(a.Raiz(5, "zoom.exe"));
    }

    [Fact]
    public void Pai_mais_novo_que_o_filho_nao_e_pai()
    {
        // O Windows reutiliza números: o pai original saiu e o Zoom recebeu o mesmo número.
        var a = Arvore((10, 0, "zoom.exe", 100), (20, 10, "jogo.exe", 50));
        Assert.Null(a.Resolver(20, Programas));
    }

    [Fact]
    public void Fotografia_do_sistema_inclui_este_processo()
    {
        var exe = Path.GetFileName(Environment.ProcessPath!).ToLowerInvariant();
        Assert.Equal(exe, ArvoreProcessos.DoSistema().Resolver((uint)Environment.ProcessId, new HashSet<string> { exe }));
    }
}
