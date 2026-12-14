using System.Diagnostics;

namespace ISALauncher
{
    /// <summary>起動ランチャー: 更新の確認・ダウンロード、名前と接続先、プレイ・ホスト・参加・専用サーバー</summary>
    public class MainForm : Form
    {
        readonly Settings settings = Settings.Load();
        List<Release> releases = new();
        CancellationTokenSource busy;

        readonly Label installed = new() { AutoSize = true };
        readonly Label latest = new() { AutoSize = true };
        readonly Label status = new() { AutoSize = true, ForeColor = Color.Silver };
        readonly ProgressBar bar = new() { Height = 16, Dock = DockStyle.Fill };
        readonly TextBox notes = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Color.FromArgb(28, 30, 34), ForeColor = Color.Gainsboro, BorderStyle = BorderStyle.None };
        readonly ComboBox versions = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        readonly TextBox playerName = new() { Width = 220 };
        readonly TextBox address = new() { Width = 220 };
        readonly TextBox port = new() { Width = 70 };
        readonly ComboBox team = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        readonly CheckBox prerelease = new() { Text = "プレリリースも表示", AutoSize = true, ForeColor = Color.Gainsboro };
        readonly Button update = Big("更新する");
        readonly Button play = Big("プレイ");
        readonly Button host = Big("ホスト");
        readonly Button join = Big("参加");
        readonly Button server = Big("専用サーバー");

        static Button Big(string text) => new() { Text = text, Width = 150, Height = 42, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(48, 64, 92), Font = new Font("Yu Gothic UI", 11f, FontStyle.Bold) };

