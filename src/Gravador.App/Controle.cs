using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Gravador.Nucleo;
using Gravador.Transcricao;
using Gravador.Windows;
using Microsoft.Win32;

namespace Gravador.App;

/// <summary>Vida do aplicativo: liga o coordenador, a bandeja e as janelas.</summary>
internal sealed class Controle : IDisposable
{
    private readonly Application _app;
    private readonly bool _isolado;
    private readonly Bandeja _bandeja;
    private readonly DispatcherTimer _ritmo = new() { Interval = TimeSpan.FromSeconds(1) };
    private JanelaPrincipal? _janela;
    private JanelaConfiguracoes? _configuracoes;
    private bool _atualizando, _repetir, _saindo;

    public Controle(Application app, string dados, bool isolado)
    {
        (_app, _isolado) = (app, isolado);
        Registro = new Registro(Path.Combine(dados, "registro.log"));
        app.DispatcherUnhandledException += (_, e) => { Registro.Escrever("Erro inesperado na tela.", e.Exception); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Registro.Escrever("Erro fatal.", x); };

        Config = Configuracao.Ler(Path.Combine(dados, "configuracao.json"));
        Vigia = new VigiaAudio();
        Vigia.Erro += e => Registro.Escrever("Falha ao consultar os dispositivos de áudio.", e);
        Fabrica = new FabricaFontes(Vigia);
        var ambiente = new AmbienteWindows(Vigia);
        Modelos = new ModelosWhisper(Path.Combine(dados, "modelos"), new HttpClient());
        Download = new DownloadModelo(Modelos, Registro);
        Fila = new FilaTranscricao(Path.Combine(dados, "transcricoes"), PrepararPedido,
            (arquivo, _, progresso, ct) => ProcessoTranscricao.IniciarAsync(Environment.ProcessPath!, arquivo, progresso, ct), Registro);
        var montador = new Montador(Programa.Ffmpeg, Fila.Adicionar);
        Coordenador = new Coordenador(Config, ambiente, Fabrica, montador.MontarAsync, Path.Combine(dados, "sessoes"), Registro, ModeloPronto);

        Fabrica.Aviso += a => NaTela(() => Avisar(a));
        Coordenador.Aviso += a => NaTela(() => Avisar(a));
        Coordenador.Salva += p => NaTela(() => MostrarSalva(p));
        Coordenador.AbrirTela += () => NaTela(() => AbrirJanela(ativar: false));
        Coordenador.Mudou += () => NaTela(EstadoMudou);
        Fila.Aviso += a => NaTela(() => Avisar(a));
        Fila.Mudou += () => NaTela(() => _janela?.AtualizarEstado());
        Fila.Pronta += p => NaTela(() => { if (_janela is { IsVisible: true } janela) janela.MostrarSalva(p, "Transcrição pronta em "); });
        Download.Concluido += () => { Avisar("O modelo do Whisper está pronto."); Fila.Continuar(); };
        ambiente.Mudou += () => NaTela(Atualizar);
        _ritmo.Tick += (_, _) => Atualizar();
        SystemEvents.PowerModeChanged += EnergiaMudou;
        _bandeja = new Bandeja(() => AbrirJanela(ativar: true), AbrirConfiguracoes, () => _ = SairAsync());
    }

    public Configuracao Config { get; }
    public Coordenador Coordenador { get; }
    public VigiaAudio Vigia { get; }
    public FabricaFontes Fabrica { get; }
    public Registro Registro { get; }
    public ModelosWhisper Modelos { get; }
    public DownloadModelo Download { get; }
    public FilaTranscricao Fila { get; }

    public void Iniciar(bool mostrar)
    {
        Registro.Escrever("Gravador iniciado.");
        AplicarInicioComWindows();
        if (mostrar) AbrirJanela(ativar: true);
        Executar(Coordenador.RecuperarAsync);
        Fila.Continuar();
        Atualizar();
    }

    /// <summary>Executa um comando sem deixar uma falha derrubar o aplicativo.</summary>
    public async void Executar(Func<Task> acao)
    {
        try { await Task.Run(acao); }
        catch (Exception e)
        {
            Registro.Escrever("Falha ao executar um comando.", e);
            Avisar("Algo deu errado. Os detalhes estão no registro do Gravador.");
        }
    }

