using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace TunnelLab;

// Reads the launch component embedded in the application so installation never depends on
// a separately downloaded file. Third-party binaries are not used.
public static class HelperSource
{
    public const string ResourceName="TunnelLabLauncher.exe";

    public static byte[]? TryReadEmbedded(Assembly? assembly=null)
    {
        assembly??=Assembly.GetExecutingAssembly();
        using var s=assembly.GetManifestResourceStream(ResourceName);
        if(s==null)return null;
        using var ms=new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static byte[] ReadFromFile(string path)
    {
        if(!File.Exists(path))throw new FileNotFoundException("Не найден компонент запуска TunnelLabLauncher.exe.",path);
        return File.ReadAllBytes(path);
    }

    // Picks the embedded helper; falls back to the file beside the application during development.
    public static byte[] ReadForInstall(string? overridePath=null)
    {
        if(overridePath!=null)return ReadFromFile(overridePath);
        byte[]? embedded=TryReadEmbedded();
        if(embedded!=null && embedded.Length>0)return embedded;
        string beside=Path.Combine(AppContext.BaseDirectory,LauncherPaths.HelperPath.Split('\\')[^1]);
        if(File.Exists(beside))return ReadFromFile(beside);
        throw new FileNotFoundException("Компонент запуска не найден в сборке. Переустановите Tunnel Lab.");
    }
}
