using System.Net;
using System.Security.Cryptography;

namespace Gravador.Nucleo.Tests;

public sealed class ModelosWhisperTests : IDisposable
{
    private static readonly byte[] Conteudo = [.. "lmgg"u8, .. new byte[300_000]];
    private readonly PastaTemporaria _pasta = new();
    public void Dispose() => _pasta.Dispose();

    private sealed class Servidor(Func<Stream> corpo) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(corpo()) });
    }

    private sealed class Progresso(Action<double> acao) : IProgress<double> { public void Report(double valor) => acao(valor); }

    private ModelosWhisper Criar(byte[] corpo) => new(_pasta.Em("modelos"), new HttpClient(new Servidor(() => new MemoryStream(corpo))));

    private static ArquivoParaBaixar Item(string nome = "teste.bin") =>
        new(nome, new Uri("https://exemplo.invalid/" + nome), Conteudo.Length, Convert.ToHexString(SHA256.HashData(Conteudo)).ToLowerInvariant());

    [Fact]
    public async Task Baixa_confere_e_fica_pronto()
    {
        var valores = new List<double>();
        await Criar(Conteudo).BaixarAsync([Item("a.bin"), Item("b.bin")], new Progresso(valores.Add), TestContext.Current.CancellationToken);
        Assert.Equal(["a.bin", "b.bin"], Directory.GetFiles(_pasta.Em("modelos")).Select(Path.GetFileName).Order());
        Assert.Equal(Conteudo, File.ReadAllBytes(_pasta.Em("modelos", "a.bin")));
        Assert.Equal(1.0, valores[^1], 3);
        Assert.Equal(valores.Order(), valores);
    }

    [Theory]
    [InlineData(true)]  // mesmo tamanho, conteúdo diferente
    [InlineData(false)] // conexão terminou antes
    public async Task Conteudo_errado_nao_vira_modelo(bool mesmoTamanho)
    {
        var ruim = mesmoTamanho ? [.. Conteudo[..^1], 7] : Conteudo[..1000];
        await Assert.ThrowsAsync<IOException>(() => Criar(ruim).BaixarAsync([Item()], new Progresso(_ => { }), TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(_pasta.Em("modelos")));
    }

    [Fact]
    public async Task Cancelar_nao_deixa_restos()
    {
        using var cancelar = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Criar(Conteudo).BaixarAsync([Item()], new Progresso(_ => cancelar.Cancel()), cancelar.Token));
        Assert.Empty(Directory.GetFiles(_pasta.Em("modelos")));
    }

    [Fact]
    public void Recusa_modelo_de_outro_formato()
    {
        File.WriteAllBytes(_pasta.Em("bom.bin"), Conteudo);
        File.WriteAllBytes(_pasta.Em("faster-whisper.bin"), [6, 0, 0, 0, 12, 0, (byte)'W', (byte)'h']);
        File.WriteAllBytes(_pasta.Em("vazio.bin"), []);
        Assert.True(ModelosWhisper.FormatoValido(_pasta.Em("bom.bin")));
        Assert.False(ModelosWhisper.FormatoValido(_pasta.Em("faster-whisper.bin")));
        Assert.False(ModelosWhisper.FormatoValido(_pasta.Em("vazio.bin")));
        Assert.False(ModelosWhisper.FormatoValido(_pasta.Em("nao-existe.bin")));
    }

    [Fact]
    public void Arquivo_do_usuario_so_precisa_do_detector()
    {
        var m = Criar(Conteudo);
        File.WriteAllBytes(_pasta.Em("meu.bin"), Conteudo);
        Assert.Equal([ModelosWhisper.Detector], m.Faltando(ModeloWhisper.Arquivo));
        Assert.Equal([ModelosWhisper.Item(ModeloWhisper.LargeV3)!, ModelosWhisper.Detector], m.Faltando(ModeloWhisper.LargeV3));
        Assert.False(m.Pronto(ModeloWhisper.Arquivo, _pasta.Em("meu.bin")));

        Directory.CreateDirectory(_pasta.Em("modelos"));
        using (var f = File.Create(m.CaminhoDetector)) f.SetLength(ModelosWhisper.Detector.Tamanho);
        Assert.True(m.Pronto(ModeloWhisper.Arquivo, _pasta.Em("meu.bin")));
        Assert.False(m.Pronto(ModeloWhisper.Arquivo, null));
        Assert.False(m.Pronto(ModeloWhisper.LargeV3, null));
    }

    [Fact]
    public void Guarda_as_escolhas_de_transcricao()
    {
        var c = Configuracao.Ler(_pasta.Em("c.json"));
        Assert.Equal((ModeloWhisper.LargeV3, false, false, false), (c.Modelo, c.DetectarIdioma, c.SoProcessador, c.Transcrever));
        (c.Modelo, c.ArquivoModelo, c.DetectarIdioma, c.SoProcessador, c.Transcrever) = (ModeloWhisper.Arquivo, @"C:\m.bin", true, true, true);
        c.Salvar();
        var lida = Configuracao.Ler(_pasta.Em("c.json"));
        Assert.Equal((ModeloWhisper.Arquivo, @"C:\m.bin", true, true, true), (lida.Modelo, lida.ArquivoModelo, lida.DetectarIdioma, lida.SoProcessador, lida.Transcrever));
    }
}
