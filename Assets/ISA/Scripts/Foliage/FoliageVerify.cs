#if UNITY_EDITOR   // 調査用。エディタだけで使う(ビルドには入れない)
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;

namespace Foliage
{
    /// <summary>
    /// 版 5 の改良(地形の陰・描く距離の端・地面の描き方)を、同じ景色で比べて測る(調査用)。
    /// エディタのメニュー Tools / Foliage / 版 5 の検証 で、TestMap を開いて再生し、自動で測る(Temp/FoliageVerify.flag がある再生だけ動く)。
    /// 地形の上の何か所かに専用のカメラを置き、場所ごとに、設定を切り替えて測る。結果は Logs/FoliageVerify.txt、画像は Logs/FoliageVerify_*.png。
    /// </summary>
    public class FoliageVerify : MonoBehaviour
    {
        public const string FlagPath = "Temp/FoliageVerify.flag";

        public int viewpoints = 6;
        public float warmupSeconds = 4f;
        public float measureSeconds = 2.5f;
        public int screenshotViewpoints = 3;
        public bool exitWhenDone = true;

        private sealed class Scenario
        {
            public string label;
            public bool occlusion, manageTerrain;
            public float fadeBand, pixelError;
            public bool matchFade;     // 草のマテリアルが消える距離より遠くは描かない
        }

        private sealed class Sum
        {
            public int frames;
            public double frameMs, mainMs, renderMs, gpuMs, tris, batches, visible, occludedChunks, occludedInstances;
            public double gpuDepth, gpuGBuffer, gpuShadow, cpuCulling, cpuCullJob, pixelError;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!File.Exists(FlagPath)) return;
            File.Delete(FlagPath);
            new GameObject("FoliageVerify").AddComponent<FoliageVerify>();
        }

        void Start() => StartCoroutine(Run());

        private IEnumerator Run()
        {
            var log = new StringBuilder();
            FoliageSystem fs = FindAnyObjectByType<FoliageSystem>();
            Terrain terrain = Terrain.activeTerrain;
            if (fs == null || terrain == null)
            {
                Finish("[FoliageVerify] FoliageSystem か Terrain が無い");
                yield break;
            }

            // 専用のカメラ(ほかのカメラは止める。プレイヤーの動きに左右されないように)
            Camera original = fs.streamingCamera != null ? fs.streamingCamera : Camera.main;
            foreach (Camera c in FindObjectsByType<Camera>(FindObjectsSortMode.None)) c.enabled = false;
            var camGo = new GameObject("FoliageVerifyCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = original != null ? original.fieldOfView : 60f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = original != null ? Mathf.Max(original.farClipPlane, 2000f) : 2000f;
            camGo.tag = "MainCamera";
            fs.streamingCamera = cam;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            bool savedOcclusion = fs.terrainOcclusion, savedManage = fs.manageTerrainRendering, savedMatch = fs.matchMaterialFadeDistance;
            float savedFade = fs.distanceFadeBand, savedPixel = fs.terrainPixelError;
            var scenarios = new[]
            {
                new Scenario { label = "旧(陰なし・端なし・地面は元のまま・草は 100m まで)", occlusion = false, manageTerrain = false, fadeBand = 0f, pixelError = savedPixel, matchFade = false },
                new Scenario { label = "前回(陰・端・地面 6。草は 100m まで)", occlusion = true, manageTerrain = true, fadeBand = savedFade, pixelError = savedPixel, matchFade = false },
                new Scenario { label = "新(全部。草はマテリアルが消える 80m まで)", occlusion = true, manageTerrain = true, fadeBand = savedFade, pixelError = savedPixel, matchFade = true },
            };
            var sums = new Sum[scenarios.Length];
            for (int i = 0; i < sums.Length; i++) sums[i] = new Sum();

            var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
            var render = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "CPU Render Thread Frame Time");
            var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "GPU Frame Time");
            var tris = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
            var batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
            ProfilerRecorder culling = default, cullJob = default;
            {
                var handles = new List<ProfilerRecorderHandle>();
                ProfilerRecorderHandle.GetAvailable(handles);
                foreach (ProfilerRecorderHandle h in handles)
                {
                    string name = ProfilerRecorderHandle.GetDescription(h).Name;
                    var opts = ProfilerRecorderOptions.Default | ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.StartImmediately;
                    if (!culling.Valid && name == "Foliage.Culling") culling = new ProfilerRecorder(h, 1, opts);
                    if (!cullJob.Valid && name.Contains("CullChunksJob")) cullJob = new ProfilerRecorder(h, 1, opts);
                }
            }
            UnityEngine.Profiling.Recorder recDepth = UnityEngine.Profiling.Recorder.Get("DeferredDepthPrepass");
            UnityEngine.Profiling.Recorder recGBuffer = UnityEngine.Profiling.Recorder.Get("GBuffer");
            UnityEngine.Profiling.Recorder recShadow = UnityEngine.Profiling.Recorder.Get("RenderShadowMaps");
            recDepth.enabled = recGBuffer.enabled = recShadow.enabled = true;

