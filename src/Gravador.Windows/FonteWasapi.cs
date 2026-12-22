using System.Runtime.InteropServices;
using Gravador.Nucleo;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Gravador.Windows;

internal sealed class FonteWasapi : IFonteAudio
{
    internal static readonly WaveFormat Formato = WaveFormat.CreateIeeeFloatWaveFormat(Pcm.Taxa, Pcm.Canais);
    private readonly WasapiRecorder _gravador;
    private readonly MMDevice? _dispositivo;
    private volatile bool _descartada;

    public FonteWasapi(WasapiRecorder gravador, MMDevice? dispositivo)
    {
        (_gravador, _dispositivo) = (gravador, dispositivo);
        _gravador.DataAvailable += Receber;
        _gravador.RecordingStopped += (_, e) => { if (!_descartada) Interrompida?.Invoke(e.Exception); };
    }

    public event BlocoRecebido? Bloco;
    public event Action<Exception?>? Interrompida;
    public void Iniciar() => _gravador.StartRecording();

    private void Receber(ReadOnlySpan<byte> bytes, AudioClientBufferFlags sinais, long posicao, long qpc)
    {
        if (_descartada || bytes.IsEmpty) return;
        var amostras = MemoryMarshal.Cast<byte, float>(bytes);
        // Neste caso o conteúdo do bloco não é confiável, só a duração.
        if (sinais.HasFlag(AudioClientBufferFlags.Silent)) amostras = new float[amostras.Length];
        var instante = qpc <= 0 || sinais.HasFlag(AudioClientBufferFlags.TimestampError)
            ? RelogioWindows.Agora() - Pcm.Duracao(amostras.Length / Pcm.Canais)
            : TimeSpan.FromTicks(qpc); // unidades de 100 ns
        Bloco?.Invoke(amostras, instante);
    }

    public async ValueTask DisposeAsync()
    {
        _descartada = true;
        await _gravador.DisposeAsync();
        _dispositivo?.Dispose();
    }
}
