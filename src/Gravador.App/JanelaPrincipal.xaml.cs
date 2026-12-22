using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Gravador.Nucleo;
using Gravador.Windows;

namespace Gravador.App;

internal partial class JanelaPrincipal : Window
{
    private static readonly Brush Vermelho = Congelar(226, 61, 61), Amarelo = Congelar(226, 160, 40), Cinza = Congelar(150, 150, 150);

    private readonly Controle _controle;
    private readonly DispatcherTimer _niveis = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Previa _previa;
    private readonly Dictionary<OrigemAudio, ProgressBar> _medidores = [];
    private bool _preenchendo;
    private string _montado = "";

    public JanelaPrincipal(Controle controle)
    {
        _controle = controle;
        _previa = new Previa(controle.Fabrica);
        InitializeComponent();
        _niveis.Tick += (_, _) => AtualizarNiveis();
        _controle.Vigia.Mudou += DispositivosMudaram;
        IsVisibleChanged += (_, _) => VisibilidadeMudou();
        StateChanged += (_, _) => VisibilidadeMudou();
    }

    private Coordenador C => _controle.Coordenador;
    private bool Gravando => C.Estado != EstadoGravador.Esperando;
    private bool AVista => IsVisible && WindowState != WindowState.Minimized;

    public void Mostrar(bool ativar)
    {
        ShowActivated = ativar;
        if (!IsVisible)
        {
            Show();
            var area = SystemParameters.WorkArea;
            (Left, Top) = (area.Right - ActualWidth - 16, area.Top + 16);
        }
        if (WindowState == WindowState.Minimized && ativar) WindowState = WindowState.Normal;
        if (ativar) Activate();
        else
        {
            // Aparece sobre a reunião sem tirar o foco dela.
            Topmost = true;
            Topmost = false;
        }
        AtualizarEstado();
    }

    public void AtualizarEstado()
    {
        var estado = C.Estado;
        BotaoGravar.Visibility = Gravando ? Visibility.Collapsed : Visibility.Visible;
        BotaoPausar.Visibility = BotaoParar.Visibility = BotaoDescartar.Visibility = Gravando ? Visibility.Visible : Visibility.Collapsed;
        BotaoConfigurar.Visibility = Gravando ? Visibility.Collapsed : Visibility.Visible;
        Luz.Fill = estado switch { EstadoGravador.Gravando => Vermelho, EstadoGravador.Esperando => Cinza, _ => Amarelo };
        Situacao.Text = estado switch
        {
            EstadoGravador.Gravando => C.Programa is { } p ? $"Gravando · {p.Nome}" : "Gravando",
            EstadoGravador.Pausado => "Em pausa",
            EstadoGravador.Encerrando => "Reunião encerrada, finalizando",
            _ => C.Montando > 0 ? "Salvando a gravação anterior" : "Esperando uma reunião",
        };
        var rotulo = estado == EstadoGravador.Pausado ? "Continuar" : "Pausar";
        BotaoPausar.Content = estado == EstadoGravador.Pausado ? "\uE768" : "\uE769";
        BotaoPausar.ToolTip = rotulo;
        System.Windows.Automation.AutomationProperties.SetName(BotaoPausar, rotulo);
        BotaoPausar.IsEnabled = estado != EstadoGravador.Encerrando;
        MostrarTempo();
        MostrarJanela();
        MontarItens();
    }

    public void MostrarMensagem(string texto)
    {
        Mensagem.Inlines.Clear();
        Mensagem.Inlines.Add(new Run(texto));
        Mensagem.Visibility = Visibility.Visible;
    }

    public void MostrarSalva(string pasta)
    {
        MostrarMensagem("Salva em ");
        var link = new Hyperlink(new Run(Path.GetFileName(pasta))) { ToolTip = "Abrir a pasta" };
        link.Click += (_, _) =>
        {
            if (Directory.Exists(pasta)) Process.Start(new ProcessStartInfo(pasta) { UseShellExecute = true });
            else MostrarMensagem("A pasta não existe mais.");
        };
        Mensagem.Inlines.Add(link);
    }

    private void Gravar(object sender, RoutedEventArgs e) { Mensagem.Visibility = Visibility.Collapsed; _controle.Executar(C.GravarAsync); }
    private void Pausar(object sender, RoutedEventArgs e) => _controle.Executar(C.PausarOuContinuarAsync);
    private void Parar(object sender, RoutedEventArgs e) => _controle.Executar(C.PararAsync);
    private void Configurar(object sender, RoutedEventArgs e) => _controle.AbrirConfiguracoes();

