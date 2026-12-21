using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スペルイーターが物を吸い寄せている間、物から口へ流れ込む細い筋（2026-11-19）。
/// 前は物が口へ動くだけで、「吸われている」ことが見えなかった。
/// 吸われている物が、毎コマ <see cref="Pull"/> を呼ぶ。筋はだんだん速くなって口で細く消える。
/// </summary>
public static class SpellEaterSuctionFx
{
    /// <summary>OFF で筋を出さない（前の見た目）。</summary>
    public static bool Enabled = true;
    public static float RatePerSecond = 64f;
    public static float LifeSeconds = 0.3f;
    public static float Width = 0.065f;
    /// <summary>口のまわりの風（物が無くても出る筋）の 1 秒あたりの本数と色。</summary>
    public static float AmbientRatePerSecond = 26f;
    public static Color AmbientColor = new Color(0.86f, 0.62f, 1f);
    public static float SourceRadius = 0.42f;
    public static float SwirlMeters = 0.28f;

    const int Points = 7;
    const int MaxStreaks = 96;

    sealed class Streak
    {
        public LineRenderer lr;
        public Vector3 from, ctrl;
        public Vector3 to;
        public float t, life;
        public Color color;
        public bool live;
    }

    static readonly List<Streak> s_streaks = new List<Streak>();
    static GameObject s_root;
    static Material s_mat;
    static System.Func<Vector3> s_mouth;
    static float s_mouthUntil;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_streaks.Clear();
        s_root = null;
        s_mat = null;
        s_mouth = null;
        s_lockLine = null; s_lockRing = null; s_lockFrom = null; s_lockTo = null; s_lockT = 1f;
        s_rings.Clear();
        s_waits.Clear();   // 呼ばずに捨てる（シーンごと作り直すとき、古い物への参照を残さない）
    }

    /// <summary>
    /// 物が吸われている間、毎コマ呼ぶ。accum は呼ぶ側が持つ端数（出す本数を時間で均すため）。
    /// mouth は口の今の位置（筋の行き先は動く口に付いていく）。
    /// </summary>
    public static void Pull(Vector3 source, System.Func<Vector3> mouth, Color color, float dt, ref float accum)
    {
        if (!Enabled || mouth == null || dt <= 0f)
            return;
        s_mouth = mouth;
        s_mouthUntil = Time.unscaledTime + 0.5f;
        accum += RatePerSecond * dt;
        int n = Mathf.Min(6, (int)accum);
        accum -= n;
        if (n <= 0)
            return;
        Ensure();
        Vector3 m = Mouth(mouth());
        Vector3 axis = m - source;
        float len = axis.magnitude;
        if (len < 0.15f)
            return;
        axis /= len;
        for (int i = 0; i < n; i++)
        {
            Streak s = Take();
            if (s == null)
                return;
            // 物のまわりから出て、少し渦を巻いて口へ
            Vector3 rnd = Random.onUnitSphere;
            Vector3 perp = Vector3.Cross(axis, rnd);
            if (perp.sqrMagnitude < 1e-4f) perp = Vector3.Cross(axis, Vector3.up);
            perp.Normalize();
            s.from = source + rnd * (SourceRadius * Random.Range(0.35f, 1f));
            s.ctrl = Vector3.Lerp(source, m, Random.Range(0.35f, 0.6f)) + perp * (SwirlMeters * Random.Range(0.5f, 1f));
            s.to = m;
            s.t = 0f;
            s.life = LifeSeconds * Random.Range(0.8f, 1.25f) * Mathf.Clamp(len / 2.5f, 0.6f, 1.5f);
            s.color = Color.Lerp(color, Color.white, Random.Range(0.25f, 0.6f));
            s.color.a = 1f;
            s.live = true;   // 絵は Runner が点を入れてから出す
        }
    }

    /// <summary>
    /// 口が開いて何かを吸っている間、毎コマ呼ぶ。口の前の扇から、口へ流れ込む風の筋を出す。
    /// </summary>
    public static void Ambient(System.Func<Vector3> mouth, Vector3 forward, float length, float dt, ref float accum)
    {
        if (!Enabled || mouth == null || dt <= 0f || forward.sqrMagnitude < 1e-4f)
            return;
        s_mouth = mouth;
        s_mouthUntil = Time.unscaledTime + 0.5f;
        accum += AmbientRatePerSecond * dt;
        int n = Mathf.Min(4, (int)accum);
        accum -= n;
        if (n <= 0)
            return;
        Ensure();
        Vector3 m = Mouth(mouth());
        forward.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, forward);
        if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
        side.Normalize();
        Vector3 up = Vector3.Cross(forward, side);
        for (int i = 0; i < n; i++)
        {
            Streak s = Take();
            if (s == null)
                return;
            // 口の前の扇の中のどこかから。遠いほど横に広い
            float d = Random.Range(0.45f, 1f) * length;
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float spread = d * Random.Range(0.12f, 0.42f);
            Vector3 off = (side * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * spread;
            s.from = m + forward * d + off;
            // 渦: 途中で横へふくらむ（口へ向かって巻き込む）
            Vector3 swirl = (side * Mathf.Cos(ang + 1.6f) + up * Mathf.Sin(ang + 1.6f)) * (spread * 0.9f + 0.1f);
            s.ctrl = m + forward * (d * 0.45f) + swirl;
            s.to = m;
            s.t = 0f;
            s.life = LifeSeconds * Random.Range(0.9f, 1.4f) * Mathf.Clamp(d / 2.5f, 0.6f, 1.4f);
            s.color = Color.Lerp(AmbientColor, Color.white, Random.Range(0.1f, 0.5f));
            s.color.a = 0.6f;
            s.live = true;   // 絵は Runner が点を入れてから出す
        }
    }

    // ── 汎用の輪（2026-11-19）──
    const int MaxRings = 12;

    sealed class RingFx
    {
        public LineRenderer lr;
        public System.Func<Vector3> center, normal;
        public float r0, r1, seconds, t, w0, w1, born;
        public Color color;
        public bool live;
    }

    static readonly List<RingFx> s_rings = new List<RingFx>();

    /// <summary>OFF で息の輪（噛んだ後に口から出る輪）を出さない。</summary>
    public static bool BloomPuffEnabled = false;   // 既定 OFF（2026-11-19 批評: 輪が多すぎる・実際のカメラでは見えない）
    public static bool ImplodeWave = false;
    /// <summary>ON: 筋と輪の行き先を、判定の箱の中心ではなく見えている口にする（0.5 m ほどずれていて、顔の横へ吸われて見えた）。</summary>
    public static bool UseVisualMouth = true;
    public static Vector3 Mouth(Vector3 boxCenter) => UseVisualMouth ? SpellEaterVisual.MouthOr(boxCenter) : boxCenter;
    /// <summary>OFF で手元にしまう時の小さな輪を出さない。</summary>
    public static bool RetractPuffEnabled = true;

    /// <summary>HDR の色（最大成分が 1 を超える）を、色相を保ったまま 0〜1 に収める。alpha はそのまま。</summary>
    public static Color Ldr(Color c)
    {
        float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        if (m > 1f) { c.r /= m; c.g /= m; c.b /= m; }
        c.r = Mathf.Max(0f, c.r); c.g = Mathf.Max(0f, c.g); c.b = Mathf.Max(0f, c.b);
        return c;
    }

    /// 輪を 1 つ出す。center は毎コマ呼ばれる（動く物に付いていく）。normal が null ならカメラの方を向く。
    public static void Ring(System.Func<Vector3> center, System.Func<Vector3> normal, float r0, float r1, float seconds, Color color, float width0, float width1)
    {
        if (!Enabled || center == null)
            return;
        Ensure();
        RingFx r = null;
        for (int i = 0; i < s_rings.Count; i++)
            if (!s_rings[i].live) { r = s_rings[i]; break; }
        if (r == null)
        {
            if (s_rings.Count < MaxRings)
            {
                r = new RingFx { lr = NewLine("Ring", RingPoints, true) };
                s_rings.Add(r);
            }
            else
            {
                // 空きが無ければ一番古いものを使い回す
                r = s_rings[0];
                for (int i = 1; i < s_rings.Count; i++)
                    if (s_rings[i].born < r.born) r = s_rings[i];
            }
        }
        r.center = center; r.normal = normal;
        r.r0 = r0; r.r1 = r1; r.seconds = Mathf.Max(0.02f, seconds);
        r.w0 = width0; r.w1 = width1;
        r.color = color;
        r.t = 0f;
        r.born = Time.unscaledTime;
        r.live = true;
        PlaceRing(r);   // 最初の位置を入れてから出す（原点に白い板が 1 コマ出るのを防ぐ・Streak と同じ理由）
        if (!r.lr.enabled) r.lr.enabled = true;
    }

    /// <summary>輪の面の基底（n に垂直な x, y）。狙いの輪と汎用の輪で共通。</summary>
    static void RingBasis(Vector3 n, out Vector3 x, out Vector3 y)
    {
        x = Vector3.Cross(n, Vector3.up);
        if (x.sqrMagnitude < 1e-4f) x = Vector3.right;
        x.Normalize();
        y = Vector3.Cross(n, x);
    }

    static void PlaceRing(RingFx r)
    {
        Vector3 c = r.center();
        Vector3 n;
        if (r.normal != null)
        {
            n = r.normal();
            n = n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.up;
        }
        else
        {
            Camera cam = Camera.main;
            n = cam != null ? (cam.transform.position - c).normalized : Vector3.up;
        }
        Vector3 x, y;
        RingBasis(n, out x, out y);
        float t = Mathf.Clamp01(r.t);
        float rad = Mathf.Lerp(r.r0, r.r1, 1f - (1f - t) * (1f - t));
        for (int i = 0; i < RingPoints; i++)
        {
            float ang = i / (float)RingPoints * Mathf.PI * 2f;
            r.lr.SetPosition(i, c + (x * Mathf.Cos(ang) + y * Mathf.Sin(ang)) * rad);
        }
        Color col = r.color;
        col.a = r.color.a * Mathf.Clamp01(t / 0.1f) * (1f - t * t);   // 出だしは素早く立ち上がり、後半で消える
        r.lr.startColor = r.lr.endColor = col;
        r.lr.widthMultiplier = Mathf.Lerp(r.w0, r.w1, t);
    }

    static void TickRings(float dt)
    {
        for (int i = 0; i < s_rings.Count; i++)
        {
            RingFx r = s_rings[i];
            if (!r.live)
                continue;
            r.t += dt / r.seconds;
            if (r.t >= 1f)
            {
                r.live = false;
                r.lr.enabled = false;
                continue;
            }
            PlaceRing(r);
        }
    }

    // ── 口に入った瞬間 ──
    public static bool ImplodeEnabled = true;

    /// <summary>物が口に入った瞬間に呼ぶ。まわりから口へ短い筋が一斉に落ち、白い輪がすぼまる。</summary>
    public static void Implode(System.Func<Vector3> mouth, Color color)
    {
        if (!Enabled || !ImplodeEnabled || mouth == null)
            return;
        Ensure();
        s_mouth = mouth;
        s_mouthUntil = Time.unscaledTime + 0.5f;
        Vector3 m = Mouth(mouth());
        Color ldr = Ldr(color);
        for (int i = 0; i < 14; i++)
        {
            Streak s = Take();
            if (s == null)
                break;
            Vector3 from = m + Random.onUnitSphere * Random.Range(0.55f, 0.85f);
            s.from = from;
            s.ctrl = (from + m) * 0.5f + Random.insideUnitSphere * 0.12f;
            s.to = m;
            s.t = 0f;
            s.life = Random.Range(0.10f, 0.15f);
            s.color = Color.Lerp(ldr, Color.white, 0.5f);
            s.color.a = 1f;
            s.live = true;   // 絵は Runner が点を入れてから出す
        }
        // 輪は口の所に小さく 1 つだけ（前は判定の箱の中心に大小 2 つ出て、実際のカメラでは顔の横にかかっていた）
        Ring(() => Mouth(mouth()), null, 0.42f, 0.05f, 0.11f, new Color(1f, 1f, 1f, 0.95f), 0.06f, 0.02f);
        Color wave = ldr; wave.a = 0.9f;
        if (ImplodeWave) Ring(() => Mouth(mouth()), null, 0.12f, 0.75f, 0.22f, wave, 0.05f, 0.01f);   // 入った後に小さく広がる波（既定 OFF: 輪が多すぎた）
    }

    // ── ゴクンが手元に着いた瞬間 ──
    public static bool GulpArriveEnabled = true;
    /// <summary>ON: 口に入った瞬間と、ゴクンが手元に着いた瞬間に、体が小さく揺れる。</summary>
    public static bool BodyReactEnabled = true;

    /// <summary>ふくらみが首を下って手元に着いた瞬間（SpellEaterVisual が呼ぶ）。手元で輪が広がる。</summary>
    public static void GulpArrive(System.Func<Vector3> hand, Color color)
    {
        if (!Enabled || !GulpArriveEnabled || hand == null)
            return;
        Color c = Ldr(color); c.a = 0.95f;
        Ring(hand, null, 0.15f, 0.85f, 0.2f, c, 0.09f, 0.01f);
        Ring(hand, null, 0.08f, 0.45f, 0.12f, new Color(1f, 1f, 1f, 0.8f), 0.05f, 0.01f);
    }

    /// <summary>ON: 妖精の回復・魂の力は、ゴクンが手元に着いた瞬間に入る。OFF: 前のまま（妖精は口に入った瞬間、魂は 0.8 秒後）。</summary>
    public static bool GainOnGulp = true;

    sealed class GulpWait
    {
        public System.Action action;
        public float elapsed, minWait, maxWait;
        public bool sawEating;
    }

    static readonly List<GulpWait> s_waits = new List<GulpWait>();

    /// <summary>
    /// 口が食べている途中（噛んでからふくらみが手元に着くまで）なら、着いた瞬間に action を呼ぶ。
    /// 食べていなければ minWait 秒後、長くても maxWait 秒後に必ず呼ぶ。
    /// </summary>
    public static void AfterGulp(System.Action action, float minWait, float maxWait)
    {
        if (action == null)
            return;
        Ensure();
        s_waits.Add(new GulpWait { action = action, minWait = minWait, maxWait = Mathf.Max(minWait, maxWait) });
    }

    static void TickWaits(float dt)
    {
        if (s_waits.Count == 0)
            return;
        bool eating = SpellEaterVisual.AwaitingGulp;
        for (int i = s_waits.Count - 1; i >= 0; i--)
        {
            if (i >= s_waits.Count)
                continue;   // 呼んだ action がリストをいじった時の保険
            GulpWait w = s_waits[i];
            w.elapsed += dt;
            if (eating) w.sawEating = true;
            if (w.elapsed >= w.maxWait || (w.sawEating && !eating) || (!w.sawEating && w.elapsed >= w.minWait))
            {
                s_waits.RemoveAt(i);
                try { w.action(); } catch (System.Exception ex) { Debug.LogException(ex); }
            }
        }
    }

    // ── 狙いの印 ──
    public static float LockSeconds = 0.28f;
    static LineRenderer s_lockLine, s_lockRing;
    static System.Func<Vector3> s_lockFrom, s_lockTo;
    static float s_lockT = 1f;
    const int RingPoints = 28;

    /// <summary>口が物を狙った瞬間に呼ぶ。口から物へ線が一瞬走り、物の上で輪がすぼまる。</summary>
    public static void LockOn(System.Func<Vector3> from, System.Func<Vector3> to)
    {
        if (!Enabled || from == null || to == null)
            return;
        Ensure();
        if (s_lockLine == null)
        {
            s_lockLine = NewLine("LockLine", 2, false);
            s_lockRing = NewLine("LockRing", RingPoints, true);
        }
        s_lockFrom = from;
        s_lockTo = to;
        s_lockT = 0f;
    }

    static LineRenderer NewLine(string name, int points, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(s_root.transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = s_mat;
        lr.useWorldSpace = true;
        lr.positionCount = points;
        lr.loop = loop;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    static void TickLock(float dt)
    {
        if (s_lockLine == null)
            return;
        if (s_lockT >= 1f || s_lockFrom == null || s_lockTo == null)
        {
            if (s_lockLine.enabled) { s_lockLine.enabled = false; s_lockRing.enabled = false; }
            return;
        }
        s_lockT += dt / Mathf.Max(0.05f, LockSeconds);
        float t = Mathf.Clamp01(s_lockT);
        Vector3 a = s_lockFrom(), b = s_lockTo();
        // 線: 口から物へ伸びきって（前半）、細くなって消える（後半）
        float grow = Mathf.Clamp01(t / 0.35f);
        s_lockLine.SetPosition(0, a);
        s_lockLine.SetPosition(1, Vector3.Lerp(a, b, 1f - (1f - grow) * (1f - grow)));
        float fade = 1f - Mathf.Clamp01((t - 0.35f) / 0.65f);
        Color c0 = AmbientColor; c0.a = 0.45f * fade;
        Color c1 = Color.Lerp(AmbientColor, Color.white, 0.6f); c1.a = 0.95f * fade;
        s_lockLine.startColor = c0;
        s_lockLine.endColor = c1;
        s_lockLine.widthMultiplier = Mathf.Lerp(0.12f, 0.04f, t);
        // 輪: 物の上で、カメラの方を向いてすぼまる（2026-11-19 見やすく: 大きく・太く・白く）
        Camera cam = Camera.main;
        Vector3 n = cam != null ? (cam.transform.position - b).normalized : Vector3.up;
        Vector3 x, y;
        RingBasis(n, out x, out y);
        float r = Mathf.Lerp(1.1f, 0.28f, 1f - (1f - t) * (1f - t));
        for (int i = 0; i < RingPoints; i++)
        {
            float ang = i / (float)RingPoints * Mathf.PI * 2f + t * 2.5f;
            s_lockRing.SetPosition(i, b + (x * Mathf.Cos(ang) + y * Mathf.Sin(ang)) * r);
        }
        Color rc = Color.Lerp(AmbientColor, Color.white, 0.8f); rc.a = Mathf.Sin(t * Mathf.PI) * 0.95f;
        s_lockRing.startColor = s_lockRing.endColor = rc;
        s_lockRing.widthMultiplier = Mathf.Lerp(0.085f, 0.035f, t);
        if (!s_lockLine.enabled) { s_lockLine.enabled = true; s_lockRing.enabled = true; }
    }

    static void Ensure()
    {
        if (s_root != null)
            return;
        s_root = new GameObject("SpellEaterSuctionFx");
        Object.DontDestroyOnLoad(s_root);
        s_root.AddComponent<Runner>();
        // 線の材質は SpellEaterRangeRing / MagicStake と同じ Sprites/Default（頂点色の透明が効く）
        s_mat = new Material(Shader.Find("Sprites/Default")) { name = "SpellEaterSuctionFx" };
    }

    static Streak Take()
    {
        for (int i = 0; i < s_streaks.Count; i++)
            if (!s_streaks[i].live)
                return s_streaks[i];
        if (s_streaks.Count >= MaxStreaks)
            return null;
        var go = new GameObject("Streak");
        go.transform.SetParent(s_root.transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = s_mat;
        lr.useWorldSpace = true;
        lr.positionCount = Points;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        // 頭が太く、尾が細い
        lr.widthCurve = new AnimationCurve(new Keyframe(0f, 0.15f), new Keyframe(0.75f, 1f), new Keyframe(1f, 0.35f));
        lr.enabled = false;
        var s = new Streak { lr = lr };
        s_streaks.Add(s);
        return s;
    }

    static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float u)
    {
        float v = 1f - u;
        return v * v * a + 2f * v * u * b + u * u * c;
    }

    sealed class Runner : MonoBehaviour
    {
        void OnDestroy()
        {
            if (s_root == gameObject)
            {
                s_root = null;
                s_streaks.Clear();
                s_lockLine = null; s_lockRing = null;
                s_rings.Clear();
                // 待っている回復・力は捨てずに今入れる（回復が消えないように）
                if (s_waits.Count > 0)
                {
                    var pending = new List<GulpWait>(s_waits);
                    s_waits.Clear();
                    for (int i = 0; i < pending.Count; i++)
                        try { pending[i].action(); } catch (System.Exception ex) { Debug.LogException(ex); }
                }
            }
            if (s_mat != null) Destroy(s_mat);
        }

        void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            TickLock(dt);
            TickRings(dt);
            TickWaits(dt);
            bool mouthLive = s_mouth != null && Time.unscaledTime < s_mouthUntil;
            Vector3 mouthNow = mouthLive ? Mouth(s_mouth()) : Vector3.zero;
            for (int i = 0; i < s_streaks.Count; i++)
            {
                Streak s = s_streaks[i];
                if (!s.live)
                    continue;
                s.t += dt / Mathf.Max(0.02f, s.life);
                if (s.t >= 1f)
                {
                    s.live = false;
                    s.lr.enabled = false;
                    continue;
                }
                if (mouthLive)
                    s.to = Vector3.Lerp(s.to, mouthNow, 1f - Mathf.Exp(-dt * 30f));   // 口が動いたら行き先も付いていく
                // 頭は加速しながら口へ。尾は少し遅れて追う（線の長さ = 速さに見える）
                float head = s.t * s.t * (3f - 2f * s.t);
                head = Mathf.Lerp(head, s.t * s.t, 0.5f);
                float tail = Mathf.Max(0f, head - Mathf.Lerp(0.08f, 0.3f, s.t));
                for (int k = 0; k < Points; k++)
                    s.lr.SetPosition(k, Bezier(s.from, s.ctrl, s.to, Mathf.Lerp(tail, head, k / (float)(Points - 1))));
                float a = Mathf.Clamp01(s.t / 0.15f) * Mathf.Clamp01((1f - s.t) / 0.2f);
                Color c0 = s.color; c0.a = 0f;
                Color c1 = s.color; c1.a = a * (s.color.a > 0.01f ? s.color.a : 0.9f);
                s.lr.startColor = c0;
                s.lr.endColor = c1;
                s.lr.widthMultiplier = Width * Mathf.Lerp(1f, 0.45f, s.t);
                if (!s.lr.enabled) s.lr.enabled = true;
            }
        }
    }
}
