// ISA Flight Core port: one vector canvas for the HUD, the helmet, the MFDs and the DED. GPL-3.0-or-later.
using System.Collections.Generic;
using UnityEngine;

namespace ISA.Air
{
    /// <summary>
    /// 線と文字を溜めて GL の 1 バッチ(QUADS)で描く。文字はストロークフォント(線)なので画面にも RenderTexture にも同じ経路で描ける。
    /// 座標はピクセル、y は下向き(GUI と同じ)。毎フレームのガベージなし(バッファ再利用)。
    /// </summary>
    public class FcCanvas
    {
        // 最適化: 線も塗りも同じ四角形(三角形は頂点を重ねた四角形)にして描く順のまま 1 回の GL.QUADS で描く。
        struct Quad { public Vector2 a, b, c, d; public Color32 colour, far; }   // far: c と d の色(線のふちのぼかし用)
        struct Picture { public int at; public Texture texture; public Rect place; public float alpha; }

        readonly List<Quad> quads = new List<Quad>(4096);
        readonly List<Picture> pictures = new List<Picture>(2);
        public Color32 colour = new Color32(0x40, 0xFF, 0x60, 0xFF);
        /// <summary>光として足す(HUD・ヘルメット: 投影された光は背景を暗くしない。明るい空では薄く見える)</summary>
        public bool additive;
        /// <summary>線のまわりのにじみの幅 [px]。0 でなし</summary>
        public float glow;
        static Material material, picture;

        public int Count => quads.Count;
        public void Clear() { quads.Clear(); pictures.Clear(); }

        public void Line(float ax, float ay, float bx, float by, float width)
        {
            float dx = bx - ax, dy = by - ay, l = Mathf.Sqrt(dx * dx + dy * dy);
            if (l < 0.0001f) { dx = 1f; dy = 0f; } else { dx /= l; dy /= l; }
            // アンチエイリアス: 芯の四角形のまわりに 1px のぼかし(外側で透明)を付ける。細い線は芯なしで濃さを幅に比例させる
            Color32 ink = colour;
            if (width < 1f) ink.a = (byte)(ink.a * Mathf.Max(0.25f, width));
            Color32 clear = ink;
            clear.a = 0;
            float h = Mathf.Max(0f, width * 0.5f - 0.5f), o = h + FEATHER;
            float ux = dx, uy = dy, vx = -dy, vy = dx;
            float hx = ux * h, hy = uy * h;   // square caps so that joints close
            ax -= hx; ay -= hy; bx += hx; by += hy;
            Vector2 a1 = new Vector2(ax + vx * h, ay + vy * h), b1 = new Vector2(bx + vx * h, by + vy * h);
            Vector2 b2 = new Vector2(bx - vx * h, by - vy * h), a2 = new Vector2(ax - vx * h, ay - vy * h);
            float f = FEATHER;
            Vector2 a1o = a1 + new Vector2(vx - ux, vy - uy) * f, b1o = b1 + new Vector2(vx + ux, vy + uy) * f;
            Vector2 b2o = b2 + new Vector2(-vx + ux, -vy + uy) * f, a2o = a2 + new Vector2(-vx - ux, -vy - uy) * f;
            if (glow > 0f)
            {
                // にじみ: 線の中心から外へ薄れる光の帯(先に描いて芯を上に重ねる)
                Color32 haze = ink;
                haze.a = (byte)(ink.a * 0.28f);
                float r = h + glow;
                Vector2 m0 = new Vector2(ax, ay), m1 = new Vector2(bx, by);
                Vector2 s0 = new Vector2(vx * r - ux * glow, vy * r - uy * glow), s1 = new Vector2(vx * r + ux * glow, vy * r + uy * glow);
                quads.Add(new Quad { a = m1, b = m0, c = m0 + s0, d = m1 + s1, colour = haze, far = clear });
                quads.Add(new Quad { a = m0, b = m1, c = m1 - s0, d = m0 - s1, colour = haze, far = clear });
            }
            if (h > 0f) quads.Add(new Quad { a = a1, b = b1, c = b2, d = a2, colour = ink, far = ink });
            quads.Add(new Quad { a = b1, b = a1, c = a1o, d = b1o, colour = ink, far = clear });
            quads.Add(new Quad { a = a2, b = b2, c = b2o, d = a2o, colour = ink, far = clear });
            quads.Add(new Quad { a = a1, b = a2, c = a2o, d = a1o, colour = ink, far = clear });
            quads.Add(new Quad { a = b2, b = b1, c = b1o, d = b2o, colour = ink, far = clear });
        }