    private void Descartar(object sender, RoutedEventArgs e)
    {
        var sessao = C.Faixas;
        if (MessageBox.Show(this, "Descartar esta gravação? Ela será apagada e não poderá ser recuperada.", "Gravador",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        // A reunião pode ter acabado, e outra começado, com a pergunta aberta.
        if (C.Faixas.Count > 0 && sessao.Count > 0 && ReferenceEquals(C.Faixas[0], sessao[0])) _controle.Executar(C.DescartarAsync);
        else MostrarMensagem("Essa gravação já tinha terminado e foi salva.");
    }

    private void ListarJanelas(object? sender, EventArgs e)
    {
        _preenchendo = true;
        try
        {
            Janelas.Items.Clear();
            foreach (var janela in Windows.Janelas.Listar(_controle.Vigia.Programas)) Janelas.Items.Add(CriarOpcao(janela));
            Janelas.SelectedItem = Janelas.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((JanelaAberta)i.Tag).Id == C.Janela?.Id);
        }
        finally { _preenchendo = false; }
    }

    private static ComboBoxItem CriarOpcao(JanelaAberta janela)
    {
        var titulo = NomePasta.LimparTitulo(janela.Titulo);
        return new ComboBoxItem { Content = new TextBlock { Text = titulo.Length > 0 ? titulo : janela.Titulo, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 290 }, Tag = janela, ToolTip = janela.Titulo };
    }

    private void JanelaEscolhida(object sender, SelectionChangedEventArgs e)
    {
        if (_preenchendo || Janelas.SelectedItem is not ComboBoxItem { Tag: JanelaAberta { Id: not 0 } janela }) return;
        _controle.Executar(() => C.EscolherJanelaAsync(janela));
    }

    private void MostrarJanela()
    {
        if (Janelas.IsDropDownOpen) return;
        var id = C.Janela?.Id ?? 0;
        if (Janelas.SelectedItem is ComboBoxItem { Tag: JanelaAberta atual } && atual.Id == id) return;
        _preenchendo = true;
        try
        {
            Janelas.Items.Clear();
            Janelas.Items.Add(C.Janela is { } janela ? CriarOpcao(janela)
                : new ComboBoxItem { Content = "Escolha a janela da reunião", Tag = new JanelaAberta(0, 0, "", "") });
            Janelas.SelectedIndex = 0;
        }
        finally { _preenchendo = false; }
    }

    private void MostrarOutros(object sender, RoutedEventArgs e) => MontarItens();
    private void DispositivosMudaram() => Dispatcher.BeginInvoke(MontarItens);

    private void MontarItens()
    {
        var marcados = Gravando ? C.Faixas.Where(f => f.Marcada).Select(f => f.Origem).ToHashSet() : [.. _controle.Config.Itens];
        OrigemAudio[] automaticos = [new(TipoOrigem.MicrofoneDoPrograma), new(TipoOrigem.SomDoPrograma)];
        var dispositivos = _controle.Vigia.Microfones.Select(d => new OrigemAudio(TipoOrigem.Microfone, d.Id, d.Nome))
            .Concat(_controle.Vigia.Saidas.Select(d => new OrigemAudio(TipoOrigem.Saida, d.Id, d.Nome)));
        var lista = automaticos.Concat(marcados).Concat(Mais.IsChecked == true ? dispositivos : []).DistinctBy(o => (o.Tipo, o.DispositivoId)).ToList();

        // Só refaz a lista quando ela muda, para não atrapalhar quem está clicando.
        var programa = C.Programa?.Nome;
        var montado = string.Join('\n', lista.Select(o => $"{o}{marcados.Any(m => (m.Tipo, m.DispositivoId) == (o.Tipo, o.DispositivoId))}")) + programa + Gravando;
        if (montado == _montado) return;
        _montado = montado;

        Itens.Children.Clear();
        _medidores.Clear();
        foreach (var origem in lista)
        {
            var marcado = marcados.FirstOrDefault(m => (m.Tipo, m.DispositivoId) == (origem.Tipo, origem.DispositivoId));
            var item = marcado ?? origem;
            var nome = item.Tipo switch
            {
                TipoOrigem.MicrofoneDoPrograma => programa is null ? "Microfone" : $"Microfone do {programa}",
                TipoOrigem.SomDoPrograma => programa is not null ? $"Som do {programa}" : Gravando ? "Som do computador" : "Som do programa",
                TipoOrigem.Saida => $"Tudo que toca em {item.Nome}",
                _ => item.Nome,
            };
            var caixa = new CheckBox { Content = new TextBlock { Text = nome, TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = marcado is not null, ToolTip = nome };
            caixa.Click += (_, _) => { var ligado = caixa.IsChecked == true; _controle.Executar(() => C.MarcarItemAsync(item, ligado)); };
            var linha = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            linha.ColumnDefinitions.Add(new ColumnDefinition());
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            linha.Children.Add(caixa);
            if (marcado is null) Grid.SetColumnSpan(caixa, 2);
            if (marcado is not null)
            {
                var medidor = new ProgressBar { Maximum = 1, Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(medidor, "Nível: " + nome);
                Grid.SetColumn(medidor, 1);
                linha.Children.Add(medidor);
                _medidores[item] = medidor;
            }
            Itens.Children.Add(linha);
        }
        AjustarPrevia();
    }

    private void VisibilidadeMudou()
    {
        _niveis.IsEnabled = AVista;
        AjustarPrevia();
    }

    private void AjustarPrevia()
    {
        IReadOnlyCollection<OrigemAudio> origens = AVista && !Gravando ? [.. _medidores.Keys] : [];
        _controle.Executar(() => _previa.DefinirAsync(origens));
    }

    private void AtualizarNiveis()
    {
        var faixas = C.Faixas;
        foreach (var (origem, medidor) in _medidores)
        {
            var pico = Gravando ? faixas.FirstOrDefault(f => f.Origem == origem)?.LerPico() ?? 0 : _previa.LerPico(origem);
            medidor.Value = Math.Max(Math.Sqrt(pico), medidor.Value * 0.7);
        }
        MostrarTempo();
    }

    private void MostrarTempo()
    {
        var t = C.Decorrido;
        Tempo.Text = $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        _niveis.Stop();
        _controle.Vigia.Mudou -= DispositivosMudaram;
        _controle.Executar(async () => await _previa.DisposeAsync());
    }

    private static SolidColorBrush Congelar(byte r, byte g, byte b)
    {
        var p = new SolidColorBrush(Color.FromRgb(r, g, b));
        p.Freeze();
        return p;
    }
}
