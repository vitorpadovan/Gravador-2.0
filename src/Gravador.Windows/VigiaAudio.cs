using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Gravador.Windows;

public enum Fluxo { Microfone, Som }

public sealed record SessaoAudio(uint Pid, string? ProgramaId, Fluxo Fluxo, string DispositivoId, bool Ativa);

/// <param name="ModoChamada">Abrir este dispositivo passa um fone Bluetooth para o modo de chamada, com som pior.</param>
public sealed record Dispositivo(string Id, string Nome, bool ModoChamada = false);

/// <summary>
/// Acompanha quais programas usam microfone e som. O Windows avisa das mudanças;
/// a conferência periódica cobre um aviso que se perca.
/// </summary>
public sealed class VigiaAudio : IDisposable
{
    private static readonly TimeSpan Conferencia = TimeSpan.FromSeconds(5);

    private static readonly PropertyKey Barramento = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 24);

    private readonly MMDeviceEnumerator _enumerador = new();
    private readonly MMDeviceNotificationClient _avisosDeDispositivo;
    private readonly Dictionary<string, Ponto> _pontos = [];
    private readonly AutoResetEvent _sinal = new(false);
    private readonly Thread _thread;
    private volatile bool _dispositivosMudaram = true, _fim;
    private volatile IReadOnlyList<SessaoAudio> _sessoes = [];
    private volatile IReadOnlyList<Dispositivo> _microfones = [], _saidas = [];
    private volatile string? _microfonePadrao, _saidaPadrao;
    private volatile IReadOnlySet<string> _programas = new HashSet<string>();

    public VigiaAudio()
    {
        Consultar();
        _avisosDeDispositivo = _enumerador.CreateNotificationClient(false);
        _avisosDeDispositivo.DeviceAdded += (_, _) => DispositivosMudaram();
        _avisosDeDispositivo.DeviceRemoved += (_, _) => DispositivosMudaram();
        _avisosDeDispositivo.DeviceStateChanged += (_, _) => DispositivosMudaram();
        _avisosDeDispositivo.DefaultDeviceChanged += (_, _) => DispositivosMudaram();
        _thread = new Thread(Vigiar) { IsBackground = true, Name = "Vigia de áudio" };
        _thread.Start();
    }

    /// <summary>Sessões ou dispositivos mudaram. Chega em uma thread própria.</summary>
    public event Action? Mudou;
    public event Action<Exception>? Erro;

    public IReadOnlySet<string> Programas { get => _programas; set { _programas = value; _sinal.Set(); } }
    public IReadOnlyList<SessaoAudio> Sessoes => _sessoes;
    public IReadOnlyList<Dispositivo> Microfones => _microfones;
    public IReadOnlyList<Dispositivo> Saidas => _saidas;
    public string? MicrofonePadrao => _microfonePadrao;
    public string? SaidaPadrao => _saidaPadrao;
    public bool TemMicrofone => _microfonePadrao is not null;
    public bool TemSaida => _saidaPadrao is not null;

    private void Vigiar()
    {
        while (!_fim)
        {
            _sinal.WaitOne(Conferencia);
            if (_fim) return;
            try { if (Consultar()) Mudou?.Invoke(); }
            catch (Exception e) { _dispositivosMudaram = true; Erro?.Invoke(e); }
        }
    }

    private bool Consultar()
    {
        var mudou = false;
        if (_dispositivosMudaram)
        {
            _dispositivosMudaram = false;
            AtualizarDispositivos();
            mudou = true;
        }

        var ativas = _pontos.Values.SelectMany(p => p.Ler()).Where(s => s.Pid != 0 && s.Pid != Environment.ProcessId).ToList();
        var processos = ativas.Count == 0 ? null : ArvoreProcessos.DoSistema();
        var sessoes = ativas.Select(s => s with { ProgramaId = processos!.Resolver(s.Pid, _programas) })
            .Distinct().OrderBy(s => s.Pid).ThenBy(s => s.DispositivoId, StringComparer.Ordinal).ThenBy(s => s.Ativa).ToList();
        if (!mudou && sessoes.SequenceEqual(_sessoes)) return false;
        _sessoes = sessoes;
        return true;
    }

    private void AtualizarDispositivos()
    {
        var vistos = new HashSet<string>();
        List<Dispositivo> microfones = [], saidas = [];
        foreach (var fluxo in new[] { DataFlow.Capture, DataFlow.Render })
        {
            foreach (var dispositivo in _enumerador.EnumerateAudioEndPoints(fluxo, DeviceState.Active))
            {
                vistos.Add(dispositivo.ID);
                (fluxo == DataFlow.Capture ? microfones : saidas).Add(new(dispositivo.ID, dispositivo.FriendlyName, UsaModoChamada(dispositivo, fluxo)));
                if (_pontos.ContainsKey(dispositivo.ID)) dispositivo.Dispose();
                else _pontos[dispositivo.ID] = new Ponto(dispositivo, fluxo == DataFlow.Capture ? Fluxo.Microfone : Fluxo.Som, () => _sinal.Set());
            }
        }
        foreach (var id in _pontos.Keys.Where(id => !vistos.Contains(id)).ToList())
        {
            _pontos[id].Dispose();
            _pontos.Remove(id);
        }
        _microfones = microfones;
        _saidas = saidas;
        _microfonePadrao = Padrao(DataFlow.Capture);
        _saidaPadrao = Padrao(DataFlow.Render);
    }

    // A saída de música do fone (BTHENUM) não troca o modo; o microfone e a saída "mãos livres" (BTHHFENUM) trocam.
    private static bool UsaModoChamada(MMDevice dispositivo, DataFlow fluxo)
    {
        try
        {
            return dispositivo.Properties.TryGetValue<string>(Barramento, out var barramento)
                && barramento?.StartsWith(fluxo == DataFlow.Capture ? "BTH" : "BTHHF", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception) { return false; /* dispositivo removido durante a leitura */ }
    }

    private string? Padrao(DataFlow fluxo)
    {
        // "Comunicações" é o dispositivo que o Windows destina a chamadas.
        if (!_enumerador.TryGetDefaultAudioEndpoint(fluxo, fluxo == DataFlow.Capture ? Role.Communications : Role.Multimedia, out var dispositivo)) return null;
        using (dispositivo) return dispositivo!.ID;
    }

    private void DispositivosMudaram() { _dispositivosMudaram = true; _sinal.Set(); }

    public void Dispose()
    {
        _fim = true;
        _sinal.Set();
        _thread.Join(TimeSpan.FromSeconds(3));
        _avisosDeDispositivo.Dispose();
        foreach (var ponto in _pontos.Values) ponto.Dispose();
        _enumerador.Dispose();
    }

    /// <summary>Um dispositivo e as sessões abertas nele. Só a thread do vigia chama <see cref="Ler"/>.</summary>
    private sealed class Ponto : IDisposable
    {
        private readonly MMDevice _dispositivo;
        private readonly AudioSessionManager _gerenciador;
        private readonly Fluxo _fluxo;
        private readonly string _id;
        private readonly Action _avisar;
        private readonly Dictionary<string, (AudioSessionControl Sessao, Ouvinte Ouvinte)> _sessoes = [];

        public Ponto(MMDevice dispositivo, Fluxo fluxo, Action avisar)
        {
            (_dispositivo, _fluxo, _avisar, _id) = (dispositivo, fluxo, avisar, dispositivo.ID);
            _gerenciador = dispositivo.AudioSessionManager;
            _gerenciador.OnSessionCreated += (_, _) => _avisar();
        }

        public List<SessaoAudio> Ler()
        {
            _gerenciador.RefreshSessions();
            var abertas = new HashSet<string>();
            var lista = _gerenciador.Sessions;
            for (var i = 0; i < lista.Count; i++)
            {
                var sessao = lista[i];
                var chave = sessao.GetSessionInstanceIdentifier;
                abertas.Add(chave);
                if (_sessoes.ContainsKey(chave)) { sessao.Dispose(); continue; }
                var ouvinte = new Ouvinte(_avisar);
                sessao.RegisterEventClient(ouvinte);
                _sessoes[chave] = (sessao, ouvinte);
            }

            var lidas = new List<SessaoAudio>();
            foreach (var (chave, (sessao, _)) in _sessoes.ToList())
            {
                var estado = sessao.State;
                if (estado == AudioSessionState.AudioSessionStateExpired || !abertas.Contains(chave)) Soltar(chave);
                else lidas.Add(new(sessao.GetProcessID, null, _fluxo, _id, estado == AudioSessionState.AudioSessionStateActive));
            }
            return lidas;
        }

        private void Soltar(string chave)
        {
            var (sessao, ouvinte) = _sessoes[chave];
            _sessoes.Remove(chave);
            try { sessao.UnRegisterEventClient(ouvinte); sessao.Dispose(); } catch (Exception) { /* a sessão já acabou */ }
        }

        public void Dispose()
        {
            foreach (var chave in _sessoes.Keys.ToList()) Soltar(chave);
            _gerenciador.Dispose();
            _dispositivo.Dispose();
        }
    }

    private sealed class Ouvinte(Action avisar) : IAudioSessionEventsHandler
    {
        public void OnStateChanged(AudioSessionState estado) => avisar();
        public void OnSessionDisconnected(AudioSessionDisconnectReason motivo) => avisar();
        public void OnVolumeChanged(float volume, bool mudo) { }
        public void OnDisplayNameChanged(string nome) { }
        public void OnIconPathChanged(string caminho) { }
        public void OnChannelVolumeChanged(uint canais, nint volumes, uint canal) { }
        public void OnGroupingParamChanged(ref Guid grupo) { }
    }
}
