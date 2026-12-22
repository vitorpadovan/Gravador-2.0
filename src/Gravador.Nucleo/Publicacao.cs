namespace Gravador.Nucleo;

public static class Publicacao
{
    /// <summary>
    /// Leva a pasta pronta para a pasta base sem sobrescrever nada. Em falha, a origem fica intacta.
    /// </summary>
    /// <param name="copiar">Nulo decide sozinho: copia quando a pasta base está em outro disco.</param>
    /// <returns>O caminho final.</returns>
    public static string Publicar(string origem, string pastaBase, string nome, bool? copiar = null)
    {
        origem = Path.GetFullPath(origem);
        pastaBase = Path.GetFullPath(pastaBase);
        Directory.CreateDirectory(pastaBase);

        var outroDisco = !string.Equals(Path.GetPathRoot(origem), Path.GetPathRoot(pastaBase), StringComparison.OrdinalIgnoreCase);
        if (!(copiar ?? outroDisco)) return Mover(origem, pastaBase, nome);

        // Copia com nome provisório para a pasta final nunca aparecer pela metade.
        var provisoria = Path.Combine(pastaBase, ".gravador-" + Guid.NewGuid().ToString("N"));
        string destino;
        try
        {
            Directory.CreateDirectory(provisoria);
            foreach (var arquivo in Directory.GetFiles(origem))
                File.Copy(arquivo, Path.Combine(provisoria, Path.GetFileName(arquivo)));
            destino = Mover(provisoria, pastaBase, nome);
        }
        catch
        {
            if (Directory.Exists(provisoria)) Directory.Delete(provisoria, recursive: true);
            throw;
        }
        Directory.Delete(origem, recursive: true);
        return destino;
    }

    private static string Mover(string origem, string pastaBase, string nome)
    {
        for (var n = 1; ; n++)
        {
            var destino = Path.Combine(pastaBase, n == 1 ? nome : $"{nome} ({n})");
            if (Path.Exists(destino)) continue;
            try
            {
                Directory.Move(origem, destino);
                return destino;
            }
            catch (IOException) when (Path.Exists(destino) && Directory.Exists(origem)) { /* criada nesse meio-tempo */ }
        }
    }
}
