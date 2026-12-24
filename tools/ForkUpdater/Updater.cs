using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

internal static class Updater {
    internal const string Flags = "-SkipUefi -NoReboot -NonInteractive";
    internal static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SharkyWoAUpdater");
    static readonly string State = Path.Combine(Home,"installed.txt");
    static readonly string Pending = Path.Combine(@"C:\WinShengUpdate",Release.First);
    internal static readonly string Cache = Path.Combine(Pending,Release.Initial.FileName);
    internal static string CachedPath(Release item) {
        return item == null ? Cache : Path.Combine(@"C:\WinShengUpdate", item.Tag, item.FileName);
    }

    internal static readonly string Later=Path.Combine(Home,"later.txt");
    internal static void Log(string text) {
        try {File.AppendAllText(Path.Combine(Home,"updates.log"),DateTime.Now.ToString("s")+" "+text+Environment.NewLine);}
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
    }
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

    internal static async Task Apply(string root, Release item) {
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
    }
}
