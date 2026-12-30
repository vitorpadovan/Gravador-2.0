using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Gravador.Nucleo;
using Microsoft.Win32;

namespace Gravador.App;

internal partial class JanelaConfiguracoes : Window
{
    private readonly Controle _controle;
    private readonly List<ProgramaMonitorado> _programas;
    private string? _arquivoModelo;

    public JanelaConfiguracoes(Controle controle)
    {
        _controle = controle;
        InitializeComponent();
        var c = controle.Config;
        _programas = [.. c.Programas];
        Titulos.Text = string.Join(Environment.NewLine, c.TitulosAutomaticos);
        PastaBase.Text = c.PastaBase;
        Espera.Text = c.EsperaFimSegundos.ToString(CultureInfo.CurrentCulture);
        IniciarComWindows.IsChecked = c.IniciarComWindows;
        _arquivoModelo = c.ArquivoModelo;
        Idioma.SelectedIndex = c.DetectarIdioma ? 1 : 0;
        Processamento.SelectedIndex = c.SoProcessador ? 1 : 0;
        Modelo.SelectedIndex = (int)c.Modelo;
        controle.Download.Mudou += MostrarModelo;
        Closed += (_, _) => controle.Download.Mudou -= MostrarModelo;
        MontarProgramas();
        LimparAdicionar();
    }

    private ModeloWhisper ModeloEscolhido => (ModeloWhisper)Modelo.SelectedIndex;

    private void ModeloMudou(object sender, SelectionChangedEventArgs e) => MostrarModelo();

    private void MostrarModelo()
    {
        var download = _controle.Download;
        var faltando = _controle.Modelos.Faltando(ModeloEscolhido);
        var meu = ModeloEscolhido == ModeloWhisper.Arquivo;
        var semArquivo = meu && (_arquivoModelo is null || !ModelosWhisper.FormatoValido(_arquivoModelo));
        ProgressoModelo.Visibility = download.Ativo ? Visibility.Visible : Visibility.Collapsed;
        ProgressoModelo.Value = download.Progresso;
        BotaoModelo.Content = download.Ativo ? "Cancelar download" : semArquivo || (meu && faltando.Count == 0) ? "Escolher arquivo" : "Baixar";
        BotaoModelo.Visibility = download.Ativo || meu || faltando.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SituacaoModelo.Text = download.Ativo ? $"Baixando: {download.Progresso:P0}. Você pode fechar esta janela."
            : download.Erro ?? (semArquivo ? (_arquivoModelo is null ? "Nenhum arquivo escolhido." : "O arquivo escolhido não foi encontrado ou não serve.")
            : faltando.Count > 0 ? (meu ? $"{Path.GetFileName(_arquivoModelo)}. Falta baixar o detector de fala (0,9 MB)." : "Ainda não baixado. Sem ele, as gravações não são transcritas.")
            : meu ? $"Pronto para usar: {Path.GetFileName(_arquivoModelo)}" : "Pronto para usar.");
    }

    private void AcaoModelo(object sender, RoutedEventArgs e)
    {
        if (_controle.Download.Ativo) _controle.Download.Cancelar();
        else if ((string)BotaoModelo.Content == "Baixar") _controle.Download.Iniciar(ModeloEscolhido);
        else EscolherModelo();
    }

