using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// OpenTrack の「UDP over network」出力を受け取る(既定 127.0.0.1:4242)。
    /// 1 回 48 バイト = double 6 個: x, y, z(cm)、yaw, pitch, roll(度)。操縦席の視点に足す。
    /// </summary>
    public static class FcOpenTrack
    {
        public static bool Enabled
        {
            get => PlayerPrefs.GetInt("ISA.OpenTrack.On", 0) == 1;
            set { PlayerPrefs.SetInt("ISA.OpenTrack.On", value ? 1 : 0); PlayerPrefs.Save(); Restart(); }
        }
        public static int Port
        {
            get => PlayerPrefs.GetInt("ISA.OpenTrack.Port", 4242);
            set { PlayerPrefs.SetInt("ISA.OpenTrack.Port", value); PlayerPrefs.Save(); Restart(); }
        }
        public static bool InvertYaw { get => PlayerPrefs.GetInt("ISA.OpenTrack.InvYaw", 0) == 1; set => PlayerPrefs.SetInt("ISA.OpenTrack.InvYaw", value ? 1 : 0); }
        public static bool InvertPitch { get => PlayerPrefs.GetInt("ISA.OpenTrack.InvPitch", 1) == 1; set => PlayerPrefs.SetInt("ISA.OpenTrack.InvPitch", value ? 1 : 0); }
        public static bool InvertRoll { get => PlayerPrefs.GetInt("ISA.OpenTrack.InvRoll", 0) == 1; set => PlayerPrefs.SetInt("ISA.OpenTrack.InvRoll", value ? 1 : 0); }
        public static bool UsePosition { get => PlayerPrefs.GetInt("ISA.OpenTrack.Pos", 1) == 1; set => PlayerPrefs.SetInt("ISA.OpenTrack.Pos", value ? 1 : 0); }

        static Thread thread;
        static UdpClient udp;
        static readonly object gate = new object();
        static double[] last = new double[6];
        static double received = -1;
        static volatile bool running;

        /// <summary>最近 0.5 秒以内に届いている</summary>
        public static bool Active => Enabled && received >= 0 && Now - received < 0.5;
        public static string Status => !Enabled ? "切" : received < 0 ? $"待機中(UDP {Port})" : Active ? "受信中" : "途切れています";

        static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            Application.quitting += Stop;
            Restart();
        }

        static void Restart()
        {
            Stop();
            if (!Enabled) return;
            try
            {
                udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port));
                running = true;
                thread = new Thread(Run) { IsBackground = true, Name = "OpenTrack" };
                thread.Start();
            }
            catch (System.Exception e) { Debug.LogWarning("[OpenTrack] " + e.Message); }
        }

        static void Stop()
        {
            running = false;
            try { udp?.Close(); } catch { }
            udp = null;
            thread = null;
            received = -1;
        }

        static void Run()
        {
            var from = new IPEndPoint(IPAddress.Any, 0);
            while (running)
            {
                try
                {
                    byte[] b = udp.Receive(ref from);
                    if (b.Length < 48) continue;
                    var v = new double[6];
                    for (int i = 0; i < 6; i++) v[i] = System.BitConverter.ToDouble(b, i * 8);
                    lock (gate) { last = v; received = Now; }
                }
                catch { if (!running) return; }
            }
        }

        /// <summary>頭の向き(度: ヨー 右が +、ピッチ 上が +、ロール)と位置(m: 右・上・前)</summary>
        public static bool Read(out Vector3 angles, out Vector3 position)
        {
            angles = position = Vector3.zero;
            if (!Active) return false;
            double[] v;
            lock (gate) v = last;
            float yaw = (float)v[3] * (InvertYaw ? -1f : 1f);
            float pitch = (float)v[4] * (InvertPitch ? -1f : 1f);
            float roll = (float)v[5] * (InvertRoll ? -1f : 1f);
            angles = new Vector3(pitch, yaw, roll);
            if (UsePosition) position = new Vector3((float)v[0], (float)v[1], -(float)v[2]) * 0.01f;
            position = Vector3.ClampMagnitude(position, 0.35f);
            return true;
        }
    }
}