        const float FEATHER = 1f;

        public void Triangle(Vector2 a, Vector2 b, Vector2 c) => quads.Add(new Quad { a = a, b = b, c = c, d = c, colour = colour, far = colour });

        public void Quadrangle(Vector2 a, Vector2 b, Vector2 c, Vector2 d) => quads.Add(new Quad { a = a, b = b, c = c, d = d, colour = colour, far = colour });

        public void Fill(float x, float y, float w, float h) =>
            Quadrangle(new Vector2(x, y), new Vector2(x + w, y), new Vector2(x + w, y + h), new Vector2(x, y + h));

        /// <summary>A convex shape, its corners in turn</summary>
        public void Polygon(List<Vector2> corners)
        {
            for (int i = 1; i + 1 < corners.Count; i += 2)
            {
                Vector2 last = i + 2 < corners.Count ? corners[i + 2] : corners[i + 1];
                Quadrangle(corners[0], corners[i], corners[i + 1], last);
            }
        }

        /// <summary>A picture under whatever is drawn after it</summary>
        public void Image(Texture texture, float x, float y, float w, float h, float alpha = 1f)
        {
            if (texture != null) pictures.Add(new Picture { at = quads.Count, texture = texture, place = new Rect(x, y, w, h), alpha = alpha });
        }

        public void Ring(float cx, float cy, float r, float width, int pieces = 24)
        {
            float step = Mathf.PI * 2f / pieces;
            float px = cx + r, py = cy;
            for (int i = 1; i <= pieces; i++)
            {
                float x = cx + Mathf.Cos(i * step) * r, y = cy + Mathf.Sin(i * step) * r;
                Line(px, py, x, y, width);
                px = x; py = y;
            }
        }

        public void Box(float cx, float cy, float hw, float hh, float width)
        {
            Line(cx - hw, cy - hh, cx + hw, cy - hh, width);
            Line(cx + hw, cy - hh, cx + hw, cy + hh, width);
            Line(cx + hw, cy + hh, cx - hw, cy + hh, width);
            Line(cx - hw, cy + hh, cx - hw, cy - hh, width);
        }

        /// <summary>Text centred on y. side 0 begins at x, 0.5 centred, 1 ends there. size: the font size in pixels</summary>
        public void Text(float x, float y, string text, float side, float size, float width = -1f)
        {
            if (string.IsNullOrEmpty(text)) return;
            float high = size * 0.7f, unit = high / 6f;
            if (width < 0f) width = Mathf.Max(1f, size * 0.09f);
            float wide = Width(text, size);
            float left = x - wide * side, baseline = y + high * 0.5f;
            for (int i = 0; i < text.Length; i++)
            {
                string glyph = FcStrokeFont.Glyph(text[i]);
                float ox = left + i * 6f * unit;
                int k = 0;
                while (k < glyph.Length)
                {
                    if (glyph[k] == '|') { k++; continue; }
                    float px = ox + (glyph[k] - '0') * unit, py = baseline - (glyph[k + 1] - '0') * unit;
                    k += 2;
                    while (k < glyph.Length && glyph[k] != '|')
                    {
                        float qx = ox + (glyph[k] - '0') * unit, qy = baseline - (glyph[k + 1] - '0') * unit;
                        Line(px, py, qx, qy, width);
                        px = qx; py = qy;
                        k += 2;
                    }
                }
            }
        }

        public static float Width(string text, float size) => string.IsNullOrEmpty(text) ? 0f : (text.Length * 6f - 2f) * size * 0.7f / 6f;

        static void Prepare()
        {
            if (material != null) return;
            material = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            material.SetInt("_Cull", 0);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
        }

        /// <summary>撮影のとき、画面の大きさの代わりに使う(0 なら画面)</summary>
        public static Vector2Int SizeOverride;
        public static int ScreenWidth => SizeOverride.x > 0 ? SizeOverride.x : Screen.width;
        public static int ScreenHeight => SizeOverride.y > 0 ? SizeOverride.y : Screen.height;

        /// <summary>Draws over what a render texture holds</summary>
        public void DrawOnto(RenderTexture target)
        {
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = target;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, target.width, target.height, 0);
            Flush();
            GL.PopMatrix();
            RenderTexture.active = was;
        }

