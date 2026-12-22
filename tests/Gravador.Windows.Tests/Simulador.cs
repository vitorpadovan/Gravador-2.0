using System.Diagnostics;

namespace Gravador.Windows.Tests;

/// <summary>Controla o programa de reunião simulado.</summary>
public static class Simulador
{
    public const string Exe = "gravador.simulador.exe";

    public static Process Simular(params string[] args)
    {
        var pasta = AppContext.BaseDirectory.Replace("Gravador.Windows.Tests", "Gravador.Simulador");
        return Process.Start(new ProcessStartInfo(Path.Combine(pasta, "Gravador.Simulador.exe"), args) { UseShellExecute = false })!;
    }

    public static async Task<bool> Ate(Func<bool> condicao, double segundos)
    {
        var limite = Stopwatch.StartNew();
        while (!condicao())
        {
            if (limite.Elapsed.TotalSeconds > segundos) return false;
            await Task.Delay(20);
        }
        return true;
    }
}
