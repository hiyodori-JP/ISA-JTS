// Ported from ISA Flight Core (ISA_FC_Math.c). GPL-3.0-or-later (FlightGear-derived parts: GPL-2.0-or-later).
using UnityEngine;

namespace ISA.Air
{
    public static class FcMath
    {
        public const float GRAVITY = 9.80665f;
        public const float SEA_DENSITY = 1.225f;
        public const float SEA_PRESSURE = 101325f;
        /// <summary>World height of the sea (local Unity y), for the air of everything that flies</summary>
        public static float SeaLevel;

        public static Vector3 Cross(Vector3 a, Vector3 b) => Vector3.Cross(a, b);

        /// <summary>0 at and below from, 1 at and above to, linear between</summary>
        public static float Share(float value, float from, float to)
        {
            if (to <= from) return value < from ? 0f : 1f;
            return Mathf.Clamp01((value - from) / (to - from));
        }

        public static float Approach(float value, float target, float step) => value + Mathf.Clamp(target - value, -step, step);

        public static float Lag(float value, float target, float time, float dt)
        {
            if (time <= 0f) return target;
            return value + (target - value) * Mathf.Clamp01(dt / time);
        }

        public static float Sign(float value) => value < 0f ? -1f : 1f;

        public static float AboveSea(float worldHeight) => worldHeight - SeaLevel;

        /// <summary>Standard atmosphere up to 32 km</summary>
        public static void Air(float height, out float density, out float soundSpeed, out float pressure, out float temperature)
        {
            float h = Mathf.Clamp(height, -500f, 32000f);
            if (h <= 11000f)
            {
                temperature = 288.15f - 0.0065f * h;
                pressure = SEA_PRESSURE * Mathf.Pow(temperature / 288.15f, 5.25588f);
            }
            else if (h <= 20000f)
            {
                temperature = 216.65f;
                pressure = 22632.1f * Mathf.Exp(-(h - 11000f) / 6341.62f);
            }
            else
            {
                temperature = 216.65f + 0.001f * (h - 20000f);
                pressure = 5474.89f * Mathf.Pow(temperature / 216.65f, -34.1632f);
            }
            density = pressure / (287.05f * temperature);
            soundSpeed = Mathf.Sqrt(1.4f * 287.05f * temperature);
        }

        public static void Atmosphere(float height, out float density, out float soundSpeed) =>
            Air(height, out density, out soundSpeed, out _, out _);

        /// <summary>Skin friction against its sea level value (Sutherland, turbulent -0.2 power)</summary>
        public static float Friction(float density, float temperature)
        {
            float viscosity = 0.000001458f * Mathf.Pow(temperature, 1.5f) / (temperature + 110.4f);
            float reynolds = density / SEA_DENSITY * 0.000017894f / Mathf.Max(0.000001f, viscosity);
            return Mathf.Clamp(Mathf.Pow(Mathf.Max(reynolds, 0.01f), -0.2f), 0.9f, 2.5f);
        }

        /// <summary>A rocket's thrust against its sea level value</summary>
        public static float Nozzle(float height)
        {
            Air(height, out _, out _, out float pressure, out _);
            return 1f + 0.1f * (1f - pressure / SEA_PRESSURE);
        }

        /// <summary>Compass heading [deg], 0 north (+z), 90 east (+x)</summary>
        public static float Heading(Vector3 direction)
        {
            float heading = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            return heading < 0f ? heading + 360f : heading;
        }
    }
}
