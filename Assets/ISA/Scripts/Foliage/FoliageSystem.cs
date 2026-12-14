using System;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace Foliage
{
    /// <summary>描く物の出どころ</summary>
    [Flags]
    public enum FoliageSourceKind
    {
        Detail = 1,     // Terrain の草
        Tree = 2,       // Terrain の木
        Instance = 4,   // 置いたプレハブ(FoliageInstanceRenderer / FoliageInstanceContainer)
        All = Detail | Tree | Instance,
    }

    /// <summary>問い合わせの結果の一つ</summary>
    public struct FoliageInstanceInfo
    {
        public GameObject prototype;   // 元のプレハブ(置いたプレハブのときは、その GameObject)
        public Vector3 position;       // 根元の位置
        public FoliageSourceKind kind;
    }

    /// <summary>カメラ以外に、草を読み込んでおく場所(CreateStreamingSphere で作る)</summary>
    public sealed class FoliageStreamingSphere : IDisposable
    {
        public Vector3 position;
        public float radius;
        internal FoliageSystem owner;
        public void Dispose() { owner?.RemoveStreamingSphere(this); owner = null; }
    }

    /// <summary>置いたプレハブなど、Terrain 以外の描く物の出どころ</summary>
    internal interface IFoliageInstanceSource
    {
        GameObject Template { get; }
        bool IsDirty { get; }
        void ClearDirty();
        /// <summary>置く位置(根元の行列)と、シーンビューでクリックしたときに選ぶ GameObject を足す</summary>
        void CollectMatrices(List<Matrix4x4> roots, List<GameObject> owners);
        void SetAttached(bool attached);
    }

    /// <summary>
    /// Terrain の草・木と、置いたプレハブを、BatchRendererGroup でまとめて描く。仕様は SPEC.md。
    /// シーンに一つ置く。再生中も編集中も動く(編集中は Render In Edit Mode がオンのとき)。
    /// 設定は、すべてこのコンポーネントで決める(カメラごとは FoliageCameraSettings、プレハブごとは FoliagePrototypeSettings)。
    /// 「すぐ効く」の項目は、再生中に変えるとすぐ反映される。それ以外は、変えると全部を読み直す。
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(1000)]   // カメラが動いたあとに、読み込む区画を決める
    public partial class FoliageSystem : MonoBehaviour
    {
        public static FoliageSystem Instance { get; private set; }

        [Header("=== 対象 ===")]
        [Tooltip("描く Terrain。空なら、シーンの全部の Terrain")]
        public Terrain[] terrains;
        [Tooltip("草を読み込む位置の基準にするカメラ。空なら Camera.main(編集中は、シーンビューのカメラも)")]
        public Camera streamingCamera;
        public bool drawDetails = true;
        public bool drawTrees = true;
        [Tooltip("置いたプレハブ(FoliageInstanceRenderer / FoliageInstanceContainer)を描く")]
        public bool drawInstances = true;
        [Tooltip("編集中(再生していないとき)も描く")]
        public bool renderInEditMode = true;

        [Header("=== 草 ===")]
        [Tooltip("草を描く距離(m)。0 なら、Terrain の Detail Distance。草のマテリアルの Distance Fade End(消え終わる距離)と同じにすると、むだがない")]
        public float detailDistance = 0f;
        [Tooltip("草の密度(0〜1)。負なら、Terrain の Detail Density Scale")]
        public float detailDensity = -1f;
        [Tooltip("草を地面の傾きに合わせる割合(0 = まっすぐ立つ、1 = 地面の傾きどおり)。負なら、Terrain の草ごとの Align To Ground")]
        [Range(-1f, 1f)] public float detailAlignToGround = 0.7f;
        [Tooltip("【すぐ効く】草が影を落とす距離(m)。0 なら、草を描く距離と同じ")]
        public float detailShadowDistance = 30f;
        [Tooltip("【すぐ効く】風で揺れる草の動きの情報(モーションベクトル)を描く距離(m)。TAA で揺れる草がにじむのを防ぐ。草のマテリアルの Animation Cutoff(揺れが止まる距離)と同じにすると、むだがない。0 なら描かない")]
        [Min(0f)] public float motionVectorDistance = 20f;

        [Header("=== 遠くの草の間引き(すぐ効く)===")]
        [Tooltip("いちばん間引いたときに残す草の割合(0〜1)。1 なら間引かない。下げるほど軽いが、遠くの草原が薄くなる")]
        [Range(0f, 1f)] public float rangeDensity = 0.4f;
        [Tooltip("間引き始める距離(m)。これより近い草は、全部描く")]
        [Min(0f)] public float rangeDensityStart = 30f;
        [Tooltip("いちばん間引く距離(m)。これより遠い草は、Range Density の割合だけ残す")]
        [Min(0f)] public float rangeDensityEnd = 100f;
        [Tooltip("間引き方のカーブ。1 で直線。2 にすると、近くは密度を保ち、遠くで急に減る")]
        [Min(0.01f)] public float rangeDensityFalloff = 2f;
        [Tooltip("間引かれる草が、消える前にディザで薄くなる幅(0〜0.5)。0 ならパッと消える")]
        [Range(0f, 0.5f)] public float rangeDensityFadeBand = 0.1f;

        [Header("=== 木・置いたプレハブ ===")]
        [Tooltip("木を描く距離(m)。0 なら、Terrain の Tree Distance")]
        public float treeDistance = 0f;
        [Tooltip("【すぐ効く】木が影を落とす距離(m)。0 なら、木を描く距離と同じ")]
        public float treeShadowDistance = 0f;
        [Tooltip("木と置いたプレハブを、まとめて選別する区画の大きさ(m)")]
        public float cellSize = 64f;

        [Header("=== LOD・影(すぐ効く)===")]
        [Tooltip("LOD の倍率(Quality の LOD Bias に掛ける)。大きいほど細かい形を遠くまで使う(きれい・重い)")]
        [Min(0.01f)] public float lodBias = 1f;
        [Tooltip("LOD の切り替えを、ディザでなめらかにする")]
        public bool crossFade = true;
        [Tooltip("切り替えの位置を、1本ずつずらす割合(0〜0.5)。全部が同じ線で切り替わって、境目が見えるのを防ぐ")]
        [Range(0f, 0.5f)] public float randomizeLodTransition = 0.1f;
        [Tooltip("画面の高さに対して、これより小さく見えるものは描かない(0〜0.1。0 なら使わない)。小石や小さな茂みに効く")]
        [Range(0f, 0.1f)] public float minScreenSize = 0f;
        [Tooltip("影に使う、いちばん細かい LOD(0 なら LOD0 も使う)。大きくすると、影が軽くなる")]
        [Range(0, 7)] public int minShadowLod = 0;
        [Tooltip("太陽の影を、近いほうから何段目(カスケード)まで落とすか。0 なら全部。遠い段の小さな影を省くと軽い")]
        [Range(0, 8)] public int maxShadowCascades = 2;
        [Tooltip("LODGroup の Fade Mode が None のときに使う、クロスフェードの幅(0〜1)。変えると全部を読み直す")]
        [Range(0f, 1f)] public float defaultFadeWidth = 0.2f;

        [Header("=== 軽くする: 地形の陰・描く距離の端 ===")]
        [Tooltip("【すぐ効く】丘や尾根の向こうに隠れた草・木・置いた物を描かない(地形の高さで判定する。カメラの視点だけで、影は描く)。" +
                 "起伏のある地形ほど軽くなる。建物の陰は対象外")]
        public bool terrainOcclusion = true;
        [Tooltip("地形の陰の判定に使う、地形の高さの地図のマスの大きさ(m)。小さいほど細かく判定できるが、作るのに時間がかかる。変えると全部を読み直す")]
        [Min(1f)] public float occlusionCellSize = 4f;
        [Tooltip("【すぐ効く】地形が見る線より、これ(m)以上高いときだけ「隠れている」とする。大きいほど慎重(見えている物を消さない)")]
        [Min(0f)] public float occlusionMargin = 1f;
        [Tooltip("【すぐ効く】描く距離の端で、草・木がパッと消えず、ディザで薄くなって消える幅(描く距離に対する割合)。0 ならパッと消える")]
        [Range(0f, 0.5f)] public float distanceFadeBand = 0.1f;
        [Tooltip("草のマテリアルが自分で消える距離(TerrainGrass の Distance Fade End)より遠くは、描かない・読み込まない。" +
                 "そこから先の草は、シェーダーが全部消しているので、描いても見えない(頂点の計算と描く処理だけが、むだにかかる)。変えると全部を読み直す")]
        public bool matchMaterialFadeDistance = true;

        [Header("=== 地面(Terrain)の描き方 ===")]
        [Tooltip("Terrain の地面の描き方を、ここで決める(下の項目)。オフにすると、Terrain の設定のまま。" +
                 "オンの間は、Terrain の Pixel Error などは、ここの値になる(止めると元に戻る。シーンには元の値が保存される)")]
        public bool manageTerrainRendering = true;
        [Tooltip("【すぐ効く】地面の形の細かさ(Pixel Error)。地形の形が、画面の上で何ピクセルずれてよいか。小さいほど細かく正確(きれい・少し重い)。" +
                 "Unity の既定は 5。200 は、いちばん粗い。カメラごとの倍率は FoliageCameraSettings の Terrain Pixel Error Scale")]
        [Range(1f, 200f)] public float terrainPixelError = 6f;
        [Tooltip("【すぐ効く】これより遠い地面は、模様を焼き込んだ 1 枚の絵(ベースマップ)で描く(m)。近いほど軽い。0 なら Terrain の値")]
        [Min(0f)] public float terrainBasemapDistance = 0f;
        [Tooltip("【すぐ効く】地面の模様(レイヤー)の境目を、高さ(マスクマップの青 = 高さ)で混ぜる。石のすき間から土がのぞくような、自然な境目になる")]
        public bool terrainHeightBlend = true;
        [Tooltip("【すぐ効く】高さで混ぜるときの、境目のなめらかさ(0 = くっきり、1 = なめらか)")]
        [Range(0f, 1f)] public float terrainHeightTransition = 0.2f;

        [Header("=== 読み込み(ふつうは変えなくてよい)===")]
        [Tooltip("1フレームに読み始める草の区画の最大数")]
        [Range(1, 64)] public int patchesPerFrame = 8;
        [Tooltip("草の区画を読むのに、1フレームでメインの処理が使ってよい時間(ms)。行列の組み立ては裏のスレッドで行う")]
        [Min(0.1f)] public float streamingBudgetMs = 2f;
        [Tooltip("読み込んだ区画を捨てるまでの、余分の距離(m)")]
        public float unloadMargin = 10f;
        [Tooltip("区画が遠くなってから、捨てるまでの時間(秒)")]
        public float unloadDelay = 0.5f;

        [Header("=== 確認用 ===")]
        [Tooltip("0 以上にすると、その LOD だけを描く(-1 でふつう)")]
        public int forceLod = -1;
        [Tooltip("読み込んでいる草の区画の数")] public int dbgLoadedPatches;
        [Tooltip("選別の単位の数")] public int dbgChunks;
        [Tooltip("描く候補の総数(草・木・置いた物)")] public int dbgInstances;
        [Tooltip("描く種類の数")] public int dbgPrototypes;
        [Tooltip("基準のカメラで、前のフレームに描いた数(LOD のクロスフェード中は 2 と数える)")] public int dbgVisible;
        [Tooltip("基準のカメラで、前のフレームに出した描く命令の数")] public int dbgDrawCommands;
        [Tooltip("基準のカメラで、前のフレームに、地形の陰に隠れて描かなかった区画の数")] public int dbgOccludedChunks;
        [Tooltip("基準のカメラで、前のフレームに、地形の陰に隠れて描かなかった木・置いた物の数(区画ごと隠れたものは含まない)")] public int dbgOccludedInstances;

        /// <summary>遠くの草の間引きの設定(選別のジョブと、問い合わせで同じものを使う)</summary>
        internal DensitySettings Density => new DensitySettings
        {
            far = rangeDensity,
            start = rangeDensityStart,
            end = rangeDensityEnd,
            falloff = rangeDensityFalloff,
            fadeBand = rangeDensityFadeBand,
        };

        /// <summary>変えたら全部を読み直す設定(読み込むときに使うもの)</summary>
        private string LoadSignature()
        {
            var sb = new StringBuilder();
            if (terrains != null) foreach (Terrain t in terrains) sb.Append(t != null ? t.GetInstanceID() : 0).Append(',');
            sb.Append('|').Append(drawDetails).Append(drawTrees).Append(drawInstances).Append(renderInEditMode)
              .Append('|').Append(detailDistance).Append('|').Append(detailDensity).Append('|').Append(detailAlignToGround)
              .Append('|').Append(treeDistance).Append('|').Append(cellSize).Append('|').Append(defaultFadeWidth)
              .Append('|').Append(occlusionCellSize).Append('|').Append(matchMaterialFadeDistance);
            return sb.ToString();
        }

        // ================================================================
        // データ
        // ================================================================

        /// <summary>部品の位置が同じ部品のまとまり(同じ行列で描ける)</summary>
        private sealed class MatrixGroup
        {
            public Matrix4x4 local;                       // 根元から、部品まで
            public readonly List<DrawItem> items = new List<DrawItem>();
            public Bounds bounds;                          // 根元から見た、部品全部の箱
            public bool hasBounds;
        }

        /// <summary>描く種類(プレハブ一つ、出どころごと)</summary>
        private sealed class Prototype
        {
            public string name;
            public GameObject template;
            public FoliageSourceKind kind;
            public int index;
            public int lodCount = 1;
            public bool hasLodGroup;
            public float[] lodHeights = Array.Empty<float>();
            public float[] fadeWidths = Array.Empty<float>();
            public float lodSize;                          // 根元から見た大きさ
            public float materialFadeEnd;                  // マテリアルが自分で消える距離(全部のマテリアルの Distance Fade End の最大)。0 なら無い
            public Vector3 lodRefLocal;                    // 根元から見た、LOD の基準点
            public readonly List<MatrixGroup> groups = new List<MatrixGroup>();
            public FoliagePrototypeSettings settings;
        }

        private sealed class Chunk
        {
            public Prototype proto;
            public MatrixGroup group;
            public bool primaryGroup;                      // 問い合わせで数えるのは、最初のまとまりだけ(同じ物を二度数えない)
            public FoliageSourceKind kind;
            public GraphicsBuffer buffer;
            public BatchID batchID;
            public NativeArray<float4> spheres;
            public NativeArray<float4> lodRefs;
            public Vector3 boundsMin, boundsMax;
            public float maxDistance, maxShadowDistance;
            public GameObject[] owners;                    // 置いたプレハブのとき: シーンビューでクリックしたときに選ぶ物(インスタンスごと)
        }

        private sealed class Patch
        {
            public readonly List<Chunk> chunks = new List<Chunk>();
            public float lastNeeded;
            public PendingBuild pending;                   // 組み立て中なら、その作業
#if UNITY_EDITOR
            public int[] hashes;                           // 編集中: 塗った内容の指紋(草の種類ごと)。変わったら読み直す
#endif
        }

        private sealed class TerrainEntry
        {
            public Terrain terrain;
            public TerrainData data;
            public Prototype[] detailPrototypes;
            public float[] alignToGround;                  // 草の種類ごとの、地面の傾きに合わせる割合
            public int patchCount;
            public int perPatch;                           // 区画の一辺の、Detail のマス数
            public Vector2 patchSize;
            public float detailDistance, density;
            public readonly Dictionary<int, Patch> patches = new Dictionary<int, Patch>();
            public readonly List<Chunk> treeChunks = new List<Chunk>();
            // 地形の高さ(草を傾けるため)。[z × 解像度 + x]、0〜1
            public NativeArray<float> heights;
            public int heightRes;
            public Vector3 heightScale;
            // 変更の検出
            public string settingsSignature;               // 距離・密度・草の種類など。変わったら全部を読み直す
            public int treeHash;
            public bool checkChanges;
            public RectInt heightDirty;                    // 高さが変わった範囲(高さのマス)
            public bool hasHeightDirty;
        }

        /// <summary>裏のスレッドで組み立て中の Chunk 一つ</summary>
        private sealed class PendingChunk
        {
            public Prototype proto;
            public MatrixGroup group;
            public bool primary;
            public FoliageSourceKind kind;
            public int count;
            public float maxDistance, maxShadowDistance;
            public NativeArray<float> upload;
            public NativeArray<float4> spheres;
            public NativeArray<float4> lodRefs;
            public GameObject[] owners;
        }

        /// <summary>裏のスレッドで組み立て中の、草の区画一つ</summary>
        private sealed class PendingBuild
        {
            public TerrainEntry entry;
            public Patch patch;
            public readonly List<PendingChunk> chunks = new List<PendingChunk>();
            public readonly List<NativeArray<DetailInstanceTransform>> items = new List<NativeArray<DetailInstanceTransform>>();
            public readonly List<NativeArray<float4x4>> roots = new List<NativeArray<float4x4>>();
            public JobHandle handle;
            public bool cancelled;
        }

        private static readonly List<IFoliageInstanceSource> sources = new List<IFoliageInstanceSource>();
        private static bool sourcesChanged;

        private BatchRendererGroup brg;
        private bool initialized;
        private bool needsInit = true;
        private float reloadAt = -1f;
        private readonly List<TerrainEntry> entries = new List<TerrainEntry>();
        private readonly List<Chunk> instanceChunks = new List<Chunk>();
        private readonly List<Prototype> prototypeList = new List<Prototype>();
        private readonly Dictionary<string, Prototype> prototypesBySignature = new Dictionary<string, Prototype>();
        private readonly Dictionary<(GameObject, FoliageSourceKind), Prototype> prototypesByTemplate = new Dictionary<(GameObject, FoliageSourceKind), Prototype>();
        private readonly Dictionary<Mesh, BatchMeshID> meshIDs = new Dictionary<Mesh, BatchMeshID>();
        private readonly Dictionary<Material, BatchMaterialID> materialIDs = new Dictionary<Material, BatchMaterialID>();
        private readonly List<FoliageStreamingSphere> streamingSpheres = new List<FoliageStreamingSphere>();
        private readonly List<PendingBuild> pendingBuilds = new List<PendingBuild>();
        private NativeArray<float> emptyHeights;   // 草を傾けない Terrain のときに、ジョブに渡す空の高さ
        private readonly System.Diagnostics.Stopwatch streamingWatch = new System.Diagnostics.Stopwatch();
        private HorizonMap horizonMap;            // 地形の陰の判定に使う、地形の高さの地図
        private float horizonRebuildAt = -1f;     // 地形を変えたら、少し待ってから作り直す

        // ジョブが読む一覧(区画が増減したら作り直す)
        private NativeArray<ChunkData> chunkTable;
        private NativeArray<ProtoData> protoTable;
        private NativeArray<DrawItem> drawItemTable;
        private readonly List<Chunk> tableChunks = new List<Chunk>();
        private int totalInstances;
        private int totalBuckets;
        private bool tableDirty;
        private JobHandle cullingJobs;
        private NativeArray<int> statsArray;
        private int statsCameraId;

        // 作業用
        private readonly List<(int key, float dist)> scratchCandidates = new List<(int, float)>();
        private readonly List<int> scratchKeys = new List<int>();
        private readonly List<(Vector3 pos, float radius)> scratchCenters = new List<(Vector3, float)>();

        // 重さを測るための目印(Profiler と FoliageBenchmark で見える)
        private static readonly ProfilerMarker TickMarker = new ProfilerMarker("Foliage.Tick");
        private static readonly ProfilerMarker CullingMarker = new ProfilerMarker("Foliage.Culling");

        private static readonly int ObjectToWorldID = Shader.PropertyToID("unity_ObjectToWorld");
        private static readonly int WorldToObjectID = Shader.PropertyToID("unity_WorldToObject");
        private static readonly int PrevObjectToWorldID = Shader.PropertyToID("unity_MatrixPreviousM");
        private static readonly int PrevWorldToObjectID = Shader.PropertyToID("unity_MatrixPreviousMI");

        // GPU のバッファの並び: 先頭 64 バイトは 0、そのあとに行列(3x4、48 バイト)を、正・逆の順に並べる(BuildChunkJob)
        private const int HeaderBytes = BuildChunkJob.HeaderFloats * 4;
        private const int PackedMatrixBytes = BuildChunkJob.FloatsPerMatrix * 4;
        private const int MaxInstancesPerChunk = 1 << 20;   // 見える番号の上位 8 ビットを、フェードの値に使うため

        // ================================================================
        // 出どころの登録(置いたプレハブ)
        // ================================================================

        internal static void RegisterSource(IFoliageInstanceSource s)
        {
            if (!sources.Contains(s)) sources.Add(s);
            sourcesChanged = true;
        }

        internal static void UnregisterSource(IFoliageInstanceSource s)
        {
            if (sources.Remove(s)) sourcesChanged = true;
        }

        // ================================================================
        // 開始・終了・毎フレーム
        // ================================================================

        void OnEnable()
        {
            Instance = this;
            needsInit = true;
            ISA.Core.WorldSpace.OriginShifted += OnOriginShifted;
            TerrainCallbacks.heightmapChanged += OnHeightmapChanged;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
#if UNITY_EDITOR
            EditorApplication.update += EditorTick;
            ObjectChangeEvents.changesPublished += OnObjectChanges;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorSceneManager.sceneSaved += OnSceneSaved;
#endif
        }

        /// <summary>原点が動いた: 描画データはワールド座標で持っているので、作り直す(数 km に一度)</summary>
        private void OnOriginShifted(Vector3 d) { RequestReload(0f); }

        void OnDisable()
        {
            ISA.Core.WorldSpace.OriginShifted -= OnOriginShifted;
            TerrainCallbacks.heightmapChanged -= OnHeightmapChanged;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
#if UNITY_EDITOR
            EditorApplication.update -= EditorTick;
            ObjectChangeEvents.changesPublished -= OnObjectChanges;
            EditorSceneManager.sceneSaving -= OnSceneSaving;
            EditorSceneManager.sceneSaved -= OnSceneSaved;
#endif
            Shutdown();
            if (Instance == this) Instance = null;
        }

        private string loadedSignature;

        void OnValidate()
        {
            // 読み込みに使う設定が変わったときだけ、全部を読み直す。それ以外(影・間引き・LOD など)は、次の選別からそのまま効く
            if (LoadSignature() != loadedSignature) RequestReload(0.2f);
        }

        void LateUpdate()
        {
            if (Application.isPlaying) Tick();
        }

#if UNITY_EDITOR
        private void EditorTick()
        {
            if (this == null || Application.isPlaying) return;
            Tick();
        }
#endif

        /// <summary>少し待ってから、全部を読み直す(Terrain を塗ったときなど)</summary>
        public void RequestReload(float delaySeconds = 0f)
        {
            reloadAt = Time.realtimeSinceStartup + delaySeconds;
        }

        private void Tick()
        {
            using ProfilerMarker.AutoScope _ = TickMarker.Auto();
            if (!Application.isPlaying && !renderInEditMode)
            {
                if (initialized) Shutdown();
                needsInit = true;
                return;
            }

            if (reloadAt >= 0f && Time.realtimeSinceStartup >= reloadAt)
            {
                reloadAt = -1f;
                Shutdown();
                needsInit = true;
            }
            if (needsInit)
            {
                needsInit = false;
                Initialize();
            }
            if (!initialized) return;

            // 前のフレームの選別のジョブは、描画で使い終わっている
            cullingJobs.Complete();
            cullingJobs = default;
            if (statsArray.IsCreated)
            {
                dbgVisible = statsArray[0];
                dbgDrawCommands = statsArray[1];
                dbgOccludedChunks = statsArray[2];
                dbgOccludedInstances = statsArray[3];
            }

            // 地形の陰の地図: 地形を変えたら作り直す。オンにしたときに無ければ作る(選別のジョブは、上で終わっている)
            if (terrainOcclusion && (horizonMap == null || (horizonRebuildAt >= 0f && Time.realtimeSinceStartup >= horizonRebuildAt)))
                RebuildHorizon();
            UpdateTerrainRendering();

            ProcessPendingBuilds(false);
            CheckTerrainChanges();
            UpdateInstanceSources();
            UpdateStreaming(patchesPerFrame, streamingBudgetMs);
            if (tableDirty)
            {
                RebuildTables();
#if UNITY_EDITOR
                if (!Application.isPlaying) SceneView.RepaintAll();
#endif
            }
        }

        private void Initialize()
        {
            brg = new BatchRendererGroup(OnPerformCulling, IntPtr.Zero);
            loadedSignature = LoadSignature();
            statsArray = new NativeArray<int>(4, Allocator.Persistent);
            emptyHeights = new NativeArray<float>(0, Allocator.Persistent);
            initialized = true;

            Terrain[] list = terrains != null && terrains.Length > 0 ? terrains : Terrain.activeTerrains;
            foreach (Terrain t in list)
            {
                if (t == null || t.terrainData == null) continue;
                entries.Add(CreateEntry(t));
            }

            if (terrainOcclusion) RebuildHorizon();

            sourcesChanged = true;
            tableDirty = true;
            UpdateInstanceSources();
            UpdateStreaming(int.MaxValue, float.MaxValue);   // 最初は、近くの区画を全部読み、組み立ても待つ
            ProcessPendingBuilds(true);
            RebuildTables();
        }

        private void Shutdown()
        {
            cullingJobs.Complete();
            cullingJobs = default;
            foreach (PendingBuild pb in pendingBuilds) pb.cancelled = true;
            ProcessPendingBuilds(true);
            foreach (TerrainEntry e in entries)
            {
                foreach (Patch p in e.patches.Values) DestroyChunks(p.chunks);
                DestroyChunks(e.treeChunks);
                if (e.heights.IsCreated) e.heights.Dispose();
                if (e.terrain != null) e.terrain.drawTreesAndFoliage = true;
            }
            entries.Clear();
            DestroyChunks(instanceChunks);
            foreach (IFoliageInstanceSource s in sources) s.SetAttached(false);

            DisposeTables();
            if (statsArray.IsCreated) statsArray.Dispose();
            if (emptyHeights.IsCreated) emptyHeights.Dispose();
            horizonMap?.Dispose();
            horizonMap = null;
            horizonRebuildAt = -1f;
            RestoreTerrainRendering();

            if (brg != null)
            {
                foreach (BatchMeshID id in meshIDs.Values) brg.UnregisterMesh(id);
                foreach (BatchMaterialID id in materialIDs.Values) brg.UnregisterMaterial(id);
                brg.Dispose();
                brg = null;
            }
            meshIDs.Clear();
            materialIDs.Clear();
            prototypeList.Clear();
            prototypesBySignature.Clear();
            prototypesByTemplate.Clear();
            initialized = false;
        }

#if UNITY_EDITOR
        // Terrain に草や木を塗ったら・設定を変えたら、次の Tick で、変わったところだけを読み直す(CheckTerrainChanges)
        private void OnObjectChanges(ref ObjectChangeEventStream stream)
        {
            if (!initialized) return;
            for (int i = 0; i < stream.length; i++)
            {
                int id;
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        stream.GetChangeAssetObjectPropertiesEvent(i, out var a);
                        id = a.instanceId;
                        break;
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var g);
                        id = g.instanceId;
                        break;
                    default:
                        continue;
                }
                foreach (TerrainEntry e in entries)
                {
                    if (e.terrain == null) continue;
                    if (id == e.data.GetInstanceID() || id == e.terrain.GetInstanceID() || id == e.terrain.gameObject.GetInstanceID())
                        e.checkChanges = true;
                }
            }
        }

        // シーンを保存するときは、Terrain の草と木の表示を元に戻しておく(切ったまま保存しない)
        private void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path)
        {
            foreach (TerrainEntry e in entries) if (e.terrain != null) e.terrain.drawTreesAndFoliage = true;
            RestoreTerrainRendering();   // 地面の描き方も、元の値で保存する(次の Tick で、また ここの値にする)
        }

        private void OnSceneSaved(UnityEngine.SceneManagement.Scene scene)
        {
            if (!initialized) return;
            foreach (TerrainEntry e in entries) if (e.terrain != null) e.terrain.drawTreesAndFoliage = false;
        }
