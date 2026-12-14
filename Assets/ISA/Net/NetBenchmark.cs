using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ISA.Air;
using UnityEngine;

namespace ISA.Net
{
    /// <summary>
    /// 起動オプション -benchmark 秒数: ホストして RJEC に出て、歩兵(エプロン)と操縦席でフレームレートを測り、書き出して終わる。
    /// 例: "ISA JTS.exe" -host -team blue -airfield RJEC -benchmark 20 -benchmarkOut C:\temp\bench.txt
    /// </summary>
    public class NetBenchmark : MonoBehaviour
    {
        float seconds = 20f;
        string output;
        AircraftController plane;
        GameObject body;
        readonly StringBuilder report = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            string[] a = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(a, "-benchmark");
            if (i < 0) return;
            var b = new GameObject("Benchmark").AddComponent<NetBenchmark>();
            DontDestroyOnLoad(b.gameObject);
            if (i + 1 < a.Length && float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s)) b.seconds = s;
            int o = System.Array.IndexOf(a, "-benchmarkOut");
            b.output = o >= 0 && o + 1 < a.Length ? a[o + 1] : Path.Combine(Application.persistentDataPath, "benchmark.txt");
        }

        void Awake()
        {
            NetGame.Spawned += (p, b) => { plane = p; body = b; };
            NetGame.Refused += why => Debug.Log("[BENCH] refused: " + why);
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            report.AppendLine($"ISA JTS {Application.version}");
            report.AppendLine($"GPU {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB), CPU {SystemInfo.processorType} x{SystemInfo.processorCount}, RAM {SystemInfo.systemMemorySize} MB");
            report.AppendLine($"画面 {Screen.width}x{Screen.height} {(Screen.fullScreen ? "全画面" : "ウィンドウ")}, 垂直同期 {QualitySettings.vSyncCount}, 品質 {QualitySettings.names[QualitySettings.GetQualityLevel()]}");
            float wait = Time.realtimeSinceStartup;
            while (body == null || plane == null)
            {
                if (Time.realtimeSinceStartup - wait > 180f) { Finish("スポーンしませんでした"); yield break; }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(8f);   // 地形とシェーダーの読み込みを待つ
            yield return Measure("歩兵(エプロン)");
            FcBoarding.Enter(plane, body);
            yield return new WaitForSecondsRealtime(4f);
            yield return Measure("操縦席(地上)");
            Finish("終わり");
        }

        IEnumerator Measure(string name)
        {
            var times = new List<float>();
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < seconds)
            {
                yield return null;
                times.Add(Time.unscaledDeltaTime);
            }
            float total = 0f;
            foreach (float t in times) total += t;
            times.Sort();
            float p99 = times[Mathf.Clamp((int)(times.Count * 0.99f), 0, times.Count - 1)];
            float worst = times[times.Count - 1];
            string line = $"{name}: 平均 {times.Count / total:0.0} FPS ({total / times.Count * 1000f:0.0} ms), 1% low {1f / p99:0.0} FPS, 最悪 {worst * 1000f:0} ms, {times.Count} フレーム";
            report.AppendLine(line);
            Debug.Log("[BENCH] " + line);
        }

        void Finish(string why)
        {
            report.AppendLine(why);
            try { File.WriteAllText(output, report.ToString(), Encoding.UTF8); } catch (System.Exception e) { Debug.LogError(e); }
            Debug.Log("[BENCH] " + report);
            Application.Quit();
        }
    }
}
