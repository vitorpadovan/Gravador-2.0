using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace Gravador.Nucleo;

public sealed class GravacaoVaziaException() : Exception("A gravação não recebeu nenhum som.");

/// <summary>Transforma a sessão em disco na pasta final.</summary>
public sealed class Montador(string ffmpeg)
{
    /// <returns>A pasta final. A sessão só é excluída depois do sucesso.</returns>
    public async Task<string> MontarAsync(SessaoEmDisco sessao)
    {
        var faixas = sessao.Dados.Faixas.Where(f => File.Exists(Path.Combine(sessao.Pasta, f.Arquivo))).ToList();
        if (IgualarDuracoes(sessao, faixas) == 0)
        {
            sessao.Excluir();
            throw new GravacaoVaziaException();
        }

        var saida = Path.Combine(sessao.Pasta, "saida");
        if (Directory.Exists(saida)) Directory.Delete(saida, recursive: true); // sobra de uma tentativa anterior
        Directory.CreateDirectory(saida);
        await ExecutarAsync(sessao.Pasta, Argumentos(faixas));

        var nome = NomePasta.Criar(sessao.Dados.Inicio, sessao.Dados.Titulo, sessao.Dados.Programa);
        var destino = await Task.Run(() => Publicacao.Publicar(saida, sessao.Dados.PastaBase, nome));
        sessao.Excluir();
        return destino;
    }

    /// <summary>Após uma queda, as trilhas param em pontos diferentes e podem ter um quadro incompleto.</summary>
    private static long IgualarDuracoes(SessaoEmDisco sessao, List<DadosFaixa> faixas)
    {
        var arquivos = faixas.Select(f => new FileInfo(Path.Combine(sessao.Pasta, f.Arquivo))).ToList();
        var quadros = arquivos.Count == 0 ? 0 : arquivos.Max(a => a.Length / Pcm.BytesPorQuadro);
        foreach (var arquivo in arquivos)
        {
            using var f = arquivo.OpenWrite();
            f.SetLength(f.Length / Pcm.BytesPorQuadro * Pcm.BytesPorQuadro);
            f.SetLength(quadros * Pcm.BytesPorQuadro); // o NTFS completa com zeros, que são silêncio
        }
        return quadros;
    }

    private static List<string> Argumentos(List<DadosFaixa> faixas)
    {
        List<string> a = ["-hide_banner", "-loglevel", "error", "-nostdin", "-y"];
        foreach (var f in faixas) a.AddRange(["-f", "s24le", "-ar", $"{Pcm.Taxa}", "-ac", $"{Pcm.Canais}", "-i", f.Arquivo]);

        string[] flac = ["-c:a", "flac", "-sample_fmt", "s32", "-bits_per_raw_sample", "24"];
        var entradas = string.Concat(faixas.Select((_, i) => $"[{i}:a]"));
        a.AddRange(["-filter_complex",
            $"{entradas}amix=inputs={faixas.Count}:duration=longest:normalize=0,alimiter=limit=0.95:level=false:latency=1[mistura]"]);

        a.AddRange(["-map", "[mistura]"]);
        for (var i = 0; i < faixas.Count; i++) a.AddRange(["-map", $"{i}:a"]);
        a.AddRange(flac);
        a.AddRange(["-metadata:s:a:0", "title=Mistura", "-disposition:a:0", "default"]);
        for (var i = 0; i < faixas.Count; i++) a.AddRange([$"-metadata:s:a:{i + 1}", $"title={faixas[i].Nome}", $"-disposition:a:{i + 1}", "0"]);
        a.Add(Path.Combine("saida", "gravacao.mkv"));

        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < faixas.Count; i++)
        {
            var nome = NomePasta.NomeArquivo(faixas[i].Nome);
            var unico = nome;
            for (var n = 2; !usados.Add(unico); n++) unico = string.Create(CultureInfo.InvariantCulture, $"{nome} ({n})");
            a.AddRange(["-map", $"{i}:a", .. flac, Path.Combine("saida", unico + ".flac")]);
        }
        return a;
    }

    private async Task ExecutarAsync(string pasta, List<string> argumentos)
    {
        var inicio = new ProcessStartInfo(ffmpeg, argumentos)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, WorkingDirectory = pasta };
        try
        {
            using var processo = Process.Start(inicio) ?? throw new IOException("Não foi possível iniciar o FFmpeg.");
            // Não disputar processador com a próxima reunião.
            try { processo.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            var erro = await processo.StandardError.ReadToEndAsync();
            await processo.WaitForExitAsync();
            if (processo.ExitCode != 0) throw new IOException("O FFmpeg não conseguiu montar a gravação: " + erro.Trim());
        }
        catch (Win32Exception e) { throw new IOException("O FFmpeg não foi encontrado: " + ffmpeg, e); }
    }
}
