namespace Gravador.Nucleo.Tests;

public class RegraReuniaoTests
{
    private const string Teams = "ms-teams.exe", Zap = "whatsapp.exe", Zoom = "zoom.exe";
    private static readonly ProgramaMonitorado[] Lista =
    [
        new(Teams, "Teams", AcaoPrograma.GravarETranscrever, SinalDeFim.MicrofoneESom),
        new(Zoom, "Zoom", AcaoPrograma.GravarETranscrever, SinalDeFim.Microfone),
        new(Zap, "WhatsApp", AcaoPrograma.SoAbrir, SinalDeFim.Microfone),
    ];

    private readonly RegraReuniao _regra = new(Lista, TimeSpan.FromSeconds(15));
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);
    private static UsoDeAudio Mic(string p) => new(p, true, true);
    private static UsoDeAudio Mudo(string p) => new(p, false, true);

    private IReadOnlyList<Comando> Em(double s, params UsoDeAudio[] usos) => _regra.Atualizar(S(s), usos);

    [Fact]
    public void Grava_quando_programa_da_lista_usa_o_microfone()
    {
        Assert.Empty(Em(0, Mudo(Zoom)));
        Assert.Equal([new Comando.Gravar(Zoom)], Em(1, Mic(Zoom)));
        Assert.Empty(Em(2, Mic(Zoom)));
    }

    [Fact]
    public void So_abre_uma_vez_por_uso()
    {
        Assert.Equal([new Comando.Abrir(Zap)], Em(0, Mic(Zap)));
        Assert.Empty(Em(1, Mic(Zap)));
        Assert.Empty(Em(2));
        Assert.Equal([new Comando.Abrir(Zap)], Em(3, Mic(Zap)));
    }

    [Fact]
    public void Ignora_programa_fora_da_lista() => Assert.Empty(Em(0, Mic("jogo.exe")));

    [Fact]
    public void Marca_o_fim_no_instante_em_que_solta_o_microfone()
    {
        Em(0, Mic(Zoom));
        Assert.Equal([new Comando.Encerrando(S(100))], Em(100));
        Assert.Empty(Em(105));
    }

    [Fact]
    public void Volta_do_microfone_na_espera_continua()
    {
        Em(0, Mic(Zoom));
        Em(100);
        Assert.Equal([new Comando.Continuar()], Em(110, Mic(Zoom)));
        Assert.Empty(Em(200, Mic(Zoom)));
        Assert.Equal([new Comando.Encerrando(S(300))], Em(300));
    }

    [Fact]
    public void Finaliza_apos_15_segundos_com_o_instante_marcado()
    {
        Em(0, Mic(Zoom));
        Em(100);
        Assert.Empty(Em(114.9));
        Assert.Equal([new Comando.Finalizar(S(100))], Em(115));
        Assert.Equal([new Comando.Gravar(Zoom)], Em(120, Mic(Zoom)));
    }

    [Fact]
    public void No_mudo_com_som_aberto_nao_encerra()
    {
        Em(0, Mic(Teams));
        Assert.Empty(Em(10, Mudo(Teams)));
        Assert.Empty(Em(3600, Mudo(Teams)));
        Assert.Empty(Em(3601, Mic(Teams)));
        Assert.Equal([new Comando.Encerrando(S(3700))], Em(3700));
    }

    [Fact]
    public void No_mudo_encerra_quando_a_janela_fecha()
    {
        Em(0, Mic(Teams));
        Em(10, Mudo(Teams));
        Assert.Equal([new Comando.Encerrando(S(20))], _regra.Atualizar(S(20), [Mudo(Teams)], janelaFechada: true));
    }

    [Fact]
    public void Som_de_notificacao_na_espera_nao_cancela_o_fim()
    {
        Em(0, Mic(Teams));
        Em(100);
        Assert.Empty(Em(105, Mudo(Teams)));
        Assert.Equal([new Comando.Finalizar(S(100))], Em(115, Mudo(Teams)));
    }

    [Fact]
    public void Segundo_programa_nao_interrompe_e_comeca_depois()
    {
        Em(0, Mic(Zoom));
        Assert.Empty(Em(10, Mic(Zoom), Mic(Teams)));
        Em(20, Mic(Teams));
        Assert.Equal([new Comando.Finalizar(S(20)), new Comando.Gravar(Teams)], Em(35, Mic(Teams)));
    }

    [Fact]
    public void Parada_pelo_usuario_nao_recomeca_ate_soltar_o_microfone()
    {
        Em(0, Mic(Zoom));
        _regra.GravacaoParada();
        Assert.Empty(Em(10, Mic(Zoom)));
        Assert.Empty(Em(20));
        Assert.Equal([new Comando.Gravar(Zoom)], Em(30, Mic(Zoom)));
    }

    [Fact]
    public void Parada_pelo_usuario_nao_recomeca_ao_sair_do_mudo()
    {
        Em(0, Mic(Teams));
        _regra.GravacaoParada();
        Assert.Empty(Em(10, Mudo(Teams)));
        Assert.Empty(Em(20, Mic(Teams)));
        Assert.Empty(Em(30));
        Assert.Equal([new Comando.Gravar(Teams)], Em(40, Mic(Teams)));
    }

    [Fact]
    public void Parada_pelo_usuario_libera_a_reuniao_do_outro_programa()
    {
        Em(0, Mic(Zoom));
        Em(10, Mic(Zoom), Mic(Teams));
        _regra.GravacaoParada();
        Assert.Equal([new Comando.Gravar(Teams)], Em(20, Mic(Zoom), Mic(Teams)));
    }

    [Fact]
    public void Gravacao_manual_nao_encerra_sozinha()
    {
        Em(0, Mic(Zap));
        _regra.GravacaoManualIniciada();
        Assert.Empty(Em(10));
        Assert.Empty(Em(100));
    }

    [Fact]
    public void Gravacao_manual_parada_inicia_programa_que_ainda_usa_o_microfone()
    {
        _regra.GravacaoManualIniciada();
        Assert.Empty(Em(10, Mic(Zoom)));
        _regra.GravacaoParada();
        Assert.Equal([new Comando.Gravar(Zoom)], Em(20, Mic(Zoom)));
    }
}
