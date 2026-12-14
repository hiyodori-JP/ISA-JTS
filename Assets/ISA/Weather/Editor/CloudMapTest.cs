using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ISA.Weather.Editor
{
    public static class CloudMapTest
    {
        public static void Run()
        {
            var cs = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/ISA/Weather/CloudMapGenerator.compute");
            var go = new GameObject("Weather");
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.sharedProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            go.SetActive(false);
            var c = go.AddComponent<DynamicCloudMapController>();
            c.volume = vol;
            c.generator = cs;
            go.SetActive(true);
            c.AddCell(new Vector2(20000, -10000), 6000, 18000, 1f, 1f);
            c.ForceRebake();
            AsyncGPUReadback.WaitAllRequests();
            float sum = 0, mx = 0; int cloudy = 0;
            for (int z = -95000; z <= 95000; z += 5000)
                for (int x = -95000; x <= 95000; x += 5000)
                {
                    Vector4 m = c.SampleMap(new Vector3(x, 0, z));
                    sum += m.x; mx = Mathf.Max(mx, m.x); if (m.x > 0.2f) cloudy++;
                }
            Debug.Log($"[CLOUDTEST] mean {sum / (39 * 39):0.00} max {mx:0.00} cloudy {cloudy}/{39 * 39}");
            Debug.Log($"[CLOUDTEST] cell {c.SampleMap(new Vector3(20000, 0, -10000))} anvil {c.SampleMap(new Vector3(32000, 0, -10000))} edge {c.SampleMap(new Vector3(99000, 0, 0))}");
            Debug.Log($"[CLOUDTEST] density in Cb at 5000m {c.SampleCloudDensity(new Vector3(20000, 5000, -10000)):0.00}, lut cu mid {c.SampleLut(3f / 8f, 0.05f)}");
            Object.DestroyImmediate(go);
        }
    }
}
