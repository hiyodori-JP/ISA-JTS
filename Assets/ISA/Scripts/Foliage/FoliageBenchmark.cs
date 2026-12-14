#if UNITY_EDITOR   // 調査用。エディタだけで使う(ビルドには入れない)
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;

namespace Foliage
{
    /// <summary>
    /// Foliage の重さを測る(調査用)。設定を自動で切り替えながら測り、どこが重いかを切り分ける。
    /// FoliageSystem と同じオブジェクトに付けて、再生する。測っている間は、マウスもキーも触らない(同じ景色で比べるため)。
    /// 結果は Console と、プロジェクトの Logs/FoliageBench.txt に書く。
    ///   Diagnose: Terrain / 今の設定 / 動きの情報なし / ディザなし / Foliage の影なし / 遠くを間引く、を順に測る
    ///   Compare : Terrain と今の設定を、交互に Cycles 回測る
    /// 設定の切り替えは、FoliageSystem の値を一時的に変えて行う。測り終わったら元に戻す。
    /// </summary>
    public class FoliageBenchmark : MonoBehaviour
    {
        public enum Mode { Diagnose, Compare }

        [Tooltip("Diagnose: 設定を一つずつ切り替えて、重い所を探す。Compare: Terrain と今の設定を比べる")]
        public Mode mode = Mode.Diagnose;
        [Tooltip("再生してから測り始めるまでの時間(秒)。この間に、草原の方を向いて止まる")]
        public float startDelay = 5f;
        [Tooltip("切り替えてから、測り始めるまでの時間(秒)。読み込みの一瞬の重さを除く")]
        public float warmupSeconds = 2f;
        [Tooltip("一回に測る時間(秒)")]
        public float measureSeconds = 5f;
        [Tooltip("Compare のとき、Terrain → FoliageSystem を何回くり返すか")]
        [Range(1, 5)] public int cycles = 2;

        // HDRP の処理の名前(HDProfileId)
        private static readonly string[] HdrpMarkers =
        {
            "RenderShadowMaps", "DeferredDepthPrepass", "ForwardDepthPrepass", "GBuffer",
            "ObjectsMotionVector", "CameraMotionVectors", "ForwardOpaque",
        };

        // CPU の内訳で測る処理: PlayerLoop の各段(メインの処理)と、下の名前
        private static readonly string[] PlayerLoopPrefixes =
        {
            "Initialization.", "EarlyUpdate.", "FixedUpdate.", "PreUpdate.", "Update.", "PreLateUpdate.", "PostLateUpdate.",
            // ゲームの処理の外(エディタ・待ち)
            "Editor", "GUI", "Inspector", "Gfx.", "WaitFor", "Semaphore", "Application.", "SceneView", "GameView", "Repaint", "OnGUI",
        };
        private static readonly string[] MainThreadMarkers =
        {
            "PlayerLoop", "EditorLoop", "Physics.Simulate", "GC.Collect", "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForRenderThread",
            "Gfx.WaitForGfxCommandsFromMainThread", "WaitForJobGroupID", "CullScriptable", "Culling", "CullResults.CreateSharedRendererScene",
            "RenderPipelineManager.DoRenderLoop_Internal()", "Inl_HDRenderPipelineAllRenderRequest", "Director.ProcessFrame",
            "Foliage.Tick", "Foliage.Culling", "Debug.Log", "DebugLogHandler",
        };
        // ほかのスレッドも合わせて測るもの(Foliage のジョブ。名前の一部が合えば測る)
        private static readonly string[] AllThreadMarkers = { "CullChunksJob", "EmitDrawCommandsJob", "BuildChunkJob", "DetailRootsJob" };

        private sealed class Stats
        {
            public int frames;
            public float viewMoved;
            public double fov;
            public Dictionary<string, double> cpuMs;   // CPU の内訳(測ったときだけ)
            public int cpuRecorders;                   // CPU の内訳で、記録できた処理の数
            public double frameMs, mainMs, renderMs, gpuMs;
            public double batches, setPass, tris, shadowCasters, foliageVisible, foliageDraws;
            public readonly Dictionary<string, double> markerGpuMs = new Dictionary<string, double>();
        }

        private sealed class Scenario
        {
            public string label;
            public bool foliage;
            public bool cpuBreakdown;                            // CPU の内訳も測る
            public System.Action<FoliageSystem> setup;           // null なら、今の設定のまま
        }

        private ProfilerRecorder mainThread, renderThread, gpuFrame, batches, setPass, tris, shadowCasters;
        // 測っている間に変える FoliageSystem の値(測る前の値。場面ごとに、ここへ戻してから変える)
        private struct SavedSettings
        {
            public float motionVectorDistance, rangeDensityFadeBand, detailShadowDistance, treeShadowDistance, rangeDensity;
            public bool crossFade;
            public int maxShadowCascades;
        }
        private FoliageSystem target;
        private SavedSettings saved;
        private bool hasSaved;

