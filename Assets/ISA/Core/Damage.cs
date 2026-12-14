using UnityEngine;

namespace ISA.Core
{
    public enum DamageKind : byte { Kinetic, Explosive, Fire, Collision }

    /// <summary>どの系(歩兵・車両・航空機)でも受けられる被害</summary>
    public interface IWorldDamage
    {
        void ApplyDamage(float damage, Vector3 point, DamageKind kind, int instigator);
    }

    public static class WorldDamage
    {
        /// <summary>IWorldDamage があればそれ、無ければ旧 FPS の TakeDamage(重さ: 5.56mm 胴体 = 1 → damage / 12)</summary>
        public static bool Apply(Component hit, float damage, Vector3 point, DamageKind kind, int instigator = 0)
        {
            if (hit == null || damage <= 0f) return false;
            var r = hit.GetComponentInParent<IWorldDamage>();
            if (r != null) { r.ApplyDamage(damage, point, kind, instigator); return true; }
            hit.SendMessageUpwards("TakeDamage", damage / 12f, SendMessageOptions.DontRequireReceiver);
            return true;
        }
    }
}
