using System;
using System.Management;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.IO;

class BrightnessSync : Form {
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
    static void SetPanel(int value) {
        using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessMethods"))
        using(var rows=query.Get())
            foreach(ManagementObject row in rows)
                using(row)
                    if(row["InstanceName"].ToString().StartsWith(Panel,StringComparison.OrdinalIgnoreCase)) {
                        row.InvokeMethod("WmiSetBrightness",new object[]{(uint)0,(byte)value});
                        Thread.Sleep(130);
                        return;
                    }
    }
    static int External(int wanted) {
        int result=-1;
        EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,delegate(IntPtr h,IntPtr dc,IntPtr rect,IntPtr data) {
            Info info=new Info {size=Marshal.SizeOf(typeof(Info))};
            Device d=new Device {size=Marshal.SizeOf(typeof(Device))};
            if(!GetMonitorInfo(h,ref info) || !EnumDisplayDevices(info.device,0,ref d,0) ||
               !d.id.StartsWith(Target,StringComparison.OrdinalIgnoreCase)) return true;

            uint count,actual,max;
            Physical[] p=new Physical[1];
            if(!GetNumberOfPhysicalMonitorsFromHMONITOR(h,out count) || count!=1 ||
               !GetPhysicalMonitorsFromHMONITOR(h,1,p)) return true;
            IntPtr handle=p[0].handle;
            try {
                if(!GetVCPFeatureAndVCPFeatureReply(handle,16,IntPtr.Zero,out actual,out max) || max==0 || max>65535) return false;
                uint desired=wanted<0?actual:(uint)((wanted*max+50)/100);
                if(actual!=desired) {
                    if(!SetVCPFeature(handle,16,desired)) return false;
                    Thread.Sleep(110);
                    if(!GetVCPFeatureAndVCPFeatureReply(handle,16,IntPtr.Zero,out actual,out max) || max==0) return false;
                }
                if(actual<=max) result=(int)Math.Round(100.0*actual/max);
                return false;
            } finally { DestroyPhysicalMonitor(handle); }
        },IntPtr.Zero);
        return result;
    }

    public class RangePair {
        public int low,high=100,min,max=100;
        public int Map(int x) {
            if(x<=low) return min;
            if(x>=high) return max;
            return min+((x-low)*(max-min)+(high-low)/2)/(high-low);
        }
        public RangePair With(bool upper,int x,int y) {
            var r=(RangePair)MemberwiseClone();
            if(upper){r.high=x;r.max=y;} else {r.low=x;r.min=y;}
            if(r.low<0 || r.min<0 || r.high>100 || r.max>100 || r.low>=r.high || r.min>=r.max)
                throw new ArgumentException("На обоих экранах минимум должен быть ниже максимума.");
            return r;
        }
        public override string ToString(){ return String.Join(" ",low,min,high,max); }
        public static RangePair Parse(string s) {
            var n=Array.ConvertAll(s.Trim().Split(' '),Int32.Parse);
            if(n.Length!=4) throw new FormatException();
            return new RangePair().With(false,n[0],n[1]).With(true,n[2],n[3]);
        }
    }
    static readonly string config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BrightnessSync","levels.txt");
    RangePair range=new RangePair();
    readonly NotifyIcon tray=new NotifyIcon();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=100};
    TrackBar master,panel,monitor;
    Label total,a,b,note;
    Button lower,upper;
    int pendingA=-1,pendingB=-1,last=-1,external=-1;
    bool linkedRequest,busy,paused,manual,refresh=true;
    DateTime next,verify;
    static Color ink=Color.FromArgb(30,43,63),blue=Color.FromArgb(24,87,164);
    Label Caption(string text,int x,int y,int w,int size,bool bold) {
        var l=new Label{Text=text,ForeColor=ink,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)};
        l.SetBounds(x,y,w,30);
        Controls.Add(l);
        return l;
    }
    TrackBar Slider(string title,int top,out Label percent) {
        Caption(title,18,top,278,10,true);
        var label=percent=Caption("—",302,top,70,10,true);
        label.TextAlign=ContentAlignment.TopRight;
        label.ForeColor=blue;
        var bar=new TrackBar{AccessibleName=title,Maximum=100,TickStyle=TickStyle.None,AutoSize=false,Enabled=false,LargeChange=5};
        bar.SetBounds(12,top+27,364,34);
        Controls.Add(bar);
        bar.Scroll+=delegate {
            label.Text=bar.Value+"%";
            linkedRequest=bar==master;
            manual=!linkedRequest;
            if(linkedRequest) {
                pendingA=bar.Value;
                pendingB=-1;
                Display(panel,a,bar.Value);
                if(monitor.Enabled) Display(monitor,b,range.Map(bar.Value));
            } else if(bar==panel) pendingA=bar.Value;
            else pendingB=bar.Value;
            next=DateTime.MinValue;
            lower.Enabled=upper.Enabled=false;
            note.Text=linkedRequest?"Общая яркость учитывает сохранённые пороги.":"Ручная настройка обоих экранов";
        };
        return bar;
    }
    Button Threshold(bool top,int y) {
        var btn=new Button{FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(231,241,255),ForeColor=blue,Enabled=false};
        btn.FlatAppearance.BorderSize=0;
        btn.SetBounds(18,y,354,42);
        Controls.Add(btn);
        btn.Click+=delegate {
            try {
                var r=range.With(top,panel.Value,monitor.Value);
                Directory.CreateDirectory(Path.GetDirectoryName(config));
                string tmp=config+".tmp";
                File.WriteAllText(tmp,r.ToString());
                if(File.Exists(config)) File.Replace(tmp,config,null); else File.Move(tmp,config);
                range=r;
                Titles();
                note.Text=top?"Верхний порог сохранён":"Нижний порог сохранён";
            } catch(ArgumentException e){note.Text=e.Message;}
              catch(Exception){note.Text="Не удалось сохранить настройки.";}
        };
        return btn;
    }
    void Titles(){
        lower.Text=String.Format("Синхронизировать нижний порог   {0}% → {1}%",range.low,range.min);
        upper.Text=String.Format("Синхронизировать верхний порог   {0}% → {1}%",range.high,range.max);
    }
    public BrightnessSync(Icon sun) {
        Font=new Font("Segoe UI",9);
        AutoScaleMode=AutoScaleMode.Dpi;
        AutoScaleDimensions=new SizeF(96,96);
        Text="BrightnessSync";
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        StartPosition=FormStartPosition.Manual;
        TopMost=true;
        BackColor=Color.White;
        ClientSize=new Size(390,431);
        Caption("Яркость экранов",18,14,294,14,true);
        var close=Caption("×",345,10,35,16,false);
        close.Cursor=Cursors.Hand;
        close.Click+=delegate {Hide();};
        master=Slider("Общая яркость",56,out total);
        var divider=new Panel{BackColor=Color.FromArgb(219,228,239)};
        divider.SetBounds(18,124,354,1);
        Controls.Add(divider);
        panel=Slider("Встроенный экран",138,out a);
        monitor=Slider("Внешний · Xiaomi",206,out b);
        lower=Threshold(false,278);
        upper=Threshold(true,327);
        note=Caption("Для калибровки настройте экраны по отдельности и сохраните пару.",18,379,354,9,false);
        note.Height=48;
        try {if(File.Exists(config)) range=RangePair.Parse(File.ReadAllText(config));}
        catch(Exception){note.Text="Ошибка настроек. Используется диапазон 0–100%.";}
        Titles();
        Deactivate+=delegate {Hide();};
        FormClosing+=delegate(object s,FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
        KeyPreview=true;
        KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Hide();};
        var menu=new ContextMenuStrip();
        menu.Items.Add("Яркость экранов",null,delegate {OpenPanel();});
        var pause=new ToolStripMenuItem("Приостановить");
        pause.Click+=delegate {
            paused=!paused;
            pause.Text=paused?"Возобновить":"Приостановить";
            if(!paused){manual=false;last=-1;}
            refresh=true;
        };
        menu.Items.Add(pause);
        menu.Items.Add("Выход",null,delegate {Application.Exit();});
        tray.Icon=sun;
        tray.Text=Text;
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=delegate(object s,MouseEventArgs e){if(e.Button==MouseButtons.Left)OpenPanel();};
        tray.Visible=true;
        timer.Tick+=Tick;
        timer.Start();
    }
    void OpenPanel(){
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        Location=new Point(Math.Max(area.Left,Math.Min(area.Right-Width,Cursor.Position.X-Width/2)),
            Cursor.Position.Y<area.Top+Height?area.Top:Math.Min(area.Bottom-Height,Cursor.Position.Y-Height));
        refresh=true;
        lower.Enabled=upper.Enabled=false;
        Show();
        Activate();
    }
    static int ReadSafe(int requested){
        try {
            if(requested>=0) SetPanel(requested);
            return ReadPanel();
        } catch(Exception){return -1;}
    }
    static int ExternalSafe(int requested){
        try {return External(requested);} catch(Exception){return -1;}
    }
    async void Tick(object sender,EventArgs args) {
        if(busy || (!refresh && DateTime.UtcNow<next)) return;
        busy=true;
        bool force=refresh;
        refresh=false;
        int x=pendingA,y=pendingB;
        bool linked=linkedRequest;
        linkedRequest=false;
        pendingA=pendingB=-1;
        try {
            int level=await System.Threading.Tasks.Task.Run(()=>ReadSafe(x));
            if(IsDisposed) return;
            bool changed=level>=0 && level!=last;
            if(changed && last>=0 && x<0 && y<0 && pendingA<0 && pendingB<0) manual=false;
            bool auto=(linked || (!manual && !paused)) && level>=0;
            last=level;
            if(force || changed || y>=0 || x>=0 || DateTime.UtcNow>=verify || external<0) {
                int requested=y>=0?y:auto?range.Map(level):-1;
                external=await System.Threading.Tasks.Task.Run(()=>ExternalSafe(requested));
                if(IsDisposed) return;
                verify=DateTime.UtcNow.AddSeconds(Visible?3:30);
            }
            if(pendingA<0 && !master.Capture) Display(master,total,level);
            if(pendingA<0 && !panel.Capture) Display(panel,a,level);
            if(!linkedRequest && pendingB<0 && !monitor.Capture) Display(monitor,b,external);
            lower.Enabled=upper.Enabled=level>=0 && external>=0 && pendingA<0 && pendingB<0 && !refresh;
            if(level<0 || external<0) note.Text=level<0?"Встроенный экран недоступен":"Проверьте подключение Xiaomi и DDC/CI.";
            else if(linked) note.Text=paused?"Оба экрана настроены. Автосинхронизация на паузе.":"Общая яркость учитывает сохранённые пороги.";
            else if(x>=0 || y>=0) note.Text="Ручная настройка. Выберите порог для этой пары.";
            else if(force || changed || note.Text.StartsWith("Проверьте") || note.Text.StartsWith("Встроенный")) note.Text=paused?"Автосинхронизация приостановлена":manual?
                "Для синхронизации измените общую яркость или нажмите клавишу яркости.":"Для калибровки настройте экраны по отдельности и сохраните пару.";
            tray.Text=(paused?"Пауза · ":"")+"Ноутбук "+a.Text+" · Xiaomi "+b.Text;
            next=(pendingA>=0 || pendingB>=0)?DateTime.MinValue:DateTime.UtcNow.AddMilliseconds(Visible?650:1800);
        } finally {busy=false;}
    }
    static void Display(TrackBar bar,Label label,int value) {
        bar.Enabled=value>=0;
        if(value>=0) bar.Value=Math.Min(100,value);
        label.Text=value>=0?value+"%":"—";
    }
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();tray.Visible=false;tray.Dispose();}
        base.Dispose(disposing);
    }
    [STAThread] static void Main(string[] args) {
        if(args.Length==1 && args[0]=="--check") {
            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"check.txt"),
                "Ноутбук "+ReadSafe(-1)+"% · Xiaomi "+ExternalSafe(-1)+"%");
            return;
        }
        bool first;
        using(var mutex=new Mutex(true,@"Local\BrightnessSync_XMI34B1",out first)) {
            if(!first) return;
            Application.EnableVisualStyles();
            using(var stream=typeof(BrightnessSync).Assembly.GetManifestResourceStream("Sun.ico"))
            using(var sun=new Icon(stream,SystemInformation.SmallIconSize))
            using(var app=new BrightnessSync(sun)) Application.Run();
        }
    }
}
