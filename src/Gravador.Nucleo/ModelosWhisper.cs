using System.Security.Cryptography;

namespace Gravador.Nucleo;

public enum ModeloWhisper { LargeV3, LargeV3Turbo, Small, Arquivo }

public sealed record ArquivoParaBaixar(string Nome, Uri Url, long Tamanho, string Sha256);

/// <summary>Modelos do Whisper neste PC. Ficam fora do aplicativo e só são baixados a pedido do usuário.</summary>
public sealed class ModelosWhisper(string pasta, HttpClient http)
{
    private const string Parcial = ".parcial";

    // Presos a uma versão: o arquivo publicado não muda sem que a conferência perceba.
    private const string Whisper = "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/";
    private const string Vad = "https://huggingface.co/ggml-org/whisper-vad/resolve/9ffd54a1e1ee413ddf265af9913beaf518d1639b/";

    /// <summary>Acha os trechos com fala, para o silêncio não chegar ao Whisper.</summary>
    public static ArquivoParaBaixar Detector { get; } = Criar(Vad, "ggml-silero-v5.1.2.bin", 885_098, "29940d98d42b91fbd05ce489f3ecf7c72f0a42f027e4875919a28fb4c04ea2cf");

    private static readonly Dictionary<ModeloWhisper, ArquivoParaBaixar> Itens = new()
    {
        [ModeloWhisper.LargeV3] = Criar(Whisper, "ggml-large-v3-q5_0.bin", 1_081_140_203, "d75795ecff3f83b5faa89d1900604ad8c780abd5739fae406de19f23ecd98ad1"),
        [ModeloWhisper.LargeV3Turbo] = Criar(Whisper, "ggml-large-v3-turbo-q5_0.bin", 574_041_195, "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2"),
        [ModeloWhisper.Small] = Criar(Whisper, "ggml-small.bin", 487_601_967, "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b"),
    };

    public string CaminhoDetector => Path.Combine(pasta, Detector.Nome);

    /// <returns>Nulo para <see cref="ModeloWhisper.Arquivo"/>, que o usuário fornece.</returns>
    public static ArquivoParaBaixar? Item(ModeloWhisper modelo) => Itens.GetValueOrDefault(modelo);

    public string? Caminho(ModeloWhisper modelo, string? arquivo) => Item(modelo) is { } item ? Path.Combine(pasta, item.Nome) : arquivo;

    public IReadOnlyList<ArquivoParaBaixar> Faltando(ModeloWhisper modelo) =>
        [.. new[] { Item(modelo), Detector }.OfType<ArquivoParaBaixar>().Where(a => !Existe(a))];

    public bool Pronto(ModeloWhisper modelo, string? arquivo) =>
        Faltando(modelo).Count == 0 && (Item(modelo) is not null || (arquivo is not null && FormatoValido(arquivo)));

    /// <summary>Só o formato do whisper.cpp serve. O model.bin do faster-whisper tem a mesma extensão, mas é outro.</summary>
    public static bool FormatoValido(string arquivo)
    {
        try
        {
            using var f = File.OpenRead(arquivo);
            var inicio = new byte[4];
            return f.ReadAtLeast(inicio, 4, throwOnEndOfStream: false) == 4 && inicio.AsSpan().SequenceEqual("lmgg"u8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    /// <summary>Um arquivo só recebe o nome final depois de conferido.</summary>
    public async Task BaixarAsync(IReadOnlyList<ArquivoParaBaixar> arquivos, IProgress<double> progresso, CancellationToken ct)
    {
        Directory.CreateDirectory(pasta);
        double total = arquivos.Sum(a => a.Tamanho);
        long feito = 0;
        foreach (var arquivo in arquivos)
        {
            var destino = Path.Combine(pasta, arquivo.Nome);
            try
            {
                using var resposta = await http.GetAsync(arquivo.Url, HttpCompletionOption.ResponseHeadersRead, ct);
                resposta.EnsureSuccessStatusCode();
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var entrada = await resposta.Content.ReadAsStreamAsync(ct))
                await using (var saida = File.Create(destino + Parcial))
                {
                    var bloco = new byte[128 * 1024];
                    int lidos;
                    while ((lidos = await entrada.ReadAsync(bloco, ct)) > 0)
                    {
                        await saida.WriteAsync(bloco.AsMemory(0, lidos), ct);
                        hash.AppendData(bloco, 0, lidos);
                        feito += lidos;
                        progresso.Report(Math.Min(feito / total, 1));
                        ct.ThrowIfCancellationRequested();
                    }
                }
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(arquivo.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("O arquivo baixado não confere com o esperado.");
                File.Move(destino + Parcial, destino, overwrite: true);
            }
            catch
            {
                File.Delete(destino + Parcial);
                throw;
            }
        }
    }

    private bool Existe(ArquivoParaBaixar arquivo) => new FileInfo(Path.Combine(pasta, arquivo.Nome)) is { Exists: true } f && f.Length == arquivo.Tamanho;

    private static ArquivoParaBaixar Criar(string origem, string nome, long tamanho, string sha256) => new(nome, new Uri(origem + nome), tamanho, sha256);
}
