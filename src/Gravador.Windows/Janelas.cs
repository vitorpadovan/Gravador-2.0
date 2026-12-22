using System.Runtime.InteropServices;
using Gravador.Nucleo;

namespace Gravador.Windows;

public static class Janelas
{
    /// <param name="programas">Programas da lista do usuário; as janelas de processos filhos são ligadas a eles.</param>
    public static IReadOnlyList<JanelaAberta> Listar(IReadOnlySet<string>? programas = null)
    {
        var processos = ArvoreProcessos.DoSistema();
        var janelas = new List<JanelaAberta>();
        EnumWindows((janela, _) =>
        {
            if (!IsWindowVisible(janela) || Oculta(janela) || Titulo(janela) is not { Length: > 0 } titulo) return true;
            GetWindowThreadProcessId(janela, out var pid);
            if (pid == Environment.ProcessId) return true;
            var programa = (programas is null ? null : processos.Resolver(pid, programas)) ?? processos.Exe(pid);
            if (programa is not null and not "explorer.exe" and not "textinputhost.exe") janelas.Add(new(janela, pid, programa, titulo));
            return true;
        }, 0);
        return [.. janelas.OrderBy(j => j.Titulo, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static bool Existe(JanelaAberta janela)
    {
        if (!IsWindow(janela.Id)) return false;
        GetWindowThreadProcessId(janela.Id, out var pid);
        return pid == janela.Pid && IsWindowVisible(janela.Id);
    }

    private static string Titulo(nint janela)
    {
        var texto = new char[512];
        return new string(texto, 0, GetWindowText(janela, texto, texto.Length)).Trim();
    }

    // Aplicativos da Loja mantêm janelas "visíveis" que o Windows não mostra.
    private static bool Oculta(nint janela) => DwmGetWindowAttribute(janela, 14, out var oculta, 4) == 0 && oculta != 0;

    private delegate bool Enumerar(nint janela, nint parametro);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Enumerar retorno, nint parametro);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint janela);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint janela);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint janela, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] private static extern int GetWindowText(nint janela, [Out] char[] texto, int tamanho);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint janela, int atributo, out int valor, int tamanho);
}