#endif

        /// <summary>区画の、草の種類ごとの塗った内容の指紋</summary>
        private static int[] PatchHashes(TerrainEntry e, int x, int z)
        {
            TerrainData td = e.data;
            int res = td.detailResolution;
            int x0 = x * e.perPatch, z0 = z * e.perPatch;
            int w = Mathf.Min(e.perPatch, res - x0), h = Mathf.Min(e.perPatch, res - z0);
            var hashes = new int[e.detailPrototypes.Length];
            if (w <= 0 || h <= 0) return hashes;
            for (int l = 0; l < hashes.Length; l++)
            {
                if (e.detailPrototypes[l] == null) continue;
                int[,] layer = td.GetDetailLayer(x0, z0, w, h, l);
                unchecked
                {
                    int hash = 17;
                    foreach (int v in layer) hash = hash * 31 + v;
                    hashes[l] = hash;
                }
            }
            return hashes;
        }

#if UNITY_EDITOR
        /// <summary>
        /// シーンビューで、置いたプレハブをクリックして選べるように(Picking)、選んだときに枠が出るように(SelectionOutline)描く。
        /// 1本ずつ命令を出すので重いが、クリックしたとき・選んでいるときだけ呼ばれる。Terrain の草と木は対象外(元から選べない)。
        /// </summary>
        private unsafe void EmitEditorPicking(BatchCullingContext ctx, BatchCullingOutput output)
        {
            bool outline = ctx.viewType == BatchCullingViewType.SelectionOutline;
            HashSet<GameObject> selected = null;
            if (outline)
            {
                selected = new HashSet<GameObject>(Selection.gameObjects);
                if (selected.Count == 0) return;
            }

            var picks = new List<(int chunk, int instance, DrawItem item, EntityId id)>();
            for (int c = 0; c < tableChunks.Count; c++)
            {
                Chunk ch = tableChunks[c];
                if (ch.owners == null) continue;
                for (int i = 0; i < ch.owners.Length; i++)
                {
                    GameObject owner = ch.owners[i];
                    if (owner == null || (outline && !IsSelected(owner, selected))) continue;
                    foreach (DrawItem item in ch.group.items)
                        if (item.lod == 0 && item.shadowCasting != ShadowCastingMode.ShadowsOnly)
                            picks.Add((c, i, item, owner.GetEntityId()));
                }
            }
            int n = picks.Count;
            if (n == 0) return;

            var result = new BatchCullingOutputDrawCommands
            {
                drawCommands = (BatchDrawCommand*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<BatchDrawCommand>() * n, UnsafeUtility.AlignOf<BatchDrawCommand>(), Allocator.TempJob),
                drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<BatchDrawRange>() * n, UnsafeUtility.AlignOf<BatchDrawRange>(), Allocator.TempJob),
                visibleInstances = (int*)UnsafeUtility.Malloc(sizeof(int) * n, UnsafeUtility.AlignOf<int>(), Allocator.TempJob),
                drawCommandPickingEntityIds = (EntityId*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<EntityId>() * n, UnsafeUtility.AlignOf<EntityId>(), Allocator.TempJob),
                drawCommandCount = n,
                drawRangeCount = n,
                visibleInstanceCount = n,
            };
            for (int k = 0; k < n; k++)
            {
                (int c, int i, DrawItem item, EntityId id) = picks[k];
                result.visibleInstances[k] = i;
                result.drawCommandPickingEntityIds[k] = id;
                result.drawCommands[k] = new BatchDrawCommand
                {
                    visibleOffset = (uint)k,
                    visibleCount = 1,
                    batchID = tableChunks[c].batchID,
                    materialID = item.materialID,
                    meshID = item.meshID,
                    submeshIndex = item.submeshIndex,
                    splitVisibilityMask = 0xff,
                    flags = BatchDrawCommandFlags.None,
                };
                result.drawRanges[k] = new BatchDrawRange
                {
                    drawCommandsBegin = (uint)k,
                    drawCommandsCount = 1,
                    filterSettings = new BatchFilterSettings
                    {
                        renderingLayerMask = item.renderingLayerMask,
                        layer = item.layer,
                        motionMode = MotionVectorGenerationMode.Camera,
                        shadowCastingMode = ShadowCastingMode.Off,
                        receiveShadows = false,
                    },
                };
            }
            output.drawCommands[0] = result;
        }

        private static bool IsSelected(GameObject owner, HashSet<GameObject> selected)
        {
            for (Transform t = owner.transform; t != null; t = t.parent)
                if (selected.Contains(t.gameObject)) return true;
            return false;
        }
#endif
    }
}
