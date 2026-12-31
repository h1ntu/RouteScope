using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace TunnelLab;

public interface IIfeoStore
{
    IfeoInfo Read();
    void SetDebugger(string value);
    void DeleteDebugger();
}

public sealed class RegistryIfeoStore : IIfeoStore
{
    public IfeoInfo Read()=>Ifeo.Read();

    public void SetDebugger(string value)
    {
        using var baseKey=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
        using var key=baseKey.CreateSubKey(Ifeo.SubKey,RegistryKeyPermissionCheck.ReadWriteSubTree);
        var info=Ifeo.Read();
        if(info.State==IfeoState.Foreign)throw new HandlerConflict(info.Detail??"Ключ IFEO занят другим Debugger.");
        key.SetValue("Debugger",value,RegistryValueKind.String);
    }

    public void DeleteDebugger()
    {
        using var baseKey=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64);
        bool deleteSubKey=false;
        using(var key=baseKey.OpenSubKey(Ifeo.SubKey,true))
        {
            if(key==null)return;
            var info=Ifeo.Read();
            if(info.State==IfeoState.Foreign)throw new HandlerConflict(info.Detail??"Ключ IFEO принадлежит другой программе.");
            object? current=key.GetValue("Debugger");
            if(current==null)return;
            string text=current.ToString()??"";
            if(!string.Equals(text.Trim(),Ifeo.DebuggerValue,StringComparison.OrdinalIgnoreCase))
                throw new HandlerConflict("Ключ IFEO принадлежит другой программе.");
            key.DeleteValue("Debugger");
            deleteSubKey=key.ValueCount==0 && key.SubKeyCount==0;
        }
        if(deleteSubKey)baseKey.DeleteSubKey(Ifeo.SubKey,false);
    }
}

public record ComponentStatus(bool Installed,bool HelperOk,string Text);

public static class ComponentInstaller
{
    public const string HelperName="TunnelLabLauncher.exe";

    static SecurityIdentifier AdminSid=>new(WellKnownSidType.BuiltinAdministratorsSid,null);
    static SecurityIdentifier SystemSid=>new(WellKnownSidType.LocalSystemSid,null);
    static SecurityIdentifier UsersSid=>new(WellKnownSidType.BuiltinUsersSid,null);

