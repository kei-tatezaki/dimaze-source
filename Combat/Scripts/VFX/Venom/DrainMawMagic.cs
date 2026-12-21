using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スペルイーターの時間の仮組みで、いろいろな魔法を吸わせる（構図・動画専用。ゲームには使わない）。
///
/// 2026-11-04 10:44 本人「いろいろ魔法吸わせてみて欲しい。魔法壁とか」
/// 2026-11-04 11:09 本人「スペルイーターに触れた瞬間魔法がそのまま止まって、その場で粒になるようにして？今急に消えるし、粒が少なすぎる」
///   → 触れた瞬間（DrainMawAnim.tBite）に魔法はその場で止まる。噛まれた所から順に崩れて大量の粒にほどけ、
///     粒は一瞬ふわっと散ってから、渦を巻いて口へ吸い込まれる。止まった魔法の本体は、粒が抜けた分だけ薄く・小さくなる。
///   Fire   火球: 炎の動きごと止まる（演出プレハブは撮る側が止める）。球の中から粒 700
///   Ice    氷槍: その場で止まった青い結晶が、先から粒 400 にほどける
///   Wall   魔法壁: 噛んだ魔法陣から外へ崩れる（膜の _Dissolve）。崩れの縁から粒 1600
///   Beam   ビーム: 触れた瞬間に流れが止まり、先から元へ向かって崩れる。粒 900
///   Circle ゴロツキの魔法陣（風）: 回転が止まり、真ん中から外へ崩れる。粒 900
/// </summary>
public static class DrainMawMagic
{
    public enum Kind { Fire, Ice, Wall, Beam, Circle }

    /// <summary>ゲームで使うとき（SpellEaterVisual）: 飲んだ物の色で粒を塗る。null なら種類ごとの色。</summary>
    public static Color? ColorOverride;
    /// <summary>火の玉の大きさの倍率（取得演出の妖精ひと口で小さくする）。</summary>
    public static float SizeScale = 1f;

    public static Color ColorOf(Kind k)
    {
        if (ColorOverride.HasValue) return ColorOverride.Value;
        switch (k)
        {
            case Kind.Ice: return new Color(0.35f, 0.8f, 1.35f, 1f);
            case Kind.Wall: return new Color(0.45f, 0.95f, 1.6f, 1f);
            case Kind.Beam: return new Color(1.5f, 0.22f, 0.18f, 1f);
            case Kind.Circle: return new Color(0.45f, 1.35f, 0.75f, 1f);
            default: return new Color(1f, 0.45f, 0.1f, 1f);
        }
    }

    /// <summary>止まった魔法の本体の残り（1=まるごと、0=全部粒になった）。撮る側が火球のプレハブの大きさに使う。</summary>
    /// <summary>
    /// 11/04 11:24 本人「掴みの演出が地味すぎる気がする。全然絡み取ってない」
    /// → 触れて止まった魔法に触手が巻きついて掴み、締め上げて砕く。粒になり始めるのは締め始め（tCrush）から。
    /// </summary>
    public const float tCrush = 0.45f;

    public static float BodyRemain(Kind k, float t)
    {
        if (t < tCrush) return 1f;
        return 1f - Mathf.Clamp01((t - tCrush) / Mathf.Max(0.01f, Disintegrate(k)));
    }

    /// <summary>崩れきるまでの秒数。</summary>
    static float Disintegrate(Kind k)
    {
        switch (k)
        {
            case Kind.Wall: return 0.3f;
            case Kind.Beam: return 0.3f;
            case Kind.Circle: return 0.22f;
            case Kind.Ice: return 0.18f;
            default: return 0.22f;
        }
    }

    static int Count(Kind k)
    {
        switch (k)
        {
            case Kind.Wall: return 1600;
            case Kind.Beam: return 900;
            case Kind.Circle: return 900;
            case Kind.Ice: return 400;
            default: return 700;
        }
    }

    static Mesh s_quad;
    static readonly Dictionary<string, Material> s_mats = new Dictionary<string, Material>();
    static Material s_wall;

    static Mesh Quad()
    {
        if (s_quad != null) return s_quad;
        s_quad = new Mesh { hideFlags = HideFlags.DontSave };
        s_quad.SetVertices(new List<Vector3> { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0) });
        s_quad.SetUVs(0, new List<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
        s_quad.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
        s_quad.RecalculateNormals(); s_quad.RecalculateBounds();
        return s_quad;
    }

    /// <summary>魔法陣のスタイル（MagicCircleStyle）の層を、板として描く。</summary>
    public static void DrawCircle(Transform parent, MagicCircleStyle style, Vector3 center, Vector3 normal, Vector3 up, float spinT, float scale, float squash, float bright)
    {
        if (style == null || style.material == null) return;
        Quaternion baseRot = Quaternion.LookRotation(-normal, up);
        int li = 0;
        foreach (var l in style.layers)
        {
            if (l.texture == null) continue;
            string key = style.name + "/" + l.texture.name;
            if (!s_mats.TryGetValue(key, out var m) || m == null)
            {
                m = new Material(style.material) { hideFlags = HideFlags.DontSave };
                m.SetTexture("_BaseMap", l.texture);
                s_mats[key] = m;
            }
            var c = style.baseColor * l.tint * (l.alpha * bright); c.a = Mathf.Clamp01(l.alpha * bright);
            m.SetColor("_BaseColor", c);
            var go = DrainMawConcept.MeshObj(parent, "circleLayer", Quad(), m);
            go.transform.position = center + normal * (0.004f * li);
            go.transform.rotation = baseRot * Quaternion.Euler(0, 0, l.spinDegreesPerSecond * spinT);
            float d = style.radius * 2f * l.scale * scale;
            go.transform.localScale = new Vector3(d * squash, d, 1f);
            li++;
        }
    }

    static float Seg(float t, float a, float b) => Mathf.Clamp01((t - a) / (b - a));
    static float EOut(float x) { x = Mathf.Clamp01(x); return 1f - (1f - x) * (1f - x) * (1f - x); }
    static float EIn(float x) { x = Mathf.Clamp01(x); return x * x * x; }
    static float EInOut(float x) { x = Mathf.Clamp01(x); return x < 0.5f ? 4f * x * x * x : 1f - Mathf.Pow(-2f * x + 2f, 3f) / 2f; }