        /// <summary>Draws onto the screen. Call from OnGUI on Repaint</summary>
        public void DrawScreen()
        {
            if (Event.current != null && Event.current.type != EventType.Repaint) return;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, Screen.width, Screen.height, 0);
            Flush();
            GL.PopMatrix();
        }

        /// <summary>Draws into a render texture, cleared to the background first</summary>
        public void DrawInto(RenderTexture target, Color background)
        {
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = target;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, target.width, target.height, 0);
            GL.Clear(true, true, background);
            Flush();
            GL.PopMatrix();
            RenderTexture.active = was;
        }

        void Flush()
        {
            Prepare();
            int from = 0;
            foreach (Picture p in pictures)
            {
                Run(from, p.at);
                // 映像のアルファは使わず、指定の濃さで重ねる(HDRP の映像はアルファ 0 のことがある)
                if (picture == null) picture = new Material(Shader.Find("Hidden/ISA/FcPicture")) { hideFlags = HideFlags.HideAndDontSave };
                picture.SetFloat("_Alpha", p.alpha);
                Graphics.DrawTexture(p.place, p.texture, picture);
                from = p.at;
            }
            Run(from, quads.Count);
        }

        void Run(int from, int to)
        {
            if (to <= from) return;
            material.SetInt("_DstBlend", (int)(additive ? UnityEngine.Rendering.BlendMode.One : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
            material.SetPass(0);
            GL.Begin(GL.QUADS);
            for (int i = from; i < to; i++)
            {
                Quad q = quads[i];
                GL.Color(q.colour);
                GL.Vertex3(q.a.x, q.a.y, 0f);
                GL.Vertex3(q.b.x, q.b.y, 0f);
                GL.Color(q.far);
                GL.Vertex3(q.c.x, q.c.y, 0f);
                GL.Vertex3(q.d.x, q.d.y, 0f);
            }
            GL.End();
        }
    }

    /// <summary>A small stroke font on a 4 by 6 grid: polylines of "xy" pairs, strokes parted by '|'</summary>
    public static class FcStrokeFont
    {
        static readonly Dictionary<char, string> glyphs = new Dictionary<char, string>
        {
            {'0', "103041453616050110"}, {'1', "152620|1030"}, {'2', "05163645440040"}, {'3', "05163645443313|334241301001"},
            {'4', "360242|3630"}, {'5', "460604344341301001"}, {'6', "3616050110304143341403"}, {'7', "064620"},
            {'8', "13040516364544331302011030414233"}, {'9', "1030414536160503123243"},
            {'A', "000516364540|0343"}, {'B', "00063645443303|3342413000"}, {'C', "4536160501103041"}, {'D', "00062645412000"},
            {'E', "46060040|0333"}, {'F', "460600|0333"}, {'G', "45361605011030414323"}, {'H', "0600|4640|0343"},
            {'I', "1636|2620|1030"}, {'J', "4641301001"}, {'K', "0600|4603|1440"}, {'L', "060040"},
            {'M', "0006234640"}, {'N', "00064046"}, {'O', "103041453616050110"}, {'P', "00063645443303"},
            {'Q', "103041453616050110|2240"}, {'R', "00063645443303|2340"}, {'S', "453616050413334241301001"}, {'T', "0646|2620"},
            {'U', "060110304146"}, {'V', "062046"}, {'W', "0610233046"}, {'X', "0640|0046"}, {'Y', "062346|2320"}, {'Z', "06460040"},
            {'.', "2021"}, {',', "2110"}, {':', "2122|2425"}, {'/', "0046"}, {'-', "0343"}, {'+', "0343|2125"},
            {'*', "1335|1533|2125"}, {'_', "0040"}, {'>', "054301"}, {'<', "450341"}, {'^', "042644"}, {'=', "0242|0444"},
            {'°', "2535362625"}, {'(', "36252130"}, {')', "16252110"}, {'#', "1016|3036|0242|0444"}, {'%', "0046|0616|3040"},
            {'!', "2622|2120"}, {'?', "05163645443323|2120"}, {'\'', "2624"}, {'|', "2026"}, {'"', "1614|3634"},
            {'[', "36262030"}, {']', "16262010"}, {' ', ""}
        };

        public static string Glyph(char c)
        {
            if (glyphs.TryGetValue(c, out string g)) return g;
            return glyphs.TryGetValue(char.ToUpperInvariant(c), out g) ? g : "";
        }
    }
}
