using UnityEngine;

/// <summary>当たった面の材質の種類(足音・着弾音を選ぶのに使う)</summary>
public enum SurfaceKind { Default, Concrete, Grass, Dirt, Wood, Metal, Flesh }

/// <summary>
/// コライダーから、面の材質の種類を調べる。次の順に見る:
///  1. タグ(Concrete / Grass / Dirt / Wood / Metal / Flesh)
///  2. 物理マテリアルの名前(grass, dirt, wood, metal, concrete などを含むか)
///  3. 地形(Terrain)なら、その点で一番濃く塗られているレイヤーの名前
/// どれでもなければ Default。
/// タグは文字列で比べる(CompareTag は、プロジェクトに無いタグを渡すとエラーになる。タグは、使うときだけ Tags に足せばよい)
/// </summary>
public static class Surfaces
{
    public static SurfaceKind Of(Collider col, Vector3 point)
    {
        if (col == null) return SurfaceKind.Default;
        switch (col.tag)
        {
            case "Concrete": return SurfaceKind.Concrete;
            case "Grass": return SurfaceKind.Grass;
            case "Dirt": return SurfaceKind.Dirt;
            case "Wood": return SurfaceKind.Wood;
            case "Metal": return SurfaceKind.Metal;
            case "Flesh": return SurfaceKind.Flesh;
        }
        if (col.sharedMaterial != null)
        {
            SurfaceKind byMaterial = FromName(col.sharedMaterial.name);
            if (byMaterial != SurfaceKind.Default) return byMaterial;
        }
        if (col is TerrainCollider terrain) return FromTerrain(terrain, point);
        return SurfaceKind.Default;
    }

    /// <summary>名前に含まれる言葉から、材質の種類を決める</summary>
    public static SurfaceKind FromName(string name)
    {
        if (string.IsNullOrEmpty(name)) return SurfaceKind.Default;
        string n = name.ToLowerInvariant();
        if (n.Contains("grass") || n.Contains("moss") || n.Contains("leaf") || n.Contains("leaves")) return SurfaceKind.Grass;
        if (n.Contains("dirt") || n.Contains("mud") || n.Contains("soil") || n.Contains("sand") || n.Contains("ground") || n.Contains("gravel")) return SurfaceKind.Dirt;
        if (n.Contains("wood") || n.Contains("plank") || n.Contains("bark")) return SurfaceKind.Wood;
        if (n.Contains("metal") || n.Contains("steel") || n.Contains("iron")) return SurfaceKind.Metal;
        if (n.Contains("concrete") || n.Contains("stone") || n.Contains("rock") || n.Contains("brick") || n.Contains("asphalt") || n.Contains("cliff")) return SurfaceKind.Concrete;
        return SurfaceKind.Default;
    }

    /// <summary>地形の、その点で一番濃く塗られているレイヤーの名前(無ければテクスチャの名前)から決める</summary>
    private static SurfaceKind FromTerrain(TerrainCollider terrain, Vector3 point)
    {
        TerrainData data = terrain.terrainData;
        if (data == null || data.alphamapLayers == 0 || data.terrainLayers == null) return SurfaceKind.Default;
        Vector3 local = point - terrain.transform.position;
        int x = Mathf.Clamp(Mathf.FloorToInt(local.x / Mathf.Max(data.size.x, 0.01f) * data.alphamapWidth), 0, data.alphamapWidth - 1);
        int z = Mathf.Clamp(Mathf.FloorToInt(local.z / Mathf.Max(data.size.z, 0.01f) * data.alphamapHeight), 0, data.alphamapHeight - 1);
        float[,,] weights = data.GetAlphamaps(x, z, 1, 1);
        int best = 0;
        for (int i = 1; i < weights.GetLength(2); i++)
            if (weights[0, 0, i] > weights[0, 0, best]) best = i;
        if (best >= data.terrainLayers.Length || data.terrainLayers[best] == null) return SurfaceKind.Default;
        TerrainLayer layer = data.terrainLayers[best];
        SurfaceKind kind = FromName(layer.name);
        if (kind == SurfaceKind.Default && layer.diffuseTexture != null) kind = FromName(layer.diffuseTexture.name);
        return kind;
    }
}
