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

class Widget : Form {
    static readonly bool test=Environment.GetCommandLineArgs().Contains("--test");
    static readonly string dir=Path.Combine(AppContext.BaseDirectory,test?"test-data":"数据");
    static readonly string file=Path.Combine(dir,"tasks.json");
    static readonly string key=Guid.NewGuid().ToString("N");
    static readonly string html=new StreamReader(typeof(Widget).Assembly.GetManifestResourceStream("ui")).ReadToEnd();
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
        FormClosing+=(_,e)=>{if(!test && WindowState==FormWindowState.Normal)
            try{File.WriteAllText(settings,JsonSerializer.Serialize(new[]{Left,Top,Width,Height,(int)Math.Round(Opacity*100),TopMost?1:0}));}catch{}};
        Controls.Add(view);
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
                            if(Visible||ShowInTaskbar||!tray.Visible||tray.Icon==null)m="test:tray hide failed";
                            trayMenu.Items[0].PerformClick();
                            if(!Visible||ShowInTaskbar)m="test:tray restore failed";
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
                    if(m=="pin")TopMost=!TopMost;
                    if(m.StartsWith("alpha"))Opacity=Math.Clamp(int.Parse(m.Substring(5)),55,100)/100d;
                    if(m=="disconnect" && lan!=null){await lan.StopAsync();await lan.DisposeAsync();lan=null;}
                    if(m=="connect" && lan==null){
                        try{
                            var token=Guid.NewGuid().ToString("N");
                            lan=Listen(test?"127.0.0.1":Address(),0,token);
                            if(test){
                                using var client=new System.Net.Http.HttpClient();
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
            }catch(Exception ex){if(test)File.WriteAllText(Path.Combine(dir,"result"),ex.ToString());else MessageBox.Show(ex.Message);Close();}
        };
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,int w,int l);
}
