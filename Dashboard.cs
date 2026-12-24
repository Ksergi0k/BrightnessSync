using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Win32;

partial class BrightnessSync {
    readonly Timer timer=new Timer{Interval=100};
    readonly Dictionary<string,int> edits=new Dictionary<string,int>();
    List<Output> displays=new List<Output>();
    string source, captureSource, captureTarget;
    DateTime noticeUntil;
    void Notice(string message) {
        status.Text=message;
        noticeUntil=DateTime.UtcNow.AddSeconds(4);
    }
    int master=-1, last=-1, pending=-1;
    bool busy, paused, manual, dirty=true, dialog, closing;
    DateTime next, verify, resume;
    readonly Panel stack=new Panel{AutoScroll=true};
    readonly Label status=new Label();
    readonly Button pause=new Button();
    readonly Dictionary<string,Level> levels=new Dictionary<string,Level>();
    Color paper,card,ink,muted,accent,rail;
    int D(int n){return (int)Math.Round(n*scale);}
    float scale;

    class Level : Control {
        public int value=-1;
        public Action<int> change;
        public Color rail,accent;
        public Level() {
            DoubleBuffered=true;
            TabStop=true;
            AccessibleRole=AccessibleRole.Slider;
            Cursor=Cursors.Hand;
        }
        public void Set(int n) {
            value=n;
            Enabled=n>=0;
            AccessibleDescription=n>=0?n+"%":"Unavailable";
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int y=Height/2,r=Height/3,x=r+(Width-2*r)*Math.Max(0,value)/100;
            using(var pen=new Pen(rail,Math.Max(3,Height/6))) {
                pen.StartCap=pen.EndCap=LineCap.Round;
                g.DrawLine(pen,r,y,Width-r,y);
                if(value>=0) {
                    pen.Color=accent;
                    g.DrawLine(pen,r,y,x,y);
                    using(var brush=new SolidBrush(accent)) g.FillEllipse(brush,x-r,y-r,2*r,2*r);
                    int dot=r/3;
                    g.FillEllipse(Brushes.White,x-dot,y-dot,2*dot,2*dot);
                }
            }
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,ClientRectangle);
        }
        void Drag(int x){change(Math.Max(0,Math.Min(100,(int)Math.Round(100.0*(x-Height/3)/(Width-2*(Height/3))))));}
        protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left){Focus();Capture=true;Drag(e.X);}}
        protected override void OnMouseMove(MouseEventArgs e){if(Capture && e.Button==MouseButtons.Left) Drag(e.X);}
        protected override void OnMouseUp(MouseEventArgs e){Capture=false;}
        protected override bool IsInputKey(Keys k){return k>=Keys.Left && k<=Keys.Down || base.IsInputKey(k);}
        protected override void OnKeyDown(KeyEventArgs e) {
            if(e.KeyCode>=Keys.Left && e.KeyCode<=Keys.Down)
                change(Math.Max(0,Math.Min(100,value+(e.KeyCode==Keys.Left || e.KeyCode==Keys.Down?-1:1))));
        }
    }
    T Place<T>(Control parent,T c,int x,int y,int w,int h) where T:Control {
        c.SetBounds(D(x),D(y),D(w),D(h));
        parent.Controls.Add(c);
        return c;
    }
    Label TextAt(Control parent,string text,int x,int y,int w,int h) {
        return Place(parent,new Label{Text=text,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft},x,y,w,h);
    }
    Button ActionButton(Control parent,string text,int x,int y,int w,Action action) {
        var b=Place(parent,new Button{Text=text},x,y,w,32);
        Style(b);
        b.Click+=delegate{action();};
        return b;
    }
    void Style(Button b) {
        b.FlatStyle=FlatStyle.Flat;
        b.FlatAppearance.BorderSize=0;
        b.BackColor=card;
        b.ForeColor=accent;
        b.Cursor=Cursors.Hand;
    }
    public BrightnessSync(Icon sun) {
        using(var g=CreateGraphics()) scale=g.DpiX/96f;
        bool dark=(int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0;
        paper=ColorTranslator.FromHtml(dark?"#191D25":"#EFF3F9");
        card=ColorTranslator.FromHtml(dark?"#252B35":"#FFFFFF");
        ink=ColorTranslator.FromHtml(dark?"#F2F6FB":"#19263B");
        muted=ColorTranslator.FromHtml(dark?"#B8C6D9":"#475C74");
        accent=ColorTranslator.FromHtml(dark?"#77DCCC":"#006E65");
        rail=ColorTranslator.FromHtml(dark?"#485362":"#DCE5EE");
        BackColor=paper; ForeColor=ink;
        Font=new Font("Segoe UI",10);
        Text="BrightnessSync";
        Icon=sun;
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        StartPosition=FormStartPosition.Manual;
        TopMost=true;
        KeyPreview=true;
        KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Escape) Hide();};
        Deactivate+=delegate{if(!dialog) Hide();};
        FormClosing+=delegate(object s,FormClosingEventArgs e){
            if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
        };
        TextAt(this,Text,18,10,208,40).Font=new Font("Segoe UI",15,FontStyle.Bold);
        ActionButton(this,"Settings",257,14,92,Settings);
        ActionButton(this,"×",356,14,36,Hide).Font=new Font("Segoe UI",14);
        Controls.Add(stack);
        status.ForeColor=muted;
        status.TextAlign=ContentAlignment.MiddleLeft;
        status.Text="Detecting displays…";
        Controls.Add(status);
        Style(pause);
        pause.Text="Pause sync";
        pause.Click+=delegate{Pause();};
        Controls.Add(pause);
        LayoutRows();
        StartWindows(sun);
        timer.Tick+=Tick;
        timer.Start();
    }
    void Pause() {
        paused=!paused;
        pause.Text=paused?"Resume sync":"Pause sync";
        if(!paused) manual=false;
        dirty=true;
    }
    void LayoutRows() {
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        int height=Math.Min(D(92*(1+displays.Count)),Math.Max(D(92),area.Height-D(142)));
        ClientSize=new Size(D(408),height+D(126));
        stack.SetBounds(D(14),D(60),D(380),height);
        status.SetBounds(D(18),height+D(62),D(248),D(60));
        pause.SetBounds(D(274),height+D(74),D(118),D(34));
        if(Visible) PositionPanel(area);
    }
    void PositionPanel(Rectangle area) {
        Location=new Point(Math.Max(area.Left,Math.Min(area.Right-Width,Cursor.Position.X-Width/2)),
            Math.Max(area.Top,Math.Min(area.Bottom-Height,Cursor.Position.Y-Height)));
    }
    void OpenPanel() {
        if(dialog) return;
        LayoutRows();
        PositionPanel(Screen.FromPoint(Cursor.Position).WorkingArea);
        dirty=true;
        Show(); Activate();
    }
    void Row(string id,string name,int index,bool calibrate) {
        var row=Place(stack,new Panel{BackColor=card},0,index*92,380,84);
        var title=TextAt(row,name,14,7,calibrate?148:290,31);
        title.Font=new Font(Font,FontStyle.Bold);
        if(calibrate) {
            var actions=Place(row,new Panel{BackColor=paper},166,7,140,32);
            ActionButton(actions,"Add point",0,0,98,()=>QueuePoint(id));
            ActionButton(actions,"…",100,0,40,()=>Calibrate(id)).AccessibleName="Edit calibration";
        }
        var percent=TextAt(row,"—",308,7,58,31);
        percent.TextAlign=ContentAlignment.MiddleRight;
        percent.ForeColor=accent;
        var level=Place(row,new Level{rail=rail,accent=accent,AccessibleName=name,Tag=percent},12,42,356,30);
        levels.Add(id,level);
        level.change=n=>{
            if(id=="") Adjust(n);
            else {
                manual=true;
                edits[id]=n;
                ShowLevel(id,n);
                dirty=true;
            }
        };
    }
    void ShowLevel(string id,int n) {
        Level l;
        if(!levels.TryGetValue(id,out l)) return;
        l.Set(n);
        ((Label)l.Tag).Text=n<0?"N/A":n+"%";
    }
    void Adjust(int n) {
        pending=master=Math.Max(0,Math.Min(100,n));
        manual=false;
        edits.Clear();
        ShowLevel("",master);
        foreach(var o in displays) if(o.value>=0) ShowLevel(o.id,o.range.Map(master));
        dirty=true;
    }
    void Step(int delta){if(master>=0) Adjust(master+delta);}
    void Render(List<Output> found,string primary,bool failed) {
        bool rebuild=levels.Count==0 || primary!=source ||
            !found.Select(o=>o.id+o.title).SequenceEqual(displays.Select(o=>o.id+o.title));
        displays=found;
        source=primary;
        if(rebuild) {
            stack.SuspendLayout();
            while(stack.Controls.Count>0) stack.Controls[0].Dispose();
            levels.Clear();
            Row("","All displays",0,false);
            int i=0;
            foreach(var o in displays) Row(o.id,o.id==source?"Source · "+o.title:o.title,++i,source!=null && o.id!=source);
            LayoutRows();
            stack.ResumeLayout();
        }
        int width=stack.Width-(stack.Height<D(92*levels.Count)?SystemInformation.VerticalScrollBarWidth:0);
        foreach(Control row in stack.Controls) {
            row.Width=width;
            foreach(Control c in row.Controls) {
                if(c is Level) c.Width=width-D(24);
                else if(c.Left>D(300)) c.Left=width-D(72);
                else if(c is Panel) c.Left=width-D(214);
                else c.Width=width-D(row.Controls.Count==4?236:92);
            }
        }
        var first=displays.Find(o=>o.value>=0);
        master=first==null?-1:first.value;
        ShowLevel("",master);
        foreach(var o in displays) ShowLevel(o.id,o.value);
        if(DateTime.UtcNow<noticeUntil && !failed) return;
        status.Text=failed?"Could not set source brightness.":first==null?"No displays available. Check DDC/CI.":
            paused?"Automatic sync paused":source==null?"Manual control · No WMI source":
            manual?"Manual mode · Move All displays to sync":
            displays.Any(o=>o.value<0)?"Display unavailable · Check DDC/CI":"Automatic sync on";
    }

    async void Tick(object sender,EventArgs args) {
        var now=DateTime.UtcNow;
        if(busy || dialog || now<resume || (!dirty && now<next)) return;
        busy=true;
        bool full=dirty || now>=verify;
        dirty=false;
        var changes=new Dictionary<string,int>(edits);
        edits.Clear();
        int all=pending;
        pending=-1;
        string original=source;
        string target=captureTarget, expected=captureSource;
        captureTarget=null;
        bool failed=false;
        try {
            var panels=await Task.Run(()=>{
                int wanted;
                if(original!=null && changes.TryGetValue(original,out wanted)) failed=!SetPanel(original,wanted);
                else if(original!=null && all>=0) failed=!SetPanel(original,all);
                return Panels();
            });
            if(closing) return;
            string primary=panels.Count==0?null:panels[0].id;
            int value=primary==null?-1:panels[0].value;
            if(!full && value==last && original==primary) return;
            if(value!=last && value>=0 && last>=0 && all<0 && changes.Count==0 && edits.Count==0)
                manual=false;
            bool sync=(!paused && !manual && target==null && captureTarget==null || all>=0) && !failed && value>=0;
            var found=await Task.Run(()=>{
                var targets=Targets(panels,delegate(Output o) {
                    o.range=LoadRange(primary,o.id);
                    int n;
                    if(changes.TryGetValue(o.id,out n)) return n;
                    if(primary==null && original==null) return all;
                    return sync?o.range.Map(value):-1;
                });
                if(primary!=null) targets.Insert(0,panels[0]);
                NameDisplays(targets);
                return targets;
            });
            if(closing) return;
            if(target!=null) {
                var monitor=found.Find(o=>o.id==target);
                if(failed || primary!=expected || value<0 || monitor==null || monitor.value<0)
                    Notice("Could not read both displays. Point not saved.");
                else CapturePoint(primary,value,monitor,SaveProfile);
            }
            last=value;
            verify=DateTime.UtcNow.AddSeconds(Visible?4:30);
            if(pending<0 && edits.Count==0 && !levels.Values.Any(l=>l.Capture))
                Render(found,primary,failed);
            else dirty=true;
        } catch(Exception) {
            Notice(target==null?"Display scan failed. Retrying…":"Scan failed. Point not saved.");
            verify=DateTime.MinValue;
        } finally {
            busy=false;
            next=DateTime.UtcNow.AddMilliseconds(Visible?900:watcher==null?1800:8000);
        }
    }

    Form Window(string title,int width,int height) {
        var f=new Form{Text=title,Font=Font,BackColor=paper,ForeColor=ink,ShowInTaskbar=false,
            FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,
            MinimizeBox=false,MaximizeBox=false,ClientSize=new Size(D(width),D(height)),TopMost=true};
        f.KeyPreview=true;
        f.KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Escape) f.Close();};
        return f;
    }
    void ShowDialogWindow(Form f) {
        dialog=true;
        try {f.ShowDialog(this);}
        finally {dialog=false;dirty=true;}
    }
    void QueuePoint(string id) {
        if(source==null || captureTarget!=null) return;
        captureSource=source;
        captureTarget=id;
        dirty=true;
        Notice("Reading brightness…");
    }
    static void SaveProfile(string primary,string id,RangePair range) {
        string path=Profile(primary,id);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path+".tmp",range.ToString());
        if(File.Exists(path)) File.Replace(path+".tmp",path,null); else File.Move(path+".tmp",path);
    }
    void CapturePoint(string primary,int value,Output monitor,Action<string,string,RangePair> save) {
        try {
            var range=monitor.range.WithPoint(value,monitor.value);
            save(primary,monitor.id,range);
            monitor.range=range;
            Notice("Saved point "+value+"% → "+monitor.value+"%");
        } catch(ArgumentException) {
            Notice("Point conflicts with the curve. Use … to edit.");
        } catch(Exception) {Notice("Could not save this profile.");}
    }
    void Calibrate(string id) {
        var o=displays.Find(item=>item.id==id);
        if(source==null || o==null || busy || edits.Count>0 || pending>=0) {
            status.Text="Wait for the displays to update, then try again.";
            return;
        }
        using(var f=Window("Calibration",370,448)) {
            TextAt(f,o.title,18,8,334,32).Font=new Font(Font,FontStyle.Bold);
            TextAt(f,"Keep at least two points. Click Save to apply changes or Cancel to discard them.",18,42,334,52);
            TextAt(f,"Source %",18,98,100,28);
            TextAt(f,"Display %",130,98,100,28);
            var rows=Place(f,new FlowLayoutPanel{AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false},18,130,334,210);
            var help=TextAt(f,"Use Add point on the monitor to record current levels.",18,342,334,48);
            var inputs=new List<NumericUpDown>();
            var buttons=new List<Button>();
            Action updateButtons=delegate {
                foreach(var button in buttons) button.Enabled=buttons.Count>2;
            };
            Action<int> removeAt=index=>{
                inputs.RemoveRange(index*2,2);
                buttons.RemoveAt(index);
                rows.Controls[index].Dispose();
            };
            int[] p=o.range.points;
            for(int i=0;i<p.Length;i+=2) {
                var row=new Panel{Margin=Padding.Empty,Size=new Size(D(310),D(43))};
                rows.Controls.Add(row);
                for(int j=0;j<2;j++)
                    inputs.Add(Place(row,new NumericUpDown{Value=p[i+j],AccessibleName=(j==0?"Source ":"Display ")+(i/2+1)},j*112,3,96,30));
                var remove=ActionButton(row,"Delete",220,0,86,delegate {
                    removeAt(rows.Controls.IndexOf(row));
                    updateButtons();
                    help.Text="Point removed. Click Save to keep changes.";
                });
                remove.AccessibleName="Delete point at "+p[i]+"%";
                buttons.Add(remove);
            }
            updateButtons();
            ActionButton(f,"Reset",18,398,90,delegate {
                while(buttons.Count>2) removeAt(buttons.Count-1);
                updateButtons();
                inputs[0].Value=inputs[1].Value=0;
                inputs[2].Value=inputs[3].Value=100;
                help.Text="Click Save to restore the default curve.";
            });
            ActionButton(f,"Cancel",152,398,90,f.Close);
            ActionButton(f,"Save",252,398,98,delegate {
                try {
                    var r=new RangePair(inputs.Select(n=>(int)n.Value).ToArray());
                    SaveProfile(source,id,r);
                    o.range=r;
                    manual=false;
                    f.Close();
                } catch(ArgumentException ex){help.Text=ex.Message;}
                catch(Exception){help.Text="Could not save this profile.";}
            });
            ShowDialogWindow(f);
        }
    }
}
