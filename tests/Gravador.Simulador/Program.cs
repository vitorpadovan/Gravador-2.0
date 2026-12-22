// Faz o papel de um programa de reunião nos testes: abre o microfone, toca um tom baixo e mostra uma janela.
// Uso: Gravador.Simulador <segundos> [mic] [tom:<hz>] [janela:<título>]
using NAudio.CoreAudioApi;
using NAudio.Wave;

var duracao = TimeSpan.FromSeconds(double.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture));
using var microfone = args.Contains("mic") ? new WasapiRecorderBuilder().Build() : null;
if (microfone is not null)
{
    microfone.DataAvailable += (_, _, _, _) => { };
    microfone.StartRecording();
}

WasapiOut? saida = null;
if (Array.Find(args, a => a.StartsWith("tom:")) is { } tom)
{
    var hz = double.Parse(tom[4..], System.Globalization.CultureInfo.InvariantCulture);
    var quadros = (int)(48000 * (duracao.TotalSeconds + 1));
    var bytes = new byte[quadros * 4];
    for (var i = 0; i < quadros; i++)
    {
        var v = (short)(300 * Math.Sin(2 * Math.PI * hz * i / 48000));
        BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), v);
        BitConverter.TryWriteBytes(bytes.AsSpan(i * 4 + 2), v);
    }
    saida = new WasapiOut(AudioClientShareMode.Shared, 100);
    saida.Init(new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(48000, 16, 2)));
    saida.Play();
}

if (Array.Find(args, a => a.StartsWith("janela:")) is { } janela)
{
    var form = new Form { Text = janela[7..], Width = 320, Height = 200, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new(0, 0) };
    var relogio = new System.Windows.Forms.Timer { Interval = (int)duracao.TotalMilliseconds };
    relogio.Tick += (_, _) => form.Close();
    relogio.Start();
    form.ShowDialog();
}
else Thread.Sleep(duracao);

microfone?.StopRecording();
saida?.Dispose();