            string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs");
            Directory.CreateDirectory(dir);
            var rng = new System.Random(12345);
            TerrainData td = terrain.terrainData;
            Vector3 origin = terrain.GetPosition();
            log.AppendLine($"[FoliageVerify] Terrain {td.size} 元の Pixel Error {terrain.heightmapPixelError} 地形の陰の地図のマス {fs.occlusionCellSize}m");

            List<(Vector3 pos, Quaternion rot, string kind)> views = PickViews(terrain, rng);
            for (int v = 0; v < views.Count; v++)
            {
                cam.transform.SetPositionAndRotation(views[v].pos, views[v].rot);
                log.AppendLine($"場所 {v}({views[v].kind}): {views[v].pos} 向き {views[v].rot.eulerAngles.y:F0}°");

                for (int s = 0; s < scenarios.Length; s++)
                {
                    Scenario sc = scenarios[s];
                    fs.terrainOcclusion = sc.occlusion;
                    fs.manageTerrainRendering = sc.manageTerrain;
                    fs.distanceFadeBand = sc.fadeBand;
                    fs.terrainPixelError = sc.pixelError;
                    if (fs.matchMaterialFadeDistance != sc.matchFade)
                    {
                        fs.matchMaterialFadeDistance = sc.matchFade;
                        fs.RequestReload(0f);   // 読み込む距離が変わるので、全部を読み直す
                    }
                    yield return new WaitForSecondsRealtime(warmupSeconds);

                    var one = new Sum();
                    float end = Time.realtimeSinceStartup + measureSeconds;
                    yield return null;
                    while (Time.realtimeSinceStartup < end)
                    {
                        yield return null;
                        one.frames++;
                        one.frameMs += Time.unscaledDeltaTime * 1000.0;
                        one.mainMs += main.LastValue * 1e-6;
                        one.renderMs += render.LastValue * 1e-6;
                        one.gpuMs += gpu.LastValue * 1e-6;
                        one.tris += tris.LastValue;
                        one.batches += batches.LastValue;
                        one.visible += fs.dbgVisible;
                        one.occludedChunks += fs.dbgOccludedChunks;
                        one.occludedInstances += fs.dbgOccludedInstances;
                        one.gpuDepth += recDepth.gpuElapsedNanoseconds * 1e-6;
                        one.gpuGBuffer += recGBuffer.gpuElapsedNanoseconds * 1e-6;
                        one.gpuShadow += recShadow.gpuElapsedNanoseconds * 1e-6;
                        one.cpuCulling += culling.Valid ? culling.LastValue * 1e-6 : 0;
                        one.cpuCullJob += cullJob.Valid ? cullJob.LastValue * 1e-6 : 0;
                        one.pixelError += terrain.heightmapPixelError;
                    }
                    Add(sums[s], one);
                    log.AppendLine("  " + Line(sc.label, one));

                    if (s == 0 || s == scenarios.Length - 1)
                    {
                        string file = Path.Combine(dir, $"FoliageVerify_{v}_{(s == 0 ? "old" : "new")}.png");
                        ScreenCapture.CaptureScreenshot(file);
                        yield return null;
                        yield return null;
                    }
                }
            }

            log.AppendLine();
            log.AppendLine("全部の場所の平均:");
            log.AppendLine("label | FPS | frame ms | main ms | render ms | gpu ms | tris(k) | batches | 描いた本数 | 陰で消した区画 | 陰で消した木 | GPU 深度 ms | GPU GBuffer ms | GPU 影 ms | CPU 選別 ms | 選別ジョブ ms | 地面の Pixel Error");
            for (int s = 0; s < scenarios.Length; s++) log.AppendLine(Line(scenarios[s].label, sums[s]));

