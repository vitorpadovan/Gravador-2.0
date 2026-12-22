namespace Gravador.Nucleo.Tests;

public sealed class GravacaoTests : IAsyncDisposable
{
    private static readonly OrigemAudio Mic = new(TipoOrigem.MicrofoneDoPrograma), Som = new(TipoOrigem.SomDoPrograma);
    private readonly PastaTemporaria _pasta = new();
    private readonly FabricaSimulada _fabrica = new();
    private readonly SessaoEmDisco _sessao;
    private readonly Gravacao _gravacao;
    private readonly List<string> _avisos = [];
    private double _agora = 1000;

    public GravacaoTests()
    {
        _sessao = SessaoEmDisco.Criar(_pasta.Em("s"), DateTimeOffset.Now, _pasta.Em("base"));
        _gravacao = new Gravacao(_sessao, _fabrica, new ProgramaAlvo("ms-teams.exe", "Teams"), () => TimeSpan.FromSeconds(_agora));
        _gravacao.Aviso += _avisos.Add;
    }

    public async ValueTask DisposeAsync()
    {
        await _gravacao.DisposeAsync();
        _pasta.Dispose();
    }

    /// <summary>Valor no canal esquerdo da faixa em cada segundo pedido.</summary>
    private float[] Valores(int faixa, params double[] segundos)
    {
        var b = File.ReadAllBytes(Path.Combine(_sessao.Pasta, _sessao.Dados.Faixas[faixa].Arquivo));
        return [.. segundos.Select(s => { var i = (int)(s * 48000) * 6; return MathF.Round((b[i] | b[i + 1] << 8 | b[i + 2] << 16) << 8 >> 8, 0) / 8388608f; }).Select(v => MathF.Round(v, 2))];
    }

    private double Duracao(int faixa) => new FileInfo(Path.Combine(_sessao.Pasta, _sessao.Dados.Faixas[faixa].Arquivo)).Length / 6 / 48000.0;

    [Fact]
    public async Task Troca_de_dispositivo_continua_na_mesma_faixa()
    {
        _fabrica.Chaves[Mic] = "notebook";
        await _gravacao.IniciarAsync([Mic]);
        var antigo = _fabrica.Ultima("notebook");
        antigo.Som(1000, 1, 0.1f);

        _fabrica.Chaves[Mic] = "headset";
        await _gravacao.AtualizarFontesAsync();
        Assert.True(antigo.Descartada);
        antigo.Som(1001, 1, 0.9f); // bloco tardio da fonte antiga
        _fabrica.Ultima("headset").Som(1001, 1, 0.2f);
        _agora = 1002;
        await _gravacao.EncerrarAsync(null);

        Assert.Single(_sessao.Dados.Faixas);
        Assert.Equal([0.1f, 0.2f], Valores(0, 0.5, 1.5));
    }

    [Fact]
    public async Task Dispositivo_antigo_grava_ate_o_novo_entregar_som()
    {
        _fabrica.Chaves[Mic] = "notebook";
        await _gravacao.IniciarAsync([Mic]);
        _fabrica.Chaves[Mic] = "headset";
        var troca = _gravacao.AtualizarFontesAsync();
        _fabrica.Ultima("notebook").Som(1000, 1, 0.1f); // o headset ainda está abrindo
        _fabrica.Ultima("headset").Som(1001, 1, 0.2f);
        await troca;
        Assert.True(_fabrica.Ultima("notebook").Descartada);
        _agora = 1002;
        await _gravacao.EncerrarAsync(null);
        Assert.Equal([0.1f, 0.2f], Valores(0, 0.5, 1.5));
    }

