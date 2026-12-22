using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Gravador.Windows;

public readonly record struct Processo(uint Pid, uint Pai, string Exe);

/// <summary>
/// Liga um processo ao programa dele. O Teams e o WhatsApp usam o microfone por
/// processos filhos com outro nome, como <c>msedgewebview2.exe</c>.
/// </summary>
public sealed class ArvoreProcessos(IReadOnlyDictionary<uint, Processo> processos, Func<uint, long?> inicio)
{
    public string? Resolver(uint pid, IReadOnlySet<string> programas)
    {
        foreach (var p in Subir(pid))
            if (programas.Contains(p.Exe.ToLowerInvariant())) return p.Exe.ToLowerInvariant();
        return null;
    }

    /// <summary>O processo mais alto do programa a partir de um processo dele.</summary>
    public uint? Raiz(uint pid, string programa)
    {
        uint? raiz = null;
        foreach (var p in Subir(pid))
            if (p.Exe.Equals(programa, StringComparison.OrdinalIgnoreCase)) raiz = p.Pid;
        return raiz;
    }

    public uint? RaizDoPrograma(string programa) =>
        processos.Values.Where(p => p.Exe.Equals(programa, StringComparison.OrdinalIgnoreCase))
            .Select(p => Raiz(p.Pid, programa)).Order().FirstOrDefault();

    public string? Exe(uint pid) => processos.TryGetValue(pid, out var p) ? p.Exe.ToLowerInvariant() : null;

    private IEnumerable<Processo> Subir(uint pid)
    {
        var vistos = new HashSet<uint>();
        while (vistos.Add(pid) && processos.TryGetValue(pid, out var atual))
        {
            yield return atual;
            // O Windows reutiliza números de processo: um pai mais novo que o filho é outro programa.
            if (!processos.ContainsKey(atual.Pai) || inicio(atual.Pai) > inicio(pid)) yield break;
            pid = atual.Pai;
        }
    }

    public static ArvoreProcessos DoSistema()
    {
        var processos = new Dictionary<uint, Processo>();
        var foto = CreateToolhelp32Snapshot(2 /* processos */, 0);
        if (foto == -1) throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var item = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            for (var ok = Process32First(foto, ref item); ok; ok = Process32Next(foto, ref item))
                processos[item.th32ProcessID] = new(item.th32ProcessID, item.th32ParentProcessID, item.szExeFile);
        }
        finally { CloseHandle(foto); }
        return new ArvoreProcessos(processos, Inicio);
    }

    private static long? Inicio(uint pid)
    {
        var processo = OpenProcess(0x1000 /* consulta limitada */, false, pid);
        if (processo == 0) return null;
        try { return GetProcessTimes(processo, out var criado, out _, out _, out _) ? criado : null; }
        finally { CloseHandle(processo); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public nint th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint tipo, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] private static extern bool Process32First(nint foto, ref PROCESSENTRY32 item);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] private static extern bool Process32Next(nint foto, ref PROCESSENTRY32 item);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint acesso, bool herdar, uint pid);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(nint processo, out long criado, out long saiu, out long nucleo, out long usuario);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint identificador);
}
