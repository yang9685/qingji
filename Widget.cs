using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using QRCoder;

sealed class NoteTab : Form {
    protected override bool ShowWithoutActivation=>true;
    public NoteTab(){
        Text="速记";
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;
        MinimumSize=new Size(1,1);
        DoubleBuffered=true;
        Cursor=Cursors.Hand;
        BackColor=Color.FromArgb(153,231,203);
        MouseEnter+=(_,_)=>BackColor=Color.FromArgb(188,248,226);
        MouseLeave+=(_,_)=>BackColor=Color.FromArgb(153,231,203);
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.ScaleTransform(Width/32f,Height/84f);
        using var ink=new SolidBrush(Color.FromArgb(22,58,49));
        using var pen=new Pen(ink,1.7f){LineJoin=System.Drawing.Drawing2D.LineJoin.Round};
        g.DrawLines(pen,new Point[]{new(16,12),new(9,12),new(9,26),new(23,26),new(23,19)});
        g.DrawPolygon(pen,new Point[]{new(14,21),new(15,18),new(22,11),new(24,13),new(17,20)});
        using var font=new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel);
        using var align=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
        g.DrawString("速",font,ink,new RectangleF(0,32,32,20),align);
        g.DrawString("记",font,ink,new RectangleF(0,51,32,20),align);
    }
}