    public void AbrirJanela(bool ativar)
    {
        if (_saindo) return;
        if (_janela is null)
        {
            _janela = new JanelaPrincipal(this);
            _janela.Closed += (_, _) => _janela = null;
        }
        _janela.Mostrar(ativar);
    }

    public void AbrirConfiguracoes()
    {
        if (_configuracoes is null)
        {
            _configuracoes = new JanelaConfiguracoes(this);
            _configuracoes.Closed += (_, _) => _configuracoes = null;
            _configuracoes.Show();
        }
        _configuracoes.Activate();
    }

    public void AplicarInicioComWindows()
    {
        if (_isolado) return;
        try
        {
            using var chave = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (Config.IniciarComWindows) chave.SetValue("Gravador2", $"\"{Environment.ProcessPath}\" --bandeja");
            else chave.DeleteValue("Gravador2", throwOnMissingValue: false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Registro.Escrever("Falha ao ajustar o início com o Windows.", e);
        }
    }

    private bool ModeloPronto() => Modelos.Pronto(Config.Modelo, Config.ArquivoModelo);

    private bool PrepararPedido(PedidoTranscricao pedido)
    {
        if (!ModeloPronto()) return false;
        pedido.Modelo = Modelos.Caminho(Config.Modelo, Config.ArquivoModelo)!;
        pedido.Detector = Modelos.CaminhoDetector;
        pedido.Idioma = Config.DetectarIdioma ? null : "pt";
        pedido.SoProcessador = Config.SoProcessador;
        return true;
    }

    // Avisos que chegam durante uma atualização viram uma só atualização em seguida.
    private async void Atualizar()
    {
        if (_atualizando) { _repetir = true; return; }
        _atualizando = true;
        try
        {
            do
            {
                _repetir = false;
                await Task.Run(Coordenador.AtualizarAsync);
            } while (_repetir);
        }
        catch (Exception e) { Registro.Escrever("Falha ao atualizar o estado.", e); }
        finally { _atualizando = false; }
    }

    private void EstadoMudou()
    {
        var gravando = Coordenador.Estado != EstadoGravador.Esperando;
        // Sem gravação, só os avisos do Windows acordam o programa.
        if (_ritmo.IsEnabled != gravando)
        {
            _ritmo.IsEnabled = gravando;
            _ = SetThreadExecutionState(gravando ? 0x80000001u : 0x80000000u); // não suspender por inatividade
        }
        _bandeja.Mostrar(Coordenador.Estado);
        _janela?.AtualizarEstado();
    }

    private void Avisar(string texto)
    {
        if (_janela is { IsVisible: true } janela) janela.MostrarMensagem(texto);
        else _bandeja.Balao(texto);
    }

    private void MostrarSalva(string pasta)
    {
        if (_janela is { IsVisible: true } janela) janela.MostrarSalva(pasta);
    }

    private void EnergiaMudou(object sender, PowerModeChangedEventArgs e)
    {
        // Na suspensão é preciso terminar antes de devolver o controle ao Windows.
        if (e.Mode == PowerModes.Suspend) Task.Run(Coordenador.SuspenderAsync).Wait(TimeSpan.FromSeconds(1.5));
        else if (e.Mode == PowerModes.Resume) Executar(Coordenador.AcordarAsync);
    }

    private async Task SairAsync()
    {
        if (_saindo) return;
        if (Coordenador.Estado != EstadoGravador.Esperando &&
            MessageBox.Show("Há uma gravação em andamento. Parar, salvar e sair?", "Gravador", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _saindo = true;
        _configuracoes?.Close();
        _janela?.Close();
        _bandeja.Mostrar(null);
        try { await Task.Run(async () => await Coordenador.DisposeAsync()); }
        catch (Exception e) { Registro.Escrever("Falha ao encerrar; a gravação será recuperada ao abrir.", e); }
        Download.Cancelar();
        await Task.Run(async () => await Fila.DisposeAsync()); // o que faltar continua ao abrir
        Registro.Escrever("Gravador encerrado.");
        _app.Shutdown();
    }

    private void NaTela(Action acao) => _app.Dispatcher.BeginInvoke(acao);

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= EnergiaMudou;
        _bandeja.Dispose();
        Vigia.Dispose();
    }

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint estado);
}
