namespace Gravador.Nucleo.Tests;

public abstract class MontadorBase : IDisposable
{
    protected static readonly DateTimeOffset Inicio = new(2026, 12, 22, 14, 0, 0, TimeSpan.FromHours(-3));
    protected readonly PastaTemporaria _pasta = new();
    protected readonly Montador _montador = new(Ffmpeg.Caminho);
    protected string Raiz => _pasta.Em("sessoes");
    protected string Base => _pasta.Em("base");
    public void Dispose()
    {
        _pasta.Dispose();
        GC.SuppressFinalize(this);
    }

    protected SessaoEmDisco Sessao(string? titulo, params (string Nome, float Valor, int Quadros)[] faixas)
    {
        var s = SessaoEmDisco.Criar(Raiz, Inicio, Base);
        s.Dados.Titulo = titulo;
        foreach (var (nome, valor, quadros) in faixas)
        {
            using var t = new Trilha(s.NovaFaixa(nome));
            var b = new float[quadros * 2];
            Array.Fill(b, valor);
            t.Escrever(b, 0);
        }
        s.Salvar();
        return s;
    }
}

// Classes separadas para o xunit rodar em paralelo: cada teste executa o FFmpeg.
public sealed class MontadorTracksTests : MontadorBase
{
    [Fact]
    public async Task Gera_mkv_com_mistura_e_uma_track_por_faixa()
    {
        var destino = await _montador.MontarAsync(Sessao("Daily", ("Microfone", 0.1f, 48000), ("Som do Teams", 0.3f, 48000)));

        Assert.Equal(Path.Combine(Base, "2026-12-22 14-00 Daily"), destino);
        Assert.Equal(["gravacao.mkv", "microfone.flac", "som do teams.flac"], Directory.GetFiles(destino).Select(Path.GetFileName).Order());
        var mkv = Path.Combine(destino, "gravacao.mkv");
        Assert.Equal(["Mistura", "Microfone", "Som do Teams"], Ffmpeg.TitulosDasTracks(mkv));
        Assert.Equal(0.4f, Ffmpeg.Decodificar(mkv, 0)[24000], 0.01f);
        Assert.Equal(0.1f, Ffmpeg.Decodificar(mkv, 1)[24000], 0.001f);
        Assert.Equal(0.3f, Ffmpeg.Decodificar(mkv, 2)[24000], 0.001f);
        Assert.Equal(0.3f, Ffmpeg.Decodificar(Path.Combine(destino, "som do teams.flac"))[24000], 0.001f);
    }
}

public sealed class MontadorDuracaoTests : MontadorBase
{
    [Fact]
    public async Task Todos_os_arquivos_tem_a_mesma_duracao()
    {
        var destino = await _montador.MontarAsync(Sessao("Daily", ("Microfone", 0.1f, 50000), ("Teams", 0.1f, 50000)));
        var mkv = Path.Combine(destino, "gravacao.mkv");
        int[] quadros =
        [
            Ffmpeg.Decodificar(mkv, 0).Length, Ffmpeg.Decodificar(mkv, 1).Length, Ffmpeg.Decodificar(mkv, 2).Length,
            Ffmpeg.Decodificar(Path.Combine(destino, "microfone.flac")).Length, Ffmpeg.Decodificar(Path.Combine(destino, "teams.flac")).Length,
        ];
        Assert.All(quadros, q => Assert.Equal(50000, q));
    }

    [Fact]
    public async Task Uma_faixa_so_tambem_funciona()
    {
        var destino = await _montador.MontarAsync(Sessao(null, ("Microfone", 0.2f, 4800)));
        Assert.Equal(["Mistura", "Microfone"], Ffmpeg.TitulosDasTracks(Path.Combine(destino, "gravacao.mkv")));
    }
}

