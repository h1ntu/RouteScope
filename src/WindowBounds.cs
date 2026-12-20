using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TunnelLab;
static class WindowBounds
{
    [StructLayout(LayoutKind.Sequential)] struct Box { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Monitor {public int Size; public Box Screen,Work;public int Flags;}
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,int flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr handle,ref Monitor info);
    public static void Attach(Window window){
        window.SourceInitialized+=(_,_)=>{
            var source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            source.AddHook(Apply);
        };
    }
    static IntPtr Apply(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled){
        if(msg==0x24 && lp!=IntPtr.Zero){
            var info=new Monitor{Size=Marshal.SizeOf<Monitor>()};
            if(GetMonitorInfo(MonitorFromWindow(hwnd,2),ref info)){
                var work=info.Work;
                // MINMAXINFO.ptMaxSize and ptMaxPosition are in monitor-relative physical pixels.
                Marshal.WriteInt32(lp,8,work.Right-work.Left);
                Marshal.WriteInt32(lp,12,work.Bottom-work.Top);
                Marshal.WriteInt32(lp,16,work.Left-info.Screen.Left);
                Marshal.WriteInt32(lp,20,work.Top-info.Screen.Top);
                handled=true;
            }
        }
        return IntPtr.Zero;
    }
}
