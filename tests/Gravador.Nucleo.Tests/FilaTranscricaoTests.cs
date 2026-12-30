namespace Gravador.Nucleo.Tests;

public sealed class FilaTranscricaoTests : IDisposable
{
    private readonly PastaTemporaria _pasta = new();
    private readonly List<(string Pasta, bool SoProcessador)> _feitas = [];
    private readonly List<string> _avisos = [], _prontas = [];
    private bool _temModelo = true;
    private Func<PedidoTranscricao, CancellationToken, Task> _transcrever = (_, _) => Task.CompletedTask;

    public void Dispose() => _pasta.Dispose();

    private FilaTranscricao Criar()
    {
        var f = new FilaTranscricao(_pasta.Em("transcricoes"), p => { p.Modelo = "m.bin"; return _temModelo; }, (arquivo, p, progresso, ct) =>
        {
            Assert.Equal("m.bin", PedidoTranscricao.Ler(arquivo)!.Modelo);
            lock (_feitas) _feitas.Add((p.Pasta, p.SoProcessador));
            progresso.Report(50);
            return _transcrever(p, ct);
        }, new Registro(_pasta.Em("registro.log")));
        f.Aviso += a => { lock (_avisos) _avisos.Add(a); };
        f.Pronta += p => { lock (_prontas) _prontas.Add(p); };
        return f;
    }

    private string Gravacao(string nome) => Directory.CreateDirectory(_pasta.Em(nome)).FullName;
    private int Pendentes => Directory.Exists(_pasta.Em("transcricoes")) ? Directory.GetFiles(_pasta.Em("transcricoes")).Length : 0;

    [Fact]
    public async Task Transcreve_e_esquece_o_pedido()
    {
        await using var fila = Criar();
        fila.Adicionar(Gravacao("um"), [new("Microfone", "microfone.flac")]);
        fila.Adicionar(Gravacao("dois"), [new("Microfone", "microfone.flac")]);
        await fila.AguardarAsync();
        Assert.Equal([_pasta.Em("um"), _pasta.Em("dois")], _prontas);
        Assert.Equal(0, Pendentes);
        Assert.Null(fila.Progresso);
        Assert.Empty(_avisos);
    }

    [Fact]
    public async Task Pendencia_continua_depois_de_reabrir()
    {
        var comecou = new TaskCompletionSource();
        _transcrever = async (_, ct) => { comecou.SetResult(); await Task.Delay(Timeout.Infinite, ct); };
        await using (var fila = Criar())
        {
            fila.Adicionar(Gravacao("um"), [new("Microfone", "microfone.flac")]);
            await comecou.Task;
        }
        Assert.Empty(_prontas);
        Assert.Equal(1, Pendentes);

        _transcrever = (p, _) => { Assert.Equal([new("Microfone", "microfone.flac")], p.Faixas); Assert.Equal(0, p.Falhas); return Task.CompletedTask; };
        await using var nova = Criar();
        nova.Continuar();
        await nova.AguardarAsync();
        Assert.Equal([_pasta.Em("um")], _prontas);
        Assert.Empty(_avisos);
    }

    [Fact]
    public async Task Falha_na_placa_tenta_o_processador()
    {
        _transcrever = (p, _) => p.SoProcessador ? Task.CompletedTask : throw new TranscricaoException("sem memória");
        await using var fila = Criar();
        fila.Adicionar(Gravacao("um"), [new("Microfone", "microfone.flac")]);
        await fila.AguardarAsync();
        Assert.Equal([false, true], _feitas.Select(f => f.SoProcessador));
        Assert.Single(_prontas);
        Assert.Empty(_avisos);
    }

    [Fact]
    public async Task Desiste_depois_de_tres_falhas()
    {
        _transcrever = (_, _) => throw new TranscricaoException("quebrou");
        for (var i = 1; i <= 3; i++)
        {
            await using var fila = Criar();
            if (i == 1) fila.Adicionar(Gravacao("um"), [new("Microfone", "microfone.flac")]); else fila.Continuar();
            await fila.AguardarAsync();
            Assert.Equal(i, _avisos.Count);
            Assert.Equal(i < 3 ? 1 : 0, Pendentes);
        }
        Assert.DoesNotContain("um", File.ReadAllText(_pasta.Em("registro.log")).Split(' ', '\n', '\\'));
    }

    [Fact]
    public async Task Pasta_apagada_some_da_fila()
    {
        await using var fila = Criar();
        fila.Adicionar(_pasta.Em("nao-existe"), [new("Microfone", "microfone.flac")]);
        await fila.AguardarAsync();
        Assert.Empty(_feitas);
        Assert.Empty(_avisos);
        Assert.Equal(0, Pendentes);
    }

    [Fact]
    public async Task Sem_modelo_a_pendencia_espera()
    {
        _temModelo = false;
        await using var fila = Criar();
        fila.Adicionar(Gravacao("um"), [new("Microfone", "microfone.flac")]);
        await fila.AguardarAsync();
        Assert.Empty(_feitas);
        Assert.Equal(1, Pendentes);
        _temModelo = true;
        fila.Continuar();
        await fila.AguardarAsync();
        Assert.Single(_prontas);
    }
}