        void Start() => StartCoroutine(Run());

        void OnDestroy()
        {
            mainThread.Dispose(); renderThread.Dispose(); gpuFrame.Dispose();
            batches.Dispose(); setPass.Dispose(); tris.Dispose(); shadowCasters.Dispose();
            RestoreSettings();
        }

        private List<Scenario> BuildScenarios()
        {
            var list = new List<Scenario>();
            if (mode == Mode.Compare)
            {
                for (int c = 0; c < cycles; c++)
                {
                    list.Add(new Scenario { label = $"Terrain #{c + 1}", foliage = false });
                    list.Add(new Scenario { label = $"Foliage #{c + 1}", foliage = true });
                }
                return list;
            }
            list.Add(new Scenario { label = "Terrain", foliage = false, cpuBreakdown = true });
            list.Add(new Scenario { label = "Foliage(今の設定)", foliage = true, cpuBreakdown = true });
            list.Add(new Scenario { label = "動きの情報なし", foliage = true, setup = s => s.motionVectorDistance = 0f });
            list.Add(new Scenario { label = "ディザなし", foliage = true, setup = s => { s.crossFade = false; s.rangeDensityFadeBand = 0f; } });
            list.Add(new Scenario { label = "Foliage の影なし", foliage = true, setup = s => { s.detailShadowDistance = 0.01f; s.treeShadowDistance = 0.01f; } });
            list.Add(new Scenario { label = "影は全段", foliage = true, setup = s => s.maxShadowCascades = 0 });
            list.Add(new Scenario { label = "間引きなし", foliage = true, setup = s => s.rangeDensity = 1f });
            return list;
        }

        private IEnumerator Run()
        {
            FoliageSystem system = GetComponent<FoliageSystem>();
            if (system == null) system = FindAnyObjectByType<FoliageSystem>(FindObjectsInactive.Include);
            if (system == null) { Debug.LogError("[FoliageBench] FoliageSystem が見つからない"); yield break; }

            mainThread = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            renderThread = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "CPU Render Thread Frame Time");
            gpuFrame = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "GPU Frame Time");
            batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            setPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
            tris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            shadowCasters = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Shadow Casters Count");
            SaveSettings(system);

            Debug.Log($"[FoliageBench] {startDelay} 秒後に測り始める。草原を向いて、マウスとキーを触らないで、Unity のウィンドウを前に出したまま待つ");
            yield return new WaitForSeconds(startDelay);

            List<Scenario> scenarios = BuildScenarios();
            var results = new List<(Scenario sc, Stats stats)>();
            foreach (Scenario sc in scenarios)
            {
                RestoreSettings();
                sc.setup?.Invoke(system);
                system.enabled = sc.foliage;
                Stats st = null;
                yield return Measure(system, sc.cpuBreakdown, s => st = s);
                results.Add((sc, st));
            }
            RestoreSettings();
            system.enabled = true;

