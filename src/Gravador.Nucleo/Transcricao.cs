using System.Globalization;
using System.Text;

namespace Gravador.Nucleo;

/// <summary>Parte do áudio em que há fala.</summary>
public sealed record Trecho(TimeSpan Inicio, TimeSpan Fim);

public sealed record Fala(TimeSpan Inicio, string Origem, string Texto);

public static class Transcricao
{
    public const string Arquivo = "transcricao.txt";

    // O Whisper trabalha em janelas de 30 segundos; a folga evita cortar a última palavra.
    public static readonly TimeSpan Maximo = TimeSpan.FromSeconds(28);
    private static readonly TimeSpan Pausa = TimeSpan.FromSeconds(1);
    private const int RepeticoesSuspeitas = 4;

    /// <summary>Une falas próximas, para o Whisper ter contexto sem receber silêncio longo.</summary>
    public static IReadOnlyList<Trecho> Juntar(IEnumerable<Trecho> falas)
    {
        var trechos = new List<Trecho>();
        foreach (var fala in falas)
        {
            if (trechos.Count > 0 && fala.Inicio - trechos[^1].Fim <= Pausa && fala.Fim - trechos[^1].Inicio <= Maximo)
                trechos[^1] = trechos[^1] with { Fim = fala.Fim };
            else trechos.Add(fala);
        }
        return trechos;
    }

    /// <summary>O Whisper às vezes inventa a mesma frase muitas vezes seguidas. Na dúvida, o texto fica.</summary>
    public static IEnumerable<Fala> SemRepeticoes(IReadOnlyList<Fala> falas)
    {
        for (var i = 0; i < falas.Count;)
        {
            var fim = i + 1;
            while (fim < falas.Count && Simples(falas[fim].Texto) == Simples(falas[i].Texto)) fim++;
            var manter = fim - i >= RepeticoesSuspeitas ? 1 : fim - i;
            for (var j = i; j < i + manter; j++) yield return falas[j];
            i = fim;
        }
    }

    public static string Montar(IEnumerable<Fala> falas)
    {
        var texto = new StringBuilder();
        foreach (var f in falas.Where(f => !string.IsNullOrWhiteSpace(f.Texto)).OrderBy(f => f.Inicio))
            texto.AppendLine(CultureInfo.InvariantCulture, $"[{(int)f.Inicio.TotalHours:00}:{f.Inicio.Minutes:00}:{f.Inicio.Seconds:00}] {f.Origem}: {f.Texto.Trim()}");
        return texto.Length > 0 ? texto.ToString() : "Nenhuma fala foi encontrada." + Environment.NewLine;
    }

    private static string Simples(string texto) => string.Concat(texto.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
