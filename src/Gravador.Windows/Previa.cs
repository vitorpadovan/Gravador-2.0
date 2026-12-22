using Gravador.Nucleo;

namespace Gravador.Windows;

/// <summary>Mede o nível dos dispositivos antes de gravar. Só existe com a janela aberta; nada é guardado.</summary>
public sealed class Previa(IFabricaFontes fabrica) : IAsyncDisposable
{
    private sealed class Item { public IFonteAudio? Fonte; public float Pico; }

    private readonly SemaphoreSlim _ordem = new(1);
    private Dictionary<OrigemAudio, Item> _itens = [];

    public async Task DefinirAsync(IReadOnlyCollection<OrigemAudio> origens)
    {
        await _ordem.WaitAsync();
        try
        {
            var antigos = _itens;
            _itens = origens.Distinct().ToDictionary(o => o, o => antigos.GetValueOrDefault(o) ?? new Item());
            foreach (var (origem, item) in antigos)
                if (!_itens.ContainsKey(origem) && item.Fonte is { } f) await f.DisposeAsync();
            foreach (var (origem, item) in _itens.Where(i => i.Value.Fonte is null).ToList())
            {
                IFonteAudio? fonte = null;
                try
                {
                    fonte = await fabrica.CriarAsync(origem, null);
                    fonte.Bloco += (b, _) => item.Pico = Math.Max(item.Pico, Medidor.Pico(b));
                    fonte.Iniciar();
                    item.Fonte = fonte;
                }
                catch (Exception) { if (fonte is not null) await fonte.DisposeAsync(); }
            }
        }
        finally { _ordem.Release(); }
    }

    public float LerPico(OrigemAudio origem)
    {
        if (!_itens.TryGetValue(origem, out var item)) return 0;
        var pico = item.Pico;
        item.Pico = 0;
        return pico;
    }

    public async ValueTask DisposeAsync() => await DefinirAsync([]);
}