    public static DirectorySecurity DirectoryAcl()
    {
        var sec=new DirectorySecurity();
        sec.SetOwner(AdminSid);
        sec.SetAccessRuleProtection(true,false);
        const InheritanceFlags inherit=InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit;
        sec.AddAccessRule(new FileSystemAccessRule(SystemSid,FileSystemRights.FullControl,inherit,PropagationFlags.None,AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(AdminSid,FileSystemRights.FullControl,inherit,PropagationFlags.None,AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(UsersSid,FileSystemRights.ReadAndExecute,inherit,PropagationFlags.None,AccessControlType.Allow));
        return sec;
    }

    public static FileSecurity FileAcl()
    {
        var sec=new FileSecurity();
        sec.SetOwner(AdminSid);
        sec.SetAccessRuleProtection(true,false);
        sec.AddAccessRule(new FileSystemAccessRule(SystemSid,FileSystemRights.FullControl,AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(AdminSid,FileSystemRights.FullControl,AccessControlType.Allow));
        sec.AddAccessRule(new FileSystemAccessRule(UsersSid,FileSystemRights.ReadAndExecute,AccessControlType.Allow));
        return sec;
    }

    static bool IsReparse(DirectoryInfo d)=>(d.Attributes&FileAttributes.ReparsePoint)!=0;
    static bool IsReparse(FileInfo f)=>(f.Attributes&FileAttributes.ReparsePoint)!=0;

    static bool OwnedByAdminOrSystem(DirectoryInfo dir)
    {
        var owner=dir.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner!=null && (owner.Equals(AdminSid)||owner.Equals(SystemSid));
    }

    static bool OwnedByAdminOrSystem(FileInfo file)
    {
        var owner=file.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        return owner!=null && (owner.Equals(AdminSid)||owner.Equals(SystemSid));
    }

    public static ComponentStatus Status(IIfeoStore? store=null,string? helperPath=null,byte[]? expectedBytes=null)
    {
        store??=new RegistryIfeoStore();
        helperPath??=LauncherPaths.HelperPath;
        var info=store.Read();
        bool helperExists=File.Exists(helperPath);
        bool bytesOk=helperExists;
        if(expectedBytes!=null && helperExists)
        {
            try
            {
                var fileBytes=File.ReadAllBytes(helperPath);
                bytesOk=fileBytes.AsSpan().SequenceEqual(expectedBytes);
            }
            catch(IOException){bytesOk=false;}
            catch(UnauthorizedAccessException){bytesOk=false;}
        }
        bool installed=info.State==IfeoState.Ours && helperExists && bytesOk;
        string text=info.State switch
        {
            IfeoState.Foreign=>"Конфликт: "+(info.Detail??"Ключ IFEO занят другой программой."),
            IfeoState.Ours when !helperExists=>"Требуется переустановка: файл компонента запуска не найден.",
            IfeoState.Ours when !bytesOk=>"Требуется переустановка: версия компонента запуска отличается.",
            IfeoState.Ours=>"Компонент запуска установлен.",
            _=>"Компонент запуска не установлен."
        };
        return new(installed,helperExists,text);
    }

    // Installs or updates the helper and registers the IFEO Debugger value.
    // Must be called with administrator rights. Safe to repeat (idempotent).
    public static ComponentStatus Install(byte[] helperBytes,IIfeoStore? store=null,string? installDir=null,string? helperPath=null,bool secureAcl=true)
    {
        if(helperBytes==null || helperBytes.Length<1024)throw new ArgumentException("Пустой файл компонента запуска.");
        store??=new RegistryIfeoStore();
        installDir??=LauncherPaths.InstallDir;
        helperPath??=Path.Combine(installDir,HelperName);
        if(!string.Equals(Path.GetFullPath(Path.GetDirectoryName(helperPath)!),Path.GetFullPath(installDir),StringComparison.OrdinalIgnoreCase))
            throw new UnsafeComponentPath("Путь компонента вне папки установки.");
        if(helperPath.StartsWith(@"\\",StringComparison.Ordinal))throw new UnsafeComponentPath("Сетевой путь не поддерживается.");

        var info=store.Read();
        if(info.State==IfeoState.Foreign)throw new HandlerConflict(info.Detail??"Ключ IFEO занят другим Debugger.");

        bool createdDir=false;
        string? temp=null;
        bool replaced=false;
        bool clearedIfeo=false;
        byte[]? backup=null;
        try
        {
            var dirInfo=new DirectoryInfo(installDir);
            if(!dirInfo.Exists)
            {
                if(secureAcl)dirInfo.Create(DirectoryAcl());
                else dirInfo.Create();
                dirInfo.Refresh();
                createdDir=true;
            }
            else
            {
                if(!dirInfo.Attributes.HasFlag(FileAttributes.Directory) || IsReparse(dirInfo))
                    throw new UnsafeComponentPath("Папка установки компонента имеет неожиданный тип.");
                if(secureAcl)
                {
                    if(!OwnedByAdminOrSystem(dirInfo))
                        throw new UnsafeComponentPath("Папка установки компонента принадлежит другому владельцу.");
                    dirInfo.SetAccessControl(DirectoryAcl());
                }
            }

            var existing=new FileInfo(helperPath);
            bool existingMatches=false;
            if(existing.Exists)
            {
                if(IsReparse(existing))throw new UnsafeComponentPath("Файл компонента является ссылкой.");
                if(secureAcl && !OwnedByAdminOrSystem(existing))
                    throw new UnsafeComponentPath("Файл компонента принадлежит другому владельцу.");
                backup=File.ReadAllBytes(helperPath);
                existingMatches=backup.AsSpan().SequenceEqual(helperBytes);
            }

            // When upgrading or repairing an existing RouteScope installation, fully remove the previous
            // IFEO registration and helper binary, verify removal, then perform a clean install.
            if(info.State==IfeoState.Ours && !existingMatches)
            {
                store.DeleteDebugger();
                if(store.Read().State!=IfeoState.NotInstalled)
                    throw new IOException("Не удалось очистить прежнюю запись IFEO перед переустановкой.");
                clearedIfeo=true;
                if(existing.Exists)
                {
                    existing.Delete();
                    replaced=true;
                }
                foreach(var leftover in dirInfo.GetFiles("launcher-*.tmp"))
                    if(!IsReparse(leftover))try{leftover.Delete();}catch(IOException){}
            }

            temp=Path.Combine(installDir,"launcher-"+Guid.NewGuid().ToString("N")+".tmp");
            using(var fs=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                fs.Write(helperBytes,0,helperBytes.Length);
                fs.Flush(true);
            }
            if(secureAcl)new FileInfo(temp).SetAccessControl(FileAcl());
            File.Move(temp,helperPath,true);
            replaced=true;
            if(secureAcl)new FileInfo(helperPath).SetAccessControl(FileAcl());
            store.SetDebugger("\""+helperPath+"\"");
            var result=Status(store,helperPath,helperBytes);
            if(!result.Installed)
                throw new IOException("Проверка компонента после установки не пройдена: "+result.Text);
            return result;
        }
        catch
        {
            if(temp!=null && File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            if(replaced)
            {
                try
                {
                    if(backup!=null)
                    {
                        File.WriteAllBytes(helperPath,backup);
                        if(secureAcl)new FileInfo(helperPath).SetAccessControl(FileAcl());
                    }
                    else if(File.Exists(helperPath))File.Delete(helperPath);
                }
                catch(IOException){}
                catch(UnauthorizedAccessException){}
            }
            if(clearedIfeo && backup!=null && File.Exists(helperPath))
            {
                try{store.SetDebugger("\""+helperPath+"\"");}
                catch(IOException){}
                catch(UnauthorizedAccessException){}
                catch(InvalidOperationException){}
            }
            if(createdDir)
            {
                try{var d=new DirectoryInfo(installDir);if(d.Exists && d.GetFiles().Length==0)d.Delete();}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            throw;
        }
    }

    public static ComponentStatus Uninstall(IIfeoStore? store=null,string? installDir=null,string? helperPath=null,bool secureAcl=true)
    {
        store??=new RegistryIfeoStore();
        installDir??=LauncherPaths.InstallDir;
        helperPath??=Path.Combine(installDir,HelperName);
        var info=store.Read();
        if(info.State==IfeoState.Foreign)throw new HandlerConflict(info.Detail??"Ключ IFEO принадлежит другой программе.");
        if(info.State==IfeoState.Ours)
        {
            store.DeleteDebugger();
            if(store.Read().State!=IfeoState.NotInstalled)
                throw new IOException("Не удалось удалить запись IFEO.");
        }

        if(Directory.Exists(installDir) && !IsReparse(new DirectoryInfo(installDir)))
        {
            if(secureAcl && !OwnedByAdminOrSystem(new DirectoryInfo(installDir)))
                throw new UnsafeComponentPath("Папка установки компонента принадлежит другому владельцу. Удаление остановлено.");
            var file=new FileInfo(helperPath);
            if(file.Exists && !IsReparse(file))file.Delete();
            foreach(var f in new DirectoryInfo(installDir).GetFiles("launcher-*.tmp"))
                if(!IsReparse(f))try{f.Delete();}catch(IOException){}
            try
            {
                if(new DirectoryInfo(installDir).GetFileSystemInfos().Length==0)Directory.Delete(installDir);
            }
            catch(IOException){}
            catch(UnauthorizedAccessException){}
        }
        return Status(store,helperPath,null);
    }

    public static int CountLegacyFirewallRules()
    {
        try
        {
            dynamic policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2",true)!)!;
            int count=0;
            foreach(dynamic rule in (dynamic)policy.Rules)
            {
                string name=(string)rule.Name;
                string grouping=(string)rule.Grouping;
                if(string.Equals(grouping,"Tunnel Lab RU probes",StringComparison.OrdinalIgnoreCase) &&
                   name.StartsWith("Tunnel Lab RU probes",StringComparison.OrdinalIgnoreCase))
                    count++;
            }
            return count;
        }
        catch(Exception e) when(e is System.Runtime.InteropServices.COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){return 0;}
    }

    // Removes firewall rules created by experimental Tunnel Lab 2.x builds. Never touches other rules.
    public static int RemoveLegacyFirewallRules()
    {
        int removed=0;
        try
        {
            dynamic policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2",true)!)!;
            var names=new List<string>();
            foreach(dynamic rule in (dynamic)policy.Rules)
            {
                string name=(string)rule.Name;
                string grouping=(string)rule.Grouping;
                if(string.Equals(grouping,"Tunnel Lab RU probes",StringComparison.OrdinalIgnoreCase) &&
                   name.StartsWith("Tunnel Lab RU probes",StringComparison.OrdinalIgnoreCase))
                    names.Add(name);
            }
            foreach(var name in names)
            {
                ((dynamic)policy.Rules).Remove(name);
                removed++;
            }
        }
        catch(Exception e) when(e is System.Runtime.InteropServices.COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException){}
        return removed;
    }
}

public static class AdminRunner
{
    public static async Task<(int Code,string Output)> Run(string action)
    {
        if(!ComponentAdmin.KnownAction(action))return Result(2);
        var psi=new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory
        };
        psi.ArgumentList.Add("--component-admin");
        psi.ArgumentList.Add(action);
        try
        {
            using var proc=Process.Start(psi)??throw new IOException("Не удалось открыть запрос прав Windows.");
            await proc.WaitForExitAsync().ConfigureAwait(false);
            return Result(proc.ExitCode);
        }
        catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode==1223)
        {
            return Result(3);
        }
    }
    // Status text is produced in the caller. No elevated process chooses or writes a result file.
    internal static (int Code,string Output) Result(int code)=>code switch
    {
        0=>(0,""),
        2=>(2,Preferences.T("Некорректные параметры команды.")),
        3=>(3,Preferences.T("Запрос прав администратора отменён.")),
        10=>(10,Preferences.English?"Another program owns the IFEO entry. It was left unchanged.":"Запись IFEO занята другой программой. Она оставлена без изменений."),
        11=>(11,Preferences.English?"Windows denied access to the files, permissions or registry.":"Windows отказала в доступе к файлам, правам доступа (ACL) или реестру."),
        12=>(12,Preferences.English?"The embedded component is missing. Download the complete release again.":"Встроенный компонент отсутствует. Скачайте полный выпуск заново."),
        13=>(13,Preferences.English?"The installation path or its owner failed the safety check.":"Проверка безопасности пути установки или его владельца не пройдена."),
        14=>(14,Preferences.English?"File operation failed. Check free space and whether the file is in use.":"Ошибка работы с файлом. Проверьте свободное место и не занят ли файл."),
        _=>(4,Preferences.T("Операция не выполнена. Проверьте состояние компонента в разделе «Маршрут»."))
    };

}

internal sealed class HandlerConflict(string message) : InvalidOperationException(message);
internal sealed class UnsafeComponentPath(string message) : InvalidOperationException(message);

public static class ComponentAdmin
{
    internal static bool KnownAction(string action)=>action is "install" or "uninstall";

    internal static int ErrorCode(Exception error)=>error switch
    {
        HandlerConflict=>10,
        UnauthorizedAccessException or System.Security.SecurityException or System.ComponentModel.Win32Exception { NativeErrorCode: 5 }=>11,
        System.Resources.MissingManifestResourceException=>12,
        UnsafeComponentPath=>13,
        IOException=>14,
        _=>4
    };

    public static int Run(string[] args)
    {
        // Reject extra arguments (including legacy result-file requests) before touching system state.
        if(args.Length!=2 || args[0]!="--component-admin" || !KnownAction(args[1]))return 2;
        try
        {
            var store=new RegistryIfeoStore();
            switch(args[1])
            {
                case "install":
                    byte[] payload;
                    try { payload=HelperSource.ReadForInstall(); }
                    catch(FileNotFoundException){return 12;}
                    ComponentInstaller.Install(payload,store,secureAcl:true);
                    ComponentInstaller.RemoveLegacyFirewallRules();
                    return 0;
                case "uninstall":
                    ComponentInstaller.Uninstall(store,secureAcl:true);
                    ComponentInstaller.RemoveLegacyFirewallRules();
                    return 0;
                default:
                    return 2;
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException or ArgumentException or System.Resources.MissingManifestResourceException or System.ComponentModel.Win32Exception)
        {
            return ErrorCode(e);
        }
    }
}
