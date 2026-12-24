using System.Collections.Generic;
using System.Linq;
using System;
using System.Management;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.IO;

[assembly:System.Reflection.AssemblyVersion("2.0.0.0")]
partial class BrightnessSync : Form {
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
    class Output {
        public string id, title;
        public int value=-1;
        public RangePair range=new RangePair();
        public override string ToString(){return title+(value<0?" (unavailable)":"");}
    }
    static List<Output> Panels() {
        var list=new List<Output>();
        try {
            using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightness WHERE Active=True"))
            using(var rows=query.Get())
                foreach(ManagementObject row in rows)
                    using(row) {
                        string id=row["InstanceName"].ToString().ToUpperInvariant();
                        int level=Convert.ToInt32(row["CurrentBrightness"]);
                        if(level>=0 && level<=100)
                            list.Add(new Output{id=id,title="WMI · "+Model(id),value=level});
                    }
        } catch(Exception) { }
        list.Sort((a,b)=>String.CompareOrdinal(a.id,b.id));
        return list;
    }
    static string Model(string id) {
        var parts=id.Split('\\');
        return parts.Length>1?parts[1]:id;
    }
    static bool SetPanel(string id,int value) {
        try {
            using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorBrightnessMethods"))
            using(var rows=query.Get())
                foreach(ManagementObject row in rows)
                    using(row)
                        if(String.Equals(row["InstanceName"].ToString(),id,StringComparison.OrdinalIgnoreCase)) {
                            if(Convert.ToUInt32(row.InvokeMethod("WmiSetBrightness",new object[]{(uint)0,(byte)value}))!=0) return false;
                            Thread.Sleep(130);
                            return true;
                        }
        } catch(Exception) { }
        return false;
    }
    static int Brightness(IntPtr handle,int wanted) {
        uint actual,max;
        if(!GetVCPFeatureAndVCPFeatureReply(handle,16,IntPtr.Zero,out actual,out max) ||
           max==0 || max>65535 || actual>max) return -1;
        if(wanted>=0) {
            uint desired=(uint)((wanted*max+50)/100);
            if(actual!=desired) {
                if(!SetVCPFeature(handle,16,desired)) return -1;
                Thread.Sleep(110);
                return Brightness(handle,-1);
            }
        }
        return (int)((100*actual+max/2)/max);
    }
    // EDD_GET_DEVICE_INTERFACE_NAME gives the PnP instance, including the connection.
    static string Instance(string display,int index) {
        Device d=new Device {size=Marshal.SizeOf(typeof(Device))};
        if(!EnumDisplayDevices(display,index,ref d,1) || String.IsNullOrEmpty(d.id)) return "";
        string path=d.id.ToUpperInvariant();
        int end=path.IndexOf("#{",StringComparison.Ordinal);
        return path.StartsWith(@"\\?\") && end>4?path.Substring(4,end-4).Replace('#','\\'):"";
    }
    static List<Output> Targets(List<Output> panels,Func<Output,int> request) {
        var result=new List<Output>();
        foreach(var other in panels.Skip(1)) {
            int wanted=request(other);
            if(wanted>=0 && other.value!=wanted) {
                var read=SetPanel(other.id,wanted)?Panels().Find(o=>o.id==other.id):null;
                other.value=read==null?-1:read.value;
            }
            result.Add(other);
        }
        EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,delegate(IntPtr h,IntPtr dc,IntPtr rect,IntPtr data) {
            Info info=new Info {size=Marshal.SizeOf(typeof(Info))};
            uint count;
            if(!GetMonitorInfo(h,ref info) || !GetNumberOfPhysicalMonitorsFromHMONITOR(h,out count) || count==0) return true;
            Physical[] physical=new Physical[count];
            if(!GetPhysicalMonitorsFromHMONITOR(h,count,physical)) return true;
            try {
                for(int i=0;i<physical.Length;i++) {
                    string id=Instance(info.device,i);
                    if(id!="" && panels.Any(o=>o.id==id || o.id.StartsWith(id+"_",StringComparison.Ordinal))) continue;
                    string number=info.device.Replace(@"\\.\DISPLAY","")+(count>1?"."+(i+1):"");
                    var output=new Output{id="DDC:"+(id==""?info.device+":"+i:id),
                        title="Display "+number+" · "+(id==""?physical[i].name:Model(id))};
                    output.value=Brightness(physical[i].handle,request(output));
                    result.Add(output);
                }
            } finally {
                foreach(var item in physical) DestroyPhysicalMonitor(item.handle);
            }
            return true;
        },IntPtr.Zero);
        return result;
    }

