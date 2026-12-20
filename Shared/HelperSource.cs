using System.IO;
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

    // Installation accepts only the nonempty component shipped in this assembly.
    public static byte[] ReadForInstall()
    {
        var embedded=TryReadEmbedded();
        if(embedded is not { Length: >0 })
            throw new FileNotFoundException("Встроенный компонент запуска отсутствует. Установка отменена.");
        return embedded;
    }
}