            string report = BuildReport(results, system);
            Debug.Log(report);
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "FoliageBench.txt"), report, Encoding.UTF8);
                Debug.Log("[FoliageBench] Logs/FoliageBench.txt に書いた");
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[FoliageBench] ファイルに書けなかった: {ex.Message}");
            }
        }

        private void SaveSettings(FoliageSystem s)
        {
            target = s;
            saved = new SavedSettings
            {
                motionVectorDistance = s.motionVectorDistance,
                rangeDensityFadeBand = s.rangeDensityFadeBand,
                detailShadowDistance = s.detailShadowDistance,
                treeShadowDistance = s.treeShadowDistance,
                rangeDensity = s.rangeDensity,
                crossFade = s.crossFade,
                maxShadowCascades = s.maxShadowCascades,
            };
            hasSaved = true;
        }

        /// <summary>測る前の値に戻す(これらは「すぐ効く」設定なので、読み直しは起きない)</summary>
        private void RestoreSettings()
        {
            if (!hasSaved || target == null) return;
            target.motionVectorDistance = saved.motionVectorDistance;
            target.rangeDensityFadeBand = saved.rangeDensityFadeBand;
            target.detailShadowDistance = saved.detailShadowDistance;
            target.treeShadowDistance = saved.treeShadowDistance;
            target.rangeDensity = saved.rangeDensity;
            target.crossFade = saved.crossFade;
            target.maxShadowCascades = saved.maxShadowCascades;
        }

        /// <summary>CPU の内訳を測る記録係を作る(名前で探す。見つからないものは測らない)</summary>
        private static Dictionary<string, ProfilerRecorder> StartCpuRecorders()
        {
            var result = new Dictionary<string, ProfilerRecorder>();
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (ProfilerRecorderHandle h in handles)
            {
                ProfilerRecorderDescription d = ProfilerRecorderHandle.GetDescription(h);
                string name = d.Name;
                if (string.IsNullOrEmpty(name) || result.ContainsKey(name)) continue;
                bool allThreads = false, wanted = false;
                foreach (string m in AllThreadMarkers) if (name.Contains(m)) { wanted = allThreads = true; break; }
                if (!wanted) foreach (string m in MainThreadMarkers) if (name == m) { wanted = true; break; }
                if (!wanted) foreach (string pfx in PlayerLoopPrefixes) if (name.StartsWith(pfx)) { wanted = true; break; }
                if (!wanted) continue;
                ProfilerRecorderOptions opts = ProfilerRecorderOptions.Default | ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.StartImmediately;
                if (!allThreads) opts |= ProfilerRecorderOptions.CollectOnlyOnCurrentThread;   // この処理はメインのスレッドで動く
                var rec = new ProfilerRecorder(h, 1, opts);
                if (!rec.IsRunning) rec.Start();   // 念のため(作っただけでは動き出さない設定のときがある)
                result[name] = rec;
            }
            return result;
        }

        private IEnumerator Measure(FoliageSystem system, bool cpuBreakdown, System.Action<Stats> done)
        {
            yield return new WaitForSeconds(warmupSeconds);
            Dictionary<string, ProfilerRecorder> cpu = cpuBreakdown ? StartCpuRecorders() : null;

            var recorders = new Dictionary<string, Recorder>();
            foreach (string name in HdrpMarkers)
            {
                Recorder r = Recorder.Get(name);
                if (r != null && r.isValid) { r.enabled = true; recorders[name] = r; }
            }

            var s = new Stats();
            if (cpu != null) { s.cpuMs = new Dictionary<string, double>(); foreach (ProfilerRecorder r in cpu.Values) if (r.Valid) s.cpuRecorders++; }
            Camera cam = system.streamingCamera != null ? system.streamingCamera : Camera.main;   // MainCamera のタグが無いシーンもある
            Vector3 startForward = cam != null ? cam.transform.forward : Vector3.forward;
            Vector3 startPos = cam != null ? cam.transform.position : Vector3.zero;
            float end = Time.unscaledTime + measureSeconds;
            yield return null;   // 有効にした計測の値が出るのは、次のフレームから
            while (Time.unscaledTime < end)
            {
                yield return null;
                s.frames++;
                if (cam != null)
                {
                    s.viewMoved = Mathf.Max(s.viewMoved, Vector3.Angle(startForward, cam.transform.forward));
                    s.viewMoved = Mathf.Max(s.viewMoved, Vector3.Distance(startPos, cam.transform.position) * 10f);
                }
                if (cam != null) s.fov += cam.fieldOfView;
                if (cpu != null)
                    foreach (KeyValuePair<string, ProfilerRecorder> kv in cpu)
                    {
                        s.cpuMs.TryGetValue(kv.Key, out double v);
                        s.cpuMs[kv.Key] = v + kv.Value.LastValue * 1e-6;
                    }
                s.frameMs += Time.unscaledDeltaTime * 1000.0;
                s.mainMs += mainThread.LastValue * 1e-6;
                s.renderMs += renderThread.LastValue * 1e-6;
                s.gpuMs += gpuFrame.LastValue * 1e-6;
                s.batches += batches.LastValue;
                s.setPass += setPass.LastValue;
                s.tris += tris.LastValue;
                s.shadowCasters += shadowCasters.LastValue;
                if (system.enabled) { s.foliageVisible += system.dbgVisible; s.foliageDraws += system.dbgDrawCommands; }
                foreach (KeyValuePair<string, Recorder> kv in recorders)
                {
                    s.markerGpuMs.TryGetValue(kv.Key, out double g);
                    s.markerGpuMs[kv.Key] = g + kv.Value.gpuElapsedNanoseconds * 1e-6;
                }
            }
            foreach (Recorder r in recorders.Values) r.enabled = false;
            if (cpu != null) foreach (ProfilerRecorder r in cpu.Values) r.Dispose();
            done(s);
        }

        private string BuildReport(List<(Scenario sc, Stats stats)> results, FoliageSystem system)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"[FoliageBench] {mode}  平均(1フレームあたり)");
            sb.AppendLine($"Foliage: patches={system.dbgLoadedPatches} chunks={system.dbgChunks} instances={system.dbgInstances} prototypes={system.dbgPrototypes}");
            sb.AppendLine($"FoliageSystem: detailDistance={system.detailDistance} detailShadowDistance={system.detailShadowDistance} detailDensity={system.detailDensity} align={system.detailAlignToGround}");
            sb.AppendLine($"Quality: lodBias={QualitySettings.lodBias} vSync={QualitySettings.vSyncCount} targetFrameRate={Application.targetFrameRate}");
