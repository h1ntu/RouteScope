using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace TunnelLab;

// Starts the game bootstrapper directly from the launch component, skipping the IFEO
// debugger entry that invoked us. Field layouts follow the 64-bit Windows ABI for
// RTL_USER_PROCESS_PARAMETERS / PS_CREATE_INFO / PS_ATTRIBUTE_LIST.
public static class NativeLaunch
{
    const uint PROCESS_QUERY_LIMITED_INFORMATION=0x1000;
    const uint SYNCHRONIZE=0x00100000;
    const uint THREAD_QUERY_LIMITED_INFORMATION=0x0800;
    const uint PROCESS_CREATE_FLAGS_INHERIT_HANDLES=0x04;
    const uint PS_ATTRIBUTE_IMAGE_NAME=0x00020005;
    const uint RTL_USER_PROC_PARAMS_NORMALIZED=0x01;
    const uint IFEO_SKIP_DEBUGGER=0x04;
    const uint WAIT_INFINITE=0xFFFFFFFF;

    [StructLayout(LayoutKind.Sequential)]
    struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public nint Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PsCreateInfo
    {
        public nint Size;
        public uint State;
        public uint Reserved;
        public uint InitFlags;
        // Remaining bytes of the PS_CREATE_INFO union (total struct size must be 88 on x64).
        [MarshalAs(UnmanagedType.ByValArray,SizeConst=68)]
        public byte[]? Rest;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PsAttribute
    {
        public nint Attribute;
        public nint Size;
        public nint Value;
        public nint ReturnLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PsAttributeList
    {
        public nint TotalLength;
        public PsAttribute ImageName;
    }

    [DllImport("ntdll.dll")]
    static extern int RtlCreateProcessParametersEx(out nint parameters,ref UnicodeString imagePathName,
        nint dllPath,ref UnicodeString currentDirectory,ref UnicodeString commandLine,nint environment,
        nint windowTitle,ref UnicodeString desktopInfo,nint shellInfo,nint runtimeData,uint flags);

    [DllImport("ntdll.dll")]
    static extern void RtlDestroyProcessParameters(nint parameters);

    [DllImport("ntdll.dll")]
    static extern int NtCreateUserProcess(out nint processHandle,out nint threadHandle,
        uint processDesiredAccess,uint threadDesiredAccess,
        nint processObjectAttributes,nint threadObjectAttributes,
        uint processFlags,uint threadFlags,
        nint processParameters,ref PsCreateInfo createInfo,nint attributeList);

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern uint GetCurrentDirectoryW(uint length,StringBuilder buffer);

    [DllImport("kernel32.dll")]
    static extern uint WaitForSingleObject(nint handle,uint milliseconds);

    [DllImport("kernel32.dll")]
    static extern bool GetExitCodeProcess(nint process,out uint exitCode);

    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(nint handle);

    static UnicodeString MakeUnicode(string value,out nint buffer)
    {
        buffer=Marshal.StringToHGlobalUni(value);
        return new UnicodeString{Length=(ushort)(value.Length*2),MaximumLength=(ushort)((value.Length+1)*2),Buffer=buffer};
    }

    static string GetCurrentDirectory()
    {
        var sb=new StringBuilder(1024);
        uint n=GetCurrentDirectoryW((uint)sb.Capacity,sb);
        return n==0?Environment.CurrentDirectory:sb.ToString();
    }

    static nint BuildEnvironmentBlock()
    {
        var strings=new List<string>();
        foreach(System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            if(e.Key==null || e.Value==null)continue;
            string item=e.Key+"="+e.Value;
            if(item.Length<=32767)strings.Add(item);
        }
        string joined=strings.Count>0?string.Join("\0",strings)+"\0\0":"\0\0";
        return Marshal.StringToHGlobalUni(joined);
    }

    public static string ToNtImagePath(string exePath)
    {
        if(exePath.StartsWith(@"\\?\",StringComparison.Ordinal))return @"\??\"+exePath[4..];
        if(exePath.StartsWith(@"\\",StringComparison.Ordinal))return @"\??\UNC\"+exePath[2..];
        return @"\??\"+exePath;
    }

    public static int SizeOfCreateInfo()=>Marshal.SizeOf<PsCreateInfo>();

    public static int RunTarget(string targetExe,string[] arguments,bool skipIfeoDebugger,out uint exitCode)
    {
        exitCode=1;
        if(!Path.IsPathFullyQualified(targetExe) || !File.Exists(targetExe))
            throw new FileNotFoundException("Не найден исполняемый файл игры.",targetExe);
        if(!string.Equals(Path.GetFileName(targetExe),Ifeo.TargetExe,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Ожидается "+Ifeo.TargetExe+".");

        string commandLine=CommandLineJoin.Quote(targetExe)+(arguments.Length>0?" "+CommandLineJoin.Join(arguments):"");
        string currentDirectory=GetCurrentDirectory();
        string ntPath=ToNtImagePath(targetExe);

        nint imgBuf=0,cmdBuf=0,wdBuf=0,desktopBuf=0,ntBuf=0,envBuf=0,paramsPtr=0,attrPtr=0;
        try
        {
            var img=MakeUnicode(targetExe,out imgBuf);
            var cmd=MakeUnicode(commandLine,out cmdBuf);
            var wd=MakeUnicode(currentDirectory,out wdBuf);
            var desktop=MakeUnicode(@"WinSta0\Default",out desktopBuf);
            var nt=MakeUnicode(ntPath,out ntBuf);
            envBuf=BuildEnvironmentBlock();
            if(envBuf==0)throw new InvalidOperationException("Не удалось подготовить окружение процесса.");

            int status=RtlCreateProcessParametersEx(out paramsPtr,ref img,0,ref wd,ref cmd,envBuf,0,ref desktop,0,0,RTL_USER_PROC_PARAMS_NORMALIZED);
            if(status!=0)throw new InvalidOperationException($"RtlCreateProcessParametersEx: 0x{status:X8}");

            var ci=new PsCreateInfo
            {
                Size=Marshal.SizeOf<PsCreateInfo>(),State=0,Reserved=0,
                InitFlags=skipIfeoDebugger?IFEO_SKIP_DEBUGGER:0u,Rest=new byte[68]
            };
            var list=new PsAttributeList
            {
                TotalLength=Marshal.SizeOf<PsAttributeList>(),
                ImageName=new PsAttribute{Attribute=(nint)PS_ATTRIBUTE_IMAGE_NAME,Size=(nint)nt.Length,Value=nt.Buffer,ReturnLength=0}
            };
            attrPtr=Marshal.AllocHGlobal(Marshal.SizeOf<PsAttributeList>());
            Marshal.StructureToPtr(list,attrPtr,false);

            status=NtCreateUserProcess(out nint hProcess,out nint hThread,
                PROCESS_QUERY_LIMITED_INFORMATION|SYNCHRONIZE,THREAD_QUERY_LIMITED_INFORMATION,
                0,0,PROCESS_CREATE_FLAGS_INHERIT_HANDLES,0,paramsPtr,ref ci,attrPtr);
            if(status!=0)throw new InvalidOperationException($"NtCreateUserProcess: 0x{status:X8}");

            try
            {
                WaitForSingleObject(hProcess,WAIT_INFINITE);
                if(!GetExitCodeProcess(hProcess,out uint code))throw new InvalidOperationException("GetExitCodeProcess failed.");
                exitCode=code;
                return 0;
            }
            finally
            {
                if(hProcess!=0)CloseHandle(hProcess);
                if(hThread!=0)CloseHandle(hThread);
            }
        }
        finally
        {
            if(attrPtr!=0)Marshal.FreeHGlobal(attrPtr);
            if(paramsPtr!=0)RtlDestroyProcessParameters(paramsPtr);
            if(envBuf!=0)Marshal.FreeHGlobal(envBuf);
            if(imgBuf!=0)Marshal.FreeHGlobal(imgBuf);
            if(cmdBuf!=0)Marshal.FreeHGlobal(cmdBuf);
            if(wdBuf!=0)Marshal.FreeHGlobal(wdBuf);
            if(desktopBuf!=0)Marshal.FreeHGlobal(desktopBuf);
            if(ntBuf!=0)Marshal.FreeHGlobal(ntBuf);
        }
    }
}
