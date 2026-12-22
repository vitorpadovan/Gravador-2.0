namespace Gravador.Nucleo;

/// <summary>
/// Converte instantes do relógio do Windows em posição na gravação, descontando as pausas.
/// Guarda os intervalos porque o áudio e a marca de fim chegam com horários no passado.
/// </summary>
public sealed class RelogioGravacao
{
    private readonly Lock _trava = new();
    private readonly List<(TimeSpan Inicio, TimeSpan? Fim)> _trechos = [];

    public void Iniciar(TimeSpan t)
    {
        lock (_trava)
        {
            if (_trechos.Count > 0) throw new InvalidOperationException("O relógio já foi iniciado.");
            _trechos.Add((t, null));
        }
    }

    public void Pausar(TimeSpan t)
    {
        lock (_trava)
        {
            if (_trechos is [.., { Fim: null } ultimo]) _trechos[^1] = (ultimo.Inicio, t);
        }
    }

    public void Retomar(TimeSpan t)
    {
        lock (_trava)
        {
            if (_trechos is [.., { Fim: not null }]) _trechos.Add((t, null));
        }
    }

    public bool Gravando(TimeSpan t)
    {
        lock (_trava) return _trechos.Exists(x => t >= x.Inicio && (x.Fim is null || t < x.Fim));
    }

    public long QuadroEm(TimeSpan t)
    {
        lock (_trava)
        {
            var total = TimeSpan.Zero;
            foreach (var (inicio, fim) in _trechos)
            {
                if (t <= inicio) break;
                total += (fim is { } f && f < t ? f : t) - inicio;
            }
            return Pcm.Quadros(total);
        }
    }
}
