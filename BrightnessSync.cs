using System;
using System.Management;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.IO;

class BrightnessSync {
    const string Target = @"MONITOR\XMI34B1\";
    const string Panel = @"DISPLAY\EDO4179\";
    delegate bool Callback(IntPtr h, IntPtr dc, IntPtr rect, IntPtr data);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Info {
        public int size;
        public Rectangle monitor, work;
        public int flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string device;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Device {
        public int size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string description;
        public int flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string key;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Physical {
        public IntPtr handle;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string name;
    }
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,Callback callback,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr h, ref Info info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevices(string name,int index,ref Device device,int flags);
    [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h,out uint count);
    [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h,uint count,[Out] Physical[] monitors);
    [DllImport("dxva2.dll")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h,byte code,IntPtr type,out uint value,out uint max);
    [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr h,byte code,uint value);
    [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitor(IntPtr h);
    static int ReadPanel() {
        using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightness WHERE Active=True"))
        using(var rows=query.Get())
            foreach(ManagementObject row in rows)
                using(row)
                    if(row["InstanceName"].ToString().StartsWith(Panel,StringComparison.OrdinalIgnoreCase))
                        return Convert.ToInt32(row["CurrentBrightness"]);
        return -1;
    }
    static int lastLevel=-1;
    static DateTime nextCheck;
    static string Sync(bool preview) {
        int level=ReadPanel();
        if(level<0 || level>100) return "Экран ноутбука недоступен";
        if(!preview && level==lastLevel && DateTime.UtcNow<nextCheck) return null;
        lastLevel=-1;
        string status="Xiaomi не подключён";
        EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,delegate(IntPtr h,IntPtr dc,IntPtr rect,IntPtr data) {
            Info info=new Info {size=Marshal.SizeOf(typeof(Info))};
            Device d=new Device {size=Marshal.SizeOf(typeof(Device))};
            if(!GetMonitorInfo(h,ref info) || !EnumDisplayDevices(info.device,0,ref d,0) ||
               !d.id.StartsWith(Target,StringComparison.OrdinalIgnoreCase)) return true;
            status="Xiaomi недоступен по DDC/CI";
            uint count,actual,max;
            Physical[] p=new Physical[1];
            if(!GetNumberOfPhysicalMonitorsFromHMONITOR(h,out count) || count!=1 ||
               !GetPhysicalMonitorsFromHMONITOR(h,1,p)) return true;
            IntPtr handle=p[0].handle;
            try {
                if(!GetVCPFeatureAndVCPFeatureReply(handle,16,IntPtr.Zero,out actual,out max) || max==0 || max>65535) return false;
                uint desired=(uint)((level*max+50)/100);
                if(!preview && actual!=desired) {
                    if(!SetVCPFeature(handle,16,desired)) return false;
                    Thread.Sleep(250);
                    if(!GetVCPFeatureAndVCPFeatureReply(handle,16,IntPtr.Zero,out actual,out max)) return false;
                }
                if(actual==desired) {
                    lastLevel=level;
                    nextCheck=DateTime.UtcNow.AddSeconds(30);
                }
                status="Ноутбук "+level+"% · Xiaomi "+actual+"/"+max;
                return false;
            } finally { DestroyPhysicalMonitor(handle); }
        },IntPtr.Zero);
        return status;
    }
    static volatile bool paused;
    static int busy;
    static NotifyIcon icon;
    static void Update(object sender,EventArgs args) {
        if(paused || Interlocked.Exchange(ref busy,1)!=0) return;
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                string result;
                try { result=Sync(false); } catch(Exception) { result="Ошибка чтения яркости"; }
                if(!paused && result!=null) icon.Text=result;
            } finally { Interlocked.Exchange(ref busy,0); }
        });
    }
    [STAThread] static void Main(string[] args) {
        if(args.Length==1 && args[0]=="--check") {
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"check.txt"),Sync(true));
            return;
        }
        bool first;
        using(var mutex=new Mutex(true,@"Local\BrightnessSync_XMI34B1",out first)) {
            if(!first) return;
            using(var stream=typeof(BrightnessSync).Assembly.GetManifestResourceStream("Sun.ico"))
            using(var sun=new Icon(stream,SystemInformation.SmallIconSize))
            using(icon=new NotifyIcon())
            using(var timer=new System.Windows.Forms.Timer {Interval=2000}) {
                var menu=new ContextMenuStrip();
                var pause=new ToolStripMenuItem("Приостановить");
                pause.Click+=delegate {
                    paused=!paused;
                    pause.Text=paused?"Возобновить":"Приостановить";
                    if(paused) icon.Text="Синхронизация приостановлена";
                    else { Interlocked.Exchange(ref lastLevel,-1); Update(null,null); }
                };
                menu.Items.Add(pause);
                menu.Items.Add("Выход",null,delegate { Application.Exit(); });
                icon.Icon=sun;
                icon.Text="BrightnessSync";
                icon.ContextMenuStrip=menu;
                icon.Visible=true;
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=delegate { Interlocked.Exchange(ref lastLevel,-1); };
                timer.Tick+=Update;
                timer.Start();
                Update(null,null);
                Application.Run();
                icon.Visible=false;
            }
        }
    }
}


