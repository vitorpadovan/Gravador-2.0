namespace Gravador.Nucleo.Tests;

public sealed class AmbienteSimulado : IAmbiente
{
    public double Segundo { get; set; } = 1000;
    public List<UsoDeAudio> UsosAtuais { get; } = [];
    public List<JanelaAberta> JanelasAtuais { get; } = [];
    public IReadOnlySet<string> Programas { get; set; } = new HashSet<string>();
    public event Action? Mudou;
    public IReadOnlyList<UsoDeAudio> Usos() => [.. UsosAtuais];
    public IReadOnlyList<JanelaAberta> Janelas() => [.. JanelasAtuais];
    public bool JanelaExiste(JanelaAberta janela) => JanelasAtuais.Any(j => j.Id == janela.Id);
    public TimeSpan Agora() => TimeSpan.FromSeconds(Segundo);
    public void Avisar() => Mudou?.Invoke();
}

public sealed class CoordenadorTests : IAsyncDisposable
{
    private const string Teams = "ms-teams.exe", Zoom = "zoom.exe";
    private static readonly UsoDeAudio TeamsFalando = new(Teams, true, true);
    private static readonly JanelaAberta Daily = new(1, 10, Teams, "Daily | Empresa | eu@x.com | Microsoft Teams");
    private static readonly JanelaAberta Chat = new(2, 10, Teams, "Chat | Empresa | eu@x.com | Microsoft Teams");

    private readonly PastaTemporaria _pasta = new();
    private readonly AmbienteSimulado _ambiente = new();
    private readonly FabricaSimulada _fabrica = new();
    private readonly Configuracao _config;
    private readonly List<string> _salvas = [], _avisos = [];
    private Func<SessaoEmDisco, Task<string>> _montar;
    private Coordenador? _coordenador;
    private bool _temModelo = true;

    public CoordenadorTests()
    {
        _config = new Configuracao { PastaBase = _pasta.Em("base") };
        _config.Programas.Add(new(Zoom, "Zoom", AcaoPrograma.GravarETranscrever, SinalDeFim.Microfone));
        _montar = new Montador(Ffmpeg.Caminho).MontarAsync;
    }

    private Coordenador C => _coordenador ??= Criar();
    private Coordenador Criar()
    {
        var c = new Coordenador(_config, _ambiente, _fabrica, s => _montar(s), _pasta.Em("sessoes"), new Registro(_pasta.Em("registro.log")), () => _temModelo);
        c.Salva += p => { lock (_salvas) _salvas.Add(p); };
        c.Aviso += a => { lock (_avisos) _avisos.Add(a); };
        return c;
    }

    public async ValueTask DisposeAsync()
    {
        if (_coordenador is not null) await _coordenador.DisposeAsync();
        _pasta.Dispose();
    }

    private async Task Em(double segundo, params UsoDeAudio[] usos)
    {
        _ambiente.Segundo = segundo;
        _ambiente.UsosAtuais.Clear();
        _ambiente.UsosAtuais.AddRange(usos);
        await C.AtualizarAsync();
    }

    private void Som(double segundo, double duracao)
    {
        foreach (var f in _fabrica.Criadas.Where(f => !f.Descartada)) f.Som(segundo, duracao, 0.1f);
    }

    [Fact]
    public async Task Gravar_e_transcrever_comeca_ligado_sem_mudar_a_escolha()
    {
        var pedidos = new List<bool>();
        _montar = s => { pedidos.Add(s.Dados.Transcrever); s.Excluir(); return Task.FromResult(_pasta.Em("pronta")); };
        Assert.False(C.Transcrever);
        await Em(1000, TeamsFalando);
        Assert.True(C.Transcrever);
        await C.PararAsync();
        Assert.False(C.Transcrever);

        await Em(1010);
        await Em(1020, TeamsFalando);
        await C.MarcarTranscreverAsync(false);
        Assert.False(C.Transcrever);
        await C.PararAsync();
        await C.AguardarMontagensAsync();
        Assert.Equal([true, false], pedidos);
        Assert.False(_config.Transcrever);
        Assert.Empty(_avisos);
    }

