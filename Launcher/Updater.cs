using System.IO.Compression;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ISALauncher
{
    public class Settings
    {
        [JsonPropertyName("repo")] public string Repo { get; set; } = "OWNER/REPO";
        [JsonPropertyName("asset")] public string Asset { get; set; } = "ISA-JTS-Windows.zip";
        [JsonPropertyName("gameFolder")] public string GameFolder { get; set; } = "game";
        [JsonPropertyName("exe")] public string Exe { get; set; } = "ISA JTS.exe";
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }

        public static string Home => AppContext.BaseDirectory;
        static string FilePath => Path.Combine(Home, "launcher.json");

        public static Settings Load()
        {
            try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
            catch { return new Settings(); }
        }

        public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

        public string GameDir => Path.Combine(Home, GameFolder);
        public string GameExe => Path.Combine(GameDir, Exe);
        public string VersionFile => Path.Combine(GameDir, "version.txt");
        public string Installed => File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : null;
    }

    public class Release
    {
        [JsonPropertyName("tag_name")] public string Tag { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("body")] public string Body { get; set; }
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("published_at")] public DateTime Published { get; set; }
        [JsonPropertyName("assets")] public List<Asset> Assets { get; set; } = new();
    }

    public class Asset
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("browser_download_url")] public string Url { get; set; }
    }

    /// <summary>GitHub Releases から最新版を探し、zip を落として game フォルダを入れ替える</summary>
    public static class Updater
    {
        static readonly HttpClient http = Make();

        static HttpClient Make()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ISA-JTS-Launcher", "1.0"));
            h.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return h;
        }

        public static async Task<List<Release>> Releases(Settings s, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(s.Repo) || !s.Repo.Contains('/') || s.Repo.StartsWith("OWNER/"))
                throw new InvalidOperationException("launcher.json の repo(例: owner/name)を設定してください");
            string json = await http.GetStringAsync($"https://api.github.com/repos/{s.Repo}/releases?per_page=20", ct);
            var all = JsonSerializer.Deserialize<List<Release>>(json) ?? new List<Release>();
            return all.Where(r => !r.Draft && (s.Prerelease || !r.Prerelease) && r.Assets.Any(a => a.Name == s.Asset)).ToList();
        }

        public static async Task Install(Settings s, Release r, IProgress<(string, double)> progress, CancellationToken ct)
        {
            Asset zip = r.Assets.First(a => a.Name == s.Asset);
            Asset sum = r.Assets.FirstOrDefault(a => a.Name == s.Asset + ".sha256");
            string temp = Path.Combine(Settings.Home, "download");
            Directory.CreateDirectory(temp);
            string file = Path.Combine(temp, zip.Name);

            using (var resp = await http.GetAsync(zip.Url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? zip.Size;
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(file);
                var buf = new byte[1 << 16];
                long got = 0;
                int n;
                var last = DateTime.MinValue;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    got += n;
                    if ((DateTime.Now - last).TotalMilliseconds > 100)
                    {
                        last = DateTime.Now;
                        progress.Report(($"ダウンロード中 {got / 1048576.0:0.0} / {total / 1048576.0:0.0} MB", total > 0 ? (double)got / total : 0));
                    }
                }
            }

            if (sum != null)
            {
                progress.Report(("確認中(SHA-256)…", 1));
                string expect = (await http.GetStringAsync(sum.Url, ct)).Trim().Split(' ', '\t')[0].ToLowerInvariant();
                string actual;
                await using (var f = File.OpenRead(file)) actual = Convert.ToHexString(await SHA256.HashDataAsync(f, ct)).ToLowerInvariant();
                if (expect != actual) { File.Delete(file); throw new InvalidDataException("ダウンロードしたファイルが壊れています(SHA-256 が一致しません)"); }
            }

            progress.Report(("展開中…", 1));
            string fresh = s.GameDir + ".new", old = s.GameDir + ".old";
            if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
            await Task.Run(() => Extract(file, fresh), ct);
            // zip の中身が 1 つのフォルダに入っていたら、その中身を使う
            string root = fresh;
            var dirs = Directory.GetDirectories(fresh);
            if (Directory.GetFiles(fresh).Length == 0 && dirs.Length == 1) root = dirs[0];
            File.WriteAllText(Path.Combine(root, "version.txt"), r.Tag);

            if (Directory.Exists(old)) Directory.Delete(old, true);
            if (Directory.Exists(s.GameDir)) Directory.Move(s.GameDir, old);
            if (root == fresh) Directory.Move(fresh, s.GameDir);
            else { Directory.Move(root, s.GameDir); Directory.Delete(fresh, true); }
            try { Directory.Delete(old, true); } catch { }
            try { File.Delete(file); } catch { }
            progress.Report(($"{r.Tag} を入れました", 1));
        }

        /// <summary>zip を展開する(フォルダの外へ出るパスは拒否)</summary>
        static void Extract(string zip, string to)
        {
            string full = Path.GetFullPath(to) + Path.DirectorySeparatorChar;
            using var z = ZipFile.OpenRead(zip);
            foreach (var e in z.Entries)
            {
                string dest = Path.GetFullPath(Path.Combine(to, e.FullName));
                if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("zip に不正なパスがあります: " + e.FullName);
                if (string.IsNullOrEmpty(e.Name)) { Directory.CreateDirectory(dest); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                e.ExtractToFile(dest, true);
            }
        }

        /// <summary>v1.2.3 形式のタグを比べる(新しければ 1)</summary>
        public static int Compare(string a, string b)
        {
            static Version V(string t)
            {
                t = (t ?? "").TrimStart('v', 'V');
                int dash = t.IndexOfAny(new[] { '-', '+' });
                if (dash >= 0) t = t[..dash];
                return Version.TryParse(t.Contains('.') ? t : t + ".0", out var v) ? v : new Version(0, 0);
            }
            return V(a).CompareTo(V(b));
        }
    }
}
