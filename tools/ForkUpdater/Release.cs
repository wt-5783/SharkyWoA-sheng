using System;
using System.IO;
using System.IO.Compression;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

[DataContract]
internal sealed class Release {
    internal const string Repo = "wt-5783/SharkyWoA-sheng";
    internal const string First = "v2026.12.17-wt.ba5e00243c98";
    internal const string FirstHash = "58a0595a7377141af33f43174a85eeec2750731f7c0c825135384b1fbb7713c6";
    internal const string Cert = "d80f46bbff2976a40fd1d0e18fa3a2f94f3e4f1519870b59466ba272646713b6";
    internal const string UpstreamCert = "993b12a0dda81fa6da064d64409584b06b8b68f1af5a3d2a8f2fdc6a3541f497";
    static readonly Regex TagRegex = new Regex(@"\Av\d{4}\.\d{2}\.\d{2}-wt\.[0-9a-f]{12}\z", RegexOptions.Compiled);
    static readonly Regex ShaLineRegex = new Regex(@"\A([0-9a-f]{64})  ([^\r\n]+)\z", RegexOptions.Compiled);
    static readonly string[] CertPinScripts = { @"scripts\Update-OnTablet.ps1", @"scripts\WinShengInit.ps1" };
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
    byte[] verifiedSignature;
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
            !TagRegex.IsMatch(item.Tag ?? ""))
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

    static HttpClient NewClient(bool allowRedirect, TimeSpan timeout) {
        var handler = new SocketsHttpHandler {
            AllowAutoRedirect = allowRedirect,
            UseProxy = true,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        var client = new HttpClient(handler, disposeHandler: true) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Sheng-Fork-Updater/1.1");
        return client;
    }

    internal static string ParseRedirectTag(Uri location) {
        if (location == null) throw new InvalidDataException("未找到正式版标签。");
        string path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        int q = path.IndexOfAny(new[] { '?', '#' });
        if (q >= 0) path = path.Substring(0, q);
        string prefix = "/" + Repo + "/releases/tag/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("未找到正式版标签。");
        string tag = Uri.UnescapeDataString(path.Substring(prefix.Length).TrimEnd('/'));
        if (!TagRegex.IsMatch(tag))
            throw new InvalidDataException("未找到正式版标签。");
        return tag;
    }

    internal static string ParseChecksum(string text, string expectedFileName) {
        if (string.IsNullOrEmpty(text)) throw new InvalidDataException("校验文件格式不符。");
        foreach (var raw in text.Split('\n')) {
            string line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0) continue;
            var match = ShaLineRegex.Match(line);
            if (!match.Success || match.Groups[2].Value != expectedFileName)
                throw new InvalidDataException("校验文件格式不符。");
            return match.Groups[1].Value;
        }
        throw new InvalidDataException("校验文件格式不符。");
    }

    internal static string ParseAtomPublished(string xml, string tag) {
        if (string.IsNullOrWhiteSpace(xml) || string.IsNullOrEmpty(tag)) return null;
        XNamespace atom = "http://www.w3.org/2005/Atom";
        var doc = XDocument.Parse(xml);
        string suffix = "/releases/tag/" + tag;
        foreach (var entry in doc.Root?.Elements(atom + "entry") ?? Enumerable.Empty<XElement>()) {
            bool matched = string.Equals((string)entry.Element(atom + "title"), tag, StringComparison.Ordinal) ||
                entry.Elements(atom + "link").Any(l => ((string)l.Attribute("href") ?? "").EndsWith(suffix, StringComparison.Ordinal));
            if (!matched) continue;
            string updated = (string)entry.Element(atom + "updated");
            if (!string.IsNullOrWhiteSpace(updated) &&
                DateTimeOffset.TryParse(updated, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto)) {
                return dto.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            }
        }
        return null;
    }

    internal static string FormatFallbackPublished(string tag, DateTimeOffset? lastModified) {
        if (lastModified.HasValue)
            return lastModified.Value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var match = Regex.Match(tag ?? "", @"\Av(\d{4})\.(\d{2})\.(\d{2})-wt\.");
        if (match.Success)
            return match.Groups[1].Value + "-" + match.Groups[2].Value + "-" + match.Groups[3].Value + "T00:00:00Z";
        return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    internal static string DescribeError(Exception ex) {
        while (ex is AggregateException agg && agg.InnerExceptions.Count == 1) ex = agg.InnerException;
        if (ex is OperationCanceledException || ex is TimeoutException)
            return "连接 GitHub 超时，请检查网络或代理设置。";
        if (ex is HttpRequestException hre) {
            if (hre.StatusCode == HttpStatusCode.Forbidden)
                return "GitHub 请求被限流 (HTTP 403)，请切换代理节点或稍后重试。";
            if (hre.StatusCode.HasValue)
                return "GitHub 返回 HTTP " + (int)hre.StatusCode.Value + "，请稍后重试。";
            return "无法连接 GitHub（DNS 解析失败或代理未就绪），请检查网络或代理设置。";
        }
        if (ex is SocketException || ex.InnerException is SocketException)
            return "无法连接 GitHub（DNS 解析失败或代理未就绪），请检查网络或代理设置。";
        return ex.Message;
    }

    static async Task<string> ResolveLatestTag(CancellationToken token) {
        var latestUrl = new Uri("https://github.com/" + Repo + "/releases/latest");
        using (var client = NewClient(allowRedirect: false, TimeSpan.FromSeconds(20))) {
            HttpResponseMessage resp = await client.SendAsync(
                new HttpRequestMessage(HttpMethod.Head, latestUrl),
                HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.MethodNotAllowed) {
                resp.Dispose();
                resp = await client.SendAsync(
                    new HttpRequestMessage(HttpMethod.Get, latestUrl),
                    HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            }
            using (resp) {
                int code = (int)resp.StatusCode;
                if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location != null) {
                    var target = resp.Headers.Location.IsAbsoluteUri
                        ? resp.Headers.Location
                        : new Uri(new Uri("https://github.com"), resp.Headers.Location);
                    return ParseRedirectTag(target);
                }
                if (resp.IsSuccessStatusCode && resp.RequestMessage?.RequestUri != null)
                    return ParseRedirectTag(resp.RequestMessage.RequestUri);
                resp.EnsureSuccessStatusCode();
                throw new InvalidDataException("未找到正式版标签。");
            }
        }
    }

    static async Task<(long size, DateTimeOffset? lastModified)> ProbeAsset(HttpClient client, string url, CancellationToken token) {
        HttpResponseMessage resp = await client.SendAsync(
            new HttpRequestMessage(HttpMethod.Head, url),
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        using (resp) {
            if (resp.IsSuccessStatusCode && resp.Content.Headers.ContentLength is long len &&
                len >= 1 && len <= 1073741824) {
                return (len, resp.Content.Headers.LastModified);
            }
            if (resp.StatusCode != HttpStatusCode.MethodNotAllowed &&
                resp.StatusCode != HttpStatusCode.NotImplemented &&
                !resp.IsSuccessStatusCode) {
                resp.EnsureSuccessStatusCode();
            }
        }
        var rangeReq = new HttpRequestMessage(HttpMethod.Get, url);
        rangeReq.Headers.Range = new RangeHeaderValue(0, 0);
        using (var resp2 = await client.SendAsync(rangeReq, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false)) {
            resp2.EnsureSuccessStatusCode();
            long? total = resp2.Content.Headers.ContentRange?.Length ?? resp2.Content.Headers.ContentLength;
            if (!total.HasValue || total.Value < 1 || total.Value > 1073741824)
                throw new InvalidDataException("安装包元数据不完整。");
            return (total.Value, resp2.Content.Headers.LastModified);
        }
    }

    static async Task<Release> LatestFromWeb(CancellationToken token) {
        string tag = await ResolveLatestTag(token).ConfigureAwait(false);
        var item = new Release { Tag = tag };
        using (var client = NewClient(allowRedirect: true, TimeSpan.FromSeconds(25))) {
            string shaText;
            using (var shaResp = await client.GetAsync(item.Download + ".sha256", token).ConfigureAwait(false)) {
                shaResp.EnsureSuccessStatusCode();
                shaText = await shaResp.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            }
            item.Hash = ParseChecksum(shaText, item.FileName);
            if (item.Tag == First) {
                if (item.Hash != FirstHash)
                    throw new InvalidDataException("初始版本的校验值已变更。");
                item.Size = Initial.Size;
                item.Published = Initial.Published;
                return item;
            }
            byte[] sig;
            using (var sigResp = await client.GetAsync(item.Download + ".sha256.sig", token).ConfigureAwait(false)) {
                sigResp.EnsureSuccessStatusCode();
                sig = await sigResp.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            }
            if (sig.Length != 384)
                throw new InvalidDataException("未找到本仓库的安装包签名。");
            item.VerifySignature(sig);
            item.verifiedSignature = sig;

            var (size, lastModified) = await ProbeAsset(client, item.Download, token).ConfigureAwait(false);
            item.Size = size;

            string published = null;
            try {
                using var atomCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                atomCts.CancelAfter(TimeSpan.FromSeconds(10));
                using (var atomResp = await client.GetAsync("https://github.com/" + Repo + "/releases.atom", atomCts.Token).ConfigureAwait(false)) {
                    if (atomResp.IsSuccessStatusCode) {
                        string xml = await atomResp.Content.ReadAsStringAsync(atomCts.Token).ConfigureAwait(false);
                        published = ParseAtomPublished(xml, tag);
                    }
                }
            } catch {
                // Best-effort metadata fetch; fallback keeps comparison monotonic.
            }
            item.Published = published ?? FormatFallbackPublished(tag, lastModified);
            return item;
        }
    }

    static async Task<Release> LatestFromApi(CancellationToken token) {
        using (var client = NewClient(allowRedirect: true, TimeSpan.FromSeconds(20))) {
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            string ghToken = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
            if (string.IsNullOrWhiteSpace(ghToken)) ghToken = Environment.GetEnvironmentVariable("GH_TOKEN");
            if (!string.IsNullOrWhiteSpace(ghToken))
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ghToken.Trim());
            using (var resp = await client.GetAsync("https://api.github.com/repos/" + Repo + "/releases/latest", token).ConfigureAwait(false)) {
                resp.EnsureSuccessStatusCode();
                return Parse(await resp.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            }
        }
    }

    internal static async Task<Release> Latest(CancellationToken token = default) {
        Exception webEx;
        try {
            return await LatestFromWeb(token).ConfigureAwait(false);
        } catch (Exception ex) {
            if (token.IsCancellationRequested) throw;
            webEx = ex;
        }
        try {
            return await LatestFromApi(token).ConfigureAwait(false);
        } catch {
            throw webEx;
        }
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
        if (Tag != First) {
            if (verifiedSignature != null) {
                VerifySignature(verifiedSignature);
            } else {
                using (var sigClient = NewClient(allowRedirect: true, TimeSpan.FromSeconds(25))) {
                    using (var sigResp = await sigClient.GetAsync(Download + ".sha256.sig", token).ConfigureAwait(false)) {
                        sigResp.EnsureSuccessStatusCode();
                        VerifySignature(await sigResp.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
                    }
                }
            }
        }
        if (!string.IsNullOrEmpty(cached) && File.Exists(cached) && new FileInfo(cached).Length == Size) return cached;
        var dest = Path.Combine(temp, FileName);
        using (var client = NewClient(allowRedirect: true, Timeout.InfiniteTimeSpan))
        using (var response = await client.GetAsync(Download, HttpCompletionOption.ResponseHeadersRead, token)) {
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
        AlignScriptCertPins(root);
        return root;
    }

    internal static void AlignScriptCertPins(string root) {
        var enc = new UTF8Encoding(false);
        foreach (string rel in CertPinScripts) {
            string path = Path.Combine(root, rel.Replace('\\', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) continue;
            string text = File.ReadAllText(path, enc);
            if (text.Contains(UpstreamCert, StringComparison.Ordinal))
                File.WriteAllText(path, text.Replace(UpstreamCert, Cert), enc);
        }
    }
}