    // ---------------------------------------------------------------- 粒
    struct Grain { public Vector3 p0; public float release; public Vector3 kick; public float fly; public float size; public int bin; public float swirl; public Vector3 tgt; }
    static readonly List<Vector3>[] s_v = { new List<Vector3>(), new List<Vector3>(), new List<Vector3>() };
    static readonly List<int>[] s_i = { new List<int>(), new List<int>(), new List<int>() };

    static void AddOcta(int bin, Vector3 c, float s, int seed)
    {
        var v = s_v[bin]; var ix = s_i[bin];
        int b = v.Count;
        Quaternion r = Quaternion.Euler(seed * 37f, seed * 71f, seed * 13f);
        v.Add(c + r * Vector3.right * s); v.Add(c - r * Vector3.right * s);
        v.Add(c + r * Vector3.up * s); v.Add(c - r * Vector3.up * s);
        v.Add(c + r * Vector3.forward * s); v.Add(c - r * Vector3.forward * s);
        int[] f = { 0, 2, 4, 2, 1, 4, 1, 3, 4, 3, 0, 4, 2, 0, 5, 1, 2, 5, 3, 1, 5, 0, 3, 5 };
        foreach (var k in f) ix.Add(b + k);
    }

    static Material BinMat(Kind kind, int bin)
    {
        string key = "grain/" + kind + "/" + bin;
        if (s_mats.TryGetValue(key, out var m) && m != null) return m;
        Color col = ColorOf(kind);
        Color c = bin == 0 ? col * 1.1f : bin == 1 ? col * 1.9f : Color.Lerp(col, Color.white, 0.55f) * 2.4f;
        c.a = 1f;
        m = DrainMawConcept.GlowMat(c);
        s_mats[key] = m;
        return m;
    }

