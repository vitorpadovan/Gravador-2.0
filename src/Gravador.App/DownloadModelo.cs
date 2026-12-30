using System.IO;
using System.Net.Http;
using Gravador.Nucleo;

namespace Gravador.App;

/// <summary>Um download por vez. Continua com a janela de configurações fechada. Usar só na thread da tela.</summary>
internal sealed class DownloadModelo(ModelosWhisper modelos, Registro registro)
{
    private CancellationTokenSource? _cancelar;

    public event Action? Mudou;
    public event Action? Concluido;

    public bool Ativo => _cancelar is not null;
    public double Progresso { get; private set; }
    public string? Erro { get; private set; }

    public async void Iniciar(ModeloWhisper modelo)
    {
        if (Ativo) return;
        using var cancelar = _cancelar = new CancellationTokenSource();
        (Progresso, Erro) = (0, null);
        Mudou?.Invoke();
        var pronto = false;
        try
        {
            var progresso = new Progress<double>(p =>
            {
                // Um aviso por milésimo basta para a barra.
                if (_cancelar != cancelar || p - Progresso < 0.001) return;
                Progresso = p;
                Mudou?.Invoke();
            });
            await Task.Run(() => modelos.BaixarAsync(modelos.Faltando(modelo), progresso, cancelar.Token));
            pronto = true;
            registro.Escrever("Modelo do Whisper baixado.");
        }
        catch (OperationCanceledException) when (cancelar.IsCancellationRequested) { }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            registro.Escrever("Falha ao baixar o modelo do Whisper.", e);
            Erro = "Não foi possível baixar. Verifique a internet e o espaço em disco e tente de novo.";
        }
        finally { _cancelar = null; }
        Mudou?.Invoke();
        if (pronto) Concluido?.Invoke();
    }

    public void Cancelar() => _cancelar?.Cancel();
}
