using System.Text.Json;

namespace Gravador.Nucleo;

/// <param name="Arquivo">Nome do arquivo dentro da pasta da gravação.</param>
public sealed record FaixaPronta(string Nome, string Arquivo);

public sealed class PedidoTranscricao
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Pasta { get; set; } = "";
    public List<FaixaPronta> Faixas { get; set; } = [];
    public int Falhas { get; set; }

    // Preenchidos na hora de transcrever, com a configuração do momento.
    public string Modelo { get; set; } = "";
    public string Detector { get; set; } = "";
    /// <summary>Nulo detecta o idioma.</summary>
    public string? Idioma { get; set; }
    public bool SoProcessador { get; set; }

    /// <returns>Nulo se o arquivo não puder ser lido.</returns>
    public static PedidoTranscricao? Ler(string arquivo)
    {
        try { return JsonSerializer.Deserialize<PedidoTranscricao>(File.ReadAllText(arquivo)) is { Pasta: not null, Faixas: not null } p ? p : null; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Salvar(string arquivo)
    {
        File.WriteAllText(arquivo + ".novo", JsonSerializer.Serialize(this, Json));
        File.Move(arquivo + ".novo", arquivo, overwrite: true);
    }
}

/// <summary>A mensagem pode ser mostrada ao usuário.</summary>
public sealed class TranscricaoException(string mensagem) : Exception(mensagem);

/// <summary>Gravações prontas à espera de transcrição. Uma por vez; o que faltar continua na próxima abertura.</summary>
/// <param name="preparar">Preenche modelo e opções. Falso quando ainda não há modelo.</param>
/// <param name="transcrever">Recebe o arquivo do pedido e o pedido.</param>
public sealed class FilaTranscricao(string raiz, Func<PedidoTranscricao, bool> preparar,
    Func<string, PedidoTranscricao, IProgress<int>, CancellationToken, Task> transcrever, Registro registro) : IAsyncDisposable
{
    private const int MaximoFalhas = 3;

    private readonly Lock _trava = new();
    private readonly CancellationTokenSource _fim = new();
    private readonly HashSet<string> _adiados = []; // falharam nesta abertura
    private Task _trabalho = Task.CompletedTask;
    private bool _trabalhando, _repetir;
    private volatile int _progresso = -1;

    public event Action? Mudou;
    public event Action<string>? Aviso;
    /// <summary>A transcrição ficou pronta na pasta informada.</summary>
    public event Action<string>? Pronta;

    /// <summary>De 0 a 100. Nulo quando não há nada sendo transcrito.</summary>
    public int? Progresso => _progresso is >= 0 and var p ? p : null;

    public void Adicionar(string pasta, IReadOnlyList<FaixaPronta> faixas)
    {
        try
        {
            Directory.CreateDirectory(raiz);
            // O horário no nome mantém a ordem de chegada.
            new PedidoTranscricao { Pasta = pasta, Faixas = [.. faixas] }.Salvar(Path.Combine(raiz, $"{DateTime.UtcNow.Ticks:D20}-{Guid.NewGuid():N}.json"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            registro.Escrever("Falha ao guardar o pedido de transcrição.", e);
            Aviso?.Invoke("A gravação foi salva, mas não será transcrita: não foi possível escrever no disco.");
            return;
        }
        Continuar();
    }

    /// <summary>Retoma o que estiver pendente. Chamar ao abrir e quando o modelo mudar.</summary>
    public void Continuar()
    {
        lock (_trava)
        {
            if (_fim.IsCancellationRequested) return;
            if (_trabalhando) { _repetir = true; return; }
            _trabalhando = true;
            _trabalho = Task.Run(TrabalharAsync);
        }
    }

    public Task AguardarAsync() { lock (_trava) return _trabalho; }

    public async ValueTask DisposeAsync()
    {
        lock (_trava) _fim.Cancel();
        await AguardarAsync();
    }

    private async Task TrabalharAsync()
    {
        while (true)
        {
            try { while (!_fim.IsCancellationRequested && Proximo() is var (arquivo, pedido)) await TratarAsync(arquivo, pedido); }
            catch (OperationCanceledException) when (_fim.IsCancellationRequested) { registro.Escrever("Transcrição interrompida; continua ao abrir."); }
            catch (Exception e) { registro.Escrever("Falha na fila de transcrição.", e); }
            if (_progresso >= 0) { _progresso = -1; Mudou?.Invoke(); }
            lock (_trava)
            {
                if (_repetir && !_fim.IsCancellationRequested) { _repetir = false; continue; }
                _trabalhando = false;
                return;
            }
        }
    }

    private (string Arquivo, PedidoTranscricao Pedido)? Proximo()
    {
        if (!Directory.Exists(raiz)) return null;
        foreach (var arquivo in Directory.GetFiles(raiz, "*.json").Order(StringComparer.Ordinal).Where(a => !_adiados.Contains(a)))
        {
            if (PedidoTranscricao.Ler(arquivo) is not { } pedido) { _adiados.Add(arquivo); continue; }
            if (!Directory.Exists(pedido.Pasta))
            {
                registro.Escrever("A gravação à espera de transcrição não existe mais.");
                File.Delete(arquivo);
                continue;
            }
            return preparar(pedido) ? (arquivo, pedido) : null;
        }
        return null;
    }

    private async Task TratarAsync(string arquivo, PedidoTranscricao pedido)
    {
        try
        {
            registro.Escrever("Transcrevendo uma gravação.");
            try { await TentarAsync(arquivo, pedido); }
            catch (Exception e) when (e is not OperationCanceledException && !pedido.SoProcessador)
            {
                // Costuma ser falta de memória na placa de vídeo, em uso por outros programas.
                registro.Escrever("Falha ao transcrever; nova tentativa só com o processador.", e);
                pedido.SoProcessador = true;
                await TentarAsync(arquivo, pedido);
            }
            File.Delete(arquivo);
            registro.Escrever("Transcrição pronta.");
            Pronta?.Invoke(pedido.Pasta);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            registro.Escrever("Falha ao transcrever.", e);
            _adiados.Add(arquivo);
            pedido.Falhas++;
            var desistir = pedido.Falhas >= MaximoFalhas;
            if (desistir) File.Delete(arquivo); else pedido.Salvar(arquivo);
            var motivo = e is TranscricaoException ? " " + e.Message : "";
            Aviso?.Invoke("Não foi possível transcrever a gravação, que continua salva." + motivo + (desistir ? "" : " Uma nova tentativa será feita ao abrir o Gravador."));
        }
    }

    private async Task TentarAsync(string arquivo, PedidoTranscricao pedido)
    {
        pedido.Salvar(arquivo);
        Informar(0);
        await transcrever(arquivo, pedido, new Direto(Informar), _fim.Token);
    }

    private void Informar(int valor)
    {
        if (_progresso == valor) return;
        _progresso = valor;
        Mudou?.Invoke();
    }

    private sealed class Direto(Action<int> acao) : IProgress<int> { public void Report(int valor) => acao(valor); }
}
