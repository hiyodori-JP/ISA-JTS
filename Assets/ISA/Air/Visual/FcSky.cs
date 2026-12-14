// 空: 時刻と日付から太陽と月を置き(簡略天文計算)、星空を回し、自前の雲(FcClouds)と露出を天気と明るさに合わせる。
using System;
using ISA.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace ISA.Air
{
    public class FcSky : MonoBehaviour
    {
        public static FcSky Instance { get; private set; }

        [Tooltip("地図の中ほど(帯広付近)")] public double latitude = 42.9, longitude = 143.1;
        [Tooltip("地方時の UTC からのずれ [h]")] public double utcOffset = 9.0;
        [Tooltip("空を計算し直す間隔 [s]")] public float interval = 1f;

        const float SUN_LUX = 100000f;
        const float MOON_LUX = 0.5f;      // 満月(実際は 0.25 lx ほど。夜に地形が見える程度に)
        Light sun, moon;
        HDAdditionalLightData sunHd, moonHd;
        Volume volume;
        VolumeProfile profile;
        PhysicallyBasedSky sky;
        Exposure exposure;
        VisualEnvironment environment;
        Cubemap stars;
        float next;
        int seenPreset = -2;
        Fog fog;
        FcCloudLibrary library;
        FcWeatherSetting setting;
        CustomPassVolume passVolume;
        float visibility = 60000f;
        float inside;

        /// <summary>雲の描画の品質(解像度、歩数、影の地図、時間方向の積み重ね)</summary>
        public static FcCloudQuality Quality = FcCloudQuality.High;
        /// <summary>カメラが雲の中にいる度合い 0..1(視界の悪さ)</summary>
        public float InCloud => inside;
        public FcWeatherSetting CurrentWeather => setting;

        public Vector3 SunDirection { get; private set; } = Vector3.up;   // 空の太陽の方向(ワールド)
        public Vector3 MoonDirection { get; private set; } = Vector3.down;
        public float SunAltitude => Mathf.Asin(Mathf.Clamp(SunDirection.y, -1f, 1f)) * Mathf.Rad2Deg;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Instance != null || Object.FindFirstObjectByType<FloatingOrigin>() == null) return;
            if (!(RenderPipelineManager.currentPipeline is HDRenderPipeline) && GraphicsSettings.currentRenderPipeline == null) return;
            new GameObject("FcSky").AddComponent<FcSky>();
        }

        void Awake()
        {
            Instance = this;
            foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { sun = l; break; }
            if (sun == null)
            {
                sun = new GameObject("Sun").AddComponent<Light>();
                sun.type = LightType.Directional;
            }
            sunHd = Hd(sun);
            sun.lightUnit = LightUnit.Lux;
            sun.shadows = LightShadows.Soft;

            moon = new GameObject("Moon").AddComponent<Light>();
            moon.transform.SetParent(transform, false);
            moon.type = LightType.Directional;
            moonHd = Hd(moon);
            moon.lightUnit = LightUnit.Lux;
            moon.color = new Color(0.78f, 0.84f, 1f);
            moonHd.angularDiameter = 0.52f;
            moonHd.celestialBodyShadingSource = HDAdditionalLightData.CelestialBodyShadingSource.Manual;
            moonHd.earthshine = 0.3f;
            moonHd.flareSize = 0f;
            moonHd.flareMultiplier = 0f;

            stars = Stars(512, 7000);
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            sky = profile.Add<PhysicallyBasedSky>();
            sky.spaceEmissionTexture.Override(stars);
            sky.spaceEmissionMultiplier.Override(1f);
            sky.spaceRotation.overrideState = true;
            // 雲は HDRP のものを使わない(自前の FcClouds をカスタムパスで描く)
            environment = profile.Add<VisualEnvironment>();
            environment.cloudType.Override(0);
            fog = profile.Add<Fog>();
            fog.enabled.Override(true);
            fog.meanFreePath.overrideState = true;
            fog.baseHeight.overrideState = true;
            fog.maximumHeight.overrideState = true;
            library = Resources.Load<FcCloudLibrary>(FcCloudLibrary.RESOURCE);
            if (library == null || library.profiles == null || library.profiles.Length == 0) { library = ScriptableObject.CreateInstance<FcCloudLibrary>(); library.Defaults(); }
            FcClouds.Library = library;
            environment.centerMode.Override(VisualEnvironment.PlanetMode.Manual);
            environment.planetCenter.overrideState = true;
            PlaceEarth();
            exposure = profile.Add<Exposure>();
            exposure.mode.Override(ExposureMode.Fixed);
            exposure.fixedExposure.overrideState = true;
            volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 50;
            volume.sharedProfile = profile;
            passVolume = gameObject.AddComponent<CustomPassVolume>();
            passVolume.isGlobal = true;
            passVolume.injectionPoint = CustomPassInjectionPoint.BeforeTransparent;
            passVolume.customPasses.Add(new FcCloudPass { name = "FcClouds" });
            WorldSpace.OriginShifted += Shifted;
            Refresh();
        }

        static HDAdditionalLightData Hd(Light l)
        {
            var hd = l.GetComponent<HDAdditionalLightData>();
            return hd != null ? hd : l.gameObject.AddComponent<HDAdditionalLightData>();
        }

        void Update()
        {
            // 風で雲を流し、雲の中にいるかを見る
            FcClouds.Quality = Quality;
            FcClouds.Advance(Time.deltaTime);
            InCloudUpdate();
            if (Time.time < next) return;
            Refresh();
        }

        /// <summary>今すぐ空を計算し直す(時刻や天気を変えたとき)</summary>
        public void Refresh()
        {
            next = Time.time + interval;
            DateTime utc = Utc();
            double d = (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays;
            double lst = Wrap(280.46061837 + 360.98564736629 * d + longitude);

            // 太陽
            double g = 357.529 + 0.98560028 * d, q = 280.459 + 0.98564736 * d;
            double sunLon = q + 1.915 * Sin(g) + 0.020 * Sin(2 * g);
            Ecliptic(d, sunLon, 0.0, out double sunRa, out double sunDec);
            SunDirection = Horizon(sunRa, sunDec, lst);
            // 月
            double ml = 218.316 + 13.176396 * d, mm = 134.963 + 13.064993 * d, mf = 93.272 + 13.229350 * d;
            Ecliptic(d, ml + 6.289 * Sin(mm), 5.128 * Sin(mf), out double moonRa, out double moonDec);
            MoonDirection = Horizon(moonRa, moonDec, lst);

            float sunAlt = SunAltitude;
            float moonAlt = Mathf.Asin(Mathf.Clamp(MoonDirection.y, -1f, 1f)) * Mathf.Rad2Deg;
            FcWeather.Night = sunAlt < -6f;

            sun.transform.rotation = Quaternion.LookRotation(-SunDirection, Vector3.up);
            float sunUp = Mathf.InverseLerp(-3f, 1f, sunAlt);
            sun.intensity = SUN_LUX * sunUp;
            sun.enabled = sunUp > 0f;
            sunHd.angularDiameter = 0.53f;

            // 月の満ち欠け: 太陽の光の当たる向き(HDRP の Manual: 月の向きのまわりの回転と、太陽との離角)
            moon.transform.rotation = Quaternion.LookRotation(-MoonDirection, Vector3.up);
            Vector3 f = moon.transform.forward, toward = sun.transform.forward;
            float cos = Mathf.Clamp(Vector3.Dot(toward, f), -1f, 1f);
            Vector3 side = toward - f * cos;
            Vector3 w0 = Quaternion.FromToRotation(Vector3.right, f) * Vector3.forward;
            moonHd.moonPhase = Mathf.Acos(cos) / (2f * Mathf.PI);
            moonHd.moonPhaseRotation = side.sqrMagnitude > 1e-8f ? Wrap360(Vector3.SignedAngle(w0, side.normalized, f)) : 0f;
            float lit = (1f - cos) * 0.5f;        // 照らされている割合(満月で 1)
            float moonUp = Mathf.InverseLerp(-2f, 2f, moonAlt);
            moon.intensity = MOON_LUX * lit * moonUp * (1f - Mathf.InverseLerp(-12f, -4f, sunAlt));
            moon.enabled = moonUp > 0f;
            moon.shadows = sun.enabled ? LightShadows.None : LightShadows.Soft;

            // 星: 赤道座標のキューブマップを地平座標に回す
            Quaternion space = Quaternion.LookRotation(Horizon(90.0, 0.0, lst), Horizon(0.0, 90.0, lst));
            sky.spaceRotation.value = space.eulerAngles;

            // 露出: 昼 13.5 EV、日没 11、薄明で下がり、夜は月明かりの分だけ
            float night = -2.5f + 1.5f * lit * moonUp;
            float ev = sunAlt >= 10f ? 13.5f
                : sunAlt >= 0f ? Mathf.Lerp(11f, 13.5f, sunAlt / 10f)
                : sunAlt >= -6f ? Mathf.Lerp(7f, 11f, (sunAlt + 6f) / 6f)
                : sunAlt >= -12f ? Mathf.Lerp(2f, 7f, (sunAlt + 12f) / 6f)
                : Mathf.Lerp(night, 2f, Mathf.InverseLerp(-18f, -12f, sunAlt));
            // 厚い雲の下は暗い(目が慣れる分を見込んで控えめに)
            if (setting != null) ev -= 2f * Mathf.InverseLerp(0.5f, 1f, setting.cloudiness);
            exposure.fixedExposure.value = ev;

            CloudLight(sunAlt, moonAlt);
            Weather();
        }

        /// <summary>天気のプリセット: FcWeather.Preset、無ければ雲の量(FcWeather.Cloud)と雨から選ぶ</summary>
        public static FcWeatherPreset PresetFor(float cover, float rain)
        {
            if (FcWeather.Preset >= 0) return (FcWeatherPreset)FcWeather.Preset;
            if (rain > 0.5f) return FcWeatherPreset.Thunderstorm;
            if (cover > 0.85f) return FcWeatherPreset.Overcast;
            if (cover > 0.5f) return FcWeatherPreset.Cloudy;
            return FcWeatherPreset.Clear;
        }

        void Weather()
        {
            float cover = Mathf.Clamp01(FcWeather.Cloud), rain = Mathf.Clamp01(FcWeather.Rain);
            int preset = (int)PresetFor(cover, rain);
            if (FcWeather.Preset < 0 && cover <= 0.02f && rain <= 0.02f) preset = -1;
            if (preset == seenPreset) return;
            seenPreset = preset;
            setting = preset >= 0 ? library.Preset((FcWeatherPreset)preset) : null;
            if (setting != null && FcWeather.Preset >= 0) { FcWeather.Cloud = setting.cloudiness; FcWeather.Rain = setting.rain; }
            visibility = setting != null ? setting.visibility : 80000f;
            FcClouds.Setting = setting;
        }

        /// <summary>雲を照らす光: 太陽(大気を抜けた色)か月、空の明るさから見積もった環境光</summary>
        void CloudLight(float sunAlt, float moonAlt)
        {
            float sunUp = Mathf.InverseLerp(-4f, 0.5f, sunAlt);   // 雲の高さでは地平線の少し下まで日が当たる
            Color sunC = Transmittance(sunAlt) * (SUN_LUX * sunUp);
            Color moonC = moon.color * (moon.enabled ? moon.intensity : 0f) * Transmittance(moonAlt);
            bool useSun = sunAlt > -4f || moonC.grayscale <= 0f;
            FcClouds.LightDir = useSun ? SunDirection : MoonDirection;
            FcClouds.LightColor = useSun ? sunC : moonC;

            // 空の明るさ(水平面照度 [lx])と色
            float skyLux = SkyLux(sunAlt) + moonC.grayscale * 0.08f;
            Color tint = sunAlt > 10f ? new Color(0.55f, 0.68f, 1f)
                : sunAlt > 0f ? Color.Lerp(new Color(1f, 0.7f, 0.55f), new Color(0.55f, 0.68f, 1f), sunAlt / 10f)
                : sunAlt > -6f ? Color.Lerp(new Color(0.5f, 0.52f, 0.85f), new Color(1f, 0.7f, 0.55f), (sunAlt + 6f) / 6f)
                : new Color(0.5f, 0.58f, 1f);
            float sunOnGround = useSun ? sunC.grayscale * Mathf.Max(0f, SunDirection.y) : 0f;
            FcClouds.AmbientTop = tint * (0.7f * skyLux / Mathf.PI);
            FcClouds.AmbientBottom = new Color(0.62f, 0.62f, 0.6f) * (0.1f * (skyLux + sunOnGround) / Mathf.PI);
            FcClouds.Haze = Color.Lerp(tint, new Color(0.9f, 0.92f, 0.95f), 0.55f) * (skyLux / Mathf.PI * 1.1f);
            FcClouds.GroundShadow = 0.85f;
        }

        /// <summary>大気を通る光の色(エアマス × 消散、雲の高さを見込んで薄め)</summary>
        static Color Transmittance(float altitude)
        {
            float h = Mathf.Max(altitude, -2.5f);
            float m = 1f / (Mathf.Sin(h * Mathf.Deg2Rad) + 0.50572f * Mathf.Pow(h + 6.07995f, -1.6364f));
            m = Mathf.Clamp(m, 1f, 60f);
            return new Color(Mathf.Exp(-0.065f * m), Mathf.Exp(-0.11f * m), Mathf.Exp(-0.21f * m));
        }

        /// <summary>空からの水平面照度 [lx](太陽の高さから、対数で補間)</summary>
        static float SkyLux(float altitude)
        {
            float[] a = { -18f, -12f, -6f, -3f, 0f, 5f, 15f, 40f, 90f };
            float[] lux = { 0.0008f, 0.01f, 3f, 60f, 600f, 4000f, 10000f, 17000f, 22000f };
            if (altitude <= a[0]) return lux[0];
            for (int i = 1; i < a.Length; i++)
                if (altitude <= a[i])
                    return Mathf.Exp(Mathf.Lerp(Mathf.Log(lux[i - 1]), Mathf.Log(lux[i]), (altitude - a[i - 1]) / (a[i] - a[i - 1])));
            return lux[^1];
        }

        /// <summary>カメラを動かした直後に、雲の中かどうかと雲の積み重ねをすぐ合わせる</summary>
        public void SnapInCloud()
        {
            FcClouds.ResetHistory();
            var cam = Camera.main;
            inside = cam != null ? InsideFor(CloudAt(cam.transform.position)) : 0f;
            InCloudUpdate(true);
        }

        /// <summary>シーンの位置の雲の消散係数 [1/m](GPU にその場で問い合わせる)</summary>
        public float CloudAt(Vector3 position) => FcClouds.DensityAt(new[] { position })[0];

        /// <summary>いくつもの位置の雲の消散係数 [1/m]</summary>
        public float[] CloudAt(Vector3[] positions) => FcClouds.DensityAt(positions);

        static float InsideFor(float sigma) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.002f, 0.02f, sigma));

        void InCloudUpdate(bool snap = false)
        {
            var cam = Camera.main;
            if (cam == null || fog == null) return;
            if (!snap)
            {
                float target = FcClouds.Active ? InsideFor(FcClouds.DensityAtCamera) : 0f;
                float rate = target > inside ? 4f : 2f;
                inside = Mathf.MoveTowards(inside, target, rate * Time.deltaTime);
            }
            // 大気のかすみ(雲の中の見え方は雲の描画そのもの)
            var o = WorldSpace.Origin;
            fog.meanFreePath.value = visibility / 3f;
            float sea = (float)-o.y;
            fog.baseHeight.value = sea;
            fog.maximumHeight.value = sea + 3000f;
        }

        /// <summary>原点が動いても、大気と雲が地球(海面 = ワールドの高さ 0)に付いたままになるよう、惑星の中心を置き直す</summary>
        void Shifted(Vector3 delta) => PlaceEarth();

        void PlaceEarth()
        {
            if (environment == null) return;
            var o = WorldSpace.Origin;
            environment.planetCenter.value = new Vector3((float)(-o.x / 1000.0), (float)(-o.y / 1000.0 - environment.planetRadius.value), (float)(-o.z / 1000.0));
        }

        DateTime Utc()
        {
            var day = new DateTime(FcWeather.Year, FcWeather.Month, FcWeather.Day, 0, 0, 0, DateTimeKind.Utc);
            return day.AddSeconds(FcWeather.StartSeconds + Time.time).AddHours(-utcOffset);
        }

        /// <summary>この日のうち、太陽がこの高さ [deg] になる地方時 [s](午後なら日没側)</summary>
        public double TimeOfSunAltitude(float altitude, bool afternoon)
        {
            var day = new DateTime(FcWeather.Year, FcWeather.Month, FcWeather.Day, 0, 0, 0, DateTimeKind.Utc);
            double best = 12 * 3600.0, bestErr = double.MaxValue;
            double from = afternoon ? 12 * 3600.0 : 0.0, to = afternoon ? 24 * 3600.0 : 12 * 3600.0;
            for (double s = from; s < to; s += 60.0)
            {
                DateTime utc = day.AddSeconds(s).AddHours(-utcOffset);
                double d = (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays;
                double lst = Wrap(280.46061837 + 360.98564736629 * d + longitude);
                double g = 357.529 + 0.98560028 * d, q = 280.459 + 0.98564736 * d;
                Ecliptic(d, q + 1.915 * Sin(g) + 0.020 * Sin(2 * g), 0.0, out double ra, out double dec);
                double err = Math.Abs(Mathf.Asin(Horizon(ra, dec, lst).y) * Mathf.Rad2Deg - altitude);
                if (err < bestErr) { bestErr = err; best = s; }
            }
            return best;
        }

        static void Ecliptic(double d, double lon, double lat, out double ra, out double dec)
        {
            double e = 23.439 - 0.00000036 * d;
            double x = Cos(lat) * Cos(lon), y = Cos(lat) * Sin(lon), z = Sin(lat);
            double ye = y * Cos(e) - z * Sin(e), ze = y * Sin(e) + z * Cos(e);
            ra = Math.Atan2(ye, x) * 180.0 / Math.PI;
            dec = Math.Asin(ze) * 180.0 / Math.PI;
        }

        /// <summary>赤経・赤緯 [deg] の方向を、ワールドの向き(+x 東、+y 上、+z 北)で</summary>
        Vector3 Horizon(double ra, double dec, double lst)
        {
            double h = lst - ra, phi = latitude;
            double east = -Cos(dec) * Sin(h);
            double north = Sin(dec) * Cos(phi) - Cos(dec) * Cos(h) * Sin(phi);
            double up = Sin(dec) * Sin(phi) + Cos(dec) * Cos(h) * Cos(phi);
            return new Vector3((float)east, (float)up, (float)north).normalized;
        }

        /// <summary>星空: キューブマップの +y が天の北極、+x が赤経 0h、+z が赤経 6h。天の川を薄く</summary>
        static Cubemap Stars(int size, int count)
        {
            var cube = new Cubemap(size, TextureFormat.RGBAHalf, false) { name = "FcStars", filterMode = FilterMode.Bilinear };
            var faces = new Color[6][];
            for (int i = 0; i < 6; i++) faces[i] = new Color[size * size];
            // 天の川(銀河面: 北銀極 赤経 192.86°, 赤緯 27.13°)
            Vector3 pole = Equatorial(192.86, 27.13);
            for (int face = 0; face < 6; face++)
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        Vector3 dir = FaceDirection(face, (x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                        float b = Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir, pole), -1f, 1f)) * Mathf.Rad2Deg;
                        float band = Mathf.Exp(-b * b / (2f * 9f * 9f));
                        float clump = Mathf.PerlinNoise(dir.x * 6f + dir.z * 3f + 10f, dir.y * 6f + dir.z * 2f + 20f);
                        float glow = 0.012f * band * (0.4f + clump);
                        faces[face][y * size + x] = new Color(glow * 0.9f, glow * 0.95f, glow, 1f);
                    }
            var rnd = new System.Random(1977);
            for (int i = 0; i < count; i++)
            {
                double u = rnd.NextDouble() * 2 - 1, a = rnd.NextDouble() * 2 * Math.PI, r = Math.Sqrt(1 - u * u);
                var dir = new Vector3((float)(r * Math.Cos(a)), (float)u, (float)(r * Math.Sin(a)));
                // 銀河面ほど星が多い
                float b = Mathf.Abs(Vector3.Dot(dir, pole));
                if (rnd.NextDouble() < b * 0.5) continue;
                // 等級: 暗い星ほど多い(1 等ごとにおよそ 3 倍)
                double mag = 6.5 - Math.Log(1 + rnd.NextDouble() * 1500.0, 3.0);
                float bright = (float)(2.5 * Math.Pow(10.0, -0.4 * (mag - 0.0)));
                float t = (float)rnd.NextDouble();
                Color tint = t < 0.15f ? new Color(0.75f, 0.85f, 1f) : t > 0.85f ? new Color(1f, 0.8f, 0.6f) : Color.white;
                Plot(faces, size, dir, tint * bright);
            }
            for (int i = 0; i < 6; i++) cube.SetPixels(faces[i], (CubemapFace)i);
            cube.Apply(false, true);
            return cube;
        }

        static Vector3 Equatorial(double ra, double dec) =>
            new Vector3((float)(Cos(dec) * Cos(ra)), (float)Sin(dec), (float)(Cos(dec) * Sin(ra)));

        // Unity のキューブマップの面の向き(+X,-X,+Y,-Y,+Z,-Z)。u, v は -1..1、v は下向き
        static Vector3 FaceDirection(int face, float u, float v)
        {
            switch (face)
            {
                case 0: return new Vector3(1f, -v, -u).normalized;
                case 1: return new Vector3(-1f, -v, u).normalized;
                case 2: return new Vector3(u, 1f, v).normalized;
                case 3: return new Vector3(u, -1f, -v).normalized;
                case 4: return new Vector3(u, -v, 1f).normalized;
                default: return new Vector3(-u, -v, -1f).normalized;
            }
        }

        static void Plot(Color[][] faces, int size, Vector3 d, Color c)
        {
            Vector3 a = new Vector3(Mathf.Abs(d.x), Mathf.Abs(d.y), Mathf.Abs(d.z));
            int face; float u, v;
            if (a.x >= a.y && a.x >= a.z) { face = d.x > 0 ? 0 : 1; u = d.x > 0 ? -d.z / a.x : d.z / a.x; v = -d.y / a.x; }
            else if (a.y >= a.z) { face = d.y > 0 ? 2 : 3; u = d.x / a.y; v = d.y > 0 ? d.z / a.y : -d.z / a.y; }
            else { face = d.z > 0 ? 4 : 5; u = d.z > 0 ? d.x / a.z : -d.x / a.z; v = -d.y / a.z; }
            int x = Mathf.Clamp((int)((u + 1f) * 0.5f * size), 0, size - 1), y = Mathf.Clamp((int)((v + 1f) * 0.5f * size), 0, size - 1);
            Color[] f = faces[face];
            f[y * size + x] += c;
        }

        static double Sin(double deg) => Math.Sin(deg * Math.PI / 180.0);
        static double Cos(double deg) => Math.Cos(deg * Math.PI / 180.0);
        static double Wrap(double deg) => (deg % 360.0 + 360.0) % 360.0;
        static float Wrap360(float deg) => (deg % 360f + 360f) % 360f;

        void OnDestroy()
        {
            WorldSpace.OriginShifted -= Shifted;
            if (Instance == this) Instance = null;
            if (profile != null) Destroy(profile);
            if (stars != null) Destroy(stars);
            FcClouds.Setting = null;
        }
    }
}
