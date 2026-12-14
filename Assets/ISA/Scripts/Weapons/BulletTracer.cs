using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// 曳光弾の光の筋。撃ったときに、WeaponSystem が弾(Projectile)に付ける(武器データの「12. 曳光弾」)。
/// 本物の弾は速すぎて見えないが、曳光弾は光りながら飛ぶので、目やカメラには、点ではなく「光の筋」として見える。
/// 光る玉を、飛んできた向きへ「速さ × 目に残る時間」の長さに引き延ばして描く。先頭は丸い玉、後ろへいくほど細くなる(しずくの形)。
/// 立体なので、横から見ても、真後ろから見ても(自分の撃った弾)、同じように光って見える。
///  ・弾は物理(FixedUpdate)で動くので、描くたびに、前の物理の計算からの時間ぶん先へ進めた位置を使う(カクカクしない)
///  ・飛び始めは、銃口から弾までの長さになる(銃口から出ていくように見える)
///  ・遠くでも細くなりすぎないよう、画面の上で決めたピクセル数より細くしない
/// 光の明るさは、物理の明るさ(輝度。カメラの露出に合わせて見え方が変わる)か、露出に左右されない明るさ。
/// 本物のライト(点光源)も一緒に飛び、通ったまわりの地面や壁を照らす(銃口から Light Start Distance 先から。
/// 手前は、マズルフラッシュの光が照らす)。ライトの明るさは物理単位(ルーメン)なので、昼はほとんどわからず、夜や暗い所でよく光る。
/// </summary>
public class BulletTracer : MonoBehaviour
{
    void OnEnable() { ISA.Core.WorldSpace.OriginShifted += OnOriginShifted; }
    void OnDisable() { ISA.Core.WorldSpace.OriginShifted -= OnOriginShifted; }
    void OnOriginShifted(Vector3 d) { muzzle += d; }

    private static readonly Dictionary<(Color, float), Material> materials = new Dictionary<(Color, float), Material>();   // 色と露出の効き方ごとに、1つのマテリアルを使い回す
    private static Camera viewCamera;   // 太さを決めるのに使う、プレイヤーの目のカメラ
    private static Mesh sphereMesh;     // 先頭の玉の形(Unity の球)
    private static readonly Dictionary<int, Mesh> taperMeshes = new Dictionary<int, Mesh>();   // 後ろへ細くなる胴の形(後ろの太さの割合ごと)
    private static bool warnedNoShader;

    private Rigidbody rb;
    private Projectile projectile;
    private Vector3 muzzle;
    private float persistence;
    private float thickness;   // 先頭の太さ(m)
    private float minPixels;   // 画面の上で、このピクセル数より細くしない
    private float startDistance;
    private float spawnTime;   // 撃った時刻
    private Light pointLight;
    private Transform headBall;   // 先頭の光る玉
    private Transform body;       // 先頭の玉から後ろへ、細くなっていく胴
    private float lightStartDistance;
    private bool useGlow, useLight;   // この弾で使うもの(弾は使い回すので、作った物を使わないこともある)
    private float burnoutDistance, burnoutFade, lightLumens;
    private float pathBefore;   // 跳ねる前までに飛んだ道のり(m)。燃え尽きる距離に使う

    /// <summary>
    /// 光る玉とライトを付ける。muzzlePosition = 撃った位置。色・強さ・長さなどは、武器データの「12. 曳光弾」。
    /// 弾は使い回す(Pool)ので、2 回目からは、前に作った玉・胴・ライトを、そのまま使い直す
    /// </summary>
    public void Init(Vector3 muzzlePosition, WeaponDef d)
    {
        enabled = true;
        muzzle = muzzlePosition;
        persistence = Mathf.Max(d.tracerPersistence, 0.001f);
        thickness = Mathf.Max(d.tracerHeadSize, 0.0005f);
        minPixels = Mathf.Max(d.tracerHeadMinPixels, 0f);
        startDistance = Mathf.Max(d.tracerStartDistance, 0f);
        spawnTime = Time.time;
        rb = GetComponent<Rigidbody>();
        projectile = GetComponent<Projectile>();
        burnoutDistance = Mathf.Max(d.tracerBurnoutDistance, 0f);
        burnoutFade = Mathf.Max(d.tracerBurnoutFade, 0f);
        lightLumens = d.tracerLightLumens;
        pathBefore = 0f;

        // まわりを照らすライト(影なし。弾ごとに影を描くと重い)
        useLight = d.tracerLight && d.tracerLightLumens > 0f;
        if (useLight)
        {
            if (pointLight == null)
            {
                var lightGo = new GameObject("TracerLight");
                lightGo.transform.SetParent(transform, false);
                pointLight = lightGo.AddComponent<Light>();
                pointLight.type = LightType.Point;
                pointLight.shadows = LightShadows.None;
                pointLight.lightUnit = LightUnit.Lumen;   // HDRP は、光の強さを、物理単位で指定する
            }
            pointLight.color = d.tracerColor;
            pointLight.intensity = d.tracerLightLumens;
            pointLight.range = Mathf.Max(d.tracerLightRange, 0.1f);
            lightStartDistance = Mathf.Max(d.tracerLightStartDistance, 0f);
        }

        // 物理の明るさ: 輝度(cd/m²)で光り、カメラの露出に合わせて見え方が変わる(昼はかすか、夜はまぶしい)。
        // オフなら、露出に関係ない明るさ(前の動き)
        Material mat = d.tracerPhysicalBrightness
            ? GetMaterial(d.tracerColor.linear * Mathf.Max(d.tracerLuminance, 0f), 1f)
            : GetMaterial(d.tracerColor * Mathf.Max(d.tracerIntensity, 0f), 0f);
        useGlow = mat != null;
        if (useGlow)
        {
            if (headBall == null) headBall = MakePart("TracerHead", SphereMesh());
            if (body == null) body = MakePart("TracerBody", null);
            headBall.GetComponent<MeshRenderer>().sharedMaterial = mat;
            body.GetComponent<MeshFilter>().sharedMesh = TaperMesh(d.tracerTailWidthRatio);
            body.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }
        HideAll();   // 光り始めは、LateUpdate が決める
    }