    [Fact]
    public async Task Gravacao_manual_segue_e_lembra_a_escolha()
    {
        var pedidos = new List<bool>();
        _montar = s => { pedidos.Add(s.Dados.Transcrever); s.Excluir(); return Task.FromResult(_pasta.Em("pronta")); };
        await C.MarcarTranscreverAsync(true);
        Assert.True(_config.Transcrever);
        await C.GravarAsync();
        Assert.True(C.Transcrever);
        await C.PararAsync();
        await C.GravarAsync();
        await C.MarcarTranscreverAsync(false);
        await C.PararAsync();
        await C.AguardarMontagensAsync();
        Assert.Equal([true, false], pedidos);
        Assert.False(_config.Transcrever);
    }

    [Fact]
    public async Task Sem_modelo_grava_e_avisa()
    {
        _temModelo = false;
        await Em(1000, TeamsFalando);
        Assert.Equal(EstadoGravador.Gravando, C.Estado);
        Assert.Contains("modelo", Assert.Single(_avisos));
    }

    [Fact]
    public async Task Reuniao_completa_gera_uma_pasta()
    {
        _ambiente.JanelasAtuais.Add(Daily);
        var abriu = 0;
        C.AbrirTela += () => abriu++;
        await Em(1000, TeamsFalando);
        Assert.Equal(EstadoGravador.Gravando, C.Estado);
        Assert.Equal(1, abriu);
        Som(1000, 20);
        await Em(1005);
        Assert.Equal(EstadoGravador.Encerrando, C.Estado);
        await Em(1020);
        Assert.Equal(EstadoGravador.Esperando, C.Estado);
        await C.AguardarMontagensAsync();

        var pasta = Assert.Single(_salvas);
        Assert.EndsWith(" Daily", pasta);
        Assert.Equal(["gravacao.mkv", "microfone.flac", "teams.flac"], Directory.GetFiles(pasta).Select(Path.GetFileName).Order());
        Assert.Equal(5 * 48000, Ffmpeg.Decodificar(Path.Combine(pasta, "teams.flac")).Length);
        Assert.Empty(Directory.GetFileSystemEntries(_pasta.Em("sessoes")));
    }

    [Fact]
    public async Task Segunda_reuniao_comeca_durante_a_montagem_da_primeira()
    {
        var liberar = new TaskCompletionSource();
        var montadas = 0;
        _montar = async s => { await liberar.Task; Interlocked.Increment(ref montadas); s.Excluir(); return "x"; };
        await Em(1000, TeamsFalando);
        await C.PararAsync();
        await Em(1001, TeamsFalando, new UsoDeAudio(Zoom, true, true));
        Assert.Equal(EstadoGravador.Gravando, C.Estado);
        Assert.Equal("Zoom", C.Programa?.Nome);
        Assert.Equal(1, C.Montando);
        await C.PararAsync();
        liberar.SetResult();
        await C.AguardarMontagensAsync();
        Assert.Equal(2, montadas);
    }

    [Fact]
    public async Task Descartar_nao_deixa_nada()
    {
        await Em(1000, TeamsFalando);
        Som(1000, 1);
        await C.DescartarAsync();
        await C.AguardarMontagensAsync();
        Assert.Empty(_salvas);
        Assert.Empty(Directory.GetFileSystemEntries(_pasta.Em("sessoes")));
        await Em(1002, TeamsFalando);
        Assert.Equal(EstadoGravador.Esperando, C.Estado);
    }

    [Fact]
    public async Task Duas_janelas_do_programa_deixam_a_escolha_para_o_usuario()
    {
        _ambiente.JanelasAtuais.AddRange([Daily, Chat]);
        await Em(1000, TeamsFalando);
        Assert.Null(C.Janela);
        await C.EscolherJanelaAsync(Chat);
        await C.EscolherJanelaAsync(Daily);
        Som(1000, 1);
        _ambiente.Segundo = 1001;
        await C.PararAsync();
        await C.AguardarMontagensAsync();
        Assert.EndsWith(" Daily", Assert.Single(_salvas));
        Assert.Null(C.Janela);
    }

