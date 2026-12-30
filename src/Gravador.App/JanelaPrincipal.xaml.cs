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
    private bool _preenchendo, _todos;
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
            _ => C.Montando > 0 ? "Salvando a gravação anterior"
                : _controle.Fila.Progresso is { } p ? $"Transcrevendo a gravação anterior: {p}%" : "Esperando uma reunião",
        };
        Transcrever.IsChecked = C.Transcrever;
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

    public void MostrarSalva(string pasta, string texto = "Salva em ")
    {
        MostrarMensagem(texto);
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
    private void MarcarTranscrever(object sender, RoutedEventArgs e)
    {
        var ligado = Transcrever.IsChecked == true;
        Mensagem.Visibility = Visibility.Collapsed;
        _controle.Executar(() => C.MarcarTranscreverAsync(ligado));
    }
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

    private void MostrarOutros(object sender, RoutedEventArgs e)
    {
        _todos = !_todos;
        Mais.Content = _todos ? "Mostrar só os escolhidos" : "Mostrar todos os dispositivos";
        MontarItens();
    }

    private void DispositivosMudaram() => Dispatcher.BeginInvoke(MontarItens);

    /// <param name="Medir">Falso quando medir o nível abriria o canal de chamada de um fone Bluetooth.</param>
    private sealed record Linha(OrigemAudio Origem, bool Entrada, bool Marcada, string Nome, string? Detalhe, string? Aviso, bool Medir);

    private void MontarItens()
    {
        var marcados = Gravando ? C.Faixas.Where(f => f.Marcada).Select(f => f.Origem).ToHashSet() : [.. _controle.Config.Itens];
        OrigemAudio[] automaticos = [new(TipoOrigem.MicrofoneDoPrograma), new(TipoOrigem.SomDoPrograma)];
        var dispositivos = _controle.Vigia.Microfones.Select(d => new OrigemAudio(TipoOrigem.Microfone, d.Id, d.Nome))
            .Concat(_controle.Vigia.Saidas.Select(d => new OrigemAudio(TipoOrigem.Saida, d.Id, d.Nome)));
        var linhas = automaticos.Concat(marcados).Concat(_todos ? dispositivos : []).DistinctBy(o => (o.Tipo, o.DispositivoId))
            .Select(o => CriarLinha(o, marcados.FirstOrDefault(m => (m.Tipo, m.DispositivoId) == (o.Tipo, o.DispositivoId)))).ToList();

        // Só refaz a lista quando ela muda, para não atrapalhar quem está clicando.
        var montado = string.Join('\n', linhas) + Gravando;
        if (montado == _montado) return;
        _montado = montado;

        Itens.Children.Clear();
        _medidores.Clear();
        MontarGrupo("\uE720", "Microfones", "Entrada: a sua voz", linhas.Where(l => l.Entrada));
        MontarGrupo("\uE7F6", "Sons do computador", "Saída: o que você ouve", linhas.Where(l => !l.Entrada));
        AjustarPrevia();
    }

    private Linha CriarLinha(OrigemAudio origem, OrigemAudio? marcado)
    {
        var item = marcado ?? origem;
        var entrada = item.Tipo is TipoOrigem.MicrofoneDoPrograma or TipoOrigem.Microfone;
        var automatico = item.Tipo is TipoOrigem.MicrofoneDoPrograma or TipoOrigem.SomDoPrograma;
        var programa = C.Programa?.Nome;
        var id = !automatico ? item.DispositivoId : programa is not null ? null : entrada ? _controle.Vigia.MicrofonePadrao : _controle.Vigia.SaidaPadrao;
        var dispositivo = (entrada ? _controle.Vigia.Microfones : _controle.Vigia.Saidas).FirstOrDefault(d => d.Id == id);
        var chamada = dispositivo?.ModoChamada == true;

        var nome = !automatico ? Arrumar(item.Nome ?? "Dispositivo")
            : programa is not null ? (entrada ? $"Microfone do {programa}" : $"Som do {programa}")
            : Gravando ? (entrada ? "Microfone padrão" : "Som do computador")
            : entrada ? "Microfone da reunião" : "Som da reunião";
        var detalhes = new List<string>();
        if (automatico && programa is null)
            detalhes.Add((Gravando ? "Padrão do Windows: " : "Automático. Sem reunião: ") + (dispositivo is null ? "nenhum" : Arrumar(dispositivo.Nome)));
        if (!automatico && dispositivo is null) detalhes.Add("Desconectado");
        return new(item, entrada, marcado is not null, nome, detalhes.Count == 0 ? null : string.Join('\n', detalhes),
            chamada ? "Bluetooth: gravar por aqui piora o som do fone" : null, Gravando || !chamada);
    }

    // Alguns drivers preenchem o nome com espaços.
    private static string Arrumar(string nome) => string.Join(' ', nome.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private void MontarGrupo(string icone, string titulo, string explicacao, IEnumerable<Linha> linhas)
    {
        var cabecalho = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 4) };
        cabecalho.Children.Add(new TextBlock { Text = icone, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
        cabecalho.Children.Add(new TextBlock { Text = titulo, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        cabecalho.Children.Add(new TextBlock { Text = explicacao, FontSize = 12, Opacity = 0.7, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        Itens.Children.Add(cabecalho);
        foreach (var linha in linhas) Itens.Children.Add(MontarLinha(linha));
    }

    private Grid MontarLinha(Linha linha)
    {
        var (item, _, marcada, nome, detalhe, aviso, medir) = linha;
        var texto = new StackPanel();
        texto.Children.Add(new TextBlock { Text = nome, TextTrimming = TextTrimming.CharacterEllipsis });
        if (detalhe is not null) texto.Children.Add(new TextBlock { Text = detalhe, FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        var caixa = new CheckBox { Content = texto, IsChecked = marcada, ToolTip = nome };
        System.Windows.Automation.AutomationProperties.SetName(caixa, nome);
        var ajuda = string.Join('\n', new[] { detalhe, aviso }.OfType<string>());
        if (ajuda.Length > 0) System.Windows.Automation.AutomationProperties.SetHelpText(caixa, ajuda);
        caixa.Click += (_, _) => { var ligado = caixa.IsChecked == true; _controle.Executar(() => C.MarcarItemAsync(item, ligado)); };

        var grade = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        grade.ColumnDefinitions.Add(new ColumnDefinition());
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        grade.Children.Add(caixa);
        if (aviso is not null)
        {
            grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var faixa = MontarAviso(aviso);
            Grid.SetRow(faixa, 1);
            Grid.SetColumnSpan(faixa, 2);
            grade.Children.Add(faixa);
        }
        if (!marcada || !medir)
        {
            Grid.SetColumnSpan(caixa, 2);
            return grade;
        }
        var medidor = new ProgressBar { Maximum = 1, Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(medidor, "Nível: " + nome);
        Grid.SetColumn(medidor, 1);
        grade.Children.Add(medidor);
        _medidores[item] = medidor;
        return grade;
    }

    /// <summary>Faixa de cor cheia, para ser vista de longe nos temas claro e escuro.</summary>
    private static Border MontarAviso(string aviso)
    {
        var conteudo = new DockPanel();
        conteudo.Children.Add(new TextBlock { Text = "\uE7BA", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 22, Foreground = Brushes.Black, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        conteudo.Children.Add(new TextBlock { Text = aviso, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.Black, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        return new Border { Background = Amarelo, CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 4, 0, 6), Child = conteudo };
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
