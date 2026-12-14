using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ISA.Core
{
    /// <summary>
    /// クライアントの原点移動。注目点(自分の操作対象・カメラ)が原点から threshold 離れたら、
    /// 原点をそこへ移し、シーンの全ルート・ワールド空間のパーティクル・トレイルを逆向きに動かす。
    /// サーバー(ヘッドレス)では使わない(サーバーはゾーンごとの物理空間で精度を保つ)。
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public class FloatingOrigin : MonoBehaviour
    {
        public static FloatingOrigin Instance { get; private set; }

        [Tooltip("注目点。空なら Camera.main")]
        public Transform focus;
        [Tooltip("原点からこの距離(m)離れたら原点を移す")]
        public float threshold = 2000f;
        [Tooltip("原点を移すとき、この刻み(m)に丸める(タイル境界と合わせやすくするため)")]
        public float snap = 100f;

        /// <summary>DontDestroyOnLoad など、シーンのルート走査で拾えない物を登録する</summary>
        static readonly HashSet<Transform> extraRoots = new HashSet<Transform>();
        public static void RegisterRoot(Transform t) { if (t) extraRoots.Add(t); }
        public static void UnregisterRoot(Transform t) => extraRoots.Remove(t);

        readonly List<GameObject> rootBuffer = new List<GameObject>(256);
        ParticleSystem.Particle[] particleBuffer = new ParticleSystem.Particle[1024];
        Vector3[] trailBuffer = new Vector3[256];

        void Awake()
        {
            if (Instance && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        void LateUpdate()
        {
            Transform f = focus ? focus : (Camera.main ? Camera.main.transform : null);
            if (!f) return;
            Vector3 p = f.position;
            if (new Vector2(p.x, p.z).magnitude < threshold && Mathf.Abs(p.y) < threshold) return;

            double3 w = WorldSpace.ToWorld(p);
            double s = math.max(1.0, snap);
            double3 newOrigin = math.round(w / s) * s;
            Shift(newOrigin);
        }

        /// <summary>原点を指定のワールド座標へ移す(テレポート・スポーン時にも呼ぶ)</summary>
        public void Shift(double3 newOrigin)
        {
            Vector3 delta = WorldSpace.SetOrigin(newOrigin);
            if (delta == Vector3.zero) return;

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene sc = SceneManager.GetSceneAt(i);
                if (!sc.isLoaded) continue;
                sc.GetRootGameObjects(rootBuffer);
                foreach (GameObject go in rootBuffer) go.transform.position += delta;
            }
            foreach (Transform t in extraRoots) if (t) t.position += delta;

            ShiftParticles(delta);
            ShiftTrails(delta);
            Physics.SyncTransforms();
        }

        void ShiftParticles(Vector3 delta)
        {
            foreach (ParticleSystem ps in FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
            {
                if (ps.main.simulationSpace != ParticleSystemSimulationSpace.World) continue;
                int n = ps.particleCount;
                if (n == 0) continue;
                if (particleBuffer.Length < n) particleBuffer = new ParticleSystem.Particle[Mathf.NextPowerOfTwo(n)];
                n = ps.GetParticles(particleBuffer, n);
                for (int i = 0; i < n; i++) particleBuffer[i].position += delta;
                ps.SetParticles(particleBuffer, n);
            }
        }

        void ShiftTrails(Vector3 delta)
        {
            foreach (TrailRenderer tr in FindObjectsByType<TrailRenderer>(FindObjectsSortMode.None))
            {
                int n = tr.positionCount;
                if (n == 0) continue;
                if (trailBuffer.Length < n) trailBuffer = new Vector3[Mathf.NextPowerOfTwo(n)];
                tr.GetPositions(trailBuffer);
                for (int i = 0; i < n; i++) trailBuffer[i] += delta;
                tr.SetPositions(trailBuffer);
            }
            foreach (LineRenderer lr in FindObjectsByType<LineRenderer>(FindObjectsSortMode.None))
            {
                if (!lr.useWorldSpace) continue;
                int n = lr.positionCount;
                if (n == 0) continue;
                if (trailBuffer.Length < n) trailBuffer = new Vector3[Mathf.NextPowerOfTwo(n)];
                lr.GetPositions(trailBuffer);
                for (int i = 0; i < n; i++) trailBuffer[i] += delta;
                lr.SetPositions(trailBuffer);
            }
        }
    }
}
