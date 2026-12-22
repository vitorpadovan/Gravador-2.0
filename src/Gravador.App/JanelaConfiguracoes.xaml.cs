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
        MontarProgramas();
        LimparAdicionar();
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
        _controle.Executar(_controle.Coordenador.AplicarConfiguracaoAsync);
        _controle.AplicarInicioComWindows();
        Close();
    }
}
