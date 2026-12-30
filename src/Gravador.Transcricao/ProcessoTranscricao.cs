using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Gravador.Nucleo;

namespace Gravador.Transcricao;

/// <summary>
/// Um erro no motor derruba o processo inteiro, e a memória dele não volta toda ao fim. Por isso a transcrição
/// acontece em outro processo, longe da gravação.
/// </summary>
public static class ProcessoTranscricao
{
    public const string Argumento = "--transcrever";
    private const int Falhou = 1, SemVisualCpp = 10, SemAudio = 11, PrincipalFechou = 12;

    /// <summary>Lado do processo separado.</summary>
    /// <returns>O código de saída.</returns>
    public static int Executar(string arquivoPedido, string ffmpeg)
    {
        try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Win32Exception) { }
        // A entrada fecha quando o Gravador termina, mesmo em uma queda.
        new Thread(() => { Console.In.ReadToEnd(); Environment.Exit(PrincipalFechou); }) { IsBackground = true }.Start();

        if (!new[] { "vcruntime140_1.dll", "msvcp140.dll", "vcomp140.dll" }.All(d => NativeLibrary.TryLoad(d, out _))) return SemVisualCpp;
        if (PedidoTranscricao.Ler(arquivoPedido) is not { } pedido) return Falhou;
        if (!pedido.Faixas.TrueForAll(f => File.Exists(Path.Combine(pedido.Pasta, f.Arquivo)))) return SemAudio;
        try
        {
            Motor.TranscreverAsync(pedido, ffmpeg, p => { Console.Out.WriteLine(p.ToString(CultureInfo.InvariantCulture)); Console.Out.Flush(); }).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception) { return Falhou; }
    }

    /// <summary>Lado do Gravador.</summary>
    public static async Task IniciarAsync(string executavel, string arquivoPedido, IProgress<int> progresso, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var inicio = new ProcessStartInfo(executavel, [Argumento, arquivoPedido])
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true };
        using var processo = Process.Start(inicio) ?? throw new IOException("Não foi possível iniciar a transcrição.");
        try
        {
            while (await processo.StandardOutput.ReadLineAsync(ct) is { } linha)
                if (int.TryParse(linha, NumberStyles.None, CultureInfo.InvariantCulture, out var valor)) progresso.Report(Math.Clamp(valor, 0, 100));
            await processo.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { processo.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            throw;
        }
        switch (processo.ExitCode)
        {
            case 0: return;
            case SemVisualCpp: throw new TranscricaoException("Instale o Microsoft Visual C++ Redistributable x64 (https://aka.ms/vs/17/release/vc_redist.x64.exe).");
            case SemAudio: throw new TranscricaoException("Os arquivos de áudio não estão mais na pasta.");
            default: throw new IOException("O processo de transcrição terminou com erro.") { HResult = processo.ExitCode };
        }
    }
}
