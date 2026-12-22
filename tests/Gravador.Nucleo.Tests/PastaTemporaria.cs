namespace Gravador.Nucleo.Tests;

public sealed class PastaTemporaria : IDisposable
{
    public string Caminho { get; } = Directory.CreateTempSubdirectory("gravador-teste-").FullName;
    public string Em(params string[] partes) => Path.Combine([Caminho, .. partes]);
    public void Dispose() => Directory.Delete(Caminho, recursive: true);
}
