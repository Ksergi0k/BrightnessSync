using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
partial class BrightnessSync {
    class Tests {
        [STAThread] public static void Main() {
            var legacy=RangePair.Parse("10 5 90 65");
            if(legacy.Map(0)!=5 || legacy.Map(50)!=35 || legacy.Map(100)!=65) throw new Exception("Legacy");
            var curve=RangePair.Parse("0 5 25 12 50 29 75 55 100 85");
            if(curve.Map(50)!=29 || curve.Map(60)!=39 || curve.Map(90)!=73) throw new Exception("Interpolation");
            foreach(string text in new[]{"1 2","0 0 0 10","0 0 50 90 100 70","0 0 100 101"}) {
                try {RangePair.Parse(text);throw new Exception("Invalid curve");} catch(ArgumentException){}
            }
            var added=new RangePair().WithPoint(55,59);
            if(added.ToString()!="0 0 55 59 100 100" || added.Map(55)!=59) throw new Exception("Insert");
            if(added.WithPoint(55,60).ToString()!="0 0 55 60 100 100") throw new Exception("Replace");
            if(added.WithPoint(0,5).Map(0)!=5 || added.WithPoint(75,100).Map(90)!=100) throw new Exception("Limits");
            if(RangePair.Parse(curve.WithPoint(60,40).ToString()).Map(60)!=40) throw new Exception("Sixth point");
            Application.EnableVisualStyles();
            using(var icon=new Icon("Sun.ico"))
            using(var f=new BrightnessSync(icon)) {
                f.timer.Stop();
                var list=new List<Output>{
                    new Output{id="1",title="EDO4179",value=50},
                    new Output{id="2",title="Display 2 · Mi Monitor",value=29,range=curve},
                    new Output{id="3",title="Display 3 · Dell U2723QE",value=35,range=legacy}
                };
                f.Render(list,"1",false);
                f.Location=new Point(-10000,-10000); f.Show(); Application.DoEvents();
                f.stack.Controls[2].Controls.OfType<Panel>().Single().Controls.OfType<Button>().First(b=>b.Text=="Add point").PerformClick();
                if(f.captureTarget!="2" || f.captureSource!="1") throw new Exception("Capture request");
                f.captureTarget=null;
                string saved=null;
                f.CapturePoint("1",40,list[2],(source,id,r)=>saved=source+"/"+id+"/"+r);
                if(saved!="1/3/10 5 40 35 90 65") throw new Exception("Save point");
                f.CapturePoint("1",80,new Output{id="3",value=20,range=list[2].range},(source,id,r)=>saved="unexpected");
                if(saved=="unexpected" || list[2].range.points.Length!=6) throw new Exception("Conflict");
                bool deleted=false;
                f.BeginInvoke((Action)delegate {
                    var editor=f.OwnedForms.Single(w=>w.Text=="Calibration");
                    try {
                        var rows=editor.Controls.OfType<FlowLayoutPanel>().Single().Controls;
                        rows[1].Controls.OfType<Button>().Single().PerformClick();
                        deleted=rows.Count==2 && rows[1].Controls.OfType<NumericUpDown>().First().Value==90 &&
                            rows.Cast<Control>().All(row=>!row.Controls.OfType<Button>().Single().Enabled);
                    } finally {editor.Close();}
                });
                f.Calibrate("3");
                if(!deleted || list[2].range.ToString()!="10 5 40 35 90 65") throw new Exception("Delete and cancel");
                f.Step(5);
                if(f.master!=55 || f.levels["2"].value!=34) throw new Exception("Master");
                f.Render(list,"1",false);
                if(Environment.GetEnvironmentVariable("CHECK_TRAY")=="1") {
                    var id=new Identifier{size=System.Runtime.InteropServices.Marshal.SizeOf(typeof(Identifier)),window=f.Handle,id=1};
                    Rectangle bounds;
                    if(Shell_NotifyIconGetRect(ref id,out bounds)<0) throw new Exception("Tray icon");
                    Console.WriteLine("Tray registered. WMI events: "+(f.watcher!=null)+", wheel: "+f.wheel);
                }
                list=new List<Output>(list); list.RemoveAt(2);
                f.Render(list,"1",false);
                if(f.levels.Count!=3) throw new Exception("Disconnect");
                f.Render(new List<Output>(),null,false);
                if(f.master!=-1) throw new Exception("No devices");
            }
            Console.WriteLine("Passed");
        }
    }
}
