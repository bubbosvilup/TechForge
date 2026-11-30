using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
namespace TechForge.App;
internal sealed class HubTray:IDisposable
{
    private const int Message=0x8001;
    private readonly HwndSource source=new(new HwndSourceParameters("TechForge notification area"){Width=0,Height=0,WindowStyle=0});
    private NotifyData data;
    public HubTray(Window main,Action controls)
    {
        void Show(){main.Show();main.WindowState=WindowState.Normal;main.Activate();}
        source.AddHook((IntPtr hwnd,int msg,IntPtr wparam,IntPtr lparam,ref bool handled)=>
        {
            if(msg!=Message)return IntPtr.Zero;
            if(lparam.ToInt32()==0x203){Show();handled=true;}
            if(lparam.ToInt32()==0x205)
            {
                var menu=new ContextMenu{Placement=PlacementMode.MousePoint};
                Add("Mostra TechForge",Show);Add("Hub / dispositivi",()=>{Show();controls();});Add("Esci (richiede arresto Hub)",()=>{Show();main.Close();});menu.IsOpen=true;handled=true;
                void Add(string label,Action action){var item=new MenuItem{Header=label};item.Click+=(_,_)=>action();menu.Items.Add(item);}
            }
            return IntPtr.Zero;
        });
        data=new(){Size=(uint)Marshal.SizeOf<NotifyData>(),Window=source.Handle,Id=1,Flags=7,Callback=Message,Icon=LoadIcon(IntPtr.Zero,(IntPtr)32512),Tip="TechForge Hub - doppio clic per aprire",Info="",InfoTitle=""};
        if(!ShellNotifyIcon(0,ref data)){source.Dispose();throw new InvalidOperationException("Area di notifica Windows non disponibile. La finestra restera visibile.");}
    }
    public void Dispose(){ShellNotifyIcon(2,ref data);source.Dispose();}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size;public IntPtr Window;public uint Id,Flags;public int Callback;public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Tip;
        public uint State,StateMask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string InfoTitle;
        public uint InfoFlags;public Guid Guid;public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll",EntryPoint="Shell_NotifyIconW",CharSet=CharSet.Unicode)] [return:MarshalAs(UnmanagedType.Bool)]private static extern bool ShellNotifyIcon(uint message,ref NotifyData data);
    [DllImport("user32.dll",EntryPoint="LoadIconW")]private static extern IntPtr LoadIcon(IntPtr instance,IntPtr name);
}
