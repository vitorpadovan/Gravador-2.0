using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Gravador.Transcricao;

namespace Gravador.App;

internal static class Programa
{
    public static string Ffmpeg { get; } = Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe");

    /// <summary>
    /// <c>--bandeja</c> inicia sem abrir a janela. <c>--dados &lt;pasta&gt;</c> usa outra pasta de dados, com
    /// instância própria e sem alterar o início com o Windows; serve para testes.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is [ProcessoTranscricao.Argumento, var pedido]) return ProcessoTranscricao.Executar(pedido, Ffmpeg);

        var i = Array.IndexOf(args, "--dados");
        var isolado = i >= 0 && i + 1 < args.Length;
        var dados = isolado ? Path.GetFullPath(args[i + 1])
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gravador2");
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dados.ToUpperInvariant())))[..16];

        using var instancia = new Mutex(true, @"Local\Gravador2-" + id, out var primeira);
        using var abrir = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Gravador2-abrir-" + id);
        if (!primeira)
        {
            abrir.Set();
            return 0;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.ThemeMode = ThemeMode.System;
        // A aceleração por placa de vídeo prende mais de 300 MB mesmo com as janelas já fechadas.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        using var controle = new Controle(app, dados, isolado);
        var espera = ThreadPool.RegisterWaitForSingleObject(abrir, (_, _) => app.Dispatcher.BeginInvoke(() => controle.AbrirJanela(ativar: true)), null, -1, false);
        app.Startup += (_, _) => controle.Iniciar(mostrar: !args.Contains("--bandeja"));
        var codigo = app.Run();
        espera.Unregister(null);
        return codigo;
    }
}
