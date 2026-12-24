using System;
using System.Drawing;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

partial class BrightnessSync {
    const int TrayMessage=0x8001;
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct TrayData {
        public int size;
        public IntPtr window;
        public int id,flags,message;
        public IntPtr icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string tip;
        public int state,mask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)] public string info;
        public int version;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string title;
        public int infoFlags;
        public Guid guid;
        public IntPtr balloon;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Identifier {public int size;public IntPtr window;public int id;public Guid guid;}
    [StructLayout(LayoutKind.Sequential)]
    struct MouseDevice {public ushort page,usage;public int flags;public IntPtr window;}
    [StructLayout(LayoutKind.Sequential)]
    struct Header {public int type,size;public IntPtr device,param;}
    [StructLayout(LayoutKind.Sequential)]
    struct MousePacket {
        public Header header;
        public uint flags;
        public ushort buttons;
        public short delta;
        public int raw,x,y,extra;
    }
    static readonly int headerBytes=Marshal.SizeOf(typeof(Header)), packetBytes=Marshal.SizeOf(typeof(MousePacket));
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern bool Shell_NotifyIcon(int action,ref TrayData data);
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref Identifier id,out Rectangle rect);
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(ref MouseDevice device,int count,int size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr handle,uint command,out MousePacket data,ref uint size,int header);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,int mods,Keys key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int size);
    TrayData tray;
    ContextMenuStrip menu;
    ManagementEventWatcher watcher;
    int taskbar,keys,wheelDelta;
    bool wheel;
    static readonly string startup=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"BrightnessSync.lnk");
    const string options=@"Software\BrightnessSync";
    void StartWindows(Icon sun) {
        IntPtr h=Handle;
        int round=2;
        DwmSetWindowAttribute(h,33,ref round,4);
        taskbar=RegisterWindowMessage("TaskbarCreated");
        menu=new ContextMenuStrip();
        menu.Items.Add("Display brightness",null,delegate{OpenPanel();});
        menu.Items.Add("Pause sync",null,delegate{Pause();});
        menu.Items.Add("Exit",null,delegate{Application.Exit();});
        tray=new TrayData{size=Marshal.SizeOf(typeof(TrayData)),window=h,id=1,flags=7,message=TrayMessage,icon=sun.Handle,tip=Text};
        Shell_NotifyIcon(0,ref tray);
        using(var key=Registry.CurrentUser.OpenSubKey(options)) {
            if(key!=null) {
                int n;
                if(Int32.TryParse(key.GetValue("Keys","0").ToString(),out n) && n>=1 && n<=3)
                    if(!Bind(n)) status.Text="Hotkeys unavailable. Check Settings.";
            }
            SetWheel(key==null || key.GetValue("Wheel",1).ToString()=="1");
        }
        SystemEvents.DisplaySettingsChanged+=Changed;
        SystemEvents.PowerModeChanged+=Power;
        Watch();
    }
    void Watch() {
        if(watcher!=null) {watcher.Dispose();watcher=null;}
        try {
            watcher=new ManagementEventWatcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessEvent");
            watcher.EventArrived+=Changed;
            watcher.Start();
        } catch(Exception) {
            if(watcher!=null) watcher.Dispose();
            watcher=null;
        }
    }
    void Changed(object sender,EventArgs args) {
        try {BeginInvoke((Action)(()=>dirty=true));} catch(InvalidOperationException){}
    }
    void Power(object sender,PowerModeChangedEventArgs args) {
        if(args.Mode!=PowerModes.Resume) return;
        try {BeginInvoke((Action)delegate {
            resume=DateTime.UtcNow.AddSeconds(2);
            dirty=true;
            Watch();
        });} catch(InvalidOperationException){}
    }
    bool Bind(int preset) {
        if(keys==preset) return true;
        if(keys!=0) {
            UnregisterHotKey(Handle,1);
            UnregisterHotKey(Handle,2);
            keys=0;
        }
        if(preset==0) return true;
        int mods=preset==1?3:preset==2?6:5;
        if(RegisterHotKey(Handle,1,mods,Keys.Up) && RegisterHotKey(Handle,2,mods,Keys.Down)) {
            keys=preset;
            return true;
        }
        UnregisterHotKey(Handle,1);
        return false;
    }
    bool SetWheel(bool on) {
        if(on==wheel) return true;
        var dev=new MouseDevice{page=1,usage=2,flags=on?0x100:1,window=on?Handle:IntPtr.Zero};
        if(!RegisterRawInputDevices(ref dev,1,Marshal.SizeOf(typeof(MouseDevice)))) return false;
        wheel=on;
        return true;
    }
    void WheelInput(IntPtr packet) {
        // Filter movement before querying Explorer for the tray icon bounds.
        uint size=(uint)packetBytes;
        MousePacket mouse;
        if(GetRawInputData(packet,0x10000003,out mouse,ref size,headerBytes)!=packetBytes ||
           mouse.header.type!=0 || (mouse.buttons&0x400)==0) return;
        var id=new Identifier{size=Marshal.SizeOf(typeof(Identifier)),window=Handle,id=1};
        Rectangle r;
        Point p=Cursor.Position;
        // Native RECT stores right and bottom in the last two fields.
        if(Shell_NotifyIconGetRect(ref id,out r)!=0 || p.X<r.X || p.Y<r.Y || p.X>=r.Width || p.Y>=r.Height) return;
        wheelDelta+=mouse.delta;
        if(Math.Abs(wheelDelta)>=120) {Step(5*(wheelDelta/120));wheelDelta%=120;}
    }
    protected override void WndProc(ref Message m) {
        if(taskbar!=0 && m.Msg==taskbar) Shell_NotifyIcon(0,ref tray);
        if(m.Msg==TrayMessage && !dialog) {
            if((int)m.LParam==0x202) OpenPanel();
            if((int)m.LParam==0x205) {
                SetForegroundWindow(Handle);
                menu.Items[1].Text=pause.Text;
                menu.Show(Cursor.Position);
            }
        }
        if(m.Msg==0x312 && !dialog) Step((int)m.WParam==1?5:-5);
        if(m.Msg==0xff && wheel && !dialog) WheelInput(m.LParam);
        base.WndProc(ref m);
    }
    void Settings() {
        using(var f=Window("Settings",368,276)) {
            var start=Place(f,new CheckBox{Text="Start with Windows",Checked=File.Exists(startup)},20,14,330,32);
            var scroll=Place(f,new CheckBox{Text="Scroll over the tray icon to adjust by 5%",Checked=wheel},20,50,335,32);
            TextAt(f,"Global shortcuts · Increase / decrease by 5%",20,90,336,30);
            var list=Place(f,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList},20,126,328,32);
            list.Items.AddRange(new string[]{"Off","Ctrl + Alt + ↑ / ↓","Ctrl + Shift + ↑ / ↓","Alt + Shift + ↑ / ↓"});
            list.SelectedIndex=keys;
            var help=TextAt(f,"",20,160,332,58);
            ActionButton(f,"Cancel",148,224,94,f.Close);
            ActionButton(f,"Save",254,224,94,delegate {
                int old=keys;
                bool previous=wheel;
                try {
                    if(!Bind(list.SelectedIndex)) {Bind(old);help.Text="Shortcut already in use. Choose another.";return;}
                    if(!SetWheel(scroll.Checked)) throw new InvalidOperationException();
                    if(start.Checked && !File.Exists(startup)) {
                        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                        dynamic link=shell.CreateShortcut(startup);
                        link.TargetPath=Application.ExecutablePath;
                        link.WorkingDirectory=Application.StartupPath;
                        link.Save();
                    } else if(!start.Checked && File.Exists(startup)) File.Delete(startup);
                    using(var key=Registry.CurrentUser.CreateSubKey(options)) {
                        key.SetValue("Keys",keys);
                        key.SetValue("Wheel",wheel?1:0);
                    }
                    f.Close();
                } catch(Exception) {
                    Bind(old);SetWheel(previous);
                    help.Text="Could not save settings. Check startup folder access.";
                }
            });
            ShowDialogWindow(f);
        }
    }
    protected override void Dispose(bool disposing) {
        if(disposing && !closing) {
            closing=true;
            timer.Dispose();
            SystemEvents.DisplaySettingsChanged-=Changed;
            SystemEvents.PowerModeChanged-=Power;
            if(watcher!=null) watcher.Dispose();
            Bind(0);SetWheel(false);
            Shell_NotifyIcon(2,ref tray);
            menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
