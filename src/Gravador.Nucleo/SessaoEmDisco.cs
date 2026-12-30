using System.Text.Json;

namespace Gravador.Nucleo;

public sealed class DadosSessao
{
    public DateTimeOffset Inicio { get; set; }
    public string PastaBase { get; set; } = "";
    public string? Titulo { get; set; }
    public string? Programa { get; set; }
    public bool Transcrever { get; set; }
    public List<DadosFaixa> Faixas { get; set; } = [];
}

public sealed record DadosFaixa(string Nome, string Arquivo);

/// <summary>Gravação ainda não entregue. Enquanto a pasta existir, dá para recuperar.</summary>
public sealed class SessaoEmDisco
{
    private const string Arquivo = "sessao.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private SessaoEmDisco(string pasta, DadosSessao dados) => (Pasta, Dados) = (pasta, dados);

    public string Pasta { get; }
    public DadosSessao Dados { get; }

    public static SessaoEmDisco Criar(string raiz, DateTimeOffset inicio, string pastaBase)
    {
        var pasta = Path.Combine(raiz, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(pasta);
        var sessao = new SessaoEmDisco(pasta, new DadosSessao { Inicio = inicio, PastaBase = pastaBase });
        sessao.Salvar();
        return sessao;
    }

    public static IReadOnlyList<SessaoEmDisco> Pendentes(string raiz)
    {
        if (!Directory.Exists(raiz)) return [];
        var sessoes = new List<SessaoEmDisco>();
        foreach (var pasta in Directory.GetDirectories(raiz))
        {
            try
            {
                if (JsonSerializer.Deserialize<DadosSessao>(File.ReadAllText(Path.Combine(pasta, Arquivo))) is { } dados)
                    sessoes.Add(new SessaoEmDisco(pasta, dados));
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { /* preservada para análise */ }
        }
        return sessoes;
    }

    /// <summary>Reserva a faixa e devolve o caminho do arquivo dela.</summary>
    public string NovaFaixa(string nome)
    {
        var faixa = new DadosFaixa(nome, $"faixa-{Dados.Faixas.Count + 1}.pcm");
        Dados.Faixas.Add(faixa);
        Salvar();
        return Path.Combine(Pasta, faixa.Arquivo);
    }

    public void Salvar()
    {
        var destino = Path.Combine(Pasta, Arquivo);
        File.WriteAllText(destino + ".novo", JsonSerializer.Serialize(Dados, Json));
        File.Move(destino + ".novo", destino, overwrite: true);
    }

    public void Excluir() => Directory.Delete(Pasta, recursive: true);
}
