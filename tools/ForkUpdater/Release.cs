using System;
using System.IO;
using System.IO.Compression;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

[DataContract]
internal sealed class Release {
    internal const string Repo = "wt-5783/SharkyWoA-sheng";
    internal const string First = "v2026.12.17-wt.ba5e00243c98";
    internal const string FirstHash = "58a0595a7377141af33f43174a85eeec2750731f7c0c825135384b1fbb7713c6";
    internal const string Cert = "d80f46bbff2976a40fd1d0e18fa3a2f94f3e4f1519870b59466ba272646713b6";
    const string Modulus = "uFvCB9O9mbFWQ3DD39di37vQxkhM369y96ws9UqvROrWj7rOr05ViyHv7EKONyfeT6mp2i/Ldue748RwX/rismVdQ+O5gNRrKooTXjux6SiimdQxkq4PiKBMjBj4/zz78npumi+UDw2EXj0DwuuNGHN6nRvwVIoVqIN4P0AYYjP7mkMWCEFKj6/4OyKhIKUBBU1wH1d+BS37QAbO3jMshzrSon8uBCU4cUJenfX4d0ZUIjYs7zwb+OTZJih2qH9rdJnMWI7gijbKDSeF6jKvmwzpoMnEwyzmbqw2M5GZlEZrm1XovaoI8GKwJ9d1+dl+uH1Yn+gXekqii38SkTISKtFj4M3Z+maU+vN447A3lcJIYvQxaS7QUn6v2JTh/YwFrdymi9J5jqShr9sfsaI1dW9q2Ye44SeGzS1AWPSXs2Wq2NlDsaHTvTe8XD/3pqJbWPdgfufbfkzgNx2TCW5i5wPJtB1KqE97ElecBNBvRo6gKLWXbScVhYEYJStEbeof";
    internal static readonly Release Initial = new Release {
        Tag=First, Published="2026-12-17T15:36:26Z", Hash=FirstHash, Size=214118787
    };