    /// <summary>光る部品(玉・胴)を、子に作る(影は落とさない・受けない。動きのぶれは掛けない)</summary>
    private Transform MakePart(string partName, Mesh mesh)
    {
        var go = new GameObject(partName);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        // 動きのぶれ(モーションブラー)を掛けない。弾は 1 フレームで十数 m 進むので、ぶれが掛かると、玉の形ではなく、帯のようにのびて見える
        // (目に残る長さは、この玉の長さで描いている)
        mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        return go.transform;
    }

    /// <summary>跳弾したとき: 光の筋を、跳ねた所から引き直す(跳ねる前の向きの筋が残らないように)</summary>
    public void Restart(Vector3 from)
    {
        pathBefore += Vector3.Distance(muzzle, from);
        muzzle = from;
        startDistance = 0f;
        lightStartDistance = 0f;
        spawnTime = Time.time;
    }

    /// <summary>曳光弾でない弾に使い回すときに、玉・胴・ライトを消して、止める</summary>
    public void Hide()
    {
        useGlow = useLight = false;
        HideAll();
        enabled = false;
    }

    private void HideAll()
    {
        if (pointLight != null) pointLight.enabled = false;
        SetGlow(false);
    }

    private void SetGlow(bool on)
    {
        if (headBall != null && headBall.gameObject.activeSelf != on) headBall.gameObject.SetActive(on);
        if (body != null && body.gameObject.activeSelf != on) body.gameObject.SetActive(on);
    }

    void LateUpdate()
    {
        if (!useGlow && !useLight) return;
        Vector3 v = projectile != null ? projectile.Velocity : rb != null ? rb.linearVelocity : Vector3.zero;
        float speed = v.magnitude;
        if (speed < 1f) { HideAll(); return; }
        Vector3 dir = v / speed;

        // 前の物理の計算(撃ったあとなら)からの時間ぶん、先へ進めた位置(描く回数が物理より多くても、なめらかに進む)
        float ahead = Mathf.Clamp(Time.time - Mathf.Max(Time.fixedTime, spawnTime), 0f, 0.1f);
        Vector3 head = (projectile != null || rb == null ? transform.position : rb.position) + v * ahead;

        // 筋の長さ = 速さ × 目に残る時間。飛び始めは、銃口(から Start Distance 先)からの長さになる
        float travelled = Vector3.Dot(head - muzzle, dir);

        // 燃え尽き: 燃え尽きる距離の手前で、だんだん暗く・細くなり、燃え尽きたら消える
        float burn = 1f;
        if (burnoutDistance > 0f)
        {
            float path = pathBefore + Vector3.Distance(muzzle, head);
            burn = burnoutFade > 0f ? Mathf.Clamp01((burnoutDistance - path) / burnoutFade) : (path < burnoutDistance ? 1f : 0f);
            if (burn <= 0f)
            {
                useGlow = useLight = false;
                HideAll();
                return;
            }
        }

        // ライトは、弾と一緒に動く(銃口のすぐ前は、マズルフラッシュの光が照らすので、点けない)
        if (useLight && pointLight != null)
        {
            pointLight.transform.position = head;
            pointLight.intensity = lightLumens * burn;
            pointLight.enabled = travelled > lightStartDistance;
        }
        if (!useGlow) return;
        if (travelled <= startDistance + 0.01f) { SetGlow(false); return; }
        float length = Mathf.Min(speed * persistence, travelled - startDistance);
        Vector3 tail = head - dir * length;
        SetStretched(tail, head, dir, burn);
    }

