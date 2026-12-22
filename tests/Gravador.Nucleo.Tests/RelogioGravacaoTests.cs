namespace Gravador.Nucleo.Tests;

public class RelogioGravacaoTests
{
    private static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void Desconta_pausas()
    {
        var r = new RelogioGravacao();
        r.Iniciar(S(100));
        r.Pausar(S(110));
        r.Retomar(S(130));
        Assert.Equal(15 * 48000, r.QuadroEm(S(135)));
    }

    [Fact]
    public void Durante_a_pausa_nao_grava_e_o_quadro_fica_parado()
    {
        var r = new RelogioGravacao();
        r.Iniciar(S(0));
        r.Pausar(S(10));
        Assert.False(r.Gravando(S(12)));
        Assert.Equal(10 * 48000, r.QuadroEm(S(12)));
    }

    [Fact]
    public void Quadro_de_instante_anterior_a_uma_pausa_nao_muda()
    {
        var r = new RelogioGravacao();
        r.Iniciar(S(0));
        r.Pausar(S(10));
        r.Retomar(S(20));
        Assert.Equal(5 * 48000, r.QuadroEm(S(5)));
        Assert.True(r.Gravando(S(5)));
    }

    [Fact]
    public void Antes_do_inicio_nao_grava()
    {
        var r = new RelogioGravacao();
        r.Iniciar(S(10));
        Assert.False(r.Gravando(S(9)));
        Assert.Equal(0, r.QuadroEm(S(9)));
    }

    [Fact]
    public void Pausar_ou_retomar_repetido_nao_altera_o_tempo()
    {
        var r = new RelogioGravacao();
        r.Iniciar(S(0));
        r.Pausar(S(10));
        r.Pausar(S(15));
        r.Retomar(S(20));
        r.Retomar(S(25));
        Assert.Equal(20 * 48000, r.QuadroEm(S(30)));
    }

    [Fact]
    public void Suspensao_do_pc_tratada_como_pausa_nao_gera_silencio()
    {
        using var pasta = new PastaTemporaria();
        var r = new RelogioGravacao();
        r.Iniciar(S(0));
        using var t = new Trilha(pasta.Em("a.pcm"));
        t.Escrever(new float[2 * 48000], 0);
        r.Pausar(S(1));
        r.Retomar(S(1 + 8 * 3600));
        t.Escrever(new float[2 * 48000], r.QuadroEm(S(1 + 8 * 3600)));
        Assert.Equal(2 * 48000, t.Quadros);
    }
}
