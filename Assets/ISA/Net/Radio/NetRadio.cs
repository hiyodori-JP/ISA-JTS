using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Transporting;
using ISA.Air;
using ISA.Core;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ISA.Net
{
    /// <summary>
    /// 音声無線。2 台の無線機(乗っている間は機上の UHF/VHF、降りたら携帯無線機 2 台)。押している間だけ送信(PTT)。
    /// サーバーが送信者と受信者の場所から、距離・地平線・山の陰で受信の良さを決めて、同じ周波数の人に配る。
    /// 暗号はない: 敵でも同じ周波数なら聞こえる。
    /// </summary>
    public class NetRadio : NetworkBehaviour
    {
        public static NetRadio Instance { get; private set; }
        public static ControlSet Keys { get; private set; }
        static InputAction ptt0, ptt1, panelKey;

        /// <summary>テスト用: サーバーが送信者本人にも返す(受信の良さは EchoQuality)</summary>
        public static bool ServerEcho;
        public static float EchoQuality = 1f;
        /// <summary>テスト用: キーの代わりに押している無線機(-1 なし)</summary>
        public static int TestPtt = -1;
        public static int HeardFrames;

        // ---------------------------------------------------------------- client state
        readonly int[] hand = new int[2], air = new int[2];
        bool handSet;
        RadioKind kind;
        int sentKind = -1, sent0, sent1;
        int talking = -1;
        ushort seq;
        GameObject body;
        AircraftController plane;
        AircraftController presetFor;
        int lastUhf = -1, lastVhf = -1;
        bool panel, typing;
        readonly string[] entry = { "", "" };
        string note = "";
        float noteUntil;

        public RadioKind Kind => kind;
        public int Frequency(int radio) => (kind == RadioKind.Aircraft ? air : hand)[radio];
        public bool Alive => body != null;
        public int Talking => talking;

        public static void Ensure()
        {
            if (Keys != null) return;
            Keys = new ControlSet("radio", "無線", new InputActionMap("Radio"));
            ptt0 = Keys.Button("ptt1", "無線 1 で送信(押している間)", "<Keyboard>/capsLock");
            ptt1 = Keys.Button("ptt2", "無線 2 で送信(押している間)", "<Keyboard>/y");
            panelKey = Keys.Button("panel", "無線のパネル", "<Keyboard>/f2");
            Controls.Register(Keys);
            Keys.map.Enable();
        }

        void Awake() => Ensure();

        public override void OnStartNetwork() => Instance = this;
        public override void OnStopNetwork()
        {
            if (Instance == this) Instance = null;
            SetPanel(false);
            if (RadioSpeaker.Existing != null) RadioSpeaker.Existing.Clear();
        }

        public override void OnStartServer()
        {
            System.Threading.Tasks.Task.Run(() => ISA.World.TerrainProfile.Load());
            ServerManager.OnRemoteConnectionState += OnConnection;
        }

        public override void OnStopServer() => ServerManager.OnRemoteConnectionState -= OnConnection;

        public override void OnStartClient()
        {
            NetGame.Spawned += OnSpawned;
            NetGame.Died += OnDied;
        }

        public override void OnStopClient()
        {
            NetGame.Spawned -= OnSpawned;
            NetGame.Died -= OnDied;
        }

        void OnSpawned(AircraftController p, GameObject b)
        {
            body = b;
            plane = p;
            presetFor = null;
            var me = NetGame.Instance != null ? NetGame.Instance.Me : null;
            byte team = me.HasValue ? me.Value.team : (byte)1;
            if (!handSet) { hand[0] = RadioBand.TeamChannel(team); hand[1] = RadioBand.Common; handSet = true; }
            sentKind = -1;
        }

        void OnDied(string why)
        {
            body = null;
            plane = null;
            StopTalking();
            SetPanel(false);
            RadioSpeaker.Instance.Clear();
        }

        void Say(string text) { note = text; noteUntil = Time.unscaledTime + 3f; }

        void Update()
        {
            if (!IsClientInitialized) return;
            var speaker = RadioSpeaker.Instance;
            if (body == null) { if (talking >= 0) StopTalking(); return; }

            // 乗っているか
            var inf = body.GetComponent<FcNetInfantry>();
            bool aboard = inf != null && inf.Aboard && plane != null && plane.occupant == body;
            kind = aboard ? RadioKind.Aircraft : RadioKind.Handheld;
            if (aboard) FollowPresets();

            if (sentKind != (int)kind || sent0 != Frequency(0) || sent1 != Frequency(1))
            {
                sentKind = (int)kind; sent0 = Frequency(0); sent1 = Frequency(1);
                Tune(sent0, sent1);
            }

            bool free = !Controls.MenuOpen && !Controls.Rebinding && !typing;
            if (panelKey.WasPressedThisFrame() && free) SetPanel(!panel);
            if (panel && (Controls.MenuOpen || Controls.MapOpen)) SetPanel(false);
            if (panel) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }

            int want = TestPtt >= 0 ? TestPtt : !free ? -1 : ptt0.IsPressed() ? 0 : ptt1.IsPressed() ? 1 : -1;
            if (want != talking)
            {
                StopTalking();
                if (want >= 0) StartTalking(want);
            }
            var mic = RadioSpeaker.Mic;
            if (mic.Running && !speaker.LoopTest)
            {
                mic.Pull();
                if (talking >= 0)
                {
                    byte[] frame;
                    while ((frame = mic.NextFrame()) != null) Talk((byte)talking, Frequency(talking), seq++, false, frame);
                }
                else mic.Pending.Clear();
            }
        }

        /// <summary>機上無線は DED のプリセット(COM1 = UHF、COM2 = VHF)に合わせる</summary>
        void FollowPresets()
        {
            var pilot = plane.GetComponent<FcPilot>();
            var av = pilot != null ? pilot.Avionics : null;
            if (av == null) return;
            if (presetFor != plane)
            {
                presetFor = plane;
                var me = NetGame.Instance != null ? NetGame.Instance.Me : null;
                av.uhf = me.HasValue && me.Value.team == 2 ? 2 : 1;
                av.vhf = 1;
                lastUhf = lastVhf = -1;
            }
            if (av.uhf != lastUhf) { lastUhf = av.uhf; air[0] = RadioBand.Uhf(av.uhf); }
            if (av.vhf != lastVhf) { lastVhf = av.vhf; air[1] = RadioBand.Vhf(av.vhf); }
        }

        void StartTalking(int radio)
        {
            var mic = RadioSpeaker.Mic;
            if (!mic.Running && !mic.Start()) { Say(mic.Error); return; }
            mic.Pending.Clear();
            mic.Restart();
            talking = radio;
        }

        void StopTalking()
        {
            if (talking < 0) return;
            var mic = RadioSpeaker.Mic;
            byte[] last = mic.NextFrame(true);
            if (IsClientInitialized) Talk((byte)talking, Frequency(talking), seq++, true, last ?? new byte[0]);
            talking = -1;
        }

        public void SetFrequency(int radio, int khz)
        {
            if (!RadioBand.Allowed(kind, radio, khz)) { Say($"{RadioBand.Label(kind, radio)} では {RadioBand.Format(khz)} は使えません"); return; }
            if (kind == RadioKind.Aircraft) air[radio] = khz; else hand[radio] = khz;
            entry[radio] = RadioBand.Format(khz);
        }

        void SetPanel(bool on)
        {
            panel = on;
            typing = false;
            Controls.PanelOpen = on;
            if (on) for (int i = 0; i < 2; i++) entry[i] = RadioBand.Format(Frequency(i));
            GUIUtility.keyboardControl = 0;
        }

        // ---------------------------------------------------------------- network

        class Tuned { public int f0, f1; public float window; public int frames; }
        readonly Dictionary<int, Tuned> tuned = new Dictionary<int, Tuned>();
        readonly Dictionary<long, (float q, float at)> links = new Dictionary<long, (float, float)>();

        void OnConnection(NetworkConnection conn, RemoteConnectionStateArgs args)
        {
            if (args.ConnectionState == RemoteConnectionState.Stopped) tuned.Remove(conn.ClientId);
        }

        [ServerRpc(RequireOwnership = false)]
        void Tune(int f0, int f1, NetworkConnection sender = null)
        {
            if (sender == null) return;
            if (!tuned.TryGetValue(sender.ClientId, out Tuned t)) tuned[sender.ClientId] = t = new Tuned();
            t.f0 = f0; t.f1 = f1;
        }

        [ServerRpc(RequireOwnership = false)]
        void Talk(byte radio, int khz, ushort number, bool end, byte[] data, Channel channel = Channel.Unreliable, NetworkConnection sender = null)
        {
            var game = NetGame.Instance;
            if (sender == null || game == null || radio > 1 || data == null || data.Length > 400) return;
            if (khz < RadioBand.HAND_LOW || khz > RadioBand.HAND_HIGH) return;
            if (!tuned.TryGetValue(sender.ClientId, out Tuned me)) return;
            float now = Time.unscaledTime;
            if (now - me.window > 1f) { me.window = now; me.frames = 0; }
            if (++me.frames > 40) return;                       // 1 秒に 25 フレームのはず
            if (!game.ServerRadioOf(sender.ClientId, out double3 from, out RadioKind fromKind)) return;

            foreach (var kv in tuned)
            {
                bool self = kv.Key == sender.ClientId;
                if (self && !ServerEcho) continue;
                byte mask = (byte)((kv.Value.f0 == khz ? 1 : 0) | (kv.Value.f1 == khz ? 2 : 0));
                if (mask == 0) continue;
                if (!ServerManager.Clients.TryGetValue(kv.Key, out NetworkConnection to)) continue;
                float q;
                if (self) q = EchoQuality;
                else
                {
                    if (!game.ServerRadioOf(kv.Key, out double3 at, out RadioKind atKind)) continue;
                    long key = ((long)sender.ClientId << 32) | (uint)kv.Key;
                    if (!links.TryGetValue(key, out var link) || now - link.at > 0.5f)
                    {
                        link = (RadioLink.Quality(from, fromKind, at, atKind, khz).quality, now);
                        links[key] = link;
                    }
                    q = link.q;
                }
                if (q < 0.03f && !end) continue;
                Hear(to, sender.ClientId, mask, (byte)(Mathf.Clamp01(q) * 255f), number, end, data);
            }
        }

        [TargetRpc]
        void Hear(NetworkConnection conn, int talker, byte mask, byte quality, ushort number, bool end, byte[] data, Channel channel = Channel.Unreliable)
        {
            if (body == null) return;
            HeardFrames++;
            for (int r = 0; r < 2; r++)
                if ((mask & (1 << r)) != 0) RadioSpeaker.Instance.Push(r, talker, number, end, quality / 255f, data);
        }

        // ---------------------------------------------------------------- HUD and panel

        GUIStyle small, head, field, btn;

        void Styles()
        {
            if (small != null) return;
            small = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true };
            head = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            field = new GUIStyle(GUI.skin.textField) { fontSize = 18 };
            btn = new GUIStyle(GUI.skin.button) { fontSize = 15 };
        }

        string KeyName(InputAction a) => Controls.Show(a, 0);

        void OnGUI()
        {
            if (!IsClientInitialized || body == null || Controls.MenuOpen) return;
            Styles();
            var speaker = RadioSpeaker.Instance;
            var game = NetGame.Instance;
            float y = Screen.height - 96f;
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(new Rect(10, y - 4, 470, 72), Texture2D.whiteTexture);
            GUI.color = Color.white;
            for (int r = 0; r < 2; r++)
            {
                int f = Frequency(r);
                string name = RadioBand.Name(f);
                string state = "";
                if (talking == r) state = "<color=#ff6a50>● 送信中</color>";
                else if (speaker.Receiving(r, out int who, out float q))
                    state = $"<color=#7dff8a>◀ {(who < 0 ? "自分" : game != null ? game.NameOf(who) : "?")} {Bars(q)}</color>";
                GUI.Label(new Rect(18, y + r * 30, 460, 28),
                    $"<b>{RadioBand.Label(kind, r)}</b> {RadioBand.Format(f)} {name}  <color=#aaaaaa>[{KeyName(r == 0 ? ptt0 : ptt1)}]</color>  {state}", small);
            }
            if (Time.unscaledTime < noteUntil) GUI.Label(new Rect(18, y - 30, 600, 26), "<color=#ffd060>" + note + "</color>", small);
            if (panel) Panel();
            typing = panel && GUI.GetNameOfFocusedControl().StartsWith("freq");
        }

        static string Bars(float q)
        {
            int n = Mathf.Clamp(Mathf.CeilToInt(q * 5f), 0, 5);
            return new string('▮', n) + new string('▯', 5 - n);
        }

        void Panel()
        {
            float w = 560f, h = 440f;
            var rect = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            GUI.color = new Color(0.05f, 0.07f, 0.09f, 0.92f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUILayout.BeginArea(new Rect(rect.x + 18, rect.y + 12, w - 36, h - 24));
            GUILayout.Label(kind == RadioKind.Aircraft ? "無線(機上 UHF / VHF)" : "無線(携帯無線機)", head);
            for (int r = 0; r < 2; r++)
            {
                GUILayout.Space(6);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<b>{RadioBand.Label(kind, r)}</b>  {RadioBand.Format(Frequency(r))} {RadioBand.Name(Frequency(r))}", small, GUILayout.Width(260));
                GUI.SetNextControlName("freq" + r);
                entry[r] = GUILayout.TextField(entry[r], 8, field, GUILayout.Width(110), GUILayout.Height(28));
                if (GUILayout.Button("合わせる", btn, GUILayout.Height(28)) ||
                    Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return && GUI.GetNameOfFocusedControl() == "freq" + r)
                {
                    if (RadioBand.TryParse(entry[r], out int khz)) SetFrequency(r, khz); else Say("周波数は MHz で(例 251.000)");
                    entry[r] = RadioBand.Format(Frequency(r));
                    GUIUtility.keyboardControl = 0;
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (kind == RadioKind.Aircraft)
                {
                    var av = plane != null && plane.GetComponent<FcPilot>() != null ? plane.GetComponent<FcPilot>().Avionics : null;
                    if (av != null)
                    {
                        GUILayout.Label($"プリセット {(r == 0 ? av.uhf : av.vhf)}", small, GUILayout.Width(110));
                        if (GUILayout.Button("−", btn, GUILayout.Width(40))) { if (r == 0) av.uhf = (av.uhf + 18) % 20 + 1; else av.vhf = (av.vhf + 18) % 20 + 1; }
                        if (GUILayout.Button("+", btn, GUILayout.Width(40))) { if (r == 0) av.uhf = av.uhf % 20 + 1; else av.vhf = av.vhf % 20 + 1; }
                    }
                }
                if (kind == RadioKind.Handheld || r == 0)
                {
                    if (GUILayout.Button("青 共通", btn)) SetFrequency(r, RadioBand.Uhf(1));
                    if (GUILayout.Button("赤 共通", btn)) SetFrequency(r, RadioBand.Uhf(2));
                    if (GUILayout.Button("全体", btn)) SetFrequency(r, RadioBand.Uhf(3));
                }
                if (GUILayout.Button("−25k", btn, GUILayout.Width(56))) SetFrequency(r, Frequency(r) - RadioBand.STEP);
                if (GUILayout.Button("+25k", btn, GUILayout.Width(56))) SetFrequency(r, Frequency(r) + RadioBand.STEP);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                GUILayout.Label("音量", small, GUILayout.Width(50));
                float v = RadioSpeaker.Volume(r), nv = GUILayout.HorizontalSlider(v, 0f, 1.5f, GUILayout.Width(150));
                if (nv != v) RadioSpeaker.SetVolume(r, nv);
                GUILayout.Label("左右", small, GUILayout.Width(50));
                float p = RadioSpeaker.Pan(r), np = GUILayout.HorizontalSlider(p, -1f, 1f, GUILayout.Width(150));
                if (np != p) RadioSpeaker.SetPan(r, np);
                GUILayout.EndHorizontal();
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label($"送信: [{KeyName(ptt0)}] 無線 1、[{KeyName(ptt1)}] 無線 2 (押している間)。暗号はないので、敵でも同じ周波数なら聞こえます。", small);
            if (GUILayout.Button($"閉じる [{KeyName(panelKey)}]", btn, GUILayout.Height(32))) { SetPanel(false); PlayerPrefs.Save(); }
            GUILayout.EndArea();
        }
    }
}
