using System;
using System.IO;
using System.Text;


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
        Check(Updater.Flags.IndexOf("-UpdateUefi",StringComparison.OrdinalIgnoreCase)<0,"never opt into UEFI flashing");

        Check(Release.ParseRedirectTag(new Uri("https://github.com/"+Release.Repo+"/releases/tag/"+b.Tag))==b.Tag,"redirect absolute tag");
        Check(Release.ParseRedirectTag(new Uri("/"+Release.Repo+"/releases/tag/"+b.Tag,UriKind.Relative))==b.Tag,"redirect relative tag");
        foreach(var badUri in new[]{new Uri("https://github.com/"+Release.Repo+"/releases"),new Uri("https://github.com/"+Release.Repo+"/releases/tag/v1.9.3")}) {
            bool bad=false;
            try { Release.ParseRedirectTag(badUri); } catch(InvalidDataException) { bad=true; }
            Check(bad,"reject invalid redirect "+badUri);
        }

        Check(Release.ParseChecksum(b.Hash+"  "+b.FileName+"\r\n",b.FileName)==b.Hash,"checksum parse");
        bool badSha=false;
        try { Release.ParseChecksum(b.Hash+"  other.zip\n",b.FileName); } catch(InvalidDataException) { badSha=true; }
        Check(badSha,"reject checksum filename mismatch");
        badSha=false;
        try { Release.ParseChecksum("abcd  "+b.FileName+"\n",b.FileName); } catch(InvalidDataException) { badSha=true; }
        Check(badSha,"reject short checksum");

        string atom="<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><title>"+b.Tag+
            "</title><updated>2026-12-17T18:35:10Z</updated><link href=\"https://github.com/"+Release.Repo+"/releases/tag/"+b.Tag+"\"/></entry></feed>";
        Check(Release.ParseAtomPublished(atom,b.Tag)=="2026-12-17T18:35:10Z","atom published match");
        Check(Release.ParseAtomPublished(atom,a.Tag)==null,"atom published miss");

        Check(Release.FormatFallbackPublished(b.Tag,new DateTimeOffset(2026,12,24,8,48,55,TimeSpan.Zero))=="2026-12-24T08:48:55Z","fallback last-modified");
        Check(Release.FormatFallbackPublished(b.Tag,null)=="2026-12-17T00:00:00Z","fallback tag date");

        string pinDir=Path.Combine(Path.GetTempPath(),"woa-pin-"+Guid.NewGuid().ToString("N"));
        try {
            string scripts=Path.Combine(pinDir,"scripts");
            Directory.CreateDirectory(scripts);
            var utf8NoBom=new UTF8Encoding(false);
            foreach(var f in new[]{"Update-OnTablet.ps1","WinShengInit.ps1"})
                File.WriteAllText(Path.Combine(scripts,f),"pin='"+Release.UpstreamCert+"'\r\n",utf8NoBom);
            Release.AlignScriptCertPins(pinDir);
            foreach(var f in new[]{"Update-OnTablet.ps1","WinShengInit.ps1"}) {
                var bytes=File.ReadAllBytes(Path.Combine(scripts,f));
                Check(!(bytes.Length>=3 && bytes[0]==0xEF && bytes[1]==0xBB && bytes[2]==0xBF),"pin no BOM "+f);
                Check(utf8NoBom.GetString(bytes)=="pin='"+Release.Cert+"'\r\n","pin aligned "+f);
            }
            Release.AlignScriptCertPins(pinDir);
            Check(utf8NoBom.GetString(File.ReadAllBytes(Path.Combine(scripts,"Update-OnTablet.ps1")))=="pin='"+Release.Cert+"'\r\n","pin align idempotent");
        } finally { if(Directory.Exists(pinDir)) Directory.Delete(pinDir,true); }

        Check(Updater.CachedPath(b)==Path.Combine(@"C:\WinShengUpdate",b.Tag,b.FileName),"cached path per tag");
    }
}