    public class RangePair {
        public readonly int[] points;
        public RangePair():this(new int[]{0,0,100,100}) {}
        public RangePair(int[] values) {
            if(values.Length<4 || values.Length>202 || values.Length%2!=0)
                throw new ArgumentException("Use at least two points.");
            for(int i=0;i<values.Length;i++)
                if(values[i]<0 || values[i]>100 || (i>=2 && (values[i]<values[i-2] || (i%2==0 && values[i]==values[i-2]))))
                    throw new ArgumentException("Source must increase. Display cannot decrease.");
            points=(int[])values.Clone();
        }
        public RangePair WithPoint(int source,int display) {
            var updated=new List<int>(points);
            int i=0;
            while(i<updated.Count && updated[i]<source) i+=2;
            if(i<updated.Count && updated[i]==source) updated[i+1]=display;
            else updated.InsertRange(i,new[]{source,display});
            return new RangePair(updated.ToArray());
        }
        public int Map(int x) {
            if(x<=points[0]) return points[1];
            for(int i=2;i<points.Length;i+=2) {
                if(x>points[i]) continue;
                int width=points[i]-points[i-2];
                return points[i-1]+((x-points[i-2])*(points[i+1]-points[i-1])+width/2)/width;
            }
            return points[points.Length-1];
        }
        public override string ToString(){return String.Join(" ",points);}
        public static RangePair Parse(string s) {
            return new RangePair(Array.ConvertAll(s.Trim().Split(' '),Int32.Parse));
        }
    }
    static readonly string config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BrightnessSync","levels.txt");
    static string Profile(string source,string target) {
        using(var hash=System.Security.Cryptography.SHA256.Create()) {
            byte[] key=hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(source+"|"+target));
            return Path.Combine(Path.GetDirectoryName(config),"levels-"+BitConverter.ToString(key).Replace("-","")+".txt");
        }
    }
    static RangePair LoadRange(string source,string target) {
        if(source!=null) try {
            string path=Profile(source,target);
            // Only the original pair can own the old, unlabelled calibration.
            if(!File.Exists(path) && Model(source)=="EDO4179" && Model(target)=="XMI34B1") path=config;
            if(File.Exists(path)) return RangePair.Parse(File.ReadAllText(path));
        } catch(Exception) { }
        return new RangePair();
    }
    static void NameDisplays(IEnumerable<Output> displays) {
        try {
            using(var query=new ManagementObjectSearcher(@"root\wmi","SELECT * FROM WmiMonitorID WHERE Active=True"))
            using(var rows=query.Get())
                foreach(ManagementObject row in rows)
                    using(row) {
                        var raw=row["UserFriendlyName"] as ushort[];
                        if(raw==null) continue;
                        string name=new string(raw.TakeWhile(c=>c!=0).Select(c=>(char)c).ToArray()).Trim();
                        if(name.Length==0) continue;
                        string id=row["InstanceName"].ToString().ToUpperInvariant();
                        foreach(var o in displays) {
                            if(o.id==id) o.title=name;
                            else if(o.id.StartsWith("DDC:") && id.StartsWith(o.id.Substring(4)+"_",StringComparison.Ordinal))
                                o.title=o.title.Split('·')[0]+"· "+name;
                        }
                    }
        } catch(ManagementException) {} catch(UnauthorizedAccessException) {} catch(COMException) {}
    }
    [STAThread] static void Main(string[] args) {
        if(args.Length==1 && args[0]=="--check") {
            var panels=Panels();
            var targets=Targets(panels,o=>-1);
            NameDisplays(panels.Take(1).Concat(targets));
            var lines=new List<string>();
            if(panels.Count==0) lines.Add("WMI: No active brightness source");
            else lines.Add("Source: "+panels[0].title+" "+panels[0].value+"%");
            foreach(var output in targets)
                lines.Add(output.ToString()+(output.value<0?"":" "+output.value+"%"));
            File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"check.txt"),lines,System.Text.Encoding.UTF8);
            return;
        }
        bool first;
        using(var mutex=new Mutex(true,@"Local\BrightnessSync",out first)) {
            if(!first) return;
            Application.EnableVisualStyles();
            using(var stream=typeof(BrightnessSync).Assembly.GetManifestResourceStream("Sun.ico"))
            using(var sun=new Icon(stream,SystemInformation.SmallIconSize))
            using(var app=new BrightnessSync(sun)) Application.Run();
        }
    }
}