    [DataContract] sealed class Asset {
        [DataMember] public string name {get;set;}
        [DataMember] public string state {get;set;}
        [DataMember] public string digest {get;set;}
        [DataMember] public long size {get;set;}
    }
    [DataMember(Name="tag_name",IsRequired=true)] internal string Tag;
    [DataMember(Name="published_at",IsRequired=true)] internal string Published;
    [DataMember(IsRequired=true)] bool draft {get;set;}
    [DataMember(IsRequired=true)] bool prerelease {get;set;}
    [DataMember] Asset[] assets {get;set;}
    internal long Size;
    internal string Hash;
    internal string FileName { get { return "SharkyWoA-sheng-installer-" + Tag + ".zip"; } }
    internal string Page { get { return "https://github.com/"+Repo+"/releases/tag/"+Tag; } }
    string Download { get { return "https://github.com/"+Repo+"/releases/download/"+Tag+"/"+FileName; } }
    internal DateTime When { get { return DateTime.ParseExact(Published,"yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal); } }

    internal bool NewerThan(Release current) {
        return When >= Initial.When && (current == null || (Tag != current.Tag && When > current.When));
    }
    internal static Release Parse(byte[] data) {
        Release item;
        using (var stream = new MemoryStream(data))
            item = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(stream);
        if (item == null || item.draft || item.prerelease || item.assets == null ||
            !Regex.IsMatch(item.Tag ?? "", @"\Av\d{4}\.\d{2}\.\d{2}-wt\.[0-9a-f]{12}\z"))
            throw new InvalidDataException("发布版本格式不符。");
        var zip = item.assets.Single(a => a.name == item.FileName && a.state == "uploaded");
        if (zip.size < 1 || zip.size > 1073741824 || !Regex.IsMatch(zip.digest ?? "", @"\Asha256:[0-9a-f]{64}\z"))
            throw new InvalidDataException("安装包元数据不完整。");
        item.Hash = zip.digest.Substring(7);
        item.Size = zip.size;
        if (item.Tag == First) {
            if (item.Hash != FirstHash || item.Published != Initial.Published || item.Size != Initial.Size)
                throw new InvalidDataException("初始版本的校验值已变更。");
        } else if (!item.assets.Any(a => a.name == item.FileName+".sha256.sig" && a.state=="uploaded" && a.size==384)) {
            throw new InvalidDataException("未找到本仓库的安装包签名。");
        }
        return item;
    }

    static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    static Release() {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Sheng-Fork-Updater/1.0");
    }
    internal static async Task<Release> Latest() {
        return Parse(await Http.GetByteArrayAsync("https://api.github.com/repos/"+Repo+"/releases/latest"));
    }

    // The CI signature binds the whole archive (including scripts) to the tag.
    internal void VerifySignature(byte[] signature) {
        var line = Encoding.ASCII.GetBytes(Hash+"  "+FileName+"\n");
        using (var rsa = RSA.Create()) {
            rsa.ImportParameters(new RSAParameters { Modulus=Convert.FromBase64String(Modulus), Exponent=new byte[]{1,0,1} });
            if (!rsa.VerifyData(line, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                throw new InvalidDataException("发布签名无效，已停止更新。");
        }
    }

    internal async Task<string> Acquire(string temp, string cached, IProgress<int> progress, CancellationToken token) {
        if (Tag == First && File.Exists(cached)) return cached;
        if (Tag != First) VerifySignature(await Http.GetByteArrayAsync(Download+".sha256.sig"));
        var dest = Path.Combine(temp, FileName);
        using (var response = await Http.GetAsync(Download, HttpCompletionOption.ResponseHeadersRead, token)) {
            response.EnsureSuccessStatusCode();
            using (var src = await response.Content.ReadAsStreamAsync())
            using (var dst = new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using (token.Register(src.Dispose)) {
                byte[] buf = new byte[131072];
                int n, last = -1;
                long total = 0;
                while ((n=await src.ReadAsync(buf,0,buf.Length,token).ConfigureAwait(false)) != 0) {
                    total+=n;
                    if (total>Size) throw new InvalidDataException("下载大小超出预期。");
                    dst.Write(buf,0,n);
                    int pct=(int)(total*100/Size);
                    if (pct!=last) progress.Report(last=pct);
                }
                if (total!=Size) throw new InvalidDataException("下载不完整，请重试。");
            }
        }
        return dest;
    }

    static string Sha(Stream stream) {
        using (var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
    }
    internal string Unpack(string zip, string dir) {
        using (var stream=File.OpenRead(zip)) {
            if (stream.Length != Size || Sha(stream)!=Hash)
                throw new InvalidDataException("安装包 SHA-256 校验失败，已停止更新。");
            stream.Position=0;
            using (var archive=new ZipArchive(stream,ZipArchiveMode.Read)) {
                foreach (var part in archive.Entries) {
                    if (!part.FullName.StartsWith("SharkyWoA-sheng/",StringComparison.Ordinal) ||
                        part.FullName.Contains("\\") || part.FullName.Contains(":") || part.FullName.Split('/').Contains(".."))
                        throw new InvalidDataException("安装包路径不合法。");
                }
                archive.ExtractToDirectory(dir);
            }
        }
        string root=Path.Combine(dir,"SharkyWoA-sheng");
        var certs=Directory.GetFiles(Path.Combine(root,"dist","drivers"),"*.cer",SearchOption.AllDirectories);
        if (certs.Length==0) throw new InvalidDataException("缺少驱动证书。");
        foreach (string cert in certs) using (var f=File.OpenRead(cert))
            if (Sha(f)!=Cert) throw new InvalidDataException("驱动证书与本仓库不符。");
        if (!File.Exists(Path.Combine(root,"Update-OnTablet.bat")) ||
            !File.Exists(Path.Combine(root,"scripts","Update-OnTablet.ps1")))
            throw new InvalidDataException("缺少平板更新程序。");
        return root;
    }
}