    private void EscolherModelo()
    {
        var escolha = new OpenFileDialog { Title = "Modelo do Whisper", Filter = "Modelos do whisper.cpp (*.bin)|*.bin|Todos os arquivos|*.*" };
        if (escolha.ShowDialog(this) != true) return;
        if (ModelosWhisper.FormatoValido(escolha.FileName))
        {
            _arquivoModelo = escolha.FileName;
            MostrarModelo();
        }
        else MessageBox.Show(this, "Este arquivo não está no formato do whisper.cpp (ggml). Modelos do faster-whisper, também chamados model.bin, não servem.",
            "Gravador", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void MontarProgramas()
    {
        Programas.Children.Clear();
        for (var i = 0; i < _programas.Count; i++)
        {
            var indice = i;
            var p = _programas[i];
            var acao = new ComboBox { Width = 196, ItemsSource = new[] { "Só abrir", "Gravar e transcrever" }, SelectedIndex = (int)p.Acao };
            System.Windows.Automation.AutomationProperties.SetName(acao, $"Ação do {p.Nome}");
            acao.SelectionChanged += (_, _) => _programas[indice] = _programas[indice] with { Acao = (AcaoPrograma)acao.SelectedIndex };
            var mudo = new CheckBox
            {
                Content = "Não encerrar no mudo", Margin = new Thickness(8, 0, 8, 0), IsChecked = p.Sinal == SinalDeFim.MicrofoneESom,
                ToolTip = "Para programas que soltam o microfone no mudo: só encerra quando o som ou a janela também fechar",
            };
            mudo.Click += (_, _) => _programas[indice] = _programas[indice] with { Sinal = mudo.IsChecked == true ? SinalDeFim.MicrofoneESom : SinalDeFim.Microfone };
            var remover = new Button { Content = "Remover" };
            remover.Click += (_, _) => { _programas.RemoveAt(indice); MontarProgramas(); };

            var linha = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            DockPanel.SetDock(remover, Dock.Right);
            DockPanel.SetDock(mudo, Dock.Right);
            DockPanel.SetDock(acao, Dock.Right);
            linha.Children.Add(remover);
            linha.Children.Add(mudo);
            linha.Children.Add(acao);
            linha.Children.Add(new TextBlock { Text = p.Nome, ToolTip = p.Id, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            Programas.Children.Add(linha);
        }
    }

    private void LimparAdicionar()
    {
        Adicionar.Items.Clear();
        Adicionar.Items.Add(new ComboBoxItem { Content = "Adicionar programa aberto" });
        Adicionar.SelectedIndex = 0;
    }

    private void ListarProgramas(object? sender, EventArgs e)
    {
        while (Adicionar.Items.Count > 1) Adicionar.Items.RemoveAt(1);
        foreach (var id in ProgramasUsados.Listar().Where(id => !_programas.Exists(p => p.Id == id)))
            Adicionar.Items.Add(new ComboBoxItem { Content = ProgramasUsados.Nome(id), Tag = id, ToolTip = id });
    }

    private void AdicionarPrograma(object sender, SelectionChangedEventArgs e)
    {
        if (Adicionar.SelectedItem is not ComboBoxItem { Tag: string id }) return;
        // Na dúvida, grava a mais: cortar uma reunião é pior.
        _programas.Add(new(id, ProgramasUsados.Nome(id), AcaoPrograma.SoAbrir, SinalDeFim.MicrofoneESom));
        MontarProgramas();
        Dispatcher.BeginInvoke(LimparAdicionar);
    }

    private void EscolherPasta(object sender, RoutedEventArgs e)
    {
        var escolha = new OpenFolderDialog { Title = "Pasta das gravações", InitialDirectory = Directory.Exists(PastaBase.Text) ? PastaBase.Text : null };
        if (escolha.ShowDialog(this) == true) PastaBase.Text = escolha.FolderName;
    }

    private void Cancelar(object sender, RoutedEventArgs e) => Close();

    private void Salvar(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(Espera.Text, NumberStyles.None, CultureInfo.CurrentCulture, out var espera) || espera > 600)
        {
            Erro.Text = "A espera deve ser um número de 0 a 600 segundos.";
            Erro.Visibility = Visibility.Visible;
            Espera.Focus();
            return;
        }
        var c = _controle.Config;
        c.Programas = [.. _programas];
        c.TitulosAutomaticos = [.. Titulos.Text.Split('\n').Select(t => t.Trim()).Where(t => t.Length > 0).Distinct()];
        c.PastaBase = PastaBase.Text;
        c.EsperaFimSegundos = espera;
        c.IniciarComWindows = IniciarComWindows.IsChecked == true;
        c.Modelo = ModeloEscolhido;
        c.ArquivoModelo = _arquivoModelo;
        c.DetectarIdioma = Idioma.SelectedIndex == 1;
        c.SoProcessador = Processamento.SelectedIndex == 1;
        _controle.Executar(_controle.Coordenador.AplicarConfiguracaoAsync);
        _controle.Fila.Continuar();
        _controle.AplicarInicioComWindows();
        Close();
    }
}
