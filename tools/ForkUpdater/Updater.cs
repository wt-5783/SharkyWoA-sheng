using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class Updater : ApplicationContext {
    const string Title = "WOA 更新";
    internal const string Flags = "-SkipUefi -NoReboot -NonInteractive";
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SharkyWoAUpdater");
    static readonly string State = Path.Combine(Home,"installed.txt");
    static readonly string Pending = Path.Combine(@"C:\WinShengUpdate",Release.First);
    static readonly string Cache = Path.Combine(Pending,Release.Initial.FileName);
    readonly EventWaitHandle request;
    readonly NotifyIcon tray;
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    DateTime next;
    bool busy;
    Form active;

    [STAThread] static void Main(string[] args) {
        bool auto = Array.IndexOf(args,"/auto") >= 0;
        bool first;
        using(var signal = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ShengForkUpdateCheck",out first)) {
            if (!first) { if(!auto) signal.Set(); return; }
            Directory.CreateDirectory(Home);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Updater(signal,auto));
        }
    }

    Updater(EventWaitHandle signal,bool auto) {
        request=signal;
        var menu=new ContextMenuStrip();
        menu.Items.Add("检查更新",null,(s,e)=>Check(true));
        menu.Items.Add("查看发布记录",null,(s,e)=>Process.Start("https://github.com/"+Release.Repo+"/releases"));
        menu.Items.Add("退出",null,(s,e)=>{ if(!busy) ExitThread(); else if(active!=null) active.Activate(); });
        tray=new NotifyIcon { Icon=SystemIcons.Information, Text=Title+" · 每 6 小时检查",ContextMenuStrip=menu,Visible=true };
        tray.DoubleClick+=(s,e)=>Check(true);
        next=DateTime.UtcNow.AddSeconds(20);
        if (!auto) request.Set();
        timer.Interval=500;
        timer.Tick+=(s,e)=>{
            timer.Interval=2000;
            if(request.WaitOne(0)) Check(true);
            else if(!busy && DateTime.UtcNow>=next) Check(false);
        };
        timer.Start();
    }
    protected override void ExitThreadCore() {
        timer.Dispose();
        tray.Visible=false;
        tray.Dispose();
        base.ExitThreadCore();
    }
    static void Log(string text) {
        try {File.AppendAllText(Path.Combine(Home,"updates.log"),DateTime.Now.ToString("s")+" "+text+Environment.NewLine);}
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
    }
    static void Info(string text) { MessageBox.Show(text,Title,MessageBoxButtons.OK,MessageBoxIcon.Information); }
    internal static Release Current() {
        if(File.Exists(State)) {
            var lines=File.ReadAllLines(State);
            return new Release {Tag=lines[0],Published=lines[1]};
        }
        return File.Exists(Path.Combine(Pending,"installed.ok")) ? Release.Initial : null;
    }
    internal static void Record(Release release, int rc, string path) {
        if(rc!=0) throw new InvalidOperationException(rc==1618 ? "另一项安装正在执行，请稍后再试。" :
            "返回码 "+rc+"。请查看 C:\\WinSheng\\logs\\update_on_tablet.log");
        string temp=path+".new";
        File.WriteAllLines(temp,new[]{release.Tag,release.Published});
        if(File.Exists(path)) File.Replace(temp,path,null);
        else File.Move(temp,path);
    }

    internal static bool Deferred(string path, string tag, bool manual) {
        return !manual && File.Exists(path) && File.ReadAllText(path)==tag &&
               File.GetLastWriteTimeUtc(path).AddHours(24)>DateTime.UtcNow;
    }

    async void Check(bool manual) {
        if (busy) { if(active!=null) active.Activate(); else if(manual) Info("正在检查更新，请稍候。"); return; }
        busy=true;
        next=DateTime.UtcNow.AddHours(6);
        tray.Text=Title+" · 正在检查";
        try {
            var current=Current();
            Release latest;
            try {latest=await Release.Latest();}
            catch(Exception e) {
                Log("Check failed: "+e.Message);
                next=DateTime.UtcNow.AddMinutes(30);
                if(current!=null || !File.Exists(Cache)) {
                    if(manual) Info("暂时无法检查更新，30 分钟后自动重试。\n"+e.Message);
                    return;
                }
                latest=Release.Initial;
            }
            if(!latest.NewerThan(current)) {
                if(manual) Info("没有更新的正式版。\n当前版本  "+(current==null?"未知":current.Tag));
                return;
            }
            var snooze=Path.Combine(Home,"later.txt");
            if(Deferred(snooze, latest.Tag, manual)) return;
            bool cached=latest.Tag==Release.First && File.Exists(Cache);
            using(var prompt=new UpdateForm(current,latest,cached)) {
                active=prompt;
                if(prompt.ShowDialog()!=DialogResult.OK) {
                    File.WriteAllText(snooze,latest.Tag);
                    Log("Deferred "+latest.Tag);
                    return;
                }
            }
            active=null;
            await Install(latest);
        } catch(Exception e) {
            Log("Update error: "+e.Message);
            Info("更新未完成。\n"+e.Message+"\n可从桌面重新检查。");
        } finally {
            busy=false;
            active=null;
            tray.Text=Title+" · 每 6 小时检查";
        }
    }

    async Task Install(Release item) {
        var temp=Path.Combine(Home,"work-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        Log("Selected "+item.Tag);
        using(var cancel=new CancellationTokenSource())
        using(var form=new Form {Text=Title,StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,
            ClientSize=new Size(410,100),MaximizeBox=false,MinimizeBox=true,AutoScaleMode=AutoScaleMode.Dpi}) {
            var text=new Label{Left=20,Top=18,Width=375,Height=29,Text="正在准备更新…"};
            var bar=new ProgressBar{Left=20,Top=53,Width=370,Height=16,Style=ProgressBarStyle.Marquee};
            form.Controls.AddRange(new Control[]{text,bar});
            bool installing=false;
            form.FormClosing+=(s,e)=>{
                if(e.CloseReason==CloseReason.UserClosing) {
                    e.Cancel=true;
                    if(!installing) { cancel.Cancel(); text.Text="正在取消…"; }
                }
            };
            active=form;
            form.Show();
            try {
                var progress=new Progress<int>(pct=>{
                    if(form.IsDisposed || installing) return;
                    text.Text="正在下载安装包  "+pct+"%";
                    bar.Style=ProgressBarStyle.Continuous;
                    bar.Value=pct;
                });
                cancel.CancelAfter(TimeSpan.FromMinutes(30));
                string zip=await item.Acquire(temp,Cache,progress,cancel.Token);
                text.Text="正在校验并解压驱动包…";
                bar.Style=ProgressBarStyle.Marquee;
                cancel.Token.ThrowIfCancellationRequested();
                string root=await Task.Run(()=>item.Unpack(zip,temp));
                cancel.Token.ThrowIfCancellationRequested();
                installing=true;
                form.ControlBox=false;
                text.Text="请确认管理员提示。安装期间请保持供电。";
                var start=new ProcessStartInfo {
                    FileName=Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                    Arguments="/d /s /c \"\""+Path.Combine(root,"Update-OnTablet.bat")+"\" "+Flags+"\"",
                    WorkingDirectory=root, UseShellExecute=true, Verb="runas"
                };
                int rc=await Task.Run(()=>{
                    using(var proc=Process.Start(start)) { proc.WaitForExit(); return proc.ExitCode; }
                });
                Log(item.Tag+" exit="+rc);
                Record(item,rc,State);
                form.Hide();
                Info("更新成功  "+item.Tag+"\n请保存工作后手动重启 Windows，让驱动生效。");
            } catch(Exception e) {
                var winError=e as Win32Exception;
                form.Hide();
                if (winError!=null && winError.NativeErrorCode==1223) {
                    Log("UAC cancelled"); Info("已取消安装。");
                } else if (!installing && cancel.IsCancellationRequested) {
                    Log("Download cancelled or timed out"); Info("下载已取消或超时，未安装更新。");
                } else throw;
            } finally {
                active=null;
                try { Directory.Delete(temp,true); }
                catch(IOException e) { Log(e.Message); }
                catch(UnauthorizedAccessException e) { Log(e.Message); }
            }
        }
    }
}