public sealed class MontadorNomesTests : MontadorBase
{
    [Fact]
    public async Task Faixas_com_mesmo_nome_nao_se_sobrescrevem()
    {
        var destino = await _montador.MontarAsync(Sessao("Daily", ("Headset", 0.1f, 4800), ("headset", 0.3f, 4800)));
        Assert.Equal(0.1f, Ffmpeg.Decodificar(Path.Combine(destino, "headset.flac"))[2400], 0.001f);
        Assert.Equal(0.3f, Ffmpeg.Decodificar(Path.Combine(destino, "headset (2).flac"))[2400], 0.001f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pede_transcricao_so_quando_ligada(bool ligada)
    {
        var pedidos = new List<(string Pasta, IReadOnlyList<FaixaPronta> Faixas)>();
        var sessao = Sessao("Daily", ("Teams", 0.1f, 4800), ("teams", 0.1f, 4800));
        sessao.Dados.Transcrever = ligada;
        var destino = await new Montador(Ffmpeg.Caminho, (pasta, faixas) =>
        {
            Assert.True(Directory.Exists(sessao.Pasta)); // uma queda aqui não pode perder o pedido
            pedidos.Add((pasta, faixas));
        }).MontarAsync(sessao);
        if (!ligada) { Assert.Empty(pedidos); return; }
        var (pasta, faixas) = Assert.Single(pedidos);
        Assert.Equal(destino, pasta);
        Assert.Equal([new("Teams", "teams.flac"), new("teams", "teams (2).flac")], faixas);
    }

    [Fact]
    public async Task Recupera_sessao_interrompida_com_trilhas_desiguais()
    {
        Sessao("Daily", ("Microfone", 0.1f, 48000), ("Teams", 0.1f, 9600), ("Mudo", 0f, 0));
        // Queda no meio da escrita de um quadro.
        var pendente = Assert.Single(SessaoEmDisco.Pendentes(Raiz));
        await File.AppendAllBytesAsync(Path.Combine(pendente.Pasta, pendente.Dados.Faixas[0].Arquivo), [1, 2, 3], TestContext.Current.CancellationToken);

        var destino = await _montador.MontarAsync(pendente);
        foreach (var nome in new[] { "microfone", "teams", "mudo" })
            Assert.Equal(48000, Ffmpeg.Decodificar(Path.Combine(destino, nome + ".flac")).Length);
    }
}

public sealed class MontadorFalhaTests : MontadorBase
{
    [Fact]
    public async Task Falha_ao_salvar_mantem_a_sessao_pendente_e_a_nova_tentativa_funciona()
    {
        var sessao = Sessao("Daily", ("Microfone", 0.1f, 48000));
        await File.WriteAllTextAsync(Base, "ocupado", TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<IOException>(() => _montador.MontarAsync(sessao));

        File.Delete(Base);
        var destino = await _montador.MontarAsync(Assert.Single(SessaoEmDisco.Pendentes(Raiz)));
        Assert.Equal(48000, Ffmpeg.Decodificar(Path.Combine(destino, "microfone.flac")).Length);
    }

    [Fact]
    public async Task Sucesso_nao_deixa_temporarios()
    {
        await _montador.MontarAsync(Sessao("Daily", ("Microfone", 0.1f, 4800)));
        Assert.Empty(Directory.GetFileSystemEntries(Raiz));
        Assert.Single(Directory.GetFileSystemEntries(Base));
        Assert.Empty(SessaoEmDisco.Pendentes(Raiz));
    }

    [Fact]
    public void Sessao_ilegivel_e_ignorada_e_preservada()
    {
        Directory.CreateDirectory(Path.Combine(Raiz, "estranha"));
        File.WriteAllText(Path.Combine(Raiz, "estranha", "sessao.json"), "{");
        Assert.Empty(SessaoEmDisco.Pendentes(Raiz));
        Assert.True(File.Exists(Path.Combine(Raiz, "estranha", "sessao.json")));
    }

    [Fact]
    public async Task Sessao_sem_nenhum_som_e_excluida_sem_criar_pasta()
    {
        var erro = await Assert.ThrowsAsync<GravacaoVaziaException>(() => _montador.MontarAsync(Sessao("Daily", ("Microfone", 0f, 0))));
        Assert.NotNull(erro);
        Assert.Empty(SessaoEmDisco.Pendentes(Raiz));
        Assert.False(Directory.Exists(Base));
    }
}
