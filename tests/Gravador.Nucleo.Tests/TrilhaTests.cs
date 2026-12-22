namespace Gravador.Nucleo.Tests;

public class TrilhaTests
{
    private static float[] Bloco(int quadros, float valor)
    {
        var b = new float[quadros * 2];
        Array.Fill(b, valor);
        return b;
    }

    private static int[] Ler(string arquivo)
    {
        var b = File.ReadAllBytes(arquivo);
        var esquerda = new int[b.Length / 6];
        for (var i = 0; i < esquerda.Length; i++) esquerda[i] = (b[i * 6] | b[i * 6 + 1] << 8 | b[i * 6 + 2] << 16) << 8 >> 8;
        return esquerda;
    }

    [Fact]
    public void Emenda_blocos_com_variacao_menor_que_40ms()
    {
        using var p = new PastaTemporaria();
        using (var t = new Trilha(p.Em("a.pcm")))
        {
            t.Escrever(Bloco(480, 0.5f), 0);
            t.Escrever(Bloco(480, 0.5f), 480 + 1900);
        }
        var a = Ler(p.Em("a.pcm"));
        Assert.Equal(960, a.Length);
        Assert.DoesNotContain(0, a);
    }

    [Fact]
    public void Preenche_lacuna_com_silencio()
    {
        using var p = new PastaTemporaria();
        using (var t = new Trilha(p.Em("a.pcm")))
        {
            t.Escrever(Bloco(480, 0.5f), 0);
            t.Escrever(Bloco(480, 0.5f), 48000);
        }
        var a = Ler(p.Em("a.pcm"));
        Assert.Equal(48480, a.Length);
        Assert.NotEqual(0, a[479]);
        Assert.Equal(0, a[480]);
        Assert.Equal(0, a[47999]);
        Assert.NotEqual(0, a[48000]);
    }

    [Fact]
    public void Ignora_trecho_sobreposto()
    {
        using var p = new PastaTemporaria();
        using (var t = new Trilha(p.Em("a.pcm")))
        {
            t.Escrever(Bloco(9600, 0.25f), 0);
            t.Escrever(Bloco(4800, 0.5f), 7200); // 2400 já escritos
            t.Escrever(Bloco(480, 0.5f), 0);     // inteiro no passado
        }
        var a = Ler(p.Em("a.pcm"));
        Assert.Equal(12000, a.Length);
        Assert.Equal(a[0], a[9599]);
        Assert.NotEqual(a[0], a[9600]);
    }

    [Fact]
    public void Finalizar_completa_trilha_que_nunca_recebeu_som()
    {
        using var p = new PastaTemporaria();
        using (var t = new Trilha(p.Em("a.pcm"))) t.Finalizar(48000 * 60);
        Assert.Equal(48000L * 60 * 6, new FileInfo(p.Em("a.pcm")).Length);
    }

    [Fact]
    public void Finalizar_corta_a_sobra()
    {
        using var p = new PastaTemporaria();
        using (var t = new Trilha(p.Em("a.pcm")))
        {
            t.Escrever(Bloco(48000, 0.5f), 0);
            t.Finalizar(1000);
            Assert.Equal(1000, t.Quadros);
        }
        Assert.Equal(1000, Ler(p.Em("a.pcm")).Length);
    }

    [Fact]
    public void Satura_amostras_fora_da_faixa()
    {
        using var p = new PastaTemporaria();
        using (var t = new Trilha(p.Em("a.pcm")))
        {
            t.Escrever([3f, 3f, -3f, -3f, float.NaN, float.NaN], 0);
        }
        Assert.Equal([8388607, -8388608, 0], Ler(p.Em("a.pcm")));
    }
}