    /// <summary>粒を全部まとめて 3 つのメッシュ（明るさ 3 段）にして出す。</summary>
    static void EmitGrains(Transform tr, Kind kind, float t, Vector3 mouth, System.Func<System.Random, int, Grain> make, int count = -1)
    {
        for (int b = 0; b < 3; b++) { s_v[b].Clear(); s_i[b].Clear(); }
        var rnd = new System.Random(1234 + (int)kind * 17 + (count > 0 ? 991 : 0));
        int n = count > 0 ? count : Count(kind);
        for (int i = 0; i < n; i++)
        {
            var g = make(rnd, i);
            // どの粒も、巻きついて締め終わる前（tWrapEnd の少し前）には口に入りきる
            float latest = DrainMawAnim.tWrapEnd - 0.04f;
            if (g.release > latest - 0.15f) g.release = latest - 0.15f;
            g.fly = Mathf.Min(g.fly, latest - g.release - 0.07f);
            float age = t - g.release;
            if (age < 0f) continue;
            const float kickT = 0.07f;
            Vector3 p;
            float sz = g.size;
            if (age < kickT)
            {
                p = g.p0 + g.kick * EOut(age / kickT);   // ほどけて一瞬ふわっと散る
            }
            else
            {
                float u = (age - kickT) / g.fly;
                if (u >= 1f) continue;   // 口に入った
                Vector3 a = g.p0 + g.kick;
                Vector3 end = mouth + g.tgt;
                Vector3 axis = (end - a); float dist = axis.magnitude; axis = dist > 1e-4f ? axis / dist : Vector3.forward;
                Vector3 side = Vector3.Cross(axis, Vector3.up); if (side.sqrMagnitude < 1e-4f) side = Vector3.right; side.Normalize();
                Vector3 up = Vector3.Cross(side, axis);
                float e = u * u * (3f - 2f * u) * 0.35f + EIn(u) * 0.65f;   // ゆっくり動き出して一気に吸われる
                float ang = g.swirl * u * Mathf.PI * 2f;
                float rad = Mathf.Min(0.35f, dist * 0.25f) * Mathf.Sin(Mathf.PI * u);
                p = Vector3.Lerp(a, end, e) + (side * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * rad;
                sz *= Mathf.Lerp(1f, 0.35f, u);
            }
            AddOcta(g.bin, p, sz, i);
        }
        for (int b = 0; b < 3; b++)
        {
            if (s_v[b].Count == 0) continue;
            var m = DrainMawConcept.Tmp(new Mesh { hideFlags = HideFlags.DontSave, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 });
            m.SetVertices(s_v[b]); m.SetTriangles(s_i[b], 0); m.RecalculateBounds();
            DrainMawConcept.MeshObj(tr, "grains" + b, m, BinMat(kind, b));
        }
    }

    static Vector3 RandDir(System.Random r)
    {
        Vector3 d;
        do { d = new Vector3((float)r.NextDouble() * 2f - 1f, (float)r.NextDouble() * 2f - 1f, (float)r.NextDouble() * 2f - 1f); } while (d.sqrMagnitude > 1f || d.sqrMagnitude < 1e-4f);
        return d.normalized;
    }

    static Grain Basic(System.Random r, Vector3 p0, float release, float sizeMul)
    {
        return new Grain
        {
            p0 = p0, release = release,
            kick = RandDir(r) * (0.03f + 0.09f * (float)r.NextDouble()),
            fly = 0.16f + 0.24f * (float)r.NextDouble(),
            size = (0.013f + 0.022f * (float)r.NextDouble()) * sizeMul,
            bin = r.NextDouble() < 0.5 ? 0 : (r.NextDouble() < 0.75 ? 1 : 2),
            swirl = (r.NextDouble() < 0.5 ? -1f : 1f) * (0.4f + 0.6f * (float)r.NextDouble()),
            tgt = RandDir(r) * 0.06f,
        };
    }

    // ---------------------------------------------------------------- 掴む触手
    const int GrabN = 14;
    const int GrabPts = 30;

    /// <summary>球（火球・氷）に巻きつく道: 口側の付け根から反対側まで、らせんで turns 周。締め sq で縮む。</summary>
    static List<Vector3> SpherePath(Vector3 c, float R, Vector3 axis, float a0, float dirS, float sq, float turns)
    {
        var pts = new List<Vector3>();
        Vector3 r0 = Vector3.Cross(Vector3.up, axis).normalized, u0 = Vector3.Cross(axis, r0);
        float rr = R * (1.08f - 0.25f * sq);
        for (int q = 0; q < GrabPts; q++)
        {
            float s1 = q / (float)(GrabPts - 1);
            float lat = Mathf.Lerp(-72f, 78f, s1) * Mathf.Deg2Rad;
            float lon = a0 + dirS * turns * Mathf.PI * 2f * s1;
            Vector3 rad = r0 * Mathf.Cos(lon) + u0 * Mathf.Sin(lon);
            pts.Add(c + (rad * Mathf.Cos(lat) + axis * Mathf.Sin(lat)) * rr * (1f + 0.05f * Mathf.Sin(s1 * 17f + a0 * 3f)));
        }
        return pts;
    }

    /// <summary>
    /// 掴む触手 14 本。口の縁から伸び、target(k, 角度, 回る向き, 締め) の道に沿って巻きつく。
    ///   0.28〜0.42 秒: 伸びて巻きつく（1 本ずつずれる。噛む前から獲物へ飛びつく）
    ///   0.45〜0.75 秒: 締める（Squeeze、3 回ぎゅっと）。道が縮み、魔法が砕けて粒になる
    ///   0.58〜0.82 秒: 粒と一緒に口の中へ引き込まれる（花びらが閉じるのと同時。先から縮み、口の中心へ寄る）
    ///   （OpenGrab=false のときは前の動き: つぼみに巻きついた形へ寄り、引き戻しでしまわれる）
    /// </summary>
    static void Grab(Transform tr, Kind kind, float t, DrainMawConcept.Frame rest, System.Func<int, float, float, float, List<Vector3>> target,
        int count = GrabN, float reach0 = 0.28f, float reach1 = 0.42f, float angOfs = 0f)
    {
        bool open = DrainMawAnim.OpenGrab;
        if (t < 0.27f || t > (open ? DrainMawAnim.tShut1 + 0.02f : DrainMawAnim.tPullEnd)) return;
        Vector3 mouth = DrainMawAnim.LastMouth, f = DrainMawAnim.LastMouthF;
        Vector3 r = Vector3.Cross(Vector3.up, f).normalized, u = Vector3.Cross(f, r);
        float rimR = DrainMawAnim.LastRimR;
        float sq = DrainMawAnim.Squeeze(t);
        float contract = open ? 0f : EInOut(Seg(t, 0.70f, DrainMawAnim.tWrapEnd));
        float retract = open ? EInOut(Seg(t, DrainMawAnim.tShut0, DrainMawAnim.tShut1)) : EIn(Seg(t, DrainMawAnim.tWiggleEnd, DrainMawAnim.tPullEnd));
        Vector3 gullet = mouth - f * 0.04f;
        for (int k = 0; k < count; k++)
        {
            float lag = (k % 5) * 0.011f + Mathf.Repeat(k * 0.381f, 1f) * 0.02f;
            float reach = EOut(Seg(t, reach0 + lag, reach1 + lag));
            if (reach < 0.02f) continue;
            float a0 = angOfs + k * Mathf.PI * 2f / count + 0.13f * Mathf.Sin(k * 2.3f);
            float dirS = (k % 2 == 0) ? 1f : -1f;
            Vector3 radial = r * Mathf.Cos(a0) + u * Mathf.Sin(a0);
            Vector3 root = mouth + radial * rimR * 0.95f - f * 0.02f;
            var path = target(k, a0, dirS, sq);
            if (contract > 0.001f)
            {
                var bud = SpherePath(mouth + f * 0.16f, 0.27f, f, a0, dirS, sq, 1.1f);
                for (int q = 0; q < path.Count; q++) path[q] = Vector3.Lerp(path[q], bud[q], contract);
            }
            // 付け根 → 道の始まりへの橋（少し外へふくらむ）
            var pts = new List<Vector3> { root };
            Vector3 p0 = path[0];
            for (int q = 1; q <= 4; q++)
            {
                float s1 = q / 5f;
                pts.Add(Vector3.Lerp(root, p0, s1) + radial * 0.12f * Mathf.Sin(Mathf.PI * s1) * (1f - contract));
            }
            pts.AddRange(path);
            // 引き込まれる間は、道全体が口の奥へ寄る（先ほど強く）
            if (open && retract > 0.001f)
                for (int q = 1; q < pts.Count; q++) pts[q] = Vector3.Lerp(pts[q], gullet, retract * (0.35f + 0.5f * q / (float)pts.Count));
            // 伸びている途中・しまう途中は先を切る。暴れる揺れ（締めている間）
            float lenK = reach * (1f - retract);
            int n = Mathf.Max(2, Mathf.CeilToInt(pts.Count * lenK));
            pts = pts.GetRange(0, Mathf.Min(n, pts.Count));
            for (int q = 1; q < pts.Count; q++)
            {
                float w = q / (float)pts.Count;
                pts[q] += (r * Mathf.Sin(t * 40f + k * 1.7f + q * 0.5f) + u * Mathf.Cos(t * 33f + k + q * 0.4f)) * 0.012f * w * (1f - contract);
            }
            float thick = (k % 3 == 0 ? 1.35f : 1f) * (1f + 0.25f * sq);
            DrainMawConcept.MeshObj(tr, "grabTendril", DrainMawConcept.Tube(pts, s1 => Mathf.Lerp(0.03f, 0.01f, s1) * thick, 6), DrainMawConcept.Body);
        }
    }

    // ---------------------------------------------------------------- ビームをよじ登る触手
    /// <summary>撮る側が入れる実時間（DrainMawAnim の時間を止め気味にしている間も進む）。</summary>
    public static float RealT;
    /// <summary>ビームの太さ（光の外側の半径 m）。11/04 13:10 本人「ビームもっと太くしよう」0.075 → 0.18。</summary>
    public static float BeamR = 0.18f;
    /// <summary>
    /// 11/04 13:17 本人（絵付き）「もっとこんな感じに発動地点は小さくして。ビームっぽさを出そう」
    /// 照射元では細く（BeamR0）、当たる側へ向かって広がる（BeamR1）。x: 0=照射元 1=当たる所。
    /// </summary>
    /// 13:35 本人「いやだんだん伸びるんじゃない。円柱の根元に半球をつけた感じ」→ 太さは一定（BeamR1）の円柱で、照射元の側の端を半球で丸める。
    public static float BeamR0 = 0.24f, BeamR1 = 0.24f;
    public static float BeamRadius(float x) => BeamR1;

    /// <summary>ビーム 1 層: 根元（照射元の側）に半球、そこから head まで円柱。rad に点ごとの半径。</summary>
    static List<Vector3> BeamShape(Vector3 root, Vector3 head, float R, List<float> rad)
    {
        var pts = new List<Vector3>(); rad.Clear();
        Vector3 bd = (head - root); float len = bd.magnitude; bd = len > 1e-4f ? bd / len : Vector3.forward;
        const int Cap = 9, Cyl = 14;
        for (int q = 0; q < Cap; q++)
        {
            float ph = Mathf.Lerp(0.06f, Mathf.PI * 0.5f, q / (float)(Cap - 1));
            pts.Add(root - bd * (R * Mathf.Cos(ph))); rad.Add(R * Mathf.Sin(ph));
        }
        for (int q = 1; q < Cyl; q++) { pts.Add(Vector3.Lerp(root, head, q / (float)(Cyl - 1))); rad.Add(R); }
        return pts;
    }

    static void BeamClimb(Transform tr, float t, float T, Vector3 bite, Vector3 src, float circR)
    {
        if (T < 0.36f || t > DrainMawAnim.tShut1 + 0.02f) return;
        Vector3 mouth = DrainMawAnim.LastMouth, f = DrainMawAnim.LastMouthF;
        Vector3 r = Vector3.Cross(Vector3.up, f).normalized, u = Vector3.Cross(f, r);
        float rimR = DrainMawAnim.LastRimR;
        float sq = DrainMawAnim.Squeeze(t);
        float retract = EInOut(Seg(t, DrainMawAnim.tShut0, DrainMawAnim.tShut1));
        Vector3 bdir = (src - bite); float L = bdir.magnitude; bdir /= L;
        Vector3 bR = Vector3.Cross(bdir, Vector3.up).normalized, bU = Vector3.Cross(bR, bdir);
        const int N = 6, H = 120, W = 36;
        float spin = 7f * Mathf.Min(T, 0.82f);   // 登る間はぐるぐる回る。掴んだら止まる
        for (int k = 0; k < N; k++)
        {
            float lag = k * 0.022f;
            float climb = Mathf.Clamp01((T - (0.37f + lag)) / 0.36f);
            climb = 1f - (1f - climb) * (1f - climb) * 0.5f - 0.5f * (1f - climb);   // 少しずつ勢いが落ちる
            if (T < 0.37f + lag) continue;
            float a0 = k * Mathf.PI * 2f / N;
            float dirS = (k % 2 == 0) ? 1f : -1f;
            Vector3 radial = r * Mathf.Cos(a0) + u * Mathf.Sin(a0);
            var pts = new List<Vector3> { mouth + radial * rimR * 0.95f - f * 0.02f };
            // らせん（ビームの円柱に巻きつく）
            float turns = 5.5f + 0.6f * (k % 3);
            float lonEnd = 0f;
            for (int q = 0; q < H; q++)
            {
                float s1 = q / (float)(H - 1);
                float lon = a0 + dirS * (turns * Mathf.PI * 2f * s1 + spin);
                lonEnd = lon;
                float rb = (BeamRadius(1f - s1) * 1.1f + 0.02f - 0.03f * sq) * (1f + 0.1f * Mathf.Sin(s1 * 31f + k)) * Mathf.Lerp(1.3f, 1f, Mathf.Clamp01(s1 * 12f));
                pts.Add(bite + bdir * (0.05f + (L - 0.05f) * s1) + (bR * Mathf.Cos(lon) + bU * Mathf.Sin(lon)) * rb);
            }
            // 魔法陣の縁へ広がり、縁に沿って回り、裏へ鉤のように回り込む
            for (int q = 1; q <= W; q++)
            {
                float s1 = q / (float)W;
                Vector3 p;
                if (s1 < 0.35f)
                {
                    float e = s1 / 0.35f;
                    float rr = Mathf.Lerp(BeamR0 * 1.1f + 0.02f, circR * 1.04f, EOut(e));
                    float lon = lonEnd + dirS * 0.6f * e;
                    p = src + (bR * Mathf.Cos(lon) + bU * Mathf.Sin(lon)) * rr - bdir * 0.03f * (1f - e);
                }
                else
                {
                    float e = (s1 - 0.35f) / 0.65f;
                    float lon = lonEnd + dirS * (0.6f + 1.3f * e);
                    float rr = circR * (1.04f + 0.04f * Mathf.Sin(e * Mathf.PI) - 0.2f * Mathf.Max(0f, e - 0.7f) / 0.3f);
                    p = src + (bR * Mathf.Cos(lon) + bU * Mathf.Sin(lon)) * rr + bdir * (0.12f * Mathf.Max(0f, e - 0.6f) / 0.4f);
                }
                pts.Add(p);
            }
            float lenK = climb * (1f - retract);
            // 先がまだビームを登っている間は、らせんの途中まで。登りきると縁へ
            int n = Mathf.Clamp(Mathf.CeilToInt(pts.Count * lenK), 2, pts.Count);
            pts = pts.GetRange(0, n);
            // 先がうねる（登っている間）
            float wild = 1f - Seg(T, 0.76f, 0.84f);
            for (int q = Mathf.Max(1, n - 18); q < n; q++)
            {
                float w = (q - (n - 18)) / 18f;
                pts[q] += (bR * Mathf.Sin(T * 45f + k * 1.7f + q * 0.6f) + bU * Mathf.Cos(T * 38f + k + q * 0.5f)) * 0.03f * w * wild;
            }
            float thick = (k % 3 == 0 ? 1.3f : 1f) * (1f + 0.25f * sq);
            DrainMawConcept.MeshObj(tr, "climbTendril", DrainMawConcept.Tube(pts, s1 => Mathf.Lerp(0.03f, 0.013f, s1) * thick, 6), DrainMawConcept.Body);
            // 登っている先の光
            if (climb < 0.999f && n > 2)
            {
                var hc = Color.Lerp(DrainMawAnim.AbsorbColor, new Color(0.8f, 0.3f, 1.6f, 1f), 0.6f); hc.a = 0.6f;
                DrainMawConcept.Halo(tr, pts[n - 1], 0.18f, hc);
            }
        }
    }

    // ---------------------------------------------------------------- 分解中にもう 1 発
    /// <summary>
    /// 11/04 12:03 本人「分解してる途中にまた魔法とかがぶつかったらそれも絡めとるようにしよう」
    /// true: 分解している途中（SecondHit 秒）に火球がもう 1 発、横上から飛んでくる。空いている触手が飛びついて掴み、
    /// 同じように締めて粒にして吸い込む。花びらはそれを吸いきるまで閉じない（撮る側が DrainMawAnim.tShut0 を遅らせる）。
    /// </summary>
    public static bool SecondFire = false;
    public static float SecondHit = 0.52f;
    const float SecondR = 0.3f;

    static Vector3 SecondHitPos(Vector3 bite, Vector3 right, Vector3 toPlayer) => bite + right * 0.75f + Vector3.up * 0.35f + toPlayer * 0.25f;

    static void BuildSecond(Transform tr, float t, DrainMawConcept.Frame rest, Vector3 bite, Vector3 mouth, Vector3 right, Vector3 toPlayer)
    {
        Vector3 H = SecondHitPos(bite, right, toPlayer);
        Vector3 from = H + right * 3.2f + Vector3.up * 1.2f - toPlayer * 2.5f;
        float tStart = SecondHit - 0.3f;
        if (t < tStart) return;
        Color col = ColorOf(Kind.Fire);
        float tC2 = SecondHit + 0.05f, D2 = 0.14f;
        float remain = t < tC2 ? 1f : 1f - Seg(t, tC2, tC2 + D2);
        Vector3 c = t < SecondHit ? Vector3.Lerp(from, H, Seg(t, tStart, SecondHit)) : H;
        if (remain > 0.01f)
        {
            float R = SecondR * Mathf.Lerp(0.25f, 1f, remain);
            var hc = col * 1.4f; hc.a = 0.95f * remain;
            DrainMawConcept.Halo(tr, c, R * 3.4f, hc);
            var wc = Color.Lerp(col, Color.white, 0.6f) * 1.6f; wc.a = remain;
            DrainMawConcept.Halo(tr, c, R * 1.5f, wc);
            // 尾（飛んでいる間）と、まとわりつく炎の舌（止まったら止まる）
            float tt = Mathf.Min(t, SecondHit);
            for (int j = 0; j < 7; j++)
            {
                Vector3 dir = (from - H).normalized;
                Vector3 d2 = Quaternion.AngleAxis(j * 51f + tt * 200f, dir) * Vector3.Cross(dir, Vector3.up).normalized;
                float len = (t < SecondHit ? 0.9f : 0.35f) * (0.6f + 0.4f * Mathf.Sin(j * 2.1f + tt * 30f)) * remain;
                var sp = new List<Vector3> { c + d2 * R * 0.6f, c + d2 * R * 0.8f + dir * len * 0.5f, c + d2 * R * 0.3f + dir * len };
                var fc = col * 1.2f; fc.a = 1f;
                DrainMawConcept.MeshObj(tr, "fire2", DrainMawConcept.Tube(sp, s1 => R * 0.35f * (1f - s1), 5), DrainMawConcept.GlowMat(fc * remain));
            }
        }
        // 当たって止まった閃光
        if (t > SecondHit && t < SecondHit + 0.08f)
        {
            var fl = Color.Lerp(col, Color.white, 0.5f); fl.a = 0.9f * (1f - Seg(t, SecondHit, SecondHit + 0.08f));
            DrainMawConcept.Halo(tr, H, 1.0f, fl);
        }
        // 粒
        EmitGrains(tr, Kind.Fire, t, mouth, (r, i) =>
        {
            Vector3 p = H + RandDir(r) * SecondR * Mathf.Pow((float)r.NextDouble(), 0.5f);
            var g = Basic(r, p, tC2 + D2 * (float)r.NextDouble(), 1f);
            g.fly = Mathf.Min(g.fly, 0.16f);
            return g;
        }, 500);
        // 空いている触手 7 本が、口の右上の縁から飛びつく（火球が着く少し前に反応する）
        Vector3 f0 = DrainMawAnim.LastMouthF;
        Vector3 rr = Vector3.Cross(Vector3.up, f0).normalized, uu = Vector3.Cross(f0, rr);
        Vector3 toH = H - mouth;
        float angH = Mathf.Atan2(Vector3.Dot(toH, uu), Vector3.Dot(toH, rr));
        Grab(tr, Kind.Fire, t, rest, (k, a0, dirS, sq) => SpherePath(H, SecondR * Mathf.Lerp(0.3f, 1f, remain) * 1.1f, (H - mouth).normalized, a0 * 3f, dirS, sq, 1.4f),
            7, SecondHit - 0.06f, SecondHit + 0.06f, angH - 0.9f);
    }

    // ---------------------------------------------------------------- 組み立て
    /// <summary>魔法の側の見た目（t 秒）。rest は構えたときの手の座標系、bite は噛む位置。</summary>
    public static GameObject Build(Kind kind, float t, DrainMawConcept.Frame rest, Vector3 bite)
    {
        var root = new GameObject("DrainMawMagic_" + kind) { hideFlags = HideFlags.DontSave };
        var tr = root.transform;
        Vector3 mouth = DrainMawAnim.LastMouth;
        Vector3 toPlayer = -rest.f;
        Vector3 right = Vector3.Cross(Vector3.up, toPlayer).normalized;
        Color col = ColorOf(kind);
        float tB = DrainMawAnim.tBite;
        float D = Disintegrate(kind);
        float tC = tCrush;
        float remain = BodyRemain(kind, t);

        // 止まった瞬間の小さな閃光（「止まった」を見せる）
        if (t > tB && t < tB + 0.1f)
        {
            float u = Seg(t, tB, tB + 0.1f);
            var hc = Color.Lerp(col, Color.white, 0.5f); hc.a = 0.9f * (1f - u);
            DrainMawConcept.Halo(tr, bite, 0.9f + 0.6f * u, hc);
        }

        switch (kind)
        {
            case Kind.Fire:
            {
                // 火球の中身（球の体積）から粒。口に近い側から先にほどける
                Vector3 c = rest.o + rest.f * DrainMawAnim.FireDist(tB);
                float R = 0.34f * SizeScale;
                EmitGrains(tr, kind, t, mouth, (r, i) =>
                {
                    Vector3 p = c + RandDir(r) * R * Mathf.Pow((float)r.NextDouble(), 0.5f);
                    float front = Mathf.Clamp01(Vector3.Dot(p - c, rest.f) / (2f * R) + 0.5f);   // 手前（口側）＝0
                    return Basic(r, p, tC + D * front * (0.8f + 0.2f * (float)r.NextDouble()), 1f);
                });
                Grab(tr, kind, t, rest, (k, a0, dirS, sq) => SpherePath(rest.o + rest.f * DrainMawAnim.FireDist(Mathf.Min(t, tB)), 0.36f * SizeScale * Mathf.Lerp(0.2f, 1f, remain), rest.f, a0, dirS, sq, 1.3f));
                break;
            }
            case Kind.Ice:
            {
                Vector3 tipAtBite = rest.o + rest.f * DrainMawAnim.FireDist(tB);
                Vector3 back = rest.f;
                // 本体: 飛んでくる → 触れたらその場で止まり、先から欠けていく
                if (remain > 0.01f)
                {
                    Vector3 p = t < tB ? rest.o + rest.f * DrainMawAnim.FireDist(t) : tipAtBite;
                    float cut = 1f - remain;   // 先から欠ける割合
                    var core = Color.Lerp(col, Color.white, 0.35f) * 1.5f; core.a = 1f;
                    Vector3 a = p + back * (0.62f * cut);
                    var pts = new List<Vector3> { a - back * 0.02f, Vector3.Lerp(a, p + back * 0.62f, 0.3f), p + back * 0.62f };
                    DrainMawConcept.MeshObj(tr, "iceSpear", DrainMawConcept.Tube(pts, s => s < 0.3f ? Mathf.Lerp(0.005f, 0.055f, s / 0.3f) : Mathf.Lerp(0.055f, 0.012f, (s - 0.3f) / 0.7f), 6, true), DrainMawConcept.GlowMat(core));
                    if (t < tB)
                    {
                        var tail = col * 0.9f; tail.a = 1f;
                        DrainMawConcept.MeshObj(tr, "iceTrail", DrainMawConcept.Tube(new List<Vector3> { p + back * 0.3f, p + back * 1.3f }, s => Mathf.Lerp(0.03f, 0.002f, s), 6, false), DrainMawConcept.GlowMat(tail));
                    }
                    var hc0 = col; hc0.a = 0.7f * remain;
                    DrainMawConcept.Halo(tr, p + back * 0.25f, 0.55f, hc0);
                }
                EmitGrains(tr, kind, t, mouth, (r, i) =>
                {
                    float s = (float)r.NextDouble();
                    Vector3 p = tipAtBite + back * (0.62f * s) + RandDir(r) * 0.045f * (1f - s * 0.6f);
                    return Basic(r, p, tC + D * s, 0.9f);
                });
                Grab(tr, kind, t, rest, (k, a0, dirS, sq) => SpherePath(rest.o + rest.f * (DrainMawAnim.FireDist(Mathf.Min(t, tB)) + 0.25f), 0.2f * Mathf.Lerp(0.3f, 1f, remain), rest.f, a0, dirS, sq, 1.6f));
                break;
            }
            case Kind.Wall:
            {
                float wW = 3.4f, wH = 2.6f;
                Vector3 floorC = new Vector3(bite.x, 0f, bite.z) + toPlayer * -0.05f;
                Vector3 c = floorC + Vector3.up * (wH * 0.5f);
                float biteY = bite.y;
                // 膜: 噛んだ所から外へ崩れる（シェーダーは真ん中から崩れる作り）
                float dis = Seg(t, tC, tC + D);
                if (dis < 0.999f)
                {
                    if (s_wall == null)
                    {
#if UNITY_EDITOR
                        var wm = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Environment/Dungeon/Gimmicks/MagicWall/M_MagicWall.mat");
                        if (wm != null) s_wall = new Material(wm) { hideFlags = HideFlags.DontSave };
#endif
                    }
                    if (s_wall != null)
                    {
                        s_wall.SetFloat("_Dissolve", dis);
                        if (s_wall.HasProperty("_Pull")) s_wall.SetFloat("_Pull", t < tB ? Seg(t, tB - 0.08f, tB) : 0f);   // 触れたら止まる
                        foreach (var dir in new[] { -toPlayer, toPlayer })
                        {
                            var w = DrainMawConcept.MeshObj(tr, "wall", Quad(), s_wall);
                            w.transform.position = c;
                            w.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                            float shrink = 1f - 0.18f * DrainMawAnim.Squeeze(t);   // 縁から引き寄せられて縮む
                            w.transform.localScale = new Vector3(wW * shrink, wH * shrink, 1f);
                        }
                    }
                }
                // 吸える印の魔法陣: 噛むまで回る。触れたら止まり、真っ先に粒になる
                float cr = t < tC ? 1f : 1f - Seg(t, tC, tC + 0.1f);
                if (cr > 0.01f)
                    DrawCircle(tr, Style("Absorbable"), bite + toPlayer * 0.04f, toPlayer, Vector3.up, Mathf.Min(t, tB), 0.62f, 1f, cr);
                // 粒: 壁一面から。噛んだ所からの距離の順にほどける（膜の崩れと同じ順）
                float maxR = Mathf.Sqrt(wW * wW * 0.25f + Mathf.Max(biteY, wH - biteY) * Mathf.Max(biteY, wH - biteY));
                EmitGrains(tr, kind, t, mouth, (r, i) =>
                {
                    float ox = ((float)r.NextDouble() - 0.5f) * wW, oy = (float)r.NextDouble() * wH;
                    Vector3 p = floorC + right * ox + Vector3.up * oy;
                    float d01 = Mathf.Clamp01(new Vector2(ox, oy - biteY).magnitude / maxR);
                    var g = Basic(r, p, tC + 0.01f + D * d01 * (0.85f + 0.15f * (float)r.NextDouble()), 0.85f);
                    g.fly += 0.18f * d01;   // 遠い粒ほど長く飛ぶ
                    return g;
                });
                // 11/04 12:03 本人「魔法壁なら魔法壁全体を絡めとる」
                // 触手が噛んだ所から壁の縁まで這い、縁で裏へ回り込んで壁ごと包む。締めると縁を引き寄せ、壁が縮んで崩れる
                Grab(tr, kind, t, rest, (k, a0, dirS, sq) =>
                {
                    var pts = new List<Vector3>();
                    float ang = a0 + 0.12f * Mathf.Sin(k * 1.9f);
                    float cx = Mathf.Cos(ang), cy = Mathf.Sin(ang);
                    // 噛んだ所から、この向きで壁の縁に着くまでの長さ
                    float lx = Mathf.Abs(cx) > 1e-3f ? (wW * 0.5f) / Mathf.Abs(cx) : 99f;
                    float ly = cy > 1e-3f ? (wH - biteY) / cy : (cy < -1e-3f ? biteY / -cy : 99f);
                    float edge = Mathf.Min(lx, ly) * (1f - 0.22f * sq);
                    Vector3 rad = right * cx + Vector3.up * cy;
                    Vector3 side = right * -cy + Vector3.up * cx;
                    Vector3 wallP = new Vector3(bite.x, bite.y, bite.z) + toPlayer * -0.05f;   // 壁の面
                    for (int q = 0; q < GrabPts; q++)
                    {
                        float s1 = q / (float)(GrabPts - 1);
                        Vector3 p;
                        if (s1 < 0.82f)
                        {
                            float e = s1 / 0.82f;
                            float bow = 0.16f * sq * Mathf.Sin(Mathf.PI * e);   // 締めると手前へ引っ張られてたわむ
                            p = wallP + toPlayer * (0.04f + bow) + rad * Mathf.Lerp(0.12f, edge, e) + side * 0.07f * Mathf.Sin(e * 11f + k * 1.3f) * (0.3f + e);
                        }
                        else
                        {
                            // 縁を越えて裏へ回り込み、内側へ鉤のように曲がる
                            float e = (s1 - 0.82f) / 0.18f;
                            float a = e * Mathf.PI;
                            p = wallP + rad * (edge + 0.07f * Mathf.Sin(a) - 0.18f * Mathf.Max(0f, e - 0.6f) / 0.4f) + toPlayer * (0.04f * Mathf.Cos(a) - 0.08f * Mathf.Sin(a) - 0.06f * e);
                        }
                        pts.Add(p);
                    }
                    return pts;
                }, 20, 0.30f, 0.50f);
                break;
            }
            case Kind.Beam:
            {
                // 11/04 12:59 本人「ビームは当たった地点からぐるぐる回転しながらビームの円柱に絡みついて、最後に魔法陣を絡め取って吸収にしたい」
                // 噛んだ所から触手 6 本がらせんで回りながらビームを元までよじ登り（実時間 0.37〜0.8 秒）、照射元の魔法陣の縁を掴む。
                // 締めると魔法陣から先に砕け、ビームは元から口へ向かって崩れて粒が流れ込む。
                // 登る間は撮る側が DrainMawAnim の時間を止め気味にする（DrainMawConceptShoot.StretchH）
                Vector3 src = bite + rest.f * 6.5f + Vector3.up * 0.35f;
                float T = RealT;
                float tFire = 0.12f;
                var lStyle = Style("LaserEnemy");
                float circR = (lStyle != null ? lStyle.radius : 1f) * 0.3f;   // 13:17「発動地点は小さく」0.6→0.3
                float grabbed = Seg(T, 0.74f, 0.84f);                      // 触手が魔法陣に掛かった
                float circCrush = Seg(t, tC, tC + 0.12f);                  // 魔法陣が砕ける
                float cAlpha = (t < tFire ? Seg(t, 0f, tFire) : 1f) * (1f - circCrush);
                if (cAlpha > 0.01f)
                    DrawCircle(tr, lStyle, src, toPlayer, Vector3.up, Mathf.Min(t, tB), 0.3f * (1f - 0.22f * grabbed) * Mathf.Lerp(1f, 0.5f, circCrush), 1f, cAlpha);
                if (t > tFire)
                {
                    // 触れる前: 先が噛む所へ伸びる。触れた後: 流れが止まる。締めると元（魔法陣の側）から口へ向かって崩れる
                    Vector3 head = t < tB ? Vector3.Lerp(src, bite, EOut(Seg(t, tFire, tB))) : bite;
                    float gone = t < tC + 0.06f ? 0f : Seg(t, tC + 0.06f, tC + D);
                    Vector3 from = Vector3.Lerp(src, bite, gone);
                    if (gone < 0.999f)
                    {
                        float pulse = t < tB ? 1f + 0.12f * Mathf.Sin(t * 70f) : 1f;   // 止まったら脈も止まる
                        float xHead = t < tB ? EOut(Seg(t, tFire, tB)) : 1f;
                        float xFrom = gone;
                        Vector3 bd0 = (bite - src).normalized;
                        // 半球の後ろの端が照射元の魔法陣に着く位置から始まる
                        Vector3 rootP = Vector3.Lerp(src + bd0 * BeamR1, bite, xFrom);
                        Vector3 headP = Vector3.Lerp(src, bite, Mathf.Max(xHead, xFrom + 0.001f));
                        if (Vector3.Dot(headP - rootP, bd0) < 0.02f) headP = rootP + bd0 * 0.02f;
                        float fade = 1f - 0.3f * gone;
                        var outer = col * 0.55f * fade; outer.a = 1f;
                        var glow = col * 1.3f * fade; glow.a = 1f;
                        var core = Color.Lerp(col, Color.white, 0.6f) * 2.2f * fade; core.a = 1f;
                        // 外側のにじみ・光・芯の 3 層。どれも根元が半球で丸い円柱
                        var radL = new List<float>();
                        foreach (var layer in new[] { new Vector3(1.4f, 12, 0), new Vector3(1f, 12, 1), new Vector3(0.42f, 8, 2) })
                        {
                            var bp = BeamShape(rootP, headP, BeamR1 * layer.x * pulse, radL);
                            var rl = new List<float>(radL);
                            var m = DrainMawConcept.Tube(bp, s1 => rl[Mathf.Clamp(Mathf.RoundToInt(s1 * (rl.Count - 1)), 0, rl.Count - 1)], (int)layer.y, false);
                            DrainMawConcept.MeshObj(tr, layer.z == 0 ? "beamOuter" : layer.z == 1 ? "beamGlow" : "beamCore", m, DrainMawConcept.GlowMat(layer.z == 0 ? outer : layer.z == 1 ? glow : core));
                        }
                        // 流れる光の輪（照射元から当たる側へ。触れたらその場で止まる）
                        float flowT = Mathf.Min(t, tB);
                        for (int q = 0; q < 9; q++)
                        {
                            float x = Mathf.Repeat(q / 9f + flowT * 2.6f, 1f);
                            if (x < xFrom || x > xHead) continue;
                            var rc = Color.Lerp(col, Color.white, 0.4f) * 1.4f * fade * Mathf.Sin(Mathf.PI * x); rc.a = 1f;
                            DrainMawConcept.Ring(tr, Vector3.Lerp(src, bite, x), bd0, BeamRadius(x) * 1.15f, 0.008f + 0.01f * x, rc);
                        }
                        if (t < tB) { var hc2 = col; hc2.a = 0.9f; DrainMawConcept.Halo(tr, headP, 0.4f + BeamR1 * 3f, hc2); }
                        // 照射元の小さな光の点
                        var sc = Color.Lerp(col, Color.white, 0.5f); sc.a = 0.9f * fade;
                        DrainMawConcept.Halo(tr, src, 0.35f, sc);
                    }
                    // ビームの粒: 元に近いほど先にほどける（崩れと同じ順）
                    EmitGrains(tr, kind, t, mouth, (r, i) =>
                    {
                        float s1 = (float)r.NextDouble();   // 0=噛んだ所 1=元
                        Vector3 p = Vector3.Lerp(bite, src, s1) + RandDir(r) * BeamRadius(1f - s1) * 0.9f * (float)r.NextDouble();
                        var g = Basic(r, p, tC + 0.06f + (D - 0.06f) * (1f - s1), 0.9f);
                        g.fly = 0.12f + 0.035f * Vector3.Distance(p, bite) + 0.06f * (float)r.NextDouble();
                        return g;
                    });
                    // 魔法陣の粒（最初に砕ける）
                    Vector3 bd = (src - bite).normalized;
                    Vector3 cR = Vector3.Cross(bd, Vector3.up).normalized, cU = Vector3.Cross(cR, bd);
                    EmitGrains(tr, kind, t, mouth, (r, i) =>
                    {
                        float rr = circR * Mathf.Sqrt((float)r.NextDouble());
                        float a = (float)r.NextDouble() * Mathf.PI * 2f;
                        Vector3 p = src + (cR * Mathf.Cos(a) + cU * Mathf.Sin(a)) * rr * (1f - 0.22f);
                        var g = Basic(r, p, tC + 0.1f * (float)r.NextDouble(), 1f);
                        g.fly = 0.22f + 0.08f * (float)r.NextDouble();
                        return g;
                    }, 350);
                }
                // 噛んだ所を掴む短い触手（ビームの先にらせん）
                Vector3 bdir = (src - bite).normalized;
                Vector3 bR = Vector3.Cross(bdir, Vector3.up).normalized, bU = Vector3.Cross(bR, bdir);
                Grab(tr, kind, t, rest, (k, a0, dirS, sq) =>
                {
                    var pts = new List<Vector3>();
                    for (int q = 0; q < GrabPts; q++)
                    {
                        float s1 = q / (float)(GrabPts - 1);
                        float lon = a0 + dirS * 2.2f * Mathf.PI * 2f * s1;
                        float rb = (BeamRadius(1f - 0.6f / 6.5f * s1) * 1.12f + 0.02f - 0.04f * sq) * (1f + 0.12f * Mathf.Sin(s1 * 13f + k));
                        pts.Add(bite + bdir * (0.6f * s1 + 0.05f * (k % 3)) + (bR * Mathf.Cos(lon) + bU * Mathf.Sin(lon)) * rb);
                    }
                    return pts;
                }, 8);
                BeamClimb(tr, t, T, bite, src, circR * (1f - 0.22f * grabbed));
                break;
            }
            case Kind.Circle:
            {
                // 風の魔法陣: 触れたら回転が止まり、真ん中から外へ崩れて粒になる
                var style = Style("Wind");
                float R = (style != null ? style.radius : 1f) * 0.75f;
                if (remain > 0.01f)
                    DrawCircle(tr, style, bite + toPlayer * 0.02f, toPlayer, Vector3.up, Mathf.Min(t, tB), 0.75f * (1f - 0.3f * DrainMawAnim.Squeeze(t)), 1f, remain);
                EmitGrains(tr, kind, t, mouth, (r, i) =>
                {
                    float rr = R * Mathf.Sqrt((float)r.NextDouble());
                    float a = (float)r.NextDouble() * Mathf.PI * 2f;
                    Vector3 p = bite + (right * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * rr;
                    var g = Basic(r, p, tC + D * (rr / R), 0.9f);
                    g.kick += toPlayer * 0.04f;
                    return g;
                });
                // 触手が魔法陣の縁に掛かり、裏へ回り込んで掴む。締めると縁を引き寄せて畳む
                Grab(tr, kind, t, rest, (k, a0, dirS, sq) =>
                {
                    var pts = new List<Vector3>();
                    float Rr = R * 1.03f * (1f - 0.35f * sq);
                    for (int q = 0; q < GrabPts; q++)
                    {
                        float s1 = q / (float)(GrabPts - 1);
                        float ang = a0 + 0.25f * dirS * s1;
                        Vector3 rad = right * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang);
                        Vector3 p = s1 < 0.7f
                            ? bite + toPlayer * (0.06f * (1f - s1 / 0.7f)) + rad * Mathf.Lerp(0.1f, Rr, s1 / 0.7f)
                            : bite + rad * (Rr * (1f - 0.15f * (s1 - 0.7f) / 0.3f)) - toPlayer * (0.14f * (s1 - 0.7f) / 0.3f);
                        pts.Add(p);
                    }
                    return pts;
                });
                break;
            }
        }
        if (SecondFire) BuildSecond(tr, t, rest, bite, mouth, right, toPlayer);
        return root;
    }

    static readonly Dictionary<string, MagicCircleStyle> s_styles = new Dictionary<string, MagicCircleStyle>();
    static MagicCircleStyle Style(string name)
    {
        if (s_styles.TryGetValue(name, out var s) && s != null) return s;
#if UNITY_EDITOR
        s = UnityEditor.AssetDatabase.LoadAssetAtPath<MagicCircleStyle>("Assets/_Project/RogueAI/Combat/VFX/MagicCircle/Styles/MagicCircle_" + name + ".asset");
#endif
        s_styles[name] = s;
        return s;
    }
}