    [Fact]
    public async Task Titulo_cadastrado_escolhe_a_janela_mas_nao_troca_a_do_usuario()
    {
        _config.TitulosAutomaticos.Add("daily");
        _ambiente.JanelasAtuais.AddRange([Chat, Daily]);
        await Em(1000, TeamsFalando);
        Assert.Equal(Daily, C.Janela);
        await C.EscolherJanelaAsync(Chat);
        await Em(1010, TeamsFalando);
        Assert.Equal(Chat, C.Janela);
    }

    [Fact]
    public async Task Janela_deduzida_que_fecha_com_outra_aberta_nao_encerra()
    {
        _ambiente.JanelasAtuais.Add(Chat);
        await Em(1000, TeamsFalando);
        Assert.Equal(Chat, C.Janela);
        _ambiente.JanelasAtuais.Clear();
        _ambiente.JanelasAtuais.Add(Daily);
        await Em(1010, new UsoDeAudio(Teams, false, true));
        Assert.Equal(EstadoGravador.Gravando, C.Estado);
    }

    [Fact]
    public async Task Avisa_quando_nenhum_audio_esta_marcado()
    {
        _config.Itens.Clear();
        await Em(1000, TeamsFalando);
        Assert.Contains("Nenhum áudio está marcado", Assert.Single(_avisos));
    }

    [Fact]
    public async Task Recuperacao_avisa_onde_ficou()
    {
        SessaoEmDisco.Criar(_pasta.Em("sessoes"), DateTimeOffset.Now, _config.PastaBase);
        _montar = s => { s.Excluir(); return Task.FromResult("pasta-recuperada"); };
        await C.RecuperarAsync();
        await C.AguardarMontagensAsync();
        Assert.Contains("pasta-recuperada", Assert.Single(_avisos));
    }

    [Fact]
    public async Task Janela_fechada_no_mudo_encerra()
    {
        _ambiente.JanelasAtuais.Add(Daily);
        await Em(1000, TeamsFalando);
        await Em(1010, new UsoDeAudio(Teams, false, true));
        Assert.Equal(EstadoGravador.Gravando, C.Estado);
        _ambiente.JanelasAtuais.Clear();
        await Em(1020, new UsoDeAudio(Teams, false, true));
        Assert.Equal(EstadoGravador.Encerrando, C.Estado);
    }

    [Fact]
    public async Task Programa_que_so_abre_nao_grava_mas_vira_alvo_do_botao_gravar()
    {
        _config.Programas.Clear();
        _config.Programas.Add(new(Zoom, "Zoom", AcaoPrograma.SoAbrir, SinalDeFim.Microfone));
        var abriu = 0;
        C.AbrirTela += () => abriu++;
        await Em(1000, new UsoDeAudio(Zoom, true, true));
        Assert.Equal((1, EstadoGravador.Esperando), (abriu, C.Estado));
        await C.GravarAsync();
        Assert.Equal("Zoom", C.Programa?.Nome);
        await Em(2000);
        Assert.Equal(EstadoGravador.Gravando, C.Estado); // manual só para manualmente
    }

    [Fact]
    public async Task Pausa_continua_pausada_se_a_reuniao_oscila()
    {
        await Em(1000, TeamsFalando);
        await C.PausarOuContinuarAsync();
        await Em(1005);
        Assert.Equal(EstadoGravador.Encerrando, C.Estado);
        await Em(1006, TeamsFalando);
        Assert.Equal(EstadoGravador.Pausado, C.Estado);
        await C.PausarOuContinuarAsync();
        Assert.Equal(EstadoGravador.Gravando, C.Estado);
    }

    [Fact]
    public async Task Suspender_o_pc_nao_grava_o_tempo_dormindo()
    {
        await Em(1000, TeamsFalando);
        _ambiente.Segundo = 1010;
        await C.SuspenderAsync();
        _ambiente.Segundo = 9000;
        await C.AcordarAsync();
        _ambiente.Segundo = 9005;
        Assert.Equal(TimeSpan.FromSeconds(15), C.Decorrido);
    }

