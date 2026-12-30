namespace Gravador.Nucleo.Tests;

public class TranscricaoTests
{
    private static Trecho T(double inicio, double fim) => new(TimeSpan.FromSeconds(inicio), TimeSpan.FromSeconds(fim));
    private static Fala F(double inicio, string origem, string texto) => new(TimeSpan.FromSeconds(inicio), origem, texto);

    [Fact]
    public void Junta_falas_proximas_ate_28_segundos() =>
        Assert.Equal([T(1, 28), T(28.5, 40)], Transcricao.Juntar([T(1, 10), T(10.5, 20), T(21, 28), T(28.5, 40)]));

    [Fact]
    public void Pausa_longa_separa() =>
        Assert.Equal([T(1, 3), T(4.5, 6)], Transcricao.Juntar([T(1, 3), T(4.5, 6)]));

    [Fact]
    public void Repeticao_inventada_vira_uma() =>
        Assert.Equal([F(1, "A", "Obrigado."), F(9, "A", "Tchau")], Transcricao.SemRepeticoes(
            [F(1, "A", "Obrigado."), F(2, "A", "obrigado"), F(3, "A", " Obrigado. "), F(4, "A", "Obrigado!"), F(9, "A", "Tchau")]));

    [Fact]
    public void Repeticao_curta_e_mantida()
    {
        Fala[] falas = [F(1, "A", "Sim"), F(2, "A", "Sim"), F(3, "A", "Sim"), F(4, "A", "Não")];
        Assert.Equal(falas, Transcricao.SemRepeticoes(falas));
    }

    [Fact]
    public void Junta_as_faixas_em_ordem() =>
        Assert.Equal($"[00:12:31] Microfone: Oi{Environment.NewLine}[00:12:35] Teams: Olá{Environment.NewLine}[25:00:00] Microfone: Fim{Environment.NewLine}",
            Transcricao.Montar([F(751.9, "Microfone", " Oi "), F(90000, "Microfone", "Fim"), F(752, "Microfone", " "), F(755, "Teams", "Olá")]));

    [Fact]
    public void Sem_fala_diz_isso() => Assert.Equal("Nenhuma fala foi encontrada." + Environment.NewLine, Transcricao.Montar([]));
}