    /// <summary>
    /// 玉を、tail から head まで、飛ぶ向きへ引き延ばして置く。先頭は丸い玉(どの向きから見ても丸い)、
    /// そこから後ろへ、胴がだんだん細くなる(しずくの形)。
    /// 太さは、画面の上で Min Pixels ピクセルより細くしない(先頭の位置で決める)
    /// </summary>
    private void SetStretched(Vector3 tail, Vector3 head, Vector3 dir, float burn)
    {
        if (headBall == null || body == null) return;
        SetGlow(true);
        float thick = WidthAt(head, thickness, minPixels) * burn;
        float parent = Mathf.Max(transform.lossyScale.x, 1e-6f);   // 弾(親)の大きさの分を打ち消す
        Quaternion rot = Quaternion.LookRotation(dir);
        headBall.SetPositionAndRotation(head, rot);
        headBall.localScale = Vector3.one * thick / parent;
        body.SetPositionAndRotation(head, rot);   // 胴の形は、先頭(z = 0)から後ろ(z = -1)へ
        body.localScale = new Vector3(thick, thick, Vector3.Distance(tail, head)) / parent;
    }

    /// <summary>
    /// 後ろへ細くなる胴の形: 先頭(z = 0)は直径 1、後ろ(z = -1)は直径 tailRatio の、円すい台(後ろはふさぐ)。
    /// 光るだけのマテリアルで描くので、向き(法線)は大まかでよい
    /// </summary>
    private static Mesh TaperMesh(float tailRatio)
    {
        int key = Mathf.RoundToInt(Mathf.Clamp01(tailRatio) * 100f);
        if (taperMeshes.TryGetValue(key, out Mesh cached) && cached != null) return cached;
        const int Sides = 12;
        float rHead = 0.5f, rTail = 0.5f * key / 100f;
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var tris = new List<int>();
        for (int i = 0; i < Sides; i++)
        {
            float a = i * Mathf.PI * 2f / Sides;
            var radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            verts.Add(radial * rHead);
            verts.Add(radial * rTail + Vector3.back);
            normals.Add(radial);
            normals.Add(radial);
        }
        for (int i = 0; i < Sides; i++)
        {
            int h0 = i * 2, t0 = i * 2 + 1, h1 = (i + 1) % Sides * 2, t1 = h1 + 1;
            tris.AddRange(new[] { h0, t0, h1, h1, t0, t1 });
        }
        int center = verts.Count;   // 後ろのふた
        verts.Add(Vector3.back);
        normals.Add(Vector3.back);
        for (int i = 0; i < Sides; i++) tris.AddRange(new[] { center, (i + 1) % Sides * 2 + 1, i * 2 + 1 });
        var mesh = new Mesh { name = "TracerTaper" };
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        taperMeshes[key] = mesh;
        return mesh;
    }

    private static Mesh SphereMesh()
    {
        if (sphereMesh != null) return sphereMesh;
        GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);   // Unity の球の形だけを借りる
        sphereMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tmp);
        return sphereMesh;
    }

    /// <summary>その位置での太さ(m)。遠くでも、画面の上で minPixels ピクセルより細くしない</summary>
    private static float WidthAt(Vector3 position, float size, float minPixels)
    {
        Camera cam = ViewCamera();
        if (cam == null || minPixels <= 0f) return size;
        float distance = Vector3.Distance(cam.transform.position, position);
        float metersPerPixel = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * distance / Mathf.Max(cam.pixelHeight, 1);
        return Mathf.Max(size, metersPerPixel * minPixels);
    }

    private static Camera ViewCamera()
    {
        if (viewCamera != null && viewCamera.isActiveAndEnabled) return viewCamera;
        FpsPlayer player = FindAnyObjectByType<FpsPlayer>();
        viewCamera = FpsPlayer.ViewCameraOf(player);
        return viewCamera;
    }

    /// <summary>
    /// 光るだけのマテリアル(HDRP の Unlit)。exposureWeight = 1 なら、emission は輝度(cd/m²)で、カメラの露出に合わせて見え方が変わる。
    /// 0 なら、露出に左右されない
    /// </summary>
    private static Material GetMaterial(Color emission, float exposureWeight)
    {
        if (materials.TryGetValue((emission, exposureWeight), out Material cached) && cached != null) return cached;
        Shader shader = Shader.Find("HDRP/Unlit");
        if (shader == null)
        {
            if (!warnedNoShader) Debug.LogWarning("[BulletTracer] HDRP/Unlit のシェーダーが見つからないので、曳光弾を描けない");
            warnedNoShader = true;
            return null;
        }
        var mat = new Material(shader) { name = "BulletTracer" };
        mat.SetColor("_UnlitColor", Color.black);
        mat.SetColor("_EmissiveColor", emission);
        mat.SetFloat("_EmissiveExposureWeight", exposureWeight);   // 1 = 露出に合わせる(物理の明るさ)、0 = 露出に左右されない
        HDMaterial.ValidateMaterial(mat);
        materials[(emission, exposureWeight)] = mat;
        return mat;
    }
}
