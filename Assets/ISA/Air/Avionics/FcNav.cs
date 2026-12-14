// Ported from ISA Flight Core (ISA_FC_Nav.c). GPL-3.0-or-later.
using System.Collections.Generic;
using ISA.Core;
using ISA.World;
using Unity.Mathematics;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>A runway end's ILS and its field's TACAN. Kept in world (double) coordinates: unaffected by origin shifts</summary>
    public class FcStation
    {
        public string name;
        public int channel;      // TACAN, band X
        public int ils;          // hundredths of a megahertz
        public double3 threshold;
        public float heading;    // the way one lands [deg, true]
        public float length;

        public Vector3 Way() => new Vector3(Mathf.Sin(heading * Mathf.Deg2Rad), 0f, Mathf.Cos(heading * Mathf.Deg2Rad));
        public Vector3 Threshold() => WorldSpace.ToLocal(threshold);
        public Vector3 Beacon() => Threshold() + Way() * (length * 0.5f);
    }

    /// <summary>Radio aids, made from the airfields in the scene (RJCB: RWY 35 / 17, TACAN 75X)</summary>
    public static class FcNav
    {
        public const float GLIDE = 3f, TOUCHDOWN = 300f, LOCALIZER_FULL = 2.5f, GLIDE_FULL = 0.7f;
        static readonly List<FcStation> stations = new List<FcStation>();
        static int builtFrom = -1;

        public static List<FcStation> Stations()
        {
            if (builtFrom == Airfield.All.Count) return stations;
            stations.Clear();
            int channel = 75, ils = 11030;
            foreach (Airfield field in Airfield.All)
            {
                if (!field.Ready) return stations;
                for (int end = 0; end < 2; end++)
                {
                    bool north = end == 0;
                    Vector3 a = north ? field.Along : -field.Along;
                    Vector3 p = -a * (field.length * 0.5f);
                    float heading = Mathf.Atan2(a.x, a.z) * Mathf.Rad2Deg;
                    stations.Add(new FcStation
                    {
                        name = field.icao + " RWY " + Mathf.RoundToInt(((heading + 360f) % 360f) / 10f).ToString("00"),
                        channel = channel,
                        ils = ils + end * 80,
                        threshold = new double3(field.Center.x + p.x, field.Elevation, field.Center.z + p.z),
                        heading = heading,
                        length = field.length
                    });
                }
                channel++;
                ils += 200;
            }
            builtFrom = Airfield.All.Count;
            return stations;
        }

        public static FcStation Tacan(int channel, bool bandY)
        {
            if (bandY) return null;
            foreach (var s in Stations()) if (s.channel == channel) return s;
            return null;
        }

        public static FcStation Ils(int frequency)
        {
            foreach (var s in Stations()) if (s.ils == frequency) return s;
            return null;
        }

        /// <summary>How far off the beams a place is. localizer + right of the centre line, glide + above the path [deg]</summary>
        public static bool Beams(FcStation station, Vector3 position, out float localizer, out float glide, out bool glideValid)
        {
            localizer = glide = 0f;
            glideValid = false;
            if (station == null) return false;
            Vector3 way = station.Way();
            Vector3 aside = new Vector3(way.z, 0f, -way.x);
            Vector3 from = position - station.Threshold();
            float along = Vector3.Dot(from, way), across = Vector3.Dot(from, aside);
            float toAerial = station.length - along;
            float far = from.magnitude;
            if (toAerial < 50f || far > 33000f) return false;
            localizer = Mathf.Atan2(across, toAerial) * Mathf.Rad2Deg;
            if (Mathf.Abs(localizer) > 35f) return false;
            float toAim = TOUCHDOWN - along;
            if (toAim > 50f && far < 18500f && Mathf.Abs(localizer) < 8f)
            {
                glide = Mathf.Atan2(from.y, toAim) * Mathf.Rad2Deg - GLIDE;
                glideValid = true;
            }
            return true;
        }
    }
}