#if UNITY_EDITOR
            sb.AppendLine($"Editor: Burst={Unity.Burst.BurstCompiler.IsEnabled} BurstSafetyChecks={Unity.Burst.BurstCompiler.Options.EnableBurstSafetyChecks} " +
                          $"LeakDetection={Unity.Collections.NativeLeakDetection.Mode} JobsDebugger={Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobDebuggerEnabled}");
#endif
            sb.AppendLine("viewMoved: 測っている間にカメラが動いた量(度。0.1m 動くと 1)。1 を超えたら、その行は比べられない");
            sb.AppendLine("label              | FPS   | frame | main  | render| gpu   | batches | setpass | tris(k) | shadowCast | fVisible | fDraws | viewMoved | fov");
            foreach ((Scenario sc, Stats s) in results)
            {
                if (s == null || s.frames == 0) { sb.AppendLine($"{sc.label,-18} | (no data)"); continue; }
                double n = s.frames;
                sb.AppendLine(string.Format(
                    "{0,-18} | {1,5:F1} | {2,5:F2} | {3,5:F2} | {4,5:F2} | {5,5:F2} | {6,7:F0} | {7,7:F0} | {8,7:F0} | {9,10:F0} | {10,8:F0} | {11,6:F0} | {12,9:F1} | {13,4:F0}",
                    sc.label, 1000.0 / (s.frameMs / n), s.frameMs / n, s.mainMs / n, s.renderMs / n, s.gpuMs / n,
                    s.batches / n, s.setPass / n, s.tris / n / 1000.0, s.shadowCasters / n, s.foliageVisible / n, s.foliageDraws / n, s.viewMoved, s.fov / n));
            }
            sb.AppendLine();
            sb.AppendLine("HDRP の処理ごとの GPU 時間(ms)");
            sb.Append($"{"",-22}");
            foreach ((Scenario sc, Stats _) in results) sb.Append($" | {sc.label}");
            sb.AppendLine();
            foreach (string m in HdrpMarkers)
            {
                sb.Append($"{m,-22}");
                foreach ((Scenario sc, Stats s) in results)
                {
                    if (s == null || s.frames == 0 || !s.markerGpuMs.ContainsKey(m)) { sb.Append(" | -"); continue; }
                    sb.Append($" | {s.markerGpuMs[m] / s.frames:F2}");
                }
                sb.AppendLine();
            }
            AppendCpuBreakdown(sb, results);
            return sb.ToString();
        }

        /// <summary>CPU の内訳を、重い順に並べる(CPU の内訳を測った場面だけ)</summary>
        private static void AppendCpuBreakdown(StringBuilder sb, List<(Scenario sc, Stats stats)> results)
        {
            var measured = results.FindAll(r => r.stats != null && r.stats.cpuMs != null && r.stats.frames > 0);
            if (measured.Count == 0) return;
            sb.AppendLine();
            sb.AppendLine("CPU の内訳(ms、1フレームあたり。入れ子になっているので、足しても合計にはならない。0.05ms 未満は省略)");
            sb.Append("記録できた処理の数:");
            foreach ((Scenario sc, Stats st) in measured) sb.Append($" {sc.label}={st.cpuRecorders}");
            sb.AppendLine();
            sb.Append($"{"処理",-60}");
            foreach ((Scenario sc, Stats _) in measured) sb.Append($" | {sc.label,10}");
            sb.AppendLine();

            var names = new List<string>();
            foreach ((Scenario _, Stats st) in measured) foreach (string n in st.cpuMs.Keys) if (!names.Contains(n)) names.Add(n);
            double Avg(Stats st, string n) => st.cpuMs.TryGetValue(n, out double v) ? v / st.frames : 0.0;
            double Max(string n)
            {
                double m = 0;
                foreach ((Scenario _, Stats st) in measured) m = System.Math.Max(m, Avg(st, n));
                return m;
            }
            names.Sort((a, b) => Max(b).CompareTo(Max(a)));
            int shown = 0;
            foreach (string n in names)
            {
                if (Max(n) < 0.05) continue;
                sb.Append($"{(n.Length > 60 ? n.Substring(0, 60) : n),-60}");
                foreach ((Scenario _, Stats st) in measured) sb.Append($" | {Avg(st, n),10:F2}");
                sb.AppendLine();
                if (++shown >= 40) break;
            }
        }
    }
}

#endif
