using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TunnelLab;

// Detects installed game folders for Steam and EXBO so the user does not have to
// hunt for the folder with start_protected_game.exe manually.
public static class GameLocator
{
    public static string? FindSteam()
    {
        try
        {
            string? steamPath=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
            if(string.IsNullOrWhiteSpace(steamPath))return null;
            steamPath=Path.GetFullPath(steamPath.Replace('/',Path.DirectorySeparatorChar));
            var roots=new List<string>{steamPath};
            string libraries=Path.Combine(steamPath,"steamapps","libraryfolders.vdf");
            if(File.Exists(libraries))
            {
                string text=File.ReadAllText(libraries,Encoding.UTF8);
                foreach(Match m in Regex.Matches(text,"\"path\"\\s+\"([^\"]+)\""))
                {
                    string p=m.Groups[1].Value.Replace(@"\\",@"\");
                    if(!roots.Contains(p,StringComparer.OrdinalIgnoreCase))roots.Add(p);
                }
            }
            foreach(var root in roots)
            {
                string[] candidates={Path.Combine(root,"steamapps","common","STALZONE"),Path.Combine(root,"steamapps","common","Stalzone")};
                foreach(var c in candidates)
                    if(IsGameDir(c))return Path.GetFullPath(c);
                string acf=Path.Combine(root,"steamapps","appmanifest_1818450.acf");
                if(File.Exists(acf))
                {
                    var im=Regex.Match(File.ReadAllText(acf,Encoding.UTF8),"\u0022installdir\u0022\\s+\u0022([^\u0022]+)\u0022");
                    if(im.Success)
                    {
                        string c=Path.Combine(root,"steamapps","common",im.Groups[1].Value);
                        if(IsGameDir(c))return Path.GetFullPath(c);
                    }
                }
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException){}
        return null;
    }

    public static string? FindExbo(string? appData=null)
    {
        try
        {
            string basePath=appData??Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if(string.IsNullOrWhiteSpace(basePath))return null;
            string clients=Path.Combine(basePath,"EXBO","runtime","clients");
            if(!File.Exists(clients))return null;
            var bytes=File.ReadAllBytes(clients);
            if(bytes.Length<8 || bytes.Length>64*1024)return null;
            int pos=4;
            string? pendingName=null;
            while(pos+2<=bytes.Length)
            {
                int len=(bytes[pos]<<8)|bytes[pos+1];pos+=2;
                if(len<=0 || pos+len>bytes.Length)break;
                string value=Encoding.UTF8.GetString(bytes,pos,len);pos+=len;
                if(pendingName==null)
                {
                    pendingName=value;
                    continue;
                }
                if(string.Equals(pendingName,"stalcraft",StringComparison.OrdinalIgnoreCase) || IsGameDir(value))
                {
                    string candidate=value.Trim();
                    if(IsGameDir(candidate) && !candidate.StartsWith(@"\",StringComparison.Ordinal))
                        return Path.GetFullPath(candidate);
                }
                pendingName=null;
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or FormatException){}
        return null;
    }

    public static string? Detect(bool steam,string? appData=null)=>steam?FindSteam():FindExbo(appData);

    public static bool IsGameDir(string? dir)=>
        !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) &&
        File.Exists(Path.Combine(dir,Ifeo.TargetExe));
}
