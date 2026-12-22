namespace Gravador.Nucleo.Tests;

public class NomePastaTests
{
    private static readonly DateTimeOffset Inicio = new(2026, 12, 22, 14, 0, 30, TimeSpan.FromHours(-3));

    [Theory]
    [InlineData("Daily do time | Empresa | fulano@empresa.com | Microsoft Teams", "Daily do time")]
    [InlineData("Daily do time | Microsoft Teams", "Daily do time")]
    [InlineData("Microsoft Teams", "")]
    [InlineData("Projeto A | Projeto B", "Projeto A | Projeto B")]
    public void Remove_so_os_complementos_do_Teams(string titulo, string esperado) =>
        Assert.Equal(esperado, NomePasta.LimparTitulo(titulo));

    [Theory]
    [InlineData("Daily do time", "Teams", "2026-12-22 14-00 Daily do time")]
    [InlineData("Orçamento: 10/20?", null, "2026-12-22 14-00 Orçamento_ 10_20_")]
    [InlineData(null, "Teams", "2026-12-22 14-00 Teams")]
    [InlineData("  ", null, "2026-12-22 14-00 Gravação")]
    [InlineData("Reunião... ", null, "2026-12-22 14-00 Reunião")]
    [InlineData("a\tb\u0001c", null, "2026-12-22 14-00 a_b_c")]
    public void Cria_nome(string? titulo, string? programa, string esperado) =>
        Assert.Equal(esperado, NomePasta.Criar(Inicio, titulo, programa));

    [Fact]
    public void Limita_o_tamanho_sem_quebrar_emoji()
    {
        var nome = NomePasta.Criar(Inicio, new string('a', 79) + "😀 resto", null);
        Assert.Equal("2026-12-22 14-00 " + new string('a', 79), nome);
    }

    [Theory]
    [InlineData("Microfone (Realtek(R) Audio)", "microfone (realtek(r) audio)")]
    [InlineData("Teams", "teams")]
    [InlineData("CON", "_con")]
    [InlineData("a/b", "a_b")]
    public void Nome_de_arquivo(string nome, string esperado) => Assert.Equal(esperado, NomePasta.NomeArquivo(nome));
}
