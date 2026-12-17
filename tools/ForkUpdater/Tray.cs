using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace ShengForkUpdater;

// Windows shell tray integration; all interactive windows are WinUI 3.
internal sealed class Tray : IDisposable
{
    const uint Callback = 0x8007;
    readonly uint created = RegisterWindowMessage("TaskbarCreated");
    readonly DispatcherQueue queue = DispatcherQueue.GetForCurrentThread();
    readonly Action check, exit;
    readonly SubclassProc callback;
    IconData data;

    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct IconData {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }
    delegate nint SubclassProc(nint h, uint msg, nint w, nint l, nuint id, nuint value);
    [DllImport("comctl32")] static extern bool SetWindowSubclass(nint h, SubclassProc fn, nuint id, nuint value);
    [DllImport("comctl32")] static extern bool RemoveWindowSubclass(nint h, SubclassProc fn, nuint id);
    [DllImport("comctl32")] static extern nint DefSubclassProc(nint h,uint msg,nint w,nint l);
    [DllImport("shell32",ExactSpelling=true)] static extern bool Shell_NotifyIconW(uint command,ref IconData data);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint LoadIcon(nint instance,nint res);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] static extern nint CreatePopupMenu();
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool AppendMenu(nint menu, uint flags,nuint id,string text);
    [DllImport("user32")] static extern bool GetCursorPos(out Windows.Graphics.PointInt32 pt);
    [DllImport("user32")] static extern int TrackPopupMenu(nint menu,uint flags,int x,int y,int reserved,nint h,nint rect);
    [DllImport("user32")] static extern bool DestroyMenu(nint menu);

    internal Tray(Window window, Action check, Action exit)
    {
        this.check=check;
        this.exit=exit;
        callback=Receive;
        data=new IconData {Size=(uint)Marshal.SizeOf<IconData>(), Window=WinRT.Interop.WindowNative.GetWindowHandle(window),
            Id=1,Flags=7,Message=Callback,Icon=LoadIcon(0,32516),Tip="WOA 更新 · 每 6 小时检查"};
        if(SetWindowSubclass(data.Window,callback,1,0)) Shell_NotifyIconW(0,ref data);
    }

    nint Receive(nint h,uint msg,nint w,nint l,nuint id,nuint value)
    {
        if (msg==created) Shell_NotifyIconW(0,ref data);
        if (msg!=Callback) return DefSubclassProc(h,msg,w,l);
        if (l==0x203 || l==0x400 || l==0x401) queue.TryEnqueue(()=>check());
        if (l==0x205) queue.TryEnqueue(Menu);
        return 0;
    }

    void Menu()
    {
        nint menu=CreatePopupMenu();
        try {
            AppendMenu(menu,0,1,"检查更新");
            AppendMenu(menu,0,2,"查看发布记录");
            AppendMenu(menu,0,3,"退出");
            GetCursorPos(out var pt);
            SetForegroundWindow(data.Window);
            int action=TrackPopupMenu(menu,0x102,pt.X,pt.Y,0,data.Window,0);
            if (action==1) check();
            if (action==2) {
                try { Process.Start(new ProcessStartInfo("https://github.com/"+Release.Repo+"/releases"){UseShellExecute=true}); }
                catch(Exception ex) { Updater.Log(ex.Message); }
            }
            if (action==3) exit();
        } finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        Shell_NotifyIconW(2,ref data);
        RemoveWindowSubclass(data.Window,callback,1);
    }
}
