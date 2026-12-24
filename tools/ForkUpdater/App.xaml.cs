using System;
using System.IO;
using System.Net.NetworkInformation;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace ShengForkUpdater;

public partial class App : Application
{
    EventWaitHandle request;
    MainWindow window;
    DispatcherQueue queue;
    NetworkAvailabilityChangedEventHandler netChanged;
    DispatcherTimer timer;
    Tray tray;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Directory.CreateDirectory(Updater.Home);
        var auto = Array.IndexOf(Environment.GetCommandLineArgs(), "/auto") >= 0;
#if PREVIEW
        if (Environment.GetEnvironmentVariable("WOA_PREVIEW") is string dir) {
            window = new MainWindow();
            window.Capture(dir);
            return;
        }
#endif
        request = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ShengForkUpdateCheck", out bool first);
        if (!first) {
            if (!auto) request.Set();
            Exit();
            return;
        }
        queue = DispatcherQueue.GetForCurrentThread();
        window = new MainWindow();
        netChanged = (_, e) => {
            if (e.IsAvailable) queue.TryEnqueue(() => window.ScheduleQuickRetry());
        };
        NetworkChange.NetworkAvailabilityChanged += netChanged;
        tray = new Tray(window, () => window.Check(true), () => {
            if (window.Busy) { window.ShowWindow(); return; }
            NetworkChange.NetworkAvailabilityChanged -= netChanged;
            tray.Dispose();
            request.Dispose();
            timer.Stop();
            Exit();
        });
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => {
            if (request.WaitOne(0)) window.Check(true);
            else if (!window.Busy && DateTime.UtcNow >= window.Next) window.Check(false);
        };
        timer.Start();
        if (!auto) window.Check(true);
    }
}
