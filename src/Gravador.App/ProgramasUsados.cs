using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace Gravador.App;

/// <summary>Programas que o usuário pode querer na lista: os que têm janela e os que já usaram o microfone.</summary>
internal static class ProgramasUsados
{
    private const string Historico = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\NonPackaged";

    public static IReadOnlyList<string> Listar()
    {
        var ids = Windows.Janelas.Listar().Select(j => j.ProgramaId).ToHashSet();
        using var chave = Registry.CurrentUser.OpenSubKey(Historico);
        // O Windows guarda o caminho com # no lugar das barras.
        foreach (var nome in chave?.GetSubKeyNames() ?? []) ids.Add(Path.GetFileName(nome.Replace('#', '\\')).ToLowerInvariant());
        ids.Remove(Path.GetFileName(Environment.ProcessPath ?? "").ToLowerInvariant());
        ids.RemoveWhere(id => !id.EndsWith(".exe", StringComparison.Ordinal));
        return [.. ids.OrderBy(Nome, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static string Nome(string id) => id switch
    {
        "ms-teams.exe" => "Teams",
        "msedge.exe" => "Edge",
        "whatsapp.root.exe" or "whatsapp.exe" => "WhatsApp",
        _ => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(Path.GetFileNameWithoutExtension(id)),
    };
}