class Widget : Form {
    readonly NoteTab noteTab=new();
    readonly Form page=new(){
        Text="轻记 · 速记",FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,
        BackColor=Color.FromArgb(34,41,51),StartPosition=FormStartPosition.Manual,
        AutoScaleMode=AutoScaleMode.None,MinimumSize=new Size(1,1)
    };
    readonly WebView2 editor=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(34,41,51)};
    bool tabReady,notesOpen,pageReady,closing;
    bool openOnLaunch=Environment.GetCommandLineArgs().Contains("--notes");
    readonly System.Windows.Forms.Timer slide=new(){Interval=15};
    readonly System.Diagnostics.Stopwatch slideClock=new();
    Rectangle pageBounds;
    bool opensRight,retracting;
    double reveal,slideFrom;
    int openFrames,closeFrames;
    readonly List<int> openingPositions=new(),closingPositions=new();
    NoteSlide overlay;
    int animationId;
    bool preparingSlide;
    static bool HeaderReady(Bitmap frame){
        // The editor always has a light title and toolbar, even on a blank note.
        for(int y=0;y<frame.Height/5;y+=2)
            for(int x=0;x<frame.Width;x+=2)
                if(frame.GetPixel(x,y).G>145)return true;
        return false;
    }
    async void AnimateNotes(bool opening){
        int id=++animationId;
        slide.Stop();
        retracting=!opening;
        slideFrom=reveal;
        if(!Visible||!page.Visible||!pageReady){
            FinishSlide();
            return;
        }
        editor.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{opening}));
        try{
            if(overlay==null){
                preparingSlide=true;
                for(int attempt=0;attempt<4;attempt++){
                    if(attempt>0)await Task.Delay(16);
                    if(id!=animationId)return;
                    using var stream=new MemoryStream();
                    await editor.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
                    if(id!=animationId)return;
                    stream.Position=0;
                    using var img=new Bitmap(stream);
                    if(!HeaderReady(img))continue;
                    using var frame=new Bitmap(img,pageBounds.Size);
                    overlay=new NoteSlide(page,frame);
                    break;
                }
                preparingSlide=false;
                if(overlay==null){FinishSlide();return;}
            }
            if(!ApplyReveal()){FinishSlide();return;}
            noteTab.Hide();
            page.Opacity=0;
            slideClock.Restart();
            slide.Start();
        }catch(Exception err){
            if(id!=animationId)return;
            if(test)File.WriteAllText(Path.Combine(dir,"slide-error.txt"),err.ToString());
            FinishSlide();
        }
    }
    void SlideFrame(){
        double t=Math.Min(1,slideClock.Elapsed.TotalMilliseconds/(retracting?235:275));
        double eased=t*t*(3-2*t);
        reveal=slideFrom+((retracting?0:1)-slideFrom)*eased;
        if(retracting)closeFrames++;else openFrames++;
        if(!ApplyReveal()||t>=1)FinishSlide();
    }
    bool ApplyReveal(){
        int width=Math.Clamp((int)Math.Round(pageBounds.Width*reveal),1,pageBounds.Width);
        if(!overlay.Draw(pageBounds,opensRight,width))return false;
        if(test)(retracting?closingPositions:openingPositions).Add(width);
        return true;
    }
    void FinishSlide(){
        ++animationId;
        preparingSlide=false;
        slide.Stop();
        slideClock.Reset();
        reveal=retracting?0:1;
        if(retracting){
            notesOpen=false;
            retracting=false;
            AlignTab();
            if(test)editor.CoreWebView2.PostWebMessageAsJson("""{"hiddenForTest":true}""");
        }else{
            noteTab.Hide();
            page.Opacity=1;
            if(overlay!=null)DwmFlush();
        }
        overlay?.Dispose();
        overlay=null;
    }
    void AlignPage(){
        if(!notesOpen||!Visible||WindowState==FormWindowState.Minimized){
            page.Hide();
            return;
        }
        var area=Screen.FromControl(this).WorkingArea;
        int left=Left-area.Left,right=area.Right-Right;
        int width=LogicalToDeviceUnits(294),height=Math.Min(area.Height,LogicalToDeviceUnits(404));
        bool flip=left<width&&right>left;
        int available=flip?right:left;
        width=Math.Min(width,Math.Max(available,LogicalToDeviceUnits(225)));
        int x=Math.Clamp(flip?Right:Left-width,area.Left,area.Right-width);
        int y=Math.Clamp(Top+LogicalToDeviceUnits(40),area.Top,area.Bottom-height);
        opensRight=flip;
        pageBounds=new Rectangle(x,y,width,height);
        if(overlay!=null||preparingSlide){FinishSlide();if(!notesOpen)return;}
        page.Bounds=pageBounds;
        if(!page.Visible)page.Opacity=reveal==0?0:1;
        if(page.TopMost!=TopMost)page.TopMost=TopMost;
        if(!page.Visible)page.Show(this);
    }
    void AlignTab(){
        if(!tabReady||noteTab.IsDisposed||IsDisposed)return;
        if(notesOpen){AlignPage();return;}
        page.Hide();
        if(!Visible||WindowState==FormWindowState.Minimized){noteTab.Hide();return;}
        int w=LogicalToDeviceUnits(32),h=LogicalToDeviceUnits(84);
        var screen=Screen.FromControl(this).WorkingArea;
        bool right=Left-w<screen.Left&&Right+w<=screen.Right;
        int x=right?Right:Math.Max(screen.Left,Left-w);
        int y=Math.Clamp(Top+LogicalToDeviceUnits(66),screen.Top,screen.Bottom-h);
        if(noteTab.Width!=w||noteTab.Height!=h||noteTab.Tag is not bool side||side!=right){
            noteTab.Tag=right;
            using var path=new System.Drawing.Drawing2D.GraphicsPath();
            int r=w/2;
            path.AddArc(0,0,r,r,180,90);
            path.AddLine(w,0,w,h);
            path.AddArc(0,h-r,r,r,90,90);
            path.CloseFigure();
            if(right){
                using var mirror=new System.Drawing.Drawing2D.Matrix(-1,0,0,1,w,0);
                path.Transform(mirror);
            }
            noteTab.Region=new Region(path);
        }
        if(noteTab.MaximumSize!=new Size(w,h))noteTab.MaximumSize=new Size(w,h);
        noteTab.SetBounds(x,y,w,h);
        if(noteTab.TopMost!=TopMost)noteTab.TopMost=TopMost;
        if(!noteTab.Visible){
            noteTab.Show(this);
            noteTab.SetBounds(x,y,w,h);
        }
    }
    void OpenNotes(){
        bool animate=!notesOpen||retracting;
        notesOpen=true;
        AlignTab();
        if(animate)AnimateNotes(true);
        page.Activate();
        editor.Focus();
        if(pageReady)editor.CoreWebView2.PostWebMessageAsJson("""{"focus":true}""");
    }
    async Task SetupNotes(CoreWebView2Environment env){
        page.Controls.Add(editor);
        page.Deactivate+=(_,_)=>{
            if(!notesOpen||retracting||closing||!pageReady||!page.Visible)return;
            BeginInvoke(()=>{
                if(notesOpen&&!closing&&page.Visible&&GetForegroundWindow()!=page.Handle)
                    editor.CoreWebView2.PostWebMessageAsJson("""{"dismiss":true}""");
            });
        };
        page.FormClosing+=(_,e)=>{
            if(e.CloseReason==CloseReason.UserClosing&&!closing){
                e.Cancel=true;
                editor.CoreWebView2?.PostWebMessageAsJson("""{"dismiss":true}""");
            }
        };
        await editor.EnsureCoreWebView2Async(env);
        var core=editor.CoreWebView2;
        core.Settings.IsStatusBarEnabled=false;
        core.Settings.IsZoomControlEnabled=false;
        core.NewWindowRequested+=(_,e)=>e.Handled=true;
        var notesUrl=local.Urls.First()+"/notes";
        core.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=notesUrl;
        core.WebMessageReceived+=(_,e)=>{
            var msg=e.TryGetWebMessageAsString();
            if(msg=="ready"){
                pageReady=true;
                view.CoreWebView2.PostWebMessageAsJson("""{"getNotes":true}""");
                if(tabReady&&openOnLaunch){openOnLaunch=false;OpenNotes();}
                if(notesOpen)core.PostWebMessageAsJson("""{"focus":true}""");
            }else if(msg=="showError"){
                Reveal();OpenNotes();
            }else if(msg=="hide"){
                if(notesOpen&&!retracting)AnimateNotes(false);
            }else if(msg=="quit"){
                closing=true;Close();
            }else if(msg.StartsWith("write:")){
                view.CoreWebView2.PostWebMessageAsJson(msg.Substring(6));
            }else if(test&&msg=="testOutside"){
                Activate();
                view.Focus();
            }else if(test&&msg.StartsWith("result:")){
                if(msg=="result:ok"&&(notesOpen||page.Visible||!noteTab.Visible))msg="result:outside click";
                if(msg=="result:ok"&&(openFrames<2||closeFrames<2||slide.Enabled||page.Region!=null))msg="result:slide";
                if(test)File.WriteAllText(Path.Combine(dir,"motion.txt"),$"width={pageBounds.Width} open={string.Join(',',openingPositions)} close={string.Join(',',closingPositions)}");
                view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{pageResult=msg.Substring(7)}));
            }
        };
        core.Navigate(notesUrl);
    }
    static readonly bool test=Environment.GetCommandLineArgs().Contains("--test");
    static readonly string dir=Path.Combine(AppContext.BaseDirectory,test?"test-data":"数据");
    static readonly string file=Path.Combine(dir,"tasks.json");
    static readonly string key=Guid.NewGuid().ToString("N");
    static readonly string html=new StreamReader(typeof(Widget).Assembly.GetManifestResourceStream("ui")).ReadToEnd();
    static readonly string notesHtml=new StreamReader(typeof(Widget).Assembly.GetManifestResourceStream("notes")).ReadToEnd();
    readonly WebView2 view=new(){Dock=DockStyle.Fill};
    readonly NotifyIcon tray=new();
    readonly ContextMenuStrip trayMenu=new();
    readonly Icon trayIcon=CreateTrayIcon();
    static Icon CreateTrayIcon(){
        using var bitmap=new Bitmap(32,32);
        using var g=Graphics.FromImage(bitmap);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var mint=new SolidBrush(Color.FromArgb(153,231,203));
        g.FillEllipse(mint,1,1,30,30);
        using var pen=new Pen(Color.FromArgb(22,58,49),4){
            StartCap=System.Drawing.Drawing2D.LineCap.Round,
            EndCap=System.Drawing.Drawing2D.LineCap.Round,
            LineJoin=System.Drawing.Drawing2D.LineJoin.Round
        };
        g.DrawLines(pen,new Point[]{new(8,16),new(14,22),new(24,10)});
        var handle=bitmap.GetHicon();
        try{using var icon=Icon.FromHandle(handle);return (Icon)icon.Clone();}
        finally{DestroyIcon(handle);}
    }
    void Reveal(){
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        if(!Visible)Show();
        BringToFront();
        Activate();
    }
    void ToggleWindow(){
        if(Visible&&WindowState!=FormWindowState.Minimized)Hide();
        else Reveal();
    }
    void SetupTray(){
        ShowInTaskbar=false;
        Icon=trayIcon;
        var toggle=trayMenu.Items.Add("显示轻记",null,(_,_)=>ToggleWindow());
        trayMenu.Opening+=(_,_)=>toggle.Text=Visible&&WindowState!=FormWindowState.Minimized?"隐藏轻记":"显示轻记";
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("退出轻记",null,(_,_)=>Close());
        tray.Text="轻记";
        tray.Icon=trayIcon;
        tray.ContextMenuStrip=trayMenu;
        tray.MouseClick+=(_,e)=>{if(e.Button==MouseButtons.Left)ToggleWindow();};
        tray.Visible=true;
        FormClosed+=(_,_)=>{
            tray.Visible=false;
            tray.Dispose();
            trayMenu.Dispose();
            trayIcon.Dispose();
        };
    }
    readonly object gate=new();
    WebApplication local,lan;
    string data="""{"groups":["收集箱","工作","生活"],"tasks":[]}""";
    int rev;
    static bool StartupLink(string action){
        // 自测只在隔离目录里创建快捷方式。
        string folder=test?dir:Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        if(string.IsNullOrEmpty(folder))throw new DirectoryNotFoundException();
        string path=Path.Combine(folder,"轻记-QingJi.lnk");
        if(!File.Exists(path)&&action!="startup:on")return false;
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic link=shell.CreateShortcut(path);
        const string owner="QingJi Desktop Startup";
        if(File.Exists(path)&&link.Description!=owner)throw new IOException("快捷方式重名");
        if(action=="startup:off"){
            File.Delete(path);
            return false;
        }
        if(action=="startup:on"){
            link.TargetPath=Application.ExecutablePath;
            link.WorkingDirectory=AppContext.BaseDirectory;
            link.Description=owner;
            link.Arguments="";
            link.Save();
        }
        return File.Exists(path)&&string.Equals((string)shell.CreateShortcut(path).TargetPath,
            Application.ExecutablePath,StringComparison.OrdinalIgnoreCase);
    }
    [STAThread] static void Main(){
        string instance=test?"QingJiTest":"QingJiDesktop1";
        using var wake=new EventWaitHandle(false,EventResetMode.AutoReset,instance+".Show");
        using var singleton=new Mutex(true,instance,out var first);
        if(!first){wake.Set();return;}
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(dir);
        using var widget=new Widget();
        using var poll=new System.Windows.Forms.Timer{Interval=400};
        poll.Tick+=(_,_)=>{if(wake.WaitOne(0))widget.Reveal();};
        poll.Start();
        Application.Run(widget);
    }
    WebApplication Listen(string ip,int port,string token){
        var b=WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.UseUrls($"http://{ip}:{port}");
        var app=b.Build();
        app.Run(async ctx=>{
            var r=ctx.Request;var s=ctx.Response;
            s.Headers["Cache-Control"]="no-store";
            s.Headers["X-Frame-Options"]="DENY";
            s.Headers["Referrer-Policy"]="no-referrer";
            if(ip=="127.0.0.1"&&r.Path=="/notes"&&r.Method=="GET"){
                s.ContentType="text/html;charset=utf-8";await s.WriteAsync(notesHtml);return;
            }
            if(r.Path=="/" && r.Method=="GET"){
                s.ContentType="text/html;charset=utf-8";await s.WriteAsync(html);return;
            }
            if(r.Path!="/data" || r.Headers.Authorization!="Bearer "+token){s.StatusCode=403;return;}
            string next=null;
            if(r.Method=="POST"){
                using var reader=new StreamReader(r.Body);
                next=await reader.ReadToEndAsync();
                using var doc=JsonDocument.Parse(next);
                if(doc.RootElement.GetProperty("groups").GetArrayLength()<1 || doc.RootElement.GetProperty("tasks").ValueKind!=JsonValueKind.Array){s.StatusCode=400;return;}
            }
            string result;
            lock(gate){
                if(next!=null){
                    if(r.Query["v"]!=rev.ToString()){s.StatusCode=409;return;}
                    File.WriteAllText(file+".tmp",next);
                    if(File.Exists(file))File.Copy(file,file+".bak",true);
                    File.Move(file+".tmp",file,true);
                    data=next;rev++;
                }else if(r.Query["v"]==rev.ToString()){s.StatusCode=204;return;}
                result="{\"v\":"+rev+",\"data\":"+data+"}";
            }
            s.ContentType="application/json";await s.WriteAsync(result);
        });
        app.StartAsync().GetAwaiter().GetResult();return app;
    }
    static string Address(){
        return NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
          .OrderBy(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211?0:1)
          .Select(n=>n.GetIPProperties()).Where(p=>p.GatewayAddresses.Count>0)
          .SelectMany(p=>p.UnicastAddresses).Select(a=>a.Address.ToString())
          .First(a=>System.Text.RegularExpressions.Regex.IsMatch(a,@"^(192\.168\.|10\.|172\.(1[6-9]|2\d|3[01])\.)"));
    }
    public Widget(){
        Text="轻记"; FormBorderStyle=FormBorderStyle.None;Opacity=.91;BackColor=Color.FromArgb(28,34,43);
        SetupTray();
        MinimumSize=new Size(320,360);Size=new Size(392,566);
        StartPosition=FormStartPosition.Manual;
        var area=Screen.PrimaryScreen.WorkingArea;
        Location=new Point(area.Right-Width-32,area.Top+48);
        var settings=Path.Combine(dir,"window.json");
        if(!test && File.Exists(settings)){
            try{var a=JsonSerializer.Deserialize<int[]>(File.ReadAllText(settings));
                var box=new Rectangle(a[0],a[1],a[2],a[3]);
                if(Screen.AllScreens.Any(x=>x.WorkingArea.Contains(new Point(box.X+100,box.Y+22))))Bounds=box;
                Opacity=Math.Clamp(a[4],55,100)/100d;TopMost=a[5]==1;
            }catch{}
        }
        FormClosing+=(_,e)=>{
            if(!test&&pageReady&&!closing&&e.CloseReason==CloseReason.UserClosing){
                e.Cancel=true;editor.CoreWebView2.PostWebMessageAsJson("""{"quit":true}""");return;
            }
            if(!test && WindowState==FormWindowState.Normal)
            try{File.WriteAllText(settings,JsonSerializer.Serialize(new[]{Left,Top,Width,Height,(int)Math.Round(Opacity*100),TopMost?1:0}));}catch{}};
        Controls.Add(view);
        slide.Tick+=(_,_)=>SlideFrame();
        noteTab.MouseClick+=(_,e)=>{if(e.Button==MouseButtons.Left)OpenNotes();};
        LocationChanged+=(_,_)=>AlignTab();
        SizeChanged+=(_,_)=>AlignTab();
        VisibleChanged+=(_,_)=>AlignTab();
        DpiChanged+=(_,_)=>AlignTab();
        FormClosed+=(_,_)=>{tabReady=false;closing=true;++animationId;slide.Dispose();overlay?.Dispose();page.Dispose();noteTab.Dispose();};
        Shown+=async (_,_)=>{
            try{
                if(!test && File.Exists(file))data=File.ReadAllText(file);
                using var parsed=JsonDocument.Parse(data);
                local=Listen("127.0.0.1",0,key);
                var origin=local.Urls.First();
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(dir,"WebView"));
                await view.EnsureCoreWebView2Async(env);
                var core=view.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.Settings.IsStatusBarEnabled=false;
                core.Settings.IsZoomControlEnabled=false;
                core.NavigationStarting+=(_,e)=>e.Cancel=!e.Uri.StartsWith(origin+"/");
                core.NewWindowRequested+=(_,e)=>e.Handled=true;
                core.WebMessageReceived+=async (_,e)=>{
                    var m=e.TryGetWebMessageAsString();
                    if(m=="ready"){
                        tabReady=true;AlignTab();
                        if(pageReady&&openOnLaunch){openOnLaunch=false;OpenNotes();}
                    }
                    if(m.StartsWith("notes:")){
                        if(pageReady)editor.CoreWebView2.PostWebMessageAsJson(m.Substring(6));
                        return;
                    }
                    if(test&&m=="openNotes"){
                        Reveal();
                        OpenNotes();
                        for(int i=0;i<120&&(!pageReady||preparingSlide||slide.Enabled);i++)await Task.Delay(50);
                        if(pageReady&&page.Visible&&!noteTab.Visible&&page.Right==Left)
                            editor.CoreWebView2.PostWebMessageAsJson("""{"test":true}""");
                        else core.PostWebMessageAsJson(JsonSerializer.Serialize(new{pageResult=$"ready={pageReady} visible={page.Visible} tab={noteTab.Visible} right={page.Right} left={Left}"}));
                        return;
                    }
                    if(m is "startup:get" or "startup:on" or "startup:off"){
                        try{
                            bool startup=StartupLink(m);
                            if(m=="startup:on"&&!startup)throw new IOException();
                            core.PostWebMessageAsJson(JsonSerializer.Serialize(new{startup}));
                        }catch{
                            core.PostWebMessageAsJson("""{"startupError":"无法访问启动快捷方式，请检查启动文件夹权限。"}""");
                        }
                        return;
                    }
                    if(test && m.StartsWith("test:")){
                        if(m.StartsWith("test:ok")){
                            Reveal();
                            ToggleWindow();
                            if(Visible||noteTab.Visible||ShowInTaskbar||!tray.Visible||tray.Icon==null)m="test:tray hide failed";
                            trayMenu.Items[0].PerformClick();
                            if(!Visible||ShowInTaskbar)m="test:tray restore failed";
                            if(!noteTab.Visible||noteTab.ShowInTaskbar||noteTab.Owner!=this)m="test:note tab";
                            if(noteTab.Width!=LogicalToDeviceUnits(32))m="test:note width "+noteTab.Width;
                        }
                        File.WriteAllText(Path.Combine(dir,"result"),m);
                        trayMenu.Items[2].PerformClick();
                        return;
                    }
                    if(m=="close"){Close();return;}
                    if(m=="min"){Hide();return;}
                    int hit=m switch {
                        "move"=>2, "w"=>10, "e"=>11, "n"=>12, "nw"=>13,
                        "ne"=>14, "s"=>15, "sw"=>16, "se"=>17, _=>0
                    };
                    if(hit!=0){
                        var pos=Cursor.Position;
                        ReleaseCapture();
                        SendMessage(Handle,0xA1,hit,(pos.X & 0xffff)|(pos.Y<<16));return;
                    }
                    if(m=="pin"){TopMost=!TopMost;AlignTab();}
                    if(m.StartsWith("alpha"))Opacity=Math.Clamp(int.Parse(m.Substring(5)),55,100)/100d;
                    if(m=="disconnect" && lan!=null){await lan.StopAsync();await lan.DisposeAsync();lan=null;}
                    if(m=="connect" && lan==null){
                        try{
                            var token=Guid.NewGuid().ToString("N");
                            lan=Listen(test?"127.0.0.1":Address(),0,token);
                            if(test){
                                // The self-test talks only to the loopback listener.
                                using var client=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler{UseProxy=false});
                                var endpoint=lan.Urls.First()+"/data";
                                if((int)(await client.GetAsync(endpoint)).StatusCode!=403)throw new Exception();
                                client.DefaultRequestHeaders.Authorization=new("Bearer",token);
                                if(!(await client.GetStringAsync(endpoint)).Contains("详情"))throw new Exception();
                            }
                            var url=lan.Urls.First()+"/#"+token;
                            core.PostWebMessageAsJson(JsonSerializer.Serialize(new{url,qr=Convert.ToBase64String(PngByteQRCodeHelper.GetQRCode(url,QRCodeGenerator.ECCLevel.M,6))}));
                        }catch(Exception err){if(test)File.WriteAllText(Path.Combine(dir,"err"),err.ToString());core.PostWebMessageAsJson("""{"error":"请检查电脑是否已连接家庭 Wi-Fi"}""");}
                    }
                    core.PostWebMessageAsJson(JsonSerializer.Serialize(new{pin=TopMost,alpha=Math.Round(Opacity*100)}));
                };
                core.Navigate(origin+"/"+(test?"?test":"")+"#"+key);
                await SetupNotes(env);
            }catch(Exception ex){if(test)File.WriteAllText(Path.Combine(dir,"result"),ex.ToString());else MessageBox.Show(ex.Message);Close();}
        };
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmFlush();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,int w,int l);
}
