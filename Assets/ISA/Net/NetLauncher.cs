using System;
using System.Collections.Generic;
using FishNet.Managing;
using FishNet.Transporting;
using ISA.Air;
using ISA.Core;
using ISA.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Net
{
    /// <summary>
    /// 起動画面と ESC メニュー。ホスト・参加・専用サーバー、チームと空港の選択、プレイヤー一覧、リスポーン、操作と画質の設定、退出。
    /// コマンドライン: -server(専用サーバー) -host -connect ip[:port] -port n -name 名前 -team blue|red -airfield ICAO
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class NetLauncher : MonoBehaviour
    {
        public NetworkManager network;
        [Tooltip("サーバーが始まったら出す(NetGame)")] public NetGame gamePrefab;
        [Tooltip("待っている間のカメラ")] public Camera lobbyCamera;
        public ushort defaultPort = 7770;

        enum Screen { Title, Connecting, Team, Airfield, Playing, Dead }
        enum Page { None, Main, Players, Controls, Devices, Sound, Radio, Graphics }

        Screen screen = Screen.Title;
        Page page = Page.None;
        string playerName, address, portText, message = "";
        bool dedicated, hostPending;
        int controlTab;
        Vector2 scroll;
        string autoTeam, autoAirfield;
        GameObject myBody;
        AircraftController myPlane;

        public static NetLauncher Instance { get; private set; }
        public bool MenuOpen => page != Page.None || screen != Screen.Playing;

        void Awake()
        {
            Instance = this;
            if (network == null) network = FindFirstObjectByType<NetworkManager>();
            playerName = PlayerPrefs.GetString("ISA.Name", "Pilot" + UnityEngine.Random.Range(100, 999));
            address = PlayerPrefs.GetString("ISA.Address", "127.0.0.1");
            portText = PlayerPrefs.GetInt("ISA.Port", defaultPort).ToString();
            FcControls.Ensure();
            FpsInput.Ensure();
            FcMap.Ensure();
            NetRadio.Ensure();
            ApplyGraphics(true);
            NetGame.Spawned += OnSpawned;
            NetGame.Died += OnDied;
            NetGame.Refused += why => message = why;
        }

        void OnDestroy()
        {
            NetGame.Spawned -= OnSpawned;
            NetGame.Died -= OnDied;
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            network.ClientManager.OnClientConnectionState += OnClientState;
            network.ServerManager.OnServerConnectionState += OnServerState;
            CommandLine();
        }

        // ------------------------------------------------------------------ start up

        void CommandLine()
        {
            string[] a = Environment.GetCommandLineArgs();
            string connect = null;
            bool host = false, server = false;
            for (int i = 0; i < a.Length; i++)
            {
                string next = i + 1 < a.Length ? a[i + 1] : null;
                switch (a[i])
                {
                    case "-server": server = true; break;
                    case "-host": host = true; break;
                    case "-connect": connect = next; break;
                    case "-port": portText = next; break;
                    case "-name": playerName = next; break;
                    case "-team": autoTeam = next; break;
                    case "-airfield": autoAirfield = next; break;
                }
            }
            if (connect != null)
            {
                int c = connect.LastIndexOf(':');
                if (c > 0) { portText = connect.Substring(c + 1); connect = connect.Substring(0, c); }
                address = connect;
                Join();
            }
            else if (server || Application.isBatchMode && !Application.isEditor) StartServer(true);
            else if (host) StartServer(false);
        }

        ushort Port => ushort.TryParse(portText, out ushort p) ? p : defaultPort;

        void Save()
        {
            PlayerPrefs.SetString("ISA.Name", playerName);
            PlayerPrefs.SetString("ISA.Address", address);
            PlayerPrefs.SetInt("ISA.Port", Port);
            PlayerPrefs.Save();
        }

        public void StartServer(bool alone)
        {
            Save();
            dedicated = alone;
            network.TransportManager.Transport.SetPort(Port);
            network.ServerManager.StartConnection(Port);
            hostPending = !alone;   // サーバーが立ち上がってから自分もつなぐ
            screen = alone ? Screen.Playing : Screen.Connecting;
            Debug.Log($"[NET] server on port {Port}{(alone ? " (dedicated)" : " + local player")}, version {NetGame.Version}");
        }

        /// <summary>テスト用: ホストして、チームと空港を自動で選ぶ</summary>
        public void AutoHost(string team, string airfield)
        {
            autoTeam = team;
            autoAirfield = airfield;
            StartServer(false);
        }

        /// <summary>テスト用: 空港を選んで出直す</summary>
        public void AutoSpawn(string airfield) { autoAirfield = airfield; screen = Screen.Airfield; }

        public void Join()
        {
            Save();
            network.ClientManager.StartConnection(address, Port);
            screen = Screen.Connecting;
            message = "";
        }

        public void Leave()
        {
            if (network.ServerManager.Started) network.ServerManager.StopConnection(true);
            if (network.ClientManager.Started) network.ClientManager.StopConnection();
            screen = Screen.Title;
            page = Page.None;
            Lobby(true);
        }

        void OnServerState(ServerConnectionStateArgs args)
        {
            Debug.Log($"[NET] server {args.ConnectionState}");
            if (args.ConnectionState != LocalConnectionState.Started) return;
            if (NetGame.Instance == null)
            {
                NetGame g = Instantiate(gamePrefab);
                network.ServerManager.Spawn(g.gameObject);
            }
            if (hostPending) { hostPending = false; network.ClientManager.StartConnection("127.0.0.1", Port); }
        }

        void OnClientState(ClientConnectionStateArgs args)
        {
            Debug.Log($"[NET] client {args.ConnectionState}");
            if (args.ConnectionState == LocalConnectionState.Started) { screen = Screen.Team; message = ""; }
            else if (args.ConnectionState == LocalConnectionState.Stopped && screen != Screen.Title)
            {
                if (message == "") message = "サーバーとの接続が切れました";
                screen = Screen.Title;
                page = Page.None;
                Lobby(true);
            }
        }

        void OnSpawned(AircraftController plane, GameObject body)
        {
            myPlane = plane;
            myBody = body;
            screen = Screen.Playing;
            page = Page.None;
            Lobby(false);
        }

        void OnDied(string why)
        {
            message = why;
            screen = Screen.Dead;
            myBody = null;
            Lobby(true);
        }

        /// <summary>待っている間は上空からの景色(自分の体のカメラが無いとき)</summary>
        void Lobby(bool on)
        {
            if (lobbyCamera == null) return;
            lobbyCamera.gameObject.SetActive(on);
            if (on)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        // ------------------------------------------------------------------ every frame

        void Update()
        {
            smoothDelta = Mathf.Lerp(smoothDelta, Time.unscaledDeltaTime, 0.05f);
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame && !Controls.Rebinding && FcMap.EscFrame != Time.frameCount)
            {
                if (screen == Screen.Playing || screen == Screen.Dead) page = page == Page.None ? Page.Main : Page.None;
                else if (screen == Screen.Airfield) screen = Screen.Team;
            }
            Controls.MenuOpen = MenuOpen && !dedicated;
            if (Controls.MenuOpen) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }

            // コマンドラインの自動選択(テスト・ボット)
            var game = NetGame.Instance;
            var me = game != null ? game.Me : null;
            if (me.HasValue && autoTeam != null && screen == Screen.Team)
            {
                game.ChooseTeam((byte)(autoTeam.ToLowerInvariant() == "red" ? 2 : 1));
                autoTeam = null;
                screen = Screen.Airfield;
            }
            if (me.HasValue && autoAirfield != null && screen == Screen.Airfield && me.Value.team != 0)
            {
                game.RequestSpawn(autoAirfield);
                autoAirfield = null;
            }
        }

        // ------------------------------------------------------------------ drawing

        GUIStyle title, big, label, button, box;

        void Styles()
        {
            if (title != null) return;
            title = new GUIStyle(GUI.skin.label) { fontSize = 40, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            big = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
            label = new GUIStyle(GUI.skin.label) { fontSize = 16 };
            button = new GUIStyle(GUI.skin.button) { fontSize = 18 };
            box = new GUIStyle(GUI.skin.box);
            var dark = new Texture2D(1, 1);
            dark.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.75f));
            dark.Apply();
            box.normal.background = dark;
        }

        void OnGUI()
        {
            if (dedicated) return;
            Styles();
            switch (screen)
            {
                case Screen.Title: if (page == Page.None) Title(); break;
                case Screen.Connecting: Panel("接続中…", () => { if (Button("やめる")) Leave(); }); break;
                case Screen.Team: TeamScreen(); break;
                case Screen.Airfield: AirfieldScreen(); break;
                case Screen.Dead: if (page == Page.None) DeadScreen(); break;
            }
            if (page != Page.None) Menu();
        }

        Rect Middle(float w, float h) => new Rect((UnityEngine.Screen.width - w) * 0.5f, (UnityEngine.Screen.height - h) * 0.5f, w, h);
        bool Button(string text, bool on = true) { GUI.enabled = on; bool b = GUILayout.Button(text, button, GUILayout.Height(40)); GUI.enabled = true; return b; }

        void Panel(string heading, Action body, float w = 560, float h = 520)
        {
            GUILayout.BeginArea(Middle(w, h), box);
            GUILayout.Space(12);
            GUILayout.Label(heading, big);
            GUILayout.Space(12);
            body();
            if (message != "") { GUILayout.FlexibleSpace(); GUILayout.Label(message, label); }
            GUILayout.EndArea();
        }

        void Title()
        {
            GUILayout.BeginArea(Middle(560, 600), box);
            GUILayout.Space(16);
            GUILayout.Label("ISA JOINT TACTICAL SIMULATOR", title);
            GUILayout.Label("バージョン " + NetGame.Version, label);
            GUILayout.Space(12);
            GUILayout.Label("名前", label);
            playerName = GUILayout.TextField(playerName, 24, GUILayout.Height(30));
            GUILayout.Label("接続先(IP)とポート", label);
            GUILayout.BeginHorizontal();
            address = GUILayout.TextField(address, GUILayout.Height(30), GUILayout.Width(380));
            portText = GUILayout.TextField(portText, 5, GUILayout.Height(30));
            GUILayout.EndHorizontal();
            GUILayout.Space(10);
            if (Button("参加する")) Join();
            if (Button("ホストする(自分もプレイ)")) StartServer(false);
            if (Button("専用サーバーを立てる")) StartServer(true);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("操作", button, GUILayout.Height(40))) page = Page.Controls;
            if (GUILayout.Button("HOTAS", button, GUILayout.Height(40))) page = Page.Devices;
            if (GUILayout.Button("音", button, GUILayout.Height(40))) page = Page.Sound;
            if (GUILayout.Button("無線", button, GUILayout.Height(40))) page = Page.Radio;
            if (GUILayout.Button("画質", button, GUILayout.Height(40))) page = Page.Graphics;
            GUILayout.EndHorizontal();
            if (Button("終了")) Quit();
            if (message != "") GUILayout.Label(message, label);
            GUILayout.EndArea();
        }

        void TeamScreen()
        {
            var game = NetGame.Instance;
            Panel("チームを選ぶ", () =>
            {
                if (game == null) { GUILayout.Label("サーバーの準備を待っています…", label); return; }
                int blue = 0, red = 0;
                foreach (var p in game.Players) { if (p.team == 1) blue++; else if (p.team == 2) red++; }
                if (Button($"青チーム({blue} 人)")) { game.ChooseTeam(1); screen = Screen.Airfield; }
                if (Button($"赤チーム({red} 人)")) { game.ChooseTeam(2); screen = Screen.Airfield; }
                GUILayout.Space(10);
                if (Button("退出")) Leave();
            });
        }

        void AirfieldScreen()
        {
            var game = NetGame.Instance;
            var me = game != null ? game.Me : null;
            Panel("空港を選ぶ", () =>
            {
                if (!me.HasValue || me.Value.team == 0) { GUILayout.Label("チームを待っています…", label); return; }
                foreach (Airfield a in Airfield.All)
                {
                    int here = 0;
                    foreach (var p in game.Players) if (p.alive && p.airfield == a.icao) here++;
                    if (Button($"{a.displayName} ({a.icao}) — 出撃中 {here} 人")) game.RequestSpawn(a.icao);
                }
                GUILayout.Space(10);
                if (Button("チームを選び直す")) screen = Screen.Team;
            });
        }

        void DeadScreen()
        {
            Panel("死亡しました", () =>
            {
                GUILayout.Label(message, big);
                GUILayout.Space(10);
                if (Button("リスポーン(空港を選ぶ)")) { message = ""; screen = Screen.Airfield; }
                if (Button("チームを選び直す")) { message = ""; screen = Screen.Team; }
            }, 560, 360);
        }

        // ------------------------------------------------------------------ ESC menu

        void Menu()
        {
            switch (page)
            {
                case Page.Main:
                    Panel("メニュー", () =>
                    {
                        if (Button("戻る")) page = Page.None;
                        if (Button("プレイヤー一覧")) page = Page.Players;
                        if (Button("リスポーン", screen == Screen.Playing || screen == Screen.Dead)) { page = Page.None; screen = Screen.Airfield; }
                        if (Button("チームを変える")) { page = Page.None; screen = Screen.Team; }
                        if (Button("操作の設定")) page = Page.Controls;
                        if (Button("HOTAS・OpenTrack")) page = Page.Devices;
                        if (Button("音の設定")) page = Page.Sound;
                        if (Button("無線・マイクの設定")) page = Page.Radio;
                        if (Button("画質の設定")) page = Page.Graphics;
                        if (Button("退出(起動画面へ)")) Leave();
                        if (Button("ゲームを終了")) Quit();
                    }, 480, 730);
                    break;
                case Page.Players: Players(); break;
                case Page.Controls: ControlsPage(); break;
                case Page.Devices: Devices(); break;
                case Page.Sound: Sound(); break;
                case Page.Radio: RadioPage(); break;
                case Page.Graphics: Graphics(); break;
            }
        }

        void Back() { page = screen == Screen.Title ? Page.None : Page.Main; }

        void Players()
        {
            var game = NetGame.Instance;
            Panel("プレイヤー一覧", () =>
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("名前", label, GUILayout.Width(220));
                GUILayout.Label("チーム", label, GUILayout.Width(80));
                GUILayout.Label("空港", label, GUILayout.Width(70));
                GUILayout.Label("状態", label, GUILayout.Width(70));
                GUILayout.Label("死亡", label, GUILayout.Width(50));
                GUILayout.EndHorizontal();
                if (game != null)
                    foreach (var p in game.Players)
                    {
                        GUILayout.BeginHorizontal();
                        GUILayout.Label(p.name, label, GUILayout.Width(220));
                        GUILayout.Label(p.team == 1 ? "青" : p.team == 2 ? "赤" : "-", label, GUILayout.Width(80));
                        GUILayout.Label(p.airfield ?? "-", label, GUILayout.Width(70));
                        GUILayout.Label(p.alive ? "出撃中" : "待機", label, GUILayout.Width(70));
                        GUILayout.Label(p.deaths.ToString(), label, GUILayout.Width(50));
                        GUILayout.EndHorizontal();
                    }
                GUILayout.FlexibleSpace();
                long ping = network.TimeManager != null ? network.TimeManager.RoundTripTime : 0;
                GUILayout.Label($"ping {ping} ms", label);
                if (Button("戻る")) Back();
            }, 640, 560);
        }

        void ControlsPage()
        {
            FcControls.Ensure();
            FpsInput.Ensure();
            FcMap.Ensure();
            NetRadio.Ensure();
            var sets = Controls.Sets;
            Panel("操作の設定", () =>
            {
                string[] names = new string[sets.Count];
                for (int i = 0; i < sets.Count; i++) names[i] = sets[i].title;
                controlTab = Mathf.Clamp(GUILayout.Toolbar(controlTab, names, button, GUILayout.Height(36)), 0, Mathf.Max(0, sets.Count - 1));
                if (sets.Count == 0) return;
                ControlSet set = sets[controlTab];
                GUILayout.Label(Controls.Rebinding ? "割り当てるキーを押してください(Esc で取り消し)" : "ボタンを押してから、割り当てるキーを押します", label);
                scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(400));
                foreach (var (id, text) in set.entries)
                {
                    string action = id;
                    int part = 0;
                    int colon = id.IndexOf(':');
                    if (colon > 0) { action = id.Substring(0, colon); part = int.Parse(id.Substring(colon + 1)); }
                    var a = set.map.FindAction(action);
                    if (a == null) continue;
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(text, label, GUILayout.Width(300));
                    int first = colon > 0 ? part : KeyIndex(a, 0);
                    int second = colon > 0 ? -1 : KeyIndex(a, 1);
                    if (first >= 0 && GUILayout.Button(Controls.Show(a, first), GUILayout.Width(150), GUILayout.Height(26))) Controls.Rebind(set, a, first);
                    if (second >= 0 && GUILayout.Button(Controls.Show(a, second), GUILayout.Width(150), GUILayout.Height(26))) Controls.Rebind(set, a, second);
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("この組を初期値に戻す", button, GUILayout.Height(36))) set.ResetAll();
                if (GUILayout.Button("戻る", button, GUILayout.Height(36))) Back();
                GUILayout.EndHorizontal();
            }, 760, 640);
        }

        /// <summary>キーボード・マウスの n 番目の割り当て(ゲームパッドと合成の部品は飛ばす)</summary>
        static int KeyIndex(UnityEngine.InputSystem.InputAction a, int n)
        {
            int seen = 0;
            for (int i = 0; i < a.bindings.Count; i++)
            {
                var b = a.bindings[i];
                if (b.isComposite || b.isPartOfComposite) continue;
                string path = b.effectivePath ?? "";
                if (path.StartsWith("<Gamepad>")) continue;
                if (seen++ == n) return i;
            }
            return -1;
        }

        void Devices()
        {
            FcControls.Ensure();
            ControlSet set = FcControls.Common;
            Panel("HOTAS・OpenTrack", () =>
            {
                var sticks = new List<string>();
                foreach (var d in InputSystem.devices) if (d is Joystick || d.description.interfaceName == "HID" && !(d is Keyboard) && !(d is Mouse)) sticks.Add(d.displayName ?? d.name);
                GUILayout.Label(sticks.Count == 0 ? "つながっているジョイスティック: なし" : "つながっている機器: " + string.Join(", ", sticks), label);
                GUILayout.Label(Controls.Rebinding ? "割り当てる軸を大きく動かしてください(Esc で取り消し)" : "ボタンを押してから、割り当てる軸を動かします", label);
                scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(330));
                foreach (var (id, text) in set.axes)
                {
                    var a = set.map.FindAction(id);
                    if (a == null) continue;
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(text, label, GUILayout.Width(210));
                    int bi = AxisIndex(a);
                    string shown = bi >= 0 ? Controls.Show(a, bi) : "なし";
                    if (GUILayout.Button(string.IsNullOrEmpty(shown) ? "なし" : shown, GUILayout.Width(150), GUILayout.Height(26)))
                    {
                        if (bi < 0) { a.AddBinding("", groups: "Joystick"); bi = AxisIndex(a); }
                        Controls.Rebind(set, a, bi);
                    }
                    bool inv = AxisTuning.Invert(id, FcControls.InvertDefault(id));
                    bool ninv = GUILayout.Toggle(inv, " 反転", GUILayout.Width(60));
                    if (ninv != inv) AxisTuning.SetInvert(id, ninv);
                    GUILayout.Label("遊び", label, GUILayout.Width(36));
                    float dead = AxisTuning.Dead(id);
                    float nd = GUILayout.HorizontalSlider(dead, 0f, 0.3f, GUILayout.Width(80));
                    if (Mathf.Abs(nd - dead) > 0.001f) AxisTuning.SetDead(id, nd);
                    float v = AxisTuning.Apply(id, FcControls.Raw(id), FcControls.InvertDefault(id));
                    GUILayout.Label(v.ToString("+0.00;-0.00"), label, GUILayout.Width(56));
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();

                GUILayout.Space(6);
                GUILayout.Label("OpenTrack(出力: UDP over network、127.0.0.1)", big);
                GUILayout.BeginHorizontal();
                bool on = GUILayout.Toggle(FcOpenTrack.Enabled, " 使う", GUILayout.Width(80));
                if (on != FcOpenTrack.Enabled) FcOpenTrack.Enabled = on;
                GUILayout.Label("ポート", label, GUILayout.Width(50));
                string pt = GUILayout.TextField(FcOpenTrack.Port.ToString(), 5, GUILayout.Width(70));
                if (int.TryParse(pt, out int pn) && pn > 0 && pn < 65536 && pn != FcOpenTrack.Port) FcOpenTrack.Port = pn;
                GUILayout.Label("状態: " + FcOpenTrack.Status, label);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                FcOpenTrack.InvertYaw = GUILayout.Toggle(FcOpenTrack.InvertYaw, " ヨー反転", GUILayout.Width(110));
                FcOpenTrack.InvertPitch = GUILayout.Toggle(FcOpenTrack.InvertPitch, " ピッチ反転", GUILayout.Width(120));
                FcOpenTrack.InvertRoll = GUILayout.Toggle(FcOpenTrack.InvertRoll, " ロール反転", GUILayout.Width(120));
                FcOpenTrack.UsePosition = GUILayout.Toggle(FcOpenTrack.UsePosition, " 頭の位置も使う");
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("軸を初期値に戻す", button, GUILayout.Height(36))) set.ResetAll();
                if (GUILayout.Button("戻る", button, GUILayout.Height(36))) { PlayerPrefs.Save(); Back(); }
                GUILayout.EndHorizontal();
            }, 820, 700);
        }

        static int AxisIndex(UnityEngine.InputSystem.InputAction a)
        {
            for (int i = 0; i < a.bindings.Count; i++) if (!a.bindings[i].isComposite && !a.bindings[i].isPartOfComposite) return i;
            return -1;
        }

        void Sound()
        {
            Panel("音の設定", () =>
            {
                foreach (var (id, text) in SoundVolume.Kinds)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(text, label, GUILayout.Width(240));
                    float v = SoundVolume.Get(id);
                    float n = GUILayout.HorizontalSlider(v, 0f, 1f, GUILayout.Width(220));
                    GUILayout.Label($"{n * 100:0}%", label, GUILayout.Width(50));
                    GUILayout.EndHorizontal();
                    if (Mathf.Abs(n - v) > 0.001f) SoundVolume.Set(id, n);
                }
                GUILayout.Space(8);
                bool bg = GUILayout.Toggle(SoundVolume.MuteInBackground, " ウィンドウが裏にあるときは消音");
                if (bg != SoundVolume.MuteInBackground) SoundVolume.MuteInBackground = bg;
                GUILayout.FlexibleSpace();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("初期値に戻す", button, GUILayout.Height(36))) foreach (var (id, _) in SoundVolume.Kinds) SoundVolume.Set(id, 1f);
                if (GUILayout.Button("戻る", button, GUILayout.Height(36))) { SoundVolume.Save(); Back(); }
                GUILayout.EndHorizontal();
            }, 620, 560);
        }

        void RadioPage()
        {
            var sp = RadioSpeaker.Instance;
            var mic = RadioSpeaker.Mic;
            Panel("無線・マイクの設定", () =>
            {
                GUILayout.Label("マイク", label);
                string[] devices = Microphone.devices;
                if (!mic.Running && devices.Length > 0 && Event.current.type == EventType.Layout) mic.Start();
                if (devices.Length == 0) GUILayout.Label("マイクが見つかりません", label);
                string now = RadioMic.Device;
                if (GUILayout.Toggle(now == "" || System.Array.IndexOf(devices, now) < 0, " 既定のマイク", GUILayout.Height(24)) && now != "") { RadioMic.Device = ""; mic.Stop(); }
                foreach (string d in devices)
                    if (GUILayout.Toggle(now == d, " " + d, GUILayout.Height(24)) && now != d) { RadioMic.Device = d; mic.Stop(); }
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                GUILayout.Label("マイクの音量", label, GUILayout.Width(180));
                float g = RadioMic.Gain, ng = GUILayout.HorizontalSlider(g, 0.2f, 4f, GUILayout.Width(220));
                GUILayout.Label($"{ng * 100:0}%", label, GUILayout.Width(60));
                GUILayout.EndHorizontal();
                if (ng != g) RadioMic.Gain = ng;
                GUILayout.BeginHorizontal();
                GUILayout.Label("入力", label, GUILayout.Width(180));
                Rect bar = GUILayoutUtility.GetRect(220, 16, GUILayout.Width(220));
                GUI.color = new Color(0.2f, 0.2f, 0.2f); GUI.DrawTexture(bar, Texture2D.whiteTexture);
                float lv = Mathf.Clamp01(mic.Level);
                GUI.color = lv > 0.9f ? Color.red : lv > 0.5f ? Color.yellow : Color.green;
                GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * lv, bar.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUILayout.EndHorizontal();
                bool agc = GUILayout.Toggle(RadioMic.Agc, " 送る声の大きさを自動でそろえる");
                if (agc != RadioMic.Agc) RadioMic.Agc = agc;
                bool fx = GUILayout.Toggle(RadioSpeaker.Effects, " 無線らしい音(帯域・雑音・スケルチ)");
                if (fx != RadioSpeaker.Effects) RadioSpeaker.Effects = fx;
                GUILayout.Space(6);
                bool test = GUILayout.Toggle(sp.LoopTest, " 自分の声を無線で聞く(テスト)");
                if (test != sp.LoopTest) { sp.LoopTest = test; if (!test) sp.Clear(); else if (!mic.Start()) { message = mic.Error; sp.LoopTest = false; } }
                if (sp.LoopTest)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("受信の良さ", label, GUILayout.Width(180));
                    sp.LoopQuality = GUILayout.HorizontalSlider(sp.LoopQuality, 0.05f, 1f, GUILayout.Width(220));
                    GUILayout.Label($"{sp.LoopQuality * 100:0}%", label, GUILayout.Width(60));
                    GUILayout.EndHorizontal();
                }
                for (int r = 0; r < 2; r++)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"無線 {r + 1} 音量", label, GUILayout.Width(120));
                    float v = RadioSpeaker.Volume(r), nv = GUILayout.HorizontalSlider(v, 0f, 1.5f, GUILayout.Width(130));
                    if (nv != v) RadioSpeaker.SetVolume(r, nv);
                    GUILayout.Label("左右", label, GUILayout.Width(44));
                    float pn = RadioSpeaker.Pan(r), np = GUILayout.HorizontalSlider(pn, -1f, 1f, GUILayout.Width(130));
                    if (np != pn) RadioSpeaker.SetPan(r, np);
                    GUILayout.EndHorizontal();
                }
                GUILayout.Label("送信キーは「操作の設定」の「無線」で変えられます(HOTAS のボタンも可)。", label);
                if (message != "") GUILayout.Label(message, label);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("戻る", button, GUILayout.Height(36))) { sp.LoopTest = false; sp.Clear(); if (NetRadio.Instance == null || NetRadio.Instance.Talking < 0) mic.Stop(); PlayerPrefs.Save(); Back(); }
            }, 680, 700);
            if (!sp.LoopTest && mic.Running) mic.Pull();
        }

        static readonly string[] QualityNames = { "低", "中", "高", "最高" };

        static readonly string[] ModeNames = { "ウィンドウ", "枠なし全画面", "全画面" };
        static readonly FullScreenMode[] Modes = { FullScreenMode.Windowed, FullScreenMode.FullScreenWindow, FullScreenMode.ExclusiveFullScreen };
        static readonly int[] Caps = { 0, 60, 90, 120, 144, 240 };
        static readonly string[] CapNames = { "無制限", "60", "90", "120", "144", "240" };
        static readonly string[] DetailNames = { "低", "中", "高" };

        void Graphics()
        {
            Panel("画質の設定", () =>
            {
                // 解像度
                var list = new List<Resolution>();
                foreach (Resolution r in UnityEngine.Screen.resolutions)
                    if (!list.Exists(x => x.width == r.width && x.height == r.height)) list.Add(r);
                int w = PlayerPrefs.GetInt("ISA.Gfx.W", UnityEngine.Screen.width), h = PlayerPrefs.GetInt("ISA.Gfx.H", UnityEngine.Screen.height);
                int at = Mathf.Max(0, list.FindIndex(x => x.width == w && x.height == h));
                GUILayout.BeginHorizontal();
                GUILayout.Label("解像度", label, GUILayout.Width(160));
                if (GUILayout.Button("◀", button, GUILayout.Width(44), GUILayout.Height(32)) && list.Count > 0) { at = (at + list.Count - 1) % list.Count; SetRes(list[at]); }
                GUILayout.Label(list.Count > 0 ? $"{list[at].width} x {list[at].height}" : $"{w} x {h}", label, GUILayout.Width(150));
                if (GUILayout.Button("▶", button, GUILayout.Width(44), GUILayout.Height(32)) && list.Count > 0) { at = (at + 1) % list.Count; SetRes(list[at]); }
                GUILayout.EndHorizontal();

                GUILayout.Label("表示", label);
                int mode = Mathf.Max(0, System.Array.IndexOf(Modes, UnityEngine.Screen.fullScreenMode));
                int nm = GUILayout.Toolbar(mode, ModeNames, button, GUILayout.Height(34));
                if (nm != mode) { PlayerPrefs.SetInt("ISA.Gfx.Mode", nm); ApplyGraphics(true); }

                GUILayout.Space(6);
                bool vs = PlayerPrefs.GetInt("ISA.Gfx.VSync", 0) == 1;
                bool nvs = GUILayout.Toggle(vs, " 垂直同期", GUILayout.Height(26));
                if (nvs != vs) { PlayerPrefs.SetInt("ISA.Gfx.VSync", nvs ? 1 : 0); ApplyGraphics(); }
                GUILayout.Label("フレームレートの上限", label);
                int cap = Mathf.Max(0, System.Array.IndexOf(Caps, PlayerPrefs.GetInt("ISA.Gfx.Cap", 0)));
                int nc = GUILayout.Toolbar(cap, CapNames, button, GUILayout.Height(34));
                if (nc != cap) { PlayerPrefs.SetInt("ISA.Gfx.Cap", Caps[nc]); ApplyGraphics(); }

                GUILayout.Space(6);
                GUILayout.Label("地形の細かさ", label);
                int d = PlayerPrefs.GetInt("ISA.Gfx.Terrain", 1);
                int nd = GUILayout.Toolbar(d, DetailNames, button, GUILayout.Height(34));
                if (nd != d) { PlayerPrefs.SetInt("ISA.Gfx.Terrain", nd); ApplyGraphics(); }

                GUILayout.Label("雲の品質", label);
                int q = PlayerPrefs.GetInt("ISA.CloudQuality", (int)FcCloudQuality.High);
                int n = GUILayout.Toolbar(q, QualityNames, button, GUILayout.Height(34));
                if (n != q) { PlayerPrefs.SetInt("ISA.CloudQuality", n); ApplyGraphics(); }

                GUILayout.Label($"いま {1f / Mathf.Max(0.0001f, smoothDelta):0} FPS", label);
                GUILayout.FlexibleSpace();
                if (Button("戻る")) { PlayerPrefs.Save(); Back(); }
            }, 640, 640);
        }

        float smoothDelta = 0.016f;

        static void SetRes(Resolution r)
        {
            PlayerPrefs.SetInt("ISA.Gfx.W", r.width);
            PlayerPrefs.SetInt("ISA.Gfx.H", r.height);
            ApplyGraphics(true);
        }

        static void ApplyGraphics(bool screen = false)
        {
            FcSky.Quality = (FcCloudQuality)PlayerPrefs.GetInt("ISA.CloudQuality", (int)FcSky.Quality);
            QualitySettings.vSyncCount = PlayerPrefs.GetInt("ISA.Gfx.VSync", 0);
            Application.targetFrameRate = PlayerPrefs.GetInt("ISA.Gfx.Cap", 0) > 0 ? PlayerPrefs.GetInt("ISA.Gfx.Cap", 0) : -1;
            int d = PlayerPrefs.GetInt("ISA.Gfx.Terrain", 1);
            foreach (var ts in UnityEngine.Object.FindObjectsByType<TerrainStreamer>(FindObjectsSortMode.None))
            {
                ts.nearPixelError = d == 0 ? 8f : d == 1 ? 4f : 2f;
                ts.farPixelError = d == 0 ? 24f : d == 1 ? 12f : 6f;
                foreach (Terrain t in ts.GetComponentsInChildren<Terrain>(true))
                    t.heightmapPixelError = t.name.StartsWith("Far_") ? ts.farPixelError : ts.nearPixelError;
            }
            if (screen && PlayerPrefs.HasKey("ISA.Gfx.W"))
            {
                int m = Mathf.Clamp(PlayerPrefs.GetInt("ISA.Gfx.Mode", 1), 0, 2);
                UnityEngine.Screen.SetResolution(PlayerPrefs.GetInt("ISA.Gfx.W"), PlayerPrefs.GetInt("ISA.Gfx.H"), Modes[m]);
            }
            else if (screen && PlayerPrefs.HasKey("ISA.Gfx.Mode")) UnityEngine.Screen.fullScreenMode = Modes[Mathf.Clamp(PlayerPrefs.GetInt("ISA.Gfx.Mode", 1), 0, 2)];
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