    [Fact]
    public async Task Falha_na_montagem_avisa_e_fica_para_recuperar()
    {
        var montar = _montar;
        _montar = _ => throw new IOException(@"C:\base\Reunião secreta");
        _ambiente.JanelasAtuais.Add(new(9, 10, Teams, "Reunião secreta"));
        await Em(1000, TeamsFalando);
        Som(1000, 1);
        _ambiente.Segundo = 1001;
        await C.PararAsync();
        await C.AguardarMontagensAsync();
        Assert.NotEmpty(_avisos);
        await C.DisposeAsync();

        _montar = montar;
        _coordenador = Criar();
        await C.RecuperarAsync();
        await C.AguardarMontagensAsync();
        Assert.Single(_salvas);
        Assert.DoesNotContain("secreta", await File.ReadAllTextAsync(_pasta.Em("registro.log"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Falha_ao_comecar_avisa_e_nao_prende_o_gravador()
    {
        await File.WriteAllTextAsync(_pasta.Em("sessoes"), "ocupado", TestContext.Current.CancellationToken);
        await Em(1000, TeamsFalando);
        Assert.Equal(EstadoGravador.Esperando, C.Estado);
        Assert.NotEmpty(_avisos);
        File.Delete(_pasta.Em("sessoes"));
        await C.GravarAsync();
        Assert.Equal(EstadoGravador.Gravando, C.Estado);
    }

    [Fact]
    public async Task Marcar_dispositivo_vale_agora_e_nas_proximas()
    {
        var headset = new OrigemAudio(TipoOrigem.Microfone, "h1", "Headset");
        await Em(1000, TeamsFalando);
        await C.MarcarItemAsync(headset, true);
        Assert.Equal(3, C.Faixas.Count);
        Assert.Contains(headset, _config.Itens);
        await C.MarcarItemAsync(headset, false);
        Assert.DoesNotContain(headset, _config.Itens);
    }

    [Fact]
    public async Task Fechar_o_programa_durante_a_gravacao_salva()
    {
        await Em(1000, TeamsFalando);
        Som(1000, 1);
        _ambiente.Segundo = 1001;
        await C.DisposeAsync();
        Assert.Single(_salvas);
    }
}

public class ConfiguracaoTests
{
    [Fact]
    public void Salva_e_le()
    {
        using var p = new PastaTemporaria();
        var c = Configuracao.Ler(p.Em("c.json"));
        Assert.Equal("ms-teams.exe", Assert.Single(c.Programas).Id);
        Assert.Equal(15, c.EsperaFimSegundos);
        Assert.EndsWith("Gravador", c.PastaBase);
        c.TitulosAutomaticos.Add("Daily");
        c.Programas.Clear();
        c.Salvar();
        var lida = Configuracao.Ler(p.Em("c.json"));
        Assert.Equal(["Daily"], lida.TitulosAutomaticos);
        Assert.Empty(lida.Programas);
        Assert.Equal([new(TipoOrigem.MicrofoneDoPrograma), new(TipoOrigem.SomDoPrograma)], lida.Itens);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"PastaBase\":null,\"Programas\":null}")]
    public void Configuracao_invalida_volta_ao_padrao_e_guarda_o_arquivo(string conteudo)
    {
        using var p = new PastaTemporaria();
        File.WriteAllText(p.Em("c.json"), conteudo);
        var c = Configuracao.Ler(p.Em("c.json"));
        Assert.Single(c.Programas);
        Assert.Equal(conteudo, File.ReadAllText(p.Em("c.json.invalido")));
    }

    [Fact]
    public void Registro_e_limitado_em_tamanho()
    {
        using var p = new PastaTemporaria();
        var r = new Registro(p.Em("r.log"), limite: 1000);
        for (var i = 0; i < 100; i++) r.Escrever("linha de registro para teste");
        Assert.InRange(new FileInfo(p.Em("r.log")).Length, 1, 1200);
        Assert.True(File.Exists(p.Em("r.log.antigo")));
    }
}
