using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

class Smoke {
    static void Check(bool ok, string label) {
        if(!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    [STAThread] static void Main() {
        var a=Release.Initial;
        var b=new Release { Tag="v2026.12.17-wt.abcdef123456", Published="2026-12-17T18:35:10Z", Hash=a.Hash };
        var signature=Convert.FromBase64String("o8pwAaJ9/96bM1HcHCPhXkA41YU9+VY9EHuAu1vKE9Fauvm5bCBZYnIiEWRn2JgO/Cqe/Dje3ZJm/o5PpdfW77MyZrZRKbhmJLLnIAruUEMxcfs82I2+8UYU+p31/TY2Lj7InjLiCCiD6kCU3/uA466+I+wGLj1Q6cW/Hh41jykksNV2ks8DmlDbtSlHp4O4S2hxJbcquUa6yjxxLzpwbZicZJ4hTDmlOFwpJAkkQ53lXLCjoy4S5GmFR01dXYBzjsiPuFnMn172m31MTO1M/tpqgnBpNND18jQAHXHIrsv1nbjTd1ZZMl3gr0allLbTXy8Kj7QsD/Fjni/C0IAZJTfzaWNAQGP5wl5U5EEARww9w9cG+tNf+Hma9lWqaiKjZy0EQgUwA2xcbzzQ8pcsnpbapVkGn5HAdtpw2KJJPGpZiAUrYxnN7U2NSslUoKOMfcGYBZuANwdLSiWgrdO9LEJ9TD+epcpG/1gHB+a0vbDBxzSz/w9XHbWN/fS4w6fe");
        a.VerifySignature(signature);
        bool rejected=false;
        try { b.VerifySignature(signature); } catch(InvalidDataException) { rejected=true; }
        Check(rejected,"signature binds version");
        Check(a.NewerThan(null) && b.NewerThan(a) && !a.NewerThan(b) && !a.NewerThan(a),"release ordering");
        var json="{\"draft\":false,\"prerelease\":false,\"tag_name\":\""+b.Tag+
            "\",\"published_at\":\""+b.Published+"\",\"assets\":[{\"name\":\""+b.FileName+
            "\",\"state\":\"uploaded\",\"size\":100,\"digest\":\"sha256:"+b.Hash+
            "\"},{\"name\":\""+b.FileName+".sha256.sig\",\"state\":\"uploaded\",\"size\":384}]}";
        Check(Release.Parse(Encoding.UTF8.GetBytes(json)).Tag==b.Tag,"release metadata");
        Check(Updater.Flags=="-SkipUefi -NoReboot -NonInteractive","driver update only");
        string temp=Path.GetTempFileName();
        try {
            File.WriteAllText(temp,a.Tag);
            Check(Updater.Deferred(temp,a.Tag,false) && !Updater.Deferred(temp,a.Tag,true) &&
                  !Updater.Deferred(temp,b.Tag,false),"defer per release");
            File.SetLastWriteTimeUtc(temp,DateTime.UtcNow.AddHours(-25));
            Check(!Updater.Deferred(temp,a.Tag,false),"defer expires");
            Updater.Record(a,0,temp);
            try { Updater.Record(b,2,temp); } catch(InvalidOperationException) {}
            Check(File.ReadAllLines(temp)[0]==a.Tag,"failed installation preserves version");
            Updater.Record(b,0,temp);
            Check(File.ReadAllLines(temp)[0]==b.Tag,"success advances version");
        } finally { File.Delete(temp); }
        using(var form=new UpdateForm(a,b,false)) {
            form.CreateControl();
            Check(form.CancelButton!=null && form.AcceptButton==null,"no default install action");
        }
    }
}
