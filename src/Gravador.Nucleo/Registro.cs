using System.Globalization;

namespace Gravador.Nucleo;

/// <summary>Registro local de funcionamento. Nunca recebe títulos, falas nem chaves.</summary>
public sealed class Registro(string arquivo, long limite = 1_000_000)
{
    private readonly Lock _trava = new();

    public void Escrever(string mensagem)
    {
        lock (_trava)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
                if (File.Exists(arquivo) && new FileInfo(arquivo).Length > limite) File.Move(arquivo, arquivo + ".antigo", overwrite: true);
                File.AppendAllText(arquivo, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} {mensagem}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* o registro nunca atrapalha a gravação */ }
        }
    }

    /// <summary>Só o tipo do erro: a mensagem pode ter um caminho com o título da reunião.</summary>
    public void Escrever(string mensagem, Exception erro) => Escrever($"{mensagem} [{erro.GetType().Name} 0x{erro.HResult:X8}]");
}
