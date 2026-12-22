using System.Globalization;

namespace Gravador.Nucleo;

public static class NomePasta
{
    private const string Teams = "Microsoft Teams";
    private const int TamanhoMaximo = 80;

    // Fixos, em vez de Path.GetInvalidFileNameChars, para o resultado não depender do sistema.
    private const string Invalidos = "<>:\"/\\|?*";
    private static readonly HashSet<string> Reservados = new(
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" })],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>O Teams acrescenta organização, conta e o próprio nome ao título, separados por " | ".</summary>
    public static string LimparTitulo(string titulo)
    {
        titulo = titulo.Trim();
        if (titulo.Equals(Teams, StringComparison.OrdinalIgnoreCase)) return "";
        if (!titulo.EndsWith(" | " + Teams, StringComparison.OrdinalIgnoreCase)) return titulo;
        return titulo[..titulo.IndexOf(" | ", StringComparison.Ordinal)].Trim();
    }

    public static string Criar(DateTimeOffset inicio, string? titulo, string? programa)
    {
        var nome = Sanear(LimparTitulo(titulo ?? ""));
        if (nome.Length == 0) nome = Sanear(programa ?? "");
        if (nome.Length == 0) nome = "Gravação";
        return inicio.ToString("yyyy-MM-dd HH-mm ", CultureInfo.InvariantCulture) + nome;
    }

    /// <summary>Nome para o arquivo de uma faixa, sem extensão.</summary>
    public static string NomeArquivo(string nome)
    {
        nome = Sanear(nome).ToLower(CultureInfo.GetCultureInfo("pt-BR"));
        if (nome.Length == 0) return "faixa";
        return Reservados.Contains(nome.Split('.')[0]) ? "_" + nome : nome;
    }

    private static string Sanear(string texto)
    {
        var nome = string.Concat(texto.Select(c => char.IsControl(c) || Invalidos.Contains(c) ? '_' : c)).Trim();
        if (nome.Length > TamanhoMaximo)
            nome = nome[..(char.IsHighSurrogate(nome[TamanhoMaximo - 1]) ? TamanhoMaximo - 1 : TamanhoMaximo)];
        return nome.TrimEnd('.', ' ');
    }
}
