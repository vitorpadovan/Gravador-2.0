using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gravador.Nucleo;

public sealed class Configuracao
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Replace,
    };

    private string? _arquivo;

    public string PastaBase { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Gravador");
    public int EsperaFimSegundos { get; set; } = 15;
    public bool IniciarComWindows { get; set; } = true;
    public List<string> TitulosAutomaticos { get; set; } = [];
    public List<OrigemAudio> Itens { get; set; } = [new(TipoOrigem.MicrofoneDoPrograma), new(TipoOrigem.SomDoPrograma)];

    public ModeloWhisper Modelo { get; set; } = ModeloWhisper.LargeV3;
    /// <summary>Usado com <see cref="ModeloWhisper.Arquivo"/>.</summary>
    public string? ArquivoModelo { get; set; }
    /// <summary>Desligado, o idioma é sempre português.</summary>
    public bool DetectarIdioma { get; set; }
    public bool SoProcessador { get; set; }
    /// <summary>Última escolha do usuário para gravações que ele mesmo inicia.</summary>
    public bool Transcrever { get; set; }

    // O Teams pode soltar o microfone no mudo, por isso o som também conta.
    public List<ProgramaMonitorado> Programas { get; set; } =
        [new("ms-teams.exe", "Teams", AcaoPrograma.GravarETranscrever, SinalDeFim.MicrofoneESom)];

    public static Configuracao Ler(string arquivo)
    {
        var c = new Configuracao();
        if (File.Exists(arquivo))
        {
            try
            {
                var lida = JsonSerializer.Deserialize<Configuracao>(File.ReadAllText(arquivo), Json);
                if (lida is not { PastaBase: not null, Programas: not null, Itens: not null, TitulosAutomaticos: not null }
                    || lida.Programas.Exists(p => p?.Id is null) || lida.Itens.Exists(i => i is null) || !Path.IsPathFullyQualified(lida.PastaBase))
                    throw new JsonException("Configuração incompleta.");
                lida.EsperaFimSegundos = Math.Clamp(lida.EsperaFimSegundos, 0, 600);
                c = lida;
            }
            catch (JsonException) { File.Copy(arquivo, arquivo + ".invalido", overwrite: true); }
        }
        c._arquivo = arquivo;
        return c;
    }

    public void Salvar()
    {
        if (_arquivo is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_arquivo)!);
        File.WriteAllText(_arquivo + ".novo", JsonSerializer.Serialize(this, Json));
        File.Move(_arquivo + ".novo", _arquivo, overwrite: true);
    }
}