    [Fact]
    public async Task Chave_desconhecida_nao_provoca_troca()
    {
        await _gravacao.IniciarAsync([Mic]);
        _fabrica.Chaves[Mic] = null; // Teams no mudo: microfone fechado
        await _gravacao.AtualizarFontesAsync();
        Assert.Single(_fabrica.Criadas);
        Assert.False(_fabrica.Criadas.Single().Descartada);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Fonte_nova_que_falha_mantem_a_anterior(bool falhaAoIniciar)
    {
        _fabrica.Chaves[Mic] = "notebook";
        (falhaAoIniciar ? _fabrica.FalhamAoIniciar : _fabrica.Indisponiveis).Add("headset");
        await _gravacao.IniciarAsync([Mic]);
        _fabrica.Chaves[Mic] = "headset";
        await _gravacao.AtualizarFontesAsync();
        _fabrica.Ultima("notebook").Som(1000, 1, 0.1f);
        _agora = 1001;
        await _gravacao.EncerrarAsync(null);
        Assert.Equal([0.1f], Valores(0, 0.5));
    }

    [Fact]
    public async Task Dispositivo_que_volta_retoma_a_mesma_faixa_sem_parar_os_demais()
    {
        await _gravacao.IniciarAsync([Mic, Som]);
        var mic = _fabrica.Ultima("MicrofoneDoPrograma");
        var som = _fabrica.Ultima("SomDoPrograma");
        mic.Som(1000, 1, 0.1f);
        som.Som(1000, 4, 0.3f);
        _fabrica.Indisponiveis.Add("MicrofoneDoPrograma");
        mic.Cair();
        await _gravacao.AtualizarFontesAsync();
        _fabrica.Indisponiveis.Clear();
        _agora = 1003;
        await _gravacao.AtualizarFontesAsync();
        _fabrica.Ultima("MicrofoneDoPrograma").Som(1003, 1, 0.2f);
        _agora = 1004;
        await _gravacao.EncerrarAsync(null);

        Assert.Equal(2, _sessao.Dados.Faixas.Count);
        Assert.Equal([0.1f, 0f, 0.2f], Valores(0, 0.5, 2, 3.5));
        Assert.Equal([0.3f, 0.3f], Valores(1, 0.5, 3.5));
    }

    [Fact]
    public async Task So_avisa_apos_a_tolerancia()
    {
        await _gravacao.IniciarAsync([Mic]);
        _fabrica.Indisponiveis.Add("MicrofoneDoPrograma");
        _fabrica.Criadas.Single().Cair();
        _agora = 1002;
        await _gravacao.AtualizarFontesAsync();
        Assert.Empty(_avisos);
        _agora = 1004;
        await _gravacao.AtualizarFontesAsync();
        await _gravacao.AtualizarFontesAsync();
        Assert.Contains("Microfone", Assert.Single(_avisos));
    }

    [Fact]
    public async Task Faixa_adicionada_no_meio_tem_silencio_antes_e_a_removida_silencio_depois()
    {
        await _gravacao.IniciarAsync([Mic]);
        _fabrica.Ultima("MicrofoneDoPrograma").Som(1000, 2, 0.1f);
        _agora = 1002;
        await _gravacao.MarcarAsync(Som);
        await _gravacao.DesmarcarAsync(Mic);
        _fabrica.Ultima("SomDoPrograma").Som(1002, 2, 0.3f);
        _agora = 1004;
        await _gravacao.EncerrarAsync(null);
        Assert.Equal([0.1f, 0f], Valores(0, 1, 3));
        Assert.Equal([0f, 0.3f], Valores(1, 1, 3));
        Assert.Equal(4, Duracao(0));
        Assert.Equal(4, Duracao(1));
    }

    [Fact]
    public async Task Marcar_de_novo_usa_a_mesma_faixa()
    {
        await _gravacao.IniciarAsync([Mic]);
        await _gravacao.DesmarcarAsync(Mic);
        Assert.False(Assert.Single(_gravacao.Faixas).Marcada);
        await _gravacao.MarcarAsync(Mic);
        Assert.True(Assert.Single(_gravacao.Faixas).Marcada);
    }

    [Fact]
    public async Task Pausa_nao_entra_nos_arquivos()
    {
        await _gravacao.IniciarAsync([Mic]);
        var f = _fabrica.Criadas.Single();
        f.Som(1000, 1, 0.1f);
        _agora = 1001;
        _gravacao.Pausar();
        f.Som(1001, 9, 0.9f);
        _agora = 1010;
        _gravacao.Retomar();
        f.Som(1010, 1, 0.2f);
        _agora = 1011;
        Assert.Equal(TimeSpan.FromSeconds(2), _gravacao.Decorrido);
        await _gravacao.EncerrarAsync(null);
        Assert.Equal(2, Duracao(0));
        Assert.Equal([0.1f, 0.2f], Valores(0, 0.5, 1.5));
    }

    [Fact]
    public async Task Encerrar_corta_no_instante_marcado()
    {
        await _gravacao.IniciarAsync([Mic, Som]);
        _fabrica.Ultima("MicrofoneDoPrograma").Som(1000, 25, 0.1f);
        _agora = 1025;
        await _gravacao.EncerrarAsync(TimeSpan.FromSeconds(1010));
        Assert.Equal(10, Duracao(0));
        Assert.Equal(10, Duracao(1));
        Assert.All(_fabrica.Criadas, f => Assert.True(f.Descartada));
    }

    [Fact]
    public async Task Falha_de_uma_fonte_no_inicio_grava_as_outras_e_tenta_de_novo()
    {
        _fabrica.Indisponiveis.Add("MicrofoneDoPrograma");
        await _gravacao.IniciarAsync([Mic, Som]);
        _fabrica.Ultima("SomDoPrograma").Som(1000, 1, 0.3f);
        _fabrica.Indisponiveis.Clear();
        await _gravacao.AtualizarFontesAsync();
        Assert.True(_fabrica.Ultima("MicrofoneDoPrograma").Iniciada);
        _agora = 1001;
        await _gravacao.EncerrarAsync(null);
        Assert.Equal([0.3f], Valores(1, 0.5));
    }

    [Fact]
    public async Task Fonte_que_cai_ao_iniciar_e_reaberta()
    {
        _fabrica.CaemAoIniciar.Add("MicrofoneDoPrograma");
        await _gravacao.IniciarAsync([Mic]);
        _fabrica.CaemAoIniciar.Clear();
        await _gravacao.AtualizarFontesAsync();
        Assert.Equal(2, _fabrica.Criadas.Count);
    }

    [Fact]
    public async Task Pico_reflete_o_som_desde_a_ultima_leitura()
    {
        await _gravacao.IniciarAsync([Mic]);
        _fabrica.Criadas.Single().Som(1000, 0.01, -0.4f);
        var faixa = Assert.Single(_gravacao.Faixas);
        Assert.Equal(0.4f, faixa.LerPico());
        Assert.Equal(0f, faixa.LerPico());
    }
}