sealed class UpdateForm : Form {
    internal UpdateForm(Release current,Release latest,bool cached) {
        Text="WOA 更新";
        Font=new Font("Microsoft YaHei UI",10);
        ClientSize=new Size(488,292);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=false;
        MinimizeBox=false;
        BackColor=Color.White;
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        var title=Line("有新的 WOA 驱动和工具",20);
        title.Font=new Font(Font.FontFamily,15,FontStyle.Bold);
        title.Height=37;
        Line("当前版本     "+(current==null?"v1.9.2-hotfix":current.Tag),71);
        Line("可用版本     "+latest.Tag,100);
        Line("来源            "+Release.Repo+"   ·   "+(cached?"已下载":Math.Ceiling(latest.Size/1048576d)+" MB"),129);
        var note=Line("将信任本仓库的测试签名证书。跳过 UEFI，不自动重启。\n稍后提醒会暂停此版本的通知 24 小时。",169);
        note.Height=55; note.ForeColor=Color.FromArgb(80,89,104);
        var later=new Button {Text="稍后提醒",Left=226,Top=232,Width=110,Height=38,DialogResult=DialogResult.Cancel};
        var install=new Button {Text="立即更新",Left=346,Top=232,Width=116,Height=38,DialogResult=DialogResult.OK,
            BackColor=Color.FromArgb(0,94,172),ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
        Controls.AddRange(new Control[]{later,install});
        CancelButton=later;
        Shown+=(s,e)=>{ Activate(); later.Focus(); };
    }
    Label Line(string value,int y) {
        var label=new Label { Text=value,Left=26,Top=y,Width=444,Height=27 };
        Controls.Add(label);
        return label;
    }
}