        public MainForm()
        {
            Text = "ISA JOINT TACTICAL SIMULATOR ランチャー";
            Width = 900; Height = 620;
            MinimumSize = new Size(760, 520);
            BackColor = Color.FromArgb(20, 22, 26);
            ForeColor = Color.Gainsboro;
            Font = new Font("Yu Gothic UI", 10f);
            StartPosition = FormStartPosition.CenterScreen;

            var title = new Label { Text = "ISA JOINT TACTICAL SIMULATOR", AutoSize = true, Font = new Font("Yu Gothic UI", 20f, FontStyle.Bold), ForeColor = Color.White };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(16) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(title, 0, 0);
            layout.SetColumnSpan(title, 2);

            var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3 };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var top = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown };
            top.Controls.Add(installed);
            top.Controls.Add(latest);
            var pick = new FlowLayoutPanel { AutoSize = true };
            pick.Controls.Add(versions);
            pick.Controls.Add(prerelease);
            top.Controls.Add(pick);
            left.Controls.Add(top, 0, 0);
            left.Controls.Add(notes, 0, 1);
            var check = Big("更新を確認");
            var folder = Big("フォルダを開く");
            var row = new FlowLayoutPanel { AutoSize = true };
            row.Controls.AddRange(new Control[] { check, update, folder });
            left.Controls.Add(row, 0, 2);
            layout.Controls.Add(left, 0, 1);

            var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            right.Controls.Add(new Label { Text = "名前", AutoSize = true });
            right.Controls.Add(playerName);
            right.Controls.Add(new Label { Text = "接続先(IP)とポート", AutoSize = true, Margin = new Padding(3, 10, 3, 3) });
            var ap = new FlowLayoutPanel { AutoSize = true };
            ap.Controls.Add(address);
            ap.Controls.Add(port);
            right.Controls.Add(ap);
            right.Controls.Add(new Label { Text = "チーム(空欄ならゲーム内で選ぶ)", AutoSize = true, Margin = new Padding(3, 10, 3, 3) });
            team.Items.AddRange(new object[] { "ゲーム内で選ぶ", "青", "赤" });
            right.Controls.Add(team);
            right.Controls.Add(new Label { Height = 12 });
            right.Controls.AddRange(new Control[] { play, join, host, server });
            layout.Controls.Add(right, 1, 1);

            layout.Controls.Add(bar, 0, 2);
            layout.SetColumnSpan(bar, 2);
            layout.Controls.Add(status, 0, 3);
            layout.SetColumnSpan(status, 2);
            Controls.Add(layout);

            var prefs = Prefs.Load();
            playerName.Text = prefs.Name;
            address.Text = prefs.Address;
            port.Text = prefs.Port;
            team.SelectedIndex = Math.Clamp(prefs.Team, 0, 2);
            prerelease.Checked = settings.Prerelease;

            check.Click += async (_, _) => await Check();
            update.Click += async (_, _) => await Install();
            folder.Click += (_, _) => { Directory.CreateDirectory(settings.GameDir); Process.Start("explorer.exe", settings.GameDir); };
            play.Click += (_, _) => Launch();
            join.Click += (_, _) => Launch($"-connect {address.Text.Trim()}:{port.Text.Trim()}");
            host.Click += (_, _) => Launch($"-host -port {port.Text.Trim()}");
            server.Click += (_, _) => Launch($"-server -batchmode -nographics -port {port.Text.Trim()}", false);
            versions.SelectedIndexChanged += (_, _) => ShowNotes();
            prerelease.CheckedChanged += async (_, _) => { settings.Prerelease = prerelease.Checked; settings.Save(); await Check(); };
            FormClosing += (_, _) => SavePrefs();
            Shown += async (_, _) => await Check();
            Refresh2();
        }

        void SavePrefs() => new Prefs { Name = playerName.Text.Trim(), Address = address.Text.Trim(), Port = port.Text.Trim(), Team = team.SelectedIndex }.Save();

        void Refresh2()
        {
            string have = settings.Installed;
            installed.Text = "入っている版: " + (have ?? "なし");
            bool ok = File.Exists(settings.GameExe);
            play.Enabled = join.Enabled = host.Enabled = server.Enabled = ok && busy == null;
            var r = versions.SelectedItem as Item;
            update.Enabled = busy == null && r != null;
            update.Text = r == null ? "更新する" : have == null ? "入れる" : r.Release.Tag == have ? "入れ直す" : Updater.Compare(r.Release.Tag, have) > 0 ? "更新する" : "この版に戻す";
        }

        class Item
        {
            public Release Release;
            public override string ToString() => $"{Release.Tag}  ({Release.Published.ToLocalTime():yyyy-MM-dd}){(Release.Prerelease ? " プレ" : "")}";
        }

        async Task Check()
        {
            if (busy != null) return;
            status.Text = "GitHub を確認しています…";
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                releases = await Updater.Releases(settings, cts.Token);
                versions.Items.Clear();
                foreach (var r in releases) versions.Items.Add(new Item { Release = r });
                if (versions.Items.Count > 0) versions.SelectedIndex = 0;
                var newest = releases.FirstOrDefault();
                string have = settings.Installed;
                latest.Text = "最新の版: " + (newest?.Tag ?? "なし");
                status.Text = newest == null ? "リリースがありません" : have == null ? "まだ入っていません。「入れる」を押してください" : Updater.Compare(newest.Tag, have) > 0 ? $"新しい版 {newest.Tag} があります" : "最新です";
            }
            catch (Exception e) { status.Text = "確認できません: " + e.Message; }
            Refresh2();
        }

        void ShowNotes()
        {
            var r = (versions.SelectedItem as Item)?.Release;
            notes.Text = r == null ? "" : $"{r.Name ?? r.Tag}\r\n\r\n{(r.Body ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n")}";
            Refresh2();
        }

        async Task Install()
        {
            var r = (versions.SelectedItem as Item)?.Release;
            if (r == null || busy != null) return;
            if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(settings.Exe)).Length > 0)
            {
                status.Text = "ゲームを閉じてから更新してください";
                return;
            }
            busy = new CancellationTokenSource();
            Refresh2();
            var progress = new Progress<(string text, double done)>(p => { status.Text = p.text; bar.Value = (int)(Math.Clamp(p.done, 0, 1) * 100); });
            try { await Updater.Install(settings, r, progress, busy.Token); }
            catch (Exception e) { status.Text = "更新できません: " + e.Message; }
            busy.Dispose();
            busy = null;
            Refresh2();
        }

        void Launch(string extra = "", bool window = true)
        {
            SavePrefs();
            if (!File.Exists(settings.GameExe)) { status.Text = "ゲームが入っていません"; return; }
            string name = playerName.Text.Trim().Replace("\"", "");
            string args = $"-name \"{(name == "" ? "Pilot" : name)}\" {extra}";
            if (team.SelectedIndex == 1) args += " -team blue";
            if (team.SelectedIndex == 2) args += " -team red";
            var info = new ProcessStartInfo(settings.GameExe, args) { WorkingDirectory = settings.GameDir, UseShellExecute = false, CreateNoWindow = !window };
            try { Process.Start(info); status.Text = "起動しました: " + args; }
            catch (Exception e) { status.Text = "起動できません: " + e.Message; }
        }
    }

    public class Prefs
    {
        public string Name { get; set; } = Environment.UserName;
        public string Address { get; set; } = "127.0.0.1";
        public string Port { get; set; } = "7770";
        public int Team { get; set; }

        static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ISA JTS", "launcher_prefs.json");

        public static Prefs Load()
        {
            try { return System.Text.Json.JsonSerializer.Deserialize<Prefs>(File.ReadAllText(FilePath)) ?? new Prefs(); }
            catch { return new Prefs(); }
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(this));
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
        }
    }
}
