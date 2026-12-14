// Ported from ISA Flight Core (ISA_FC_Gauges.c). GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>What drives the instruments' moving parts: the order of tools/gen_f16_cockpit.py GAUGE_VALUES</summary>
    public enum Gauge
    {
        KIAS, MACH, RPM, FTIT, NOZZLE, FUEL_FR, FUEL_AL, FUEL_10, FUEL_100, FUEL_1000, FUEL_10000, FUEL_100000,
        FLOW_100, FLOW_1000, FLOW_10000, ROLL, PITCH, HEADING, COUNT
    }

    /// <summary>Needles, dials and drums in the cockpit. 最適化: 値が前回とほぼ同じ計器は姿勢を更新しない</summary>
    public class FcGauges
    {
        readonly CockpitData data;
        readonly List<Transform> models = new List<Transform>();
        readonly float[] seen;

        public FcGauges(Transform owner, CockpitData data)
        {
            this.data = data;
            seen = new float[(int)Gauge.COUNT];
            for (int i = 0; i < seen.Length; i++) seen[i] = float.NaN;
            if (data.gauges == null) return;
            foreach (GaugeData g in data.gauges)
            {
                GameObject model = !string.IsNullOrEmpty(g.model) && FcModels.Has(g.model)
                    ? FcModels.Spawn(g.model, owner, g.pivot, Quaternion.identity) : null;
                models.Add(model != null ? model.transform : null);
            }
            Pose(new float[(int)Gauge.COUNT]);
        }

        /// <summary>values by Gauge</summary>
        public void Pose(float[] values)
        {
            bool any = false;
            for (int v = 0; v < seen.Length; v++)
                if (!(Mathf.Abs(values[v] - seen[v]) < 1e-4f)) { any = true; seen[v] = values[v]; }
            if (!any) return;
            for (int i = 0; i < models.Count; i++)
            {
                Transform model = models[i];
                if (model == null) continue;
                GaugeData g = data.gauges[i];
                Quaternion turn = Quaternion.identity;
                Vector3 at = g.pivot;
                for (int k = g.terms.Count - 1; k >= 0; k--)
                {
                    GaugeTerm term = g.terms[k];
                    float amount = Lookup(term, values[Mathf.Clamp(term.value, 0, values.Length - 1)]);
                    Vector3 axis = term.axis.normalized;
                    if (term.slide) { at += axis * amount; continue; }
                    Quaternion q = Quaternion.AngleAxis(amount, axis);
                    turn = q * turn;
                    at = term.centre + q * (at - term.centre);
                }
                model.SetLocalPositionAndRotation(at, turn);
            }
        }

        static float Lookup(GaugeTerm term, float value)
        {
            List<float> ins = term.@in, outs = term.@out;
            int n = Mathf.Min(ins.Count, outs.Count);
            if (n == 0) return 0f;
            if (value <= ins[0]) return outs[0];
            for (int i = 1; i < n; i++)
            {
                if (value > ins[i]) continue;
                float span = ins[i] - ins[i - 1];
                return span <= 0f ? outs[i] : outs[i - 1] + (outs[i] - outs[i - 1]) * (value - ins[i - 1]) / span;
            }
            return outs[n - 1];
        }

        public void Delete()
        {
            foreach (Transform m in models) if (m != null) FcModels.Release(m.gameObject);
            models.Clear();
        }
    }
}