            fs.terrainOcclusion = savedOcclusion;
            fs.manageTerrainRendering = savedManage;
            fs.distanceFadeBand = savedFade;
            fs.terrainPixelError = savedPixel;
            if (fs.matchMaterialFadeDistance != savedMatch) { fs.matchMaterialFadeDistance = savedMatch; fs.RequestReload(0f); }
            main.Dispose(); render.Dispose(); gpu.Dispose(); tris.Dispose(); batches.Dispose(); culling.Dispose(); cullJob.Dispose();
            recDepth.enabled = recGBuffer.enabled = recShadow.enabled = false;
            Finish(log.ToString());
        }

        /// <summary>
        /// 測る場所: 谷から丘を向く場所(地形の陰が出やすい)3 か所、高い所から地形を見下ろす場所(地面の形がよく見える)2 か所、ランダム 3 か所
        /// </summary>
        private static List<(Vector3, Quaternion, string)> PickViews(Terrain terrain, System.Random rng)
        {
            TerrainData td = terrain.terrainData;
            Vector3 origin = terrain.GetPosition();
            Vector3 Ground(float nx, float nz)
            {
                Vector3 p = origin + new Vector3(nx * td.size.x, 0f, nz * td.size.z);
                p.y = terrain.SampleHeight(p) + origin.y;
                return p;
            }
            var list = new List<(Vector3, Quaternion, string)>();
            // 谷: たくさん選んだ場所のうち、周り(50〜300m)を見上げる角度が一番大きい所。その方を向く
            var valleys = new List<(float rise, Vector3 pos, Vector3 look)>();
            for (int i = 0; i < 80; i++)
            {
                Vector3 p = Ground(0.15f + 0.7f * (float)rng.NextDouble(), 0.15f + 0.7f * (float)rng.NextDouble());
                float best = -1f;
                Vector3 look = p;
                for (int a = 0; a < 16; a++)
                {
                    for (float r = 50f; r <= 300f; r += 50f)
                    {
                        Vector3 q = p + Quaternion.Euler(0f, a * 22.5f, 0f) * Vector3.forward * r;
                        q.y = terrain.SampleHeight(q) + origin.y;
                        float rise = (q.y - p.y) / r;
                        if (rise > best) { best = rise; look = q; }
                    }
                }
                valleys.Add((best, p, look));
            }
            valleys.Sort((x, y) => y.rise.CompareTo(x.rise));
            for (int i = 0; i < 3 && i < valleys.Count; i++)
            {
                Vector3 eye = valleys[i].pos + Vector3.up * 1.7f;
                Vector3 dir = valleys[i].look - eye;
                dir.y = 0f;
                list.Add((eye, Quaternion.LookRotation(dir.normalized) * Quaternion.Euler(-3f, 0f, 0f), "谷から丘"));
            }
            // 高い所: 地面から 40m 上から、地形の真ん中の方を見下ろす
            for (int i = 0; i < 2; i++)
            {
                Vector3 eye = Ground(0.25f + 0.5f * (float)rng.NextDouble(), 0.25f + 0.5f * (float)rng.NextDouble()) + Vector3.up * 40f;
                Vector3 dir = Ground(0.5f, 0.5f) - eye;
                dir.y = 0f;
                if (dir.sqrMagnitude < 1f) dir = Vector3.forward;
                list.Add((eye, Quaternion.LookRotation(dir.normalized) * Quaternion.Euler(12f, 0f, 0f), "高い所"));
            }
            for (int i = 0; i < 3; i++)
            {
                Vector3 eye = Ground(0.2f + 0.6f * (float)rng.NextDouble(), 0.2f + 0.6f * (float)rng.NextDouble()) + Vector3.up * 1.7f;
                list.Add((eye, Quaternion.Euler(3f, (float)rng.NextDouble() * 360f, 0f), "ランダム"));
            }
            return list;
        }

        private static void Add(Sum to, Sum one)
        {
            if (one.frames == 0) return;
            // 場所ごとの平均を、同じ重みで足す
            to.frames++;
            to.frameMs += one.frameMs / one.frames;
            to.mainMs += one.mainMs / one.frames;
            to.renderMs += one.renderMs / one.frames;
            to.gpuMs += one.gpuMs / one.frames;
            to.tris += one.tris / one.frames;
            to.batches += one.batches / one.frames;
            to.visible += one.visible / one.frames;
            to.occludedChunks += one.occludedChunks / one.frames;
            to.occludedInstances += one.occludedInstances / one.frames;
            to.gpuDepth += one.gpuDepth / one.frames;
            to.gpuGBuffer += one.gpuGBuffer / one.frames;
            to.gpuShadow += one.gpuShadow / one.frames;
            to.cpuCulling += one.cpuCulling / one.frames;
            to.cpuCullJob += one.cpuCullJob / one.frames;
            to.pixelError += one.pixelError / one.frames;
        }

        private static string Line(string label, Sum s)
        {
            if (s.frames == 0) return $"{label} | (no data)";
            double n = s.frames;
            return string.Format("{0} | {1:F1} | {2:F2} | {3:F2} | {4:F2} | {5:F2} | {6:F0} | {7:F0} | {8:F0} | {9:F0} | {10:F0} | {11:F2} | {12:F2} | {13:F2} | {14:F3} | {15:F3} | {16:F0}",
                label, 1000.0 / (s.frameMs / n), s.frameMs / n, s.mainMs / n, s.renderMs / n, s.gpuMs / n,
                s.tris / n / 1000.0, s.batches / n, s.visible / n, s.occludedChunks / n, s.occludedInstances / n,
                s.gpuDepth / n, s.gpuGBuffer / n, s.gpuShadow / n, s.cpuCulling / n, s.cpuCullJob / n, s.pixelError / n);
        }

        private void Finish(string report)
        {
            Debug.Log(report);
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Logs");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "FoliageVerify.txt"), report, Encoding.UTF8);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[FoliageVerify] 書けなかった: {ex.Message}");
            }
#if UNITY_EDITOR
            // コマンドラインから始めたときだけ、エディタを閉じる(メニューから始めたときは閉じない)
            if (exitWhenDone && System.Environment.CommandLine.Contains("FoliageVerifyLauncher.Run")) StartCoroutine(ExitSoon());
#endif
        }

#if UNITY_EDITOR
        private IEnumerator ExitSoon()
        {
            yield return new WaitForSecondsRealtime(1f);
            UnityEditor.EditorApplication.isPlaying = false;
            UnityEditor.EditorApplication.delayCall += () => UnityEditor.EditorApplication.Exit(0);
        }
#endif
    }
}

#endif
