using System.Collections.Concurrent;
using Gravador.Nucleo;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Gravador.Windows;

public sealed class FabricaFontes(VigiaAudio vigia) : IFabricaFontes
{
    private static readonly PropertyKey Barramento = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);

    // Processos em que o Windows recusou a captura isolada; para eles vale a saída inteira.
    private readonly ConcurrentDictionary<uint, bool> _semCapturaIsolada = new();

    public event Action<string>? Aviso;

    public string? Chave(OrigemAudio origem, ProgramaAlvo? alvo)
    {
        switch (origem.Tipo)
        {
            case TipoOrigem.MicrofoneDoPrograma:
                return alvo is null ? vigia.MicrofonePadrao : DispositivoEmUso(Fluxo.Microfone, alvo);
            case TipoOrigem.SomDoPrograma when alvo is not null:
                if (Raiz(alvo) is not { } pid) return null;
                return _semCapturaIsolada.ContainsKey(pid) ? DispositivoEmUso(Fluxo.Som, alvo) : $"app:{pid}";
            case TipoOrigem.SomDoPrograma:
                return vigia.SaidaPadrao;
            default:
                return origem.DispositivoId;
        }
    }

    public string Nome(OrigemAudio origem, ProgramaAlvo? alvo) => origem.Tipo switch
    {
        TipoOrigem.MicrofoneDoPrograma => "Microfone",
        TipoOrigem.SomDoPrograma => alvo?.Nome ?? "Computador",
        _ => origem.Nome ?? "Dispositivo",
    };

    public TimeSpan Tolerancia(OrigemAudio origem, ProgramaAlvo? alvo)
    {
        // Fones Bluetooth caem e voltam sozinhos.
        var bluetooth = false;
        try
        {
            if ((Chave(origem, alvo) ?? vigia.MicrofonePadrao) is { } id && !id.StartsWith("app:", StringComparison.Ordinal))
            {
                using var enumerador = new MMDeviceEnumerator();
                using var dispositivo = enumerador.GetDevice(id);
                bluetooth = dispositivo.Properties.TryGetValue<string>(Barramento, out var barramento) && barramento?.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) == true;
            }
        }
        catch (Exception) { /* dispositivo removido */ }
        return TimeSpan.FromSeconds(bluetooth ? 8 : 3);
    }

    public async Task<IFonteAudio> CriarAsync(OrigemAudio origem, ProgramaAlvo? alvo)
    {
        var som = origem.Tipo is TipoOrigem.SomDoPrograma or TipoOrigem.Saida;
        if (origem.Tipo == TipoOrigem.SomDoPrograma && alvo is not null && Raiz(alvo) is { } pid && !_semCapturaIsolada.ContainsKey(pid))
        {
            try
            {
                return new FonteWasapi(await new WasapiRecorderBuilder()
                    .WithProcessLoopback(pid, ProcessLoopbackMode.IncludeTargetProcessTree).WithFormat(FonteWasapi.Formato).BuildAsync(), null);
            }
            catch (Exception)
            {
                _semCapturaIsolada[pid] = true;
                Aviso?.Invoke($"Não foi possível separar o som do {alvo.Nome}. Gravando tudo o que toca na saída.");
            }
        }

        var id = origem.Tipo is TipoOrigem.Microfone or TipoOrigem.Saida ? origem.DispositivoId
            : alvo is null ? null : DispositivoEmUso(som ? Fluxo.Som : Fluxo.Microfone, alvo);
        id ??= som ? vigia.SaidaPadrao : vigia.MicrofonePadrao;
        if (id is null) throw new IOException(som ? "Nenhuma saída de som disponível." : "Nenhum microfone disponível.");

        using var enumerador = new MMDeviceEnumerator();
        var dispositivo = enumerador.GetDevice(id);
        try
        {
            var construtor = new WasapiRecorderBuilder().WithDevice(dispositivo).WithFormat(FonteWasapi.Formato);
            if (som) construtor = construtor.WithLoopbackCapture();
            return new FonteWasapi(construtor.Build(), dispositivo);
        }
        catch
        {
            dispositivo.Dispose();
            throw;
        }
    }

    private string? DispositivoEmUso(Fluxo fluxo, ProgramaAlvo alvo) =>
        vigia.Sessoes.FirstOrDefault(s => s.ProgramaId == alvo.Id && s.Fluxo == fluxo && s.Ativa)?.DispositivoId;

    private uint? Raiz(ProgramaAlvo alvo)
    {
        var processos = ArvoreProcessos.DoSistema();
        // Entre várias cópias do programa, vale a que está usando o microfone ou o som.
        var sessao = vigia.Sessoes.Where(s => s.ProgramaId == alvo.Id && s.Ativa).OrderBy(s => s.Fluxo).FirstOrDefault();
        var raiz = sessao is null ? null : processos.Raiz(sessao.Pid, alvo.Id);
        return raiz ?? processos.RaizDoPrograma(alvo.Id);
    }
}
