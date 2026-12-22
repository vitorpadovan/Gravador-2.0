namespace Gravador.Nucleo.Tests;

public class PublicacaoTests
{
    private static string CriarOrigem(PastaTemporaria p, string conteudo)
    {
        var origem = Directory.CreateDirectory(p.Em("origem-" + conteudo)).FullName;
        File.WriteAllText(Path.Combine(origem, "a.txt"), conteudo);
        return origem;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Publica_sem_sobrescrever(bool copiar)
    {
        using var p = new PastaTemporaria();
        var primeira = Publicacao.Publicar(CriarOrigem(p, "1"), p.Em("base"), "Daily", copiar);
        var segunda = Publicacao.Publicar(CriarOrigem(p, "2"), p.Em("base"), "Daily", copiar);
        Assert.Equal(p.Em("base", "Daily"), primeira);
        Assert.Equal(p.Em("base", "Daily (2)"), segunda);
        Assert.Equal("1", File.ReadAllText(Path.Combine(primeira, "a.txt")));
        Assert.Equal("2", File.ReadAllText(Path.Combine(segunda, "a.txt")));
        Assert.Equal(2, Directory.GetFileSystemEntries(p.Em("base")).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Falha_preserva_a_origem(bool copiar)
    {
        using var p = new PastaTemporaria();
        var origem = CriarOrigem(p, "1");
        File.WriteAllText(p.Em("base"), "um arquivo ocupa o lugar da pasta base");
        Assert.ThrowsAny<IOException>(() => Publicacao.Publicar(origem, p.Em("base"), "Daily", copiar));
        Assert.Equal("1", File.ReadAllText(Path.Combine(origem, "a.txt")));
    }

    [Fact]
    public void Copia_interrompida_nao_deixa_pasta_pela_metade()
    {
        using var p = new PastaTemporaria();
        var origem = CriarOrigem(p, "1");
        using (File.Open(Path.Combine(origem, "a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => Publicacao.Publicar(origem, p.Em("base"), "Daily", copiar: true));
        Assert.Empty(Directory.GetFileSystemEntries(p.Em("base")));
        Assert.True(File.Exists(Path.Combine(origem, "a.txt")));
    }
}
