using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;

namespace ShengForkUpdater;

public sealed partial class MainWindow : Window
{
    enum Stage { Idle, Checking, Ready, Downloading, Verifying, Installing, Done, Error }
    Stage stage;
    Release item;
    CancellationTokenSource cancellation, checkCancellation;
    int failedChecks;
    bool manual, dismissed;
    internal bool Busy => stage is Stage.Checking or Stage.Downloading or Stage.Verifying or Stage.Installing;
    internal bool NeedsRetry => failedChecks > 0 && !Busy && stage != Stage.Ready;
    internal DateTime Next = DateTime.UtcNow.AddSeconds(20);
    internal void ScheduleQuickRetry() {
        if (NeedsRetry) {
            var soon = DateTime.UtcNow.AddSeconds(10);
            if (soon < Next) Next = soon;
        }
    }
    [DllImport("user32")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint hwnd);
    nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        if (AppWindow.Presenter is OverlappedPresenter p) {
            p.IsMaximizable = false;
            p.IsResizable = false;
        }
        AppWindow.Closing += (_, e) => { e.Cancel = true; Dismiss(null, null); };
        Source.NavigateUri = new Uri("https://github.com/"+Release.Repo+"/releases");
    }

    internal void ShowWindow()
    {
        if (!AppWindow.IsVisible) {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            double scale = GetDpiForWindow(Handle) / 96.0;
            int w = Math.Min(area.Width, (int)(540 * scale));
            int h = Math.Min(area.Height, (int)(472 * scale));
            AppWindow.MoveAndResize(new RectInt32(area.X+(area.Width-w)/2, area.Y+(area.Height-h)/2, w, h));
        }
        if (AppWindow.Presenter is OverlappedPresenter p && p.State == OverlappedPresenterState.Minimized) p.Restore();
        Activate();
        AppWindow.Show();
        SetForegroundWindow(Handle);
    }

    void Display(Stage value, string heading, string text)
    {
        stage = value;
        bool ready = value == Stage.Ready;
        bool transfer = value is Stage.Downloading or Stage.Verifying or Stage.Installing;
        bool error = value == Stage.Error;
        Heading.Text = heading;
        Message.Text = text;
        TargetRow.Visibility = ready || transfer ? Visibility.Visible : Visibility.Collapsed;
        SymbolIcon.Visibility = Busy ? Visibility.Collapsed : Visibility.Visible;
        SymbolIcon.Glyph = error ? "\uE7BA" : ready ? "\uE895" : "\uE73E";
        NoteIcon.Glyph = error ? "\uE7BA" : "\uE946";
        Spinner.Visibility = Busy ? Visibility.Visible : Visibility.Collapsed;
        Spinner.IsActive = Busy;
        Progress.Visibility = transfer ? Visibility.Visible : Visibility.Collapsed;
        Progress.IsIndeterminate = transfer;
        SecondaryAction.Visibility = ready || error || Busy ? Visibility.Visible : Visibility.Collapsed;
        SecondaryAction.Content = ready ? "24 小时后提醒" : Busy && value != Stage.Installing ? "取消" : "关闭";
        SecondaryAction.IsEnabled = value != Stage.Installing;
        PrimaryAction.Visibility = Busy ? Visibility.Collapsed : Visibility.Visible;
        PrimaryAction.Content = ready ? "立即更新" : error ? "重新检查" : "完成";
        if (!transfer && !ready) PackageSize.Text = "";
    }

    void Offer(Release latest, bool cached)
    {
        item = latest;
        Available.Text = latest.Tag;
        Source.NavigateUri = new Uri(latest.Page);
        PackageSize.Text = (cached ? "已下载 · " : "") + Math.Ceiling(latest.Size/1048576d) + " MB";
        Display(Stage.Ready, "有可用更新",
            "更新驱动和工具，并信任此仓库的测试签名证书。\n保留当前 UEFI，安装后不会自动重启。");
        ShowWindow();
        SecondaryAction.Focus(FocusState.Programmatic);
    }

    internal async void Check(bool requested)
    {
        if (Busy || stage == Stage.Ready) {
            if (requested) { manual = true; dismissed = false; ShowWindow(); }
            return;
        }
        manual = requested; dismissed = false;
        Next = DateTime.UtcNow.AddHours(6);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        checkCancellation = cts;
        try {
            var current = Updater.Current();
            Installed.Text = current?.Tag ?? "v1.9.2-hotfix";
            Display(Stage.Checking, "正在检查更新", "正在查询 GitHub 上的最新正式版。");
            if (manual) ShowWindow();
            Release latest;
            try { latest = await Release.Latest(cts.Token); failedChecks = 0; }
            catch (Exception ex) {
                if (dismissed || (cts.IsCancellationRequested && !manual)) {
                    stage = Stage.Idle;
                    return;
                }
                string detail = ex.InnerException != null ? ex.Message + " | " + ex.InnerException.Message : ex.Message;
                Updater.Log("Check failed: " + detail);
                failedChecks++;
                int retryMinutes = failedChecks <= 1 ? 2 : failedChecks == 2 ? 5 : 30;
                Next = DateTime.UtcNow.AddMinutes(retryMinutes);
                if (current != null || !File.Exists(Updater.Cache)) {
                    if (manual) Display(Stage.Error, "暂时无法检查更新", Release.DescribeError(ex) + "\n将在 " + retryMinutes + " 分钟后自动重试。");
                    else stage = Stage.Idle;
                    return;
                }
                latest = Release.Initial;
            }
            if (dismissed) { stage = Stage.Idle; return; }
            if (!latest.NewerThan(current)) {
                if (manual) Display(Stage.Done, "已是最新版本", "未发现更新的正式版，将在 6 小时后再次检查。");
                else stage = Stage.Idle;
                return;
            }
            if (Updater.Deferred(Updater.Later, latest.Tag, manual)) { stage = Stage.Idle; return; }
            string cachedPath = Updater.CachedPath(latest);
            bool hasCache = File.Exists(cachedPath) && new FileInfo(cachedPath).Length == latest.Size;
            Offer(latest, hasCache);
        } catch (Exception ex) {
            Updater.Log(ex.Message);
            Display(Stage.Error, "检查更新失败", ex.Message);
            if (manual) ShowWindow();
        } finally {
            checkCancellation = null;
        }
    }

    void OnKey(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; Dismiss(null, null); }
    }
    void Dismiss(object sender, RoutedEventArgs args)
    {
        if (stage == Stage.Installing) return;
        if (stage is Stage.Downloading or Stage.Verifying) {
            cancellation?.Cancel();
            SecondaryAction.IsEnabled = false;
            Message.Text = "正在取消，请稍候。";
            return;
        }
        if (stage == Stage.Ready) {
            try { File.WriteAllText(Updater.Later, item.Tag); }
            catch (Exception ex) { Updater.Log(ex.Message); }
        }
        if (stage == Stage.Checking) { manual = false; dismissed = true; checkCancellation?.Cancel(); }
        else stage = Stage.Idle;
        AppWindow.Hide();
    }

    async void Primary(object sender, RoutedEventArgs e)
    {
        if (stage == Stage.Error) { Check(true); return; }
        if (stage == Stage.Done) { Dismiss(null,null); return; }
        if (stage != Stage.Ready) return;
        string temp = Path.Combine(Updater.Home, "work-"+Guid.NewGuid().ToString("N"));
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        cancellation = cts;
        try {
            Updater.Log("Selected "+item.Tag);
            Directory.CreateDirectory(temp);
            Display(Stage.Downloading, "正在下载更新", "正在验证发布签名。");
            var percent = new System.Progress<int>(p => {
                if (stage != Stage.Downloading || cts.IsCancellationRequested) return;
                Progress.IsIndeterminate = false;
                Progress.Value = p;
                Message.Text = "已下载 "+p+"%";
            });
            var zip = await item.Acquire(temp, Updater.CachedPath(item), percent, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            Display(Stage.Verifying, "正在验证安装包", "正在检查 SHA-256、解压文件并核对驱动证书。");
            string root = await Task.Run(() => item.Unpack(zip,temp));
            cts.Token.ThrowIfCancellationRequested();
            Display(Stage.Installing, "正在安装更新", "请确认 Windows 管理员提示，并保持供电。\n本次更新会跳过 UEFI，不会自动重启。");
            await Updater.Apply(root,item);
            Installed.Text = item.Tag;
            Display(Stage.Done, "更新已完成", "请保存工作并手动重启 Windows，让新驱动生效。");
        } catch (Exception ex) {
            Updater.Log("Update: "+ex.Message);
            if ((stage != Stage.Installing && cts.IsCancellationRequested) ||
                ex is Win32Exception { NativeErrorCode: 1223 })
                Display(Stage.Error,"已取消更新","没有安装新版本，可稍后重新检查。");
            else Display(Stage.Error,"更新未完成",ex.Message);
        } finally {
            cancellation = null;
            try { if (Directory.Exists(temp)) Directory.Delete(temp,true); }
            catch (Exception ex) { Updater.Log(ex.Message); }
        }
    }
}
