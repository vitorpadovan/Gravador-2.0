using System.Buffers;
using Microsoft.Win32.SafeHandles;

namespace Gravador.Nucleo;

/// <summary>
/// Áudio contínuo de uma faixa em disco. Não tem cabeçalho, então o arquivo
/// continua legível se o programa ou o PC cair no meio da gravação.
/// </summary>
public sealed class Trilha : IDisposable
{
    // Variações menores são da entrega dos blocos; corrigi-las causaria estalos.
    private const int Tolerancia = Pcm.Taxa * 40 / 1000;
    private static readonly byte[] Silencio = new byte[Pcm.BytesPorQuadro * 4096];

    private readonly SafeFileHandle _identificador;
    private readonly FileStream _arquivo;

    public Trilha(string arquivo)
    {
        _identificador = File.OpenHandle(arquivo, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
        _arquivo = new FileStream(_identificador, FileAccess.ReadWrite, 64 * 1024);
    }

    public long Quadros { get; private set; }

    public void Escrever(ReadOnlySpan<float> estereo, long quadroInicial)
    {
        var diferenca = quadroInicial - Quadros;
        if (diferenca > Tolerancia) Preencher(diferenca);
        else if (diferenca < -Tolerancia)
        {
            var ignorar = Math.Min(-diferenca, estereo.Length / Pcm.Canais);
            estereo = estereo[(int)(ignorar * Pcm.Canais)..];
        }
        if (estereo.IsEmpty) return;

        var bytes = ArrayPool<byte>.Shared.Rent(estereo.Length * 3);
        try
        {
            for (var i = 0; i < estereo.Length; i++)
            {
                var v = float.IsNaN(estereo[i]) ? 0 : (int)Math.Clamp(estereo[i] * 8388608.0, -8388608, 8388607);
                bytes[i * 3] = (byte)v;
                bytes[i * 3 + 1] = (byte)(v >> 8);
                bytes[i * 3 + 2] = (byte)(v >> 16);
            }
            _arquivo.Write(bytes, 0, estereo.Length * 3);
            Quadros += estereo.Length / Pcm.Canais;
        }
        finally { ArrayPool<byte>.Shared.Return(bytes); }
    }

    /// <summary>Deixa a faixa com a duração exata: completa com silêncio ou corta a sobra.</summary>
    public void Finalizar(long quadros)
    {
        if (quadros > Quadros) Preencher(quadros - Quadros);
        else if (quadros < Quadros)
        {
            _arquivo.SetLength(quadros * Pcm.BytesPorQuadro);
            _arquivo.Seek(0, SeekOrigin.End);
            Quadros = quadros;
        }
        Descarregar();
    }

    /// <summary>Entrega ao Windows o que ainda está na memória do programa.</summary>
    public void Descarregar() => _arquivo.Flush();

    /// <summary>Força a escrita física. Pode demorar; é seguro chamar enquanto outra thread escreve.</summary>
    public void SincronizarDisco() => RandomAccess.FlushToDisk(_identificador);

    private void Preencher(long quadros)
    {
        for (var faltam = quadros * Pcm.BytesPorQuadro; faltam > 0; faltam -= Silencio.Length)
            _arquivo.Write(Silencio, 0, (int)Math.Min(faltam, Silencio.Length));
        Quadros += quadros;
    }

    public void Dispose() => _arquivo.Dispose();
}
