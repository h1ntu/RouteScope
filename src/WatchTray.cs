using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TunnelLab;

internal sealed class WatchTray : IDisposable
{
    const int Callback = 0x8000 + 181;
    readonly HwndSource source;
    readonly Window owner;
    readonly Action stop;
    readonly uint restart = RegisterWindowMessage("TaskbarCreated");
    readonly bool english;
    readonly string label;
    bool disposed;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct IconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id, Flags, Message;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] struct Point {public int X,Y;}
    [DllImport("shell32",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(uint op, ref IconData data);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32")] static extern IntPtr LoadIcon(IntPtr module, IntPtr icon);
    [DllImport("user32")] static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);
    [DllImport("user32")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool AppendMenu(IntPtr menu,uint flags,nuint id,string text);
    [DllImport("user32")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32")] static extern int TrackPopupMenu(IntPtr menu,uint flags,int x,int y,int reserved,IntPtr hwnd,IntPtr rect);
    [DllImport("user32")] static extern bool DestroyMenu(IntPtr menu);

    IconData Data() => new() {Size=(uint)Marshal.SizeOf<IconData>(), Window=source.Handle, Id=1,
        Tip=label, Info="", Title=""};
    bool Add()
    {
        var d=Data(); d.Flags=7; d.Message=Callback;
        d.Icon=SendMessage(source.Handle,0x7f,(IntPtr)1,IntPtr.Zero);
        if(d.Icon==IntPtr.Zero)d.Icon=LoadIcon(IntPtr.Zero,(IntPtr)32512);
        return Shell_NotifyIcon(0,ref d);
    }
    internal WatchTray(Window owner,string label,bool en,Action stop)
    {
        this.owner=owner;this.label=label;english=en;this.stop=stop;
        source=HwndSource.FromHwnd(new WindowInteropHelper(owner).EnsureHandle())!;
        source.AddHook(Hook);
        if(!Add()){Dispose();throw new InvalidOperationException(en?"Cannot create tray icon.":"Не удалось создать значок в трее.");}
    }
    internal void Balloon(string text)
    {
        var d=Data(); d.Flags=16; d.InfoFlags=0x10 | 1; // NIIF_NOSOUND | NIIF_INFO
        d.Title=label.Length>63?label[..63]:label;
        d.Info=text.Length>255?text[..255]:text;
        Shell_NotifyIcon(1,ref d);
    }
    internal void Restore()
    {
        owner.Show();
        if(owner.WindowState==WindowState.Minimized)owner.WindowState=WindowState.Normal;
        owner.Activate();
    }
    IntPtr Hook(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)
    {
        if(msg==restart && !Add()) Restore();
        if(msg!=Callback)return IntPtr.Zero;
        if(lp.ToInt64() is 0x202 or 0x405) Restore();
        if(lp.ToInt64()==0x205)
        {
            var menu=CreatePopupMenu();
            try
            {
                AppendMenu(menu,0,1,english?"Open RouteScope":"Открыть RouteScope");
                AppendMenu(menu,0,2,english?"Stop monitoring":"Остановить наблюдение");
                AppendMenu(menu,0,3,english?"Exit":"Выход");
                GetCursorPos(out var p);SetForegroundWindow(hwnd);
                int command=TrackPopupMenu(menu,0x102,p.X,p.Y,0,hwnd,IntPtr.Zero);
                if(command==1)Restore();
                if(command==2){Restore();stop();}
                if(command==3)owner.Close();
            }
            finally{DestroyMenu(menu);}
        }
        handled=true;return IntPtr.Zero;
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        var d=Data();Shell_NotifyIcon(2,ref d);source.RemoveHook(Hook);
    }
}
