using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ドレインホール「触手で編んだ口」の時間の仮組み（2026-11-04・エディタで 1 コマずつ組み立てて撮る）。
/// 本人「全部の触手同じ動きしてるけどある程度ばらつきがあったほうがいいんじゃない？」→ 触手・花びらごとに
/// 太さ・巻きの速さ・遅れ・揺れ・大きさ・角度を変える（種で決まるので毎回同じ）。
/// 時刻（秒・ジャスト）:
///   0〜0.08 開く / 〜0.27 待つ / 0.27〜0.35 首を伸ばす / 0.35〜0.37 噛んで閉じる / 0.37〜0.47 止め / 0.47〜0.50 粘り
///   0.50〜0.60 引き戻し（0.64 まで行き過ぎて戻る）/ 0.64〜0.80 ゴクン / 0.70〜0.90 花が開いて息 / 1.00〜1.15 手首へしまう
/// </summary>
public static class DrainMawAnim
{
    public const float Duration = 1.65f;
    // 本人 11/04 04:08「ぶつかってから吸うの早すぎるかも、しっかり巻きついて吸う感じにしたい」→ 噛んだ後に巻きつく段を足した
    public const float tBite = 0.35f, tClose = 0.37f, tHoldEnd = 0.47f, tWrapEnd = 0.85f, tWiggleEnd = 0.88f,
        tPullEnd = 0.98f, tOverEnd = 1.02f, tGulpEnd = 1.18f, tClimbEnd = 1.35f, tBloom0 = 1.08f, tBloom1 = 1.18f, tBloomEnd = 1.38f,
        tRetract0 = 1.40f, tRetract1 = 1.62f;   // しまう尺 0.15 → 0.22 秒（2026-11-19。短すぎて花が急に消えて見えた）
    /// <summary>飲み込んだ魔法の色（体の中を運ばれる光・漏れる光）。火球なら橙。撮る側が魔法の種類に合わせて入れる。</summary>
    public static Color AbsorbColor = new Color(1f, 0.45f, 0.1f, 1f);
    static Color AC(float bright, float alpha) { var c = AbsorbColor * bright; c.a = alpha; return c; }
    static Color ACw(float alpha) { var c = Color.Lerp(AbsorbColor, Color.white, 0.45f); c.a = alpha; return c; }
    /// <summary>直前に組み立てた口の位置と向き・締めの強さ（魔法の側の見た目が口へ吸い込まれるのに使う）。</summary>
    public static Vector3 LastMouth, LastMouthF;
    public static float LastSqueeze, LastRimR;
    /// <summary>
    /// 11/04 11:25 本人「花は開いたまんまで絡み取って、粒にしたら吸収しながら閉じる感じにしよう」
    /// true: 噛んでも花びらは開いたまま（触手が魔法を掴む）→ 粒を吸い込みながら tShut0〜tShut1 で閉じる。
    /// false: 前の動き（噛んだ瞬間につぼみに閉じ、触手がつぼみに巻きつく）。
    /// </summary>
    public static bool OpenGrab = true;
    public static float tShut0 = 0.58f, tShut1 = 0.82f;   // 分解中にもう 1 発掴むときは撮る側が遅らせる

    /// <summary>肩（上腕の付け根）。撮る側が入れる。巻きつきを肩から手首まで描く。</summary>
    public static Vector3 Shoulder;
    public static float FireSpeed = 10f, FireStart = 5.5f;
    public static float FireDist(float t) => FireStart - FireSpeed * Mathf.Min(t, 0.35f);

    struct Strand { public float ph, twist, sign, thick, lag, wobF, wobA, radMul, wobPh; }
    struct PetalV { public float size, ang, lag, curlJ, flutPh; }
    static Strand[] s_strands;
    static PetalV[] s_petals;
    static float[] s_whiskPh;

    static void EnsureVariation()
    {
        if (s_strands != null) return;
        var r = new System.Random(4242);
        float R(float a, float b) => a + (float)r.NextDouble() * (b - a);
        s_strands = new Strand[14];
        for (int i = 0; i < 14; i++)
            s_strands[i] = new Strand
            {
                ph = i * Mathf.PI * 2f / 14f + R(-0.14f, 0.14f),
                twist = R(0.75f, 1.25f), sign = (i % 2 == 0) ? 1f : -1f,
                thick = (i % 3 == 0 ? 1.25f : 1f) * R(0.8f, 1.2f),
                lag = R(0f, 0.022f), wobF = R(5f, 11f), wobA = R(0.03f, 0.09f), radMul = R(0.93f, 1.07f), wobPh = R(0f, 6.28f)
            };
        s_petals = new PetalV[5];
        float[] sizes = { 0.95f, 1.3f, 0.86f, 1.08f, 0.92f };
        for (int k = 0; k < 5; k++)
            s_petals[k] = new PetalV { size = sizes[k], ang = R(-0.16f, 0.16f), lag = k == 3 ? 0.03f : R(0f, 0.018f), curlJ = R(-0.18f, 0.18f), flutPh = R(0f, 6.28f) };
        s_whiskPh = new[] { R(0f, 6.28f), R(0f, 6.28f), R(0f, 6.28f) };
    }

    // ---------------------------------------------------------------- 時間の曲線
    static float Seg(float t, float a, float b) => Mathf.Clamp01((t - a) / (b - a));
    static float EOut(float x) { x = Mathf.Clamp01(x); return 1f - (1f - x) * (1f - x) * (1f - x); }
    static float EIn(float x) { x = Mathf.Clamp01(x); return x * x * x; }
    static float EInOut(float x) { x = Mathf.Clamp01(x); return x < 0.5f ? 4f * x * x * x : 1f - Mathf.Pow(-2f * x + 2f, 3f) / 2f; }
    static float EBack(float x) { x = Mathf.Clamp01(x); const float c1 = 1.9f, c3 = c1 + 1f; return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f); }

    public static float LungeL => FireDist(0.35f) - 0.25f;

    // ── ゲームで使うとき（2026-11-05 SpellEaterVisual）: 既定値のままなら撮影の動きと同じ ──
    /// <summary>構えて待つ間の首の長さ（m）。ゲームでは手から口（判定）までの距離を入れる。</summary>
    public static float RestLen = 0.78f;
    /// <summary>しまうとき（tRetract0〜）の、しまい始めの長さ。空振りでしまうときは待つ間の長さを入れる。</summary>
    public static float RetractFrom = 0.78f;
    /// <summary>0 以上なら、染まり具合をこの値に固定する（空振りでしまうときは 0）。</summary>
    public static float TintOverride = -1f;
    /// <summary>口（縁・花びら・締める触手）の大きさの倍率。取得演出の小さな最初のひと口で使う。</summary>
    public static float HeadScale = 1f;
    // ── 綱引き（2026-11-11 SpellEaterTug）: 呼ぶ側が毎コマ入れて、組み立てた後に 0 へ戻す。既定値なら前と同じ ──
    /// <summary>噛みついた口を、相手が動いた分だけずらす（ワールド）。</summary>
    public static Vector3 RestOffset;
    /// <summary>首の真ん中のたわみ（ワールド）。根元と口は動かさず、真ん中ほど大きい。</summary>
    public static Vector3 NeckBow;
    /// <summary>首の張りの震え（0〜1）。</summary>
    public static float NeckTremble;
    /// <summary>首を走るふくらみの位置（0 = 根元・1 = 口、負なら無し）と大きさ。引き戻すたびに口から手元へ走らせる。</summary>
    public static float ExtraBulgeAt = -1f, ExtraBulgeAmp;

    /// <summary>ON: しまう時、首がなめらかに縮む。OFF: 前のまま（最後にいっきに縮む）。</summary>
    public static bool SmoothRetract = true;
    /// <summary>しまう間の口の大きさの倍率（手元へ小さくなって消える）。</summary>
    public static float RetractHeadScale(float t) => SmoothRetract ? Mathf.Lerp(1f, 0.3f, EInOut(Seg(t, tRetract0 + 0.03f, tRetract1))) : 1f;

    public static float Length(float t)
    {
        if (t < 0.08f) return RestLen * EBack(t / 0.08f);
        if (t < 0.27f) return RestLen + 0.015f * Mathf.Sin(t * 14f);
        if (t < 0.35f) return Mathf.Lerp(RestLen, LungeL, EOut(Seg(t, 0.27f, 0.35f)));
        if (t < tWiggleEnd) return LungeL;
        if (t < tPullEnd) return Mathf.Lerp(LungeL, 0.50f, EInOut(Seg(t, tWiggleEnd, tPullEnd)));
        if (t < tOverEnd) return Mathf.Lerp(0.50f, 0.60f, EOut(Seg(t, tPullEnd, tOverEnd)));
        if (t < tGulpEnd) return Mathf.Lerp(0.60f, 0.78f, EInOut(Seg(t, tOverEnd, tGulpEnd)));
        if (t < tRetract0) return 0.78f;
        // しまう: 前は最後の 0.04 秒でいっきに縮み、花が 1 コマで消えて見えた（2026-11-19）。ON なら、すぐ縮み始めて手元へ収まる
        float rk = Seg(t, tRetract0, tRetract1);
        return Mathf.Lerp(RetractFrom, 0f, SmoothRetract ? EInOut(rk) : EIn(rk));
    }

    // 花びらの形: curl（反り）・dm（外への開き）・len・width
    struct PP { public float curl, dm, len, w; public static PP L(PP a, PP b, float k) => new PP { curl = Mathf.LerpUnclamped(a.curl, b.curl, k), dm = Mathf.LerpUnclamped(a.dm, b.dm, k), len = Mathf.LerpUnclamped(a.len, b.len, k), w = Mathf.LerpUnclamped(a.w, b.w, k) }; }
    static readonly PP FOLD = new PP { curl = -1.9f, dm = 0.25f, len = 0.30f, w = 0.30f };
    static readonly PP OPEN = new PP { curl = 1.75f, dm = 0f, len = 0.46f, w = 0.40f };
    static readonly PP WIDE = new PP { curl = 2.15f, dm = 0f, len = 0.50f, w = 0.42f };
    static readonly PP JAW = new PP { curl = -1.35f, dm = 0.65f, len = 0.50f, w = 0.42f };
    static readonly PP BUD = new PP { curl = -1.95f, dm = 0.30f, len = 0.56f, w = 0.48f };
    static readonly PP BLOOM = new PP { curl = 2.3f, dm = 0f, len = 0.52f, w = 0.46f };
    static readonly PP GRIP = new PP { curl = 2.5f, dm = -0.12f, len = 0.53f, w = 0.45f };   // 掴んでいる間: 大きく開いて外へ反り、踏ん張る

    /// <summary>
    /// 0 以上なら、時刻に関係なく花びらを「開いた形 → 噛み合わせ → 閉じたつぼみ」へ寄せる（0＝開いたまま、1＝閉じきる）。
    /// 外したときに口が空を噛む（SpellEaterVisual の Snap・2026-11-12）。撮る側が組み立ての前に入れ、後で -1 に戻す。
    /// </summary>
    public static float PetalSnap = -1f;

    static PP PetalAt(float t)
    {
        if (PetalSnap >= 0f)
        {
            float k = Mathf.Clamp01(PetalSnap);
            return k < 0.55f ? PP.L(OPEN, JAW, EIn(k / 0.55f)) : PP.L(JAW, BUD, EOut((k - 0.55f) / 0.45f));
        }
        if (t < 0.08f) return PP.L(FOLD, OPEN, EBack(t / 0.08f));
        if (t < 0.27f) return OPEN;
        if (t < 0.33f) return PP.L(OPEN, WIDE, EOut(Seg(t, 0.27f, 0.33f)));
        if (OpenGrab && t < tBloom0)
        {
            if (t < 0.38f) return PP.L(WIDE, GRIP, EBack(Seg(t, 0.33f, 0.38f)));
            if (t < tShut0) return GRIP;
            if (t < tShut1) return PP.L(GRIP, BUD, EInOut(Seg(t, tShut0, tShut1)));
            return BUD;
        }
        if (t < 0.35f) return PP.L(WIDE, JAW, EIn(Seg(t, 0.33f, 0.35f)));
        if (t < 0.37f) return PP.L(JAW, BUD, EOut(Seg(t, 0.35f, 0.37f)));
        if (t < tBloom0) return BUD;
        if (t < tBloom1) return PP.L(BUD, BLOOM, EBack(Seg(t, tBloom0, tBloom1)));
        if (t < tBloomEnd) return PP.L(BLOOM, OPEN, EInOut(Seg(t, tBloom1, tBloomEnd)));
        return PP.L(OPEN, FOLD, EIn(Seg(t, tRetract0, tRetract0 + 0.12f)));
    }

    static float Bulge(float t, out float amp)
    {
        amp = 0f;
        if (t < tWiggleEnd || t > tGulpEnd + 0.02f) return -1f;
        if (t < tOverEnd) { amp = 0.75f; return 0.86f; }
        float k = EInOut(Seg(t, tOverEnd, tGulpEnd));
        amp = Mathf.Lerp(0.75f, 0.45f, k);
        return Mathf.Lerp(0.86f, 0.04f, k);
    }

    /// <summary>巻きついて締める強さ（0〜1）。巻きつく間に 3 回ぎゅっと締まる。</summary>
    public static float Squeeze(float t)
    {
        if (t < tHoldEnd || t > tWiggleEnd) return 0f;
        float u = Seg(t, tHoldEnd, tWrapEnd);
        float grip = Mathf.SmoothStep(0f, 1f, u);
        float pulse = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(u * Mathf.PI * 3f)), 3f);
        return Mathf.Clamp01(grip * 0.45f + pulse * 0.55f * grip + (t > tWrapEnd ? 0.6f : 0f));
    }

    /// <summary>体（肩〜手首）の巻きつき。thick で太さ、glowAt で光が上る位置（1=手首・0=肩、-1 で無し）、glowAll で全体の灯り。</summary>
    static void BodyWrap(Transform tr, Vector3 shoulder, Vector3 elbow, Vector3 wrist, float t, float thick, float glowAt, float glowAll)
    {
        var path = new List<Vector3>();
        for (int k = 0; k <= 60; k++) { float s = k / 60f; path.Add(s < 0.45f ? Vector3.Lerp(shoulder, elbow, s / 0.45f) : Vector3.Lerp(elbow, wrist, (s - 0.45f) / 0.55f)); }
        for (int i = 0; i < 4; i++)
        {
            var pts = new List<Vector3>();
            float ph = i * Mathf.PI * 0.5f + i * 0.31f;
            float turns = 2.6f + 0.35f * i;
            for (int k = 0; k <= 60; k++)
            {
                float s = k / 60f;
                Vector3 c = path[k];
                Vector3 ax = (path[Mathf.Min(60, k + 1)] - path[Mathf.Max(0, k - 1)]).normalized;
                Vector3 b1 = Vector3.Cross(ax, Vector3.up).normalized; if (b1.sqrMagnitude < 1e-4f) b1 = Vector3.right;
                Vector3 b2 = Vector3.Cross(ax, b1);
                float a = ph + turns * Mathf.PI * 2f * s + (i % 2 == 0 ? 1f : -1f) * 0.4f * Mathf.Sin(s * 5f);
                float rr = Mathf.Lerp(0.092f, 0.052f, s) * (1f + 0.12f * Mathf.Sin(s * 11f + i * 1.7f + t * 6f));
                pts.Add(c + (b1 * Mathf.Cos(a) + b2 * Mathf.Sin(a)) * rr);
            }
            float th = thick * (i % 2 == 0 ? 1.15f : 0.85f);
            // 体から手へ流れていく脈（ラッパが出ている間）
            DrainMawConcept.MeshObj(tr, "bodyWrap", DrainMawConcept.Tube(pts, s => th * (0.85f + 0.15f * Mathf.Sin(s * 18f - t * 30f)), 6), DrainMawConcept.Body);
            if (glowAt >= 0f || glowAll > 0f)
            {
                int a0 = glowAt >= 0f ? Mathf.Clamp(Mathf.RoundToInt((glowAt - 0.12f) * 60f), 0, 59) : 0;
                int a1 = glowAt >= 0f ? Mathf.Clamp(Mathf.RoundToInt((glowAt + 0.12f) * 60f), a0 + 1, 60) : 60;
                var seg = pts.GetRange(a0, a1 - a0 + 1);
                float g = glowAt >= 0f ? 1f : glowAll;
                var col = AC(2.4f, 1f) * g; col.a = 1f;
                if (seg.Count >= 2)
                    DrainMawConcept.MeshObj(tr, "bodyGlow", DrainMawConcept.Tube(seg, s => th * 1.25f, 5), DrainMawConcept.GlowMat(col));
                if (glowAt >= 0f && i == 0)
                {
                    int hi = Mathf.Clamp(Mathf.RoundToInt(glowAt * 60f), 0, 60);
                    DrainMawConcept.Halo(tr, path[hi], 0.32f, AC(1.05f, 0.9f));
                }
            }
        }
    }

    // ---------------------------------------------------------------- 柔らかさ（11/04 本人「アニメーションを直してほしい。今固すぎる」）
    // 固さの原因: 全部が「決めた曲線どおりに動いてぴたっと止まる」だった。行き過ぎ・遅れ・揺り戻しが無く、主人公の体も最初から最後まで止まっていた。
    // → 目標の形はそのままにして、ばね（行き過ぎて戻る・遅れて付いてくる）で追わせる。首は根元から先へ遅れが伝わる鞭にする。

    /// <summary>構えたときの手の座標系（体が動く前）。火球の通り道と、噛みついた位置の固定に使う。撮る側が入れる。</summary>
    public static DrainMawConcept.Frame Rest;
    public static bool HasRest;
    /// <summary>OFF で柔らかさを全部外す（比較用）。</summary>
    public static bool Loose = true;

    /// <summary>目標の曲線を、ばねで 0 秒から t 秒まで追わせた値（毎回最初から計算するので、どのコマから撮っても同じになる）。</summary>
    // ── 重さ対策（2026-11-05）: ばねを毎コマ 0 秒から積分し直していた（1 コマで約 1.2 万回）。
    // ゲーム中は時間が進む向きにしか動かないので、前のコマの続きから積分する（結果は同じ）。時間が戻ったら 0 からやり直す。
    public static bool UseSpringCache;
    struct SpringState { public float x, v, tt, hz, zeta; }
    static readonly System.Collections.Generic.Dictionary<int, SpringState> s_spring = new System.Collections.Generic.Dictionary<int, SpringState>();
    static float SpringSimC(int key, System.Func<float, float> target, float t, float hz, float zeta)
    {
        if (!UseSpringCache) return SpringSim(target, t, hz, zeta);
        const float dt = 1f / 600f;
        SpringState st;
        // 続きから使えるのは、すでに積んだ最後の一歩（tt - dt）が今の t より前のときだけ
        if (!s_spring.TryGetValue(key, out st) || st.hz != hz || st.zeta != zeta || st.tt - dt >= t)
            st = new SpringState { x = target(0f), v = 0f, tt = 0f, hz = hz, zeta = zeta };
        float w = 2f * Mathf.PI * hz;
        float x = st.x, v = st.v, tt = st.tt;
        for (; tt < t; tt += dt)
        {
            float acc = w * w * (target(tt) - x) - 2f * zeta * w * v;
            v += acc * dt; x += v * dt;
        }
        st.x = x; st.v = v; st.tt = tt;
        s_spring[key] = st;
        return x;
    }

    static float SpringSim(System.Func<float, float> target, float t, float hz, float zeta)
    {
        float x = target(0f), v = 0f, w = 2f * Mathf.PI * hz;
        const float dt = 1f / 600f;
        for (float tt = 0f; tt < t; tt += dt)
        {
            float acc = w * w * (target(tt) - x) - 2f * zeta * w * v;
            v += acc * dt; x += v * dt;
        }
        return x;
    }

    // 体の前後の傾き（度、+ で前へ）の目標
    static float LeanTarget(float t)
    {
        if (t < 0.03f) return -4f;          // 予備動作: 一瞬胸を引く
        if (t < 0.27f) return 4f;           // 突き出す
        if (t < tBite) return 9f;           // 首を伸ばして乗り出す
        if (t < tHoldEnd) return 14f;       // 噛んだ衝撃で前へ引っ張られる
        if (t < tWrapEnd) return -5f + 8f * Squeeze(t);   // 踏ん張って後ろへ。締めるたびに前へ持っていかれる
        if (t < tWiggleEnd) return 9f;      // 粘り（最後の抵抗に引かれる）
        if (t < tOverEnd) return -12f;      // 引き戻す: 体ごと後ろへ引っこ抜く
        if (t < tGulpEnd) return 4f;        // ゴクン: 前へ少し丸まる
        if (t < tBloomEnd) return -4f;      // 胸を張る（光が肩へ上る）
        return 0f;
    }
    // 左右（度、+ で腕の側＝左へ）の目標: 中で暴れる獲物に振り回される
    static float SideTarget(float t)
    {
        if (t >= tBite && t < tHoldEnd) return 5f;
        if (t >= tHoldEnd && t < tWiggleEnd) return 7f * (1f - 0.5f * Squeeze(t)) * Mathf.Sin(2f * Mathf.PI * 2.3f * (t - tHoldEnd) + 0.6f);
        return 0f;
    }
    // 左肩の前への出（0〜1）
    static float ShoulderFwdTarget(float t)
    {
        if (t < 0.03f) return -0.3f;
        if (t < 0.27f) return 0.5f;
        if (t < tHoldEnd) return 1f;
        if (t < tWiggleEnd) return 0.4f;
        if (t < tOverEnd) return -0.6f;
        return 0f;
    }
    // 左肩の上がり（0〜1）: 光が肩へ上るとすくむ
    static float ShoulderUpTarget(float t)
    {
        if (t >= tBite && t < tHoldEnd) return 0.5f;
        if (t >= tGulpEnd - 0.02f && t < tClimbEnd + 0.05f) return 1f;
        return 0f;
    }

    /// <summary>この時刻の体の動き。lean/side は度、shoulderFwd/Up は 0〜1 前後。</summary>
    public static void BodyAt(float t, out float lean, out float side, out float shoulderFwd, out float shoulderUp)
    {
        if (!Loose) { lean = side = shoulderFwd = shoulderUp = 0f; return; }
        lean = SpringSimC(30, LeanTarget, t, 4.2f, 0.42f);
        side = SpringSimC(31, SideTarget, t, 3.6f, 0.45f);
        shoulderFwd = SpringSimC(32, ShoulderFwdTarget, t, 5f, 0.5f);
        shoulderUp = SpringSimC(33, ShoulderUpTarget, t, 4.5f, 0.45f);
    }

    // 首の先の振れ（m、x=右・y=上）の目標
    static Vector2 SwayTarget(float t)
    {
        var v = Vector2.zero;
        if (t > 0.08f && t < 0.27f) v += new Vector2(0.03f * Mathf.Sin(2f * Mathf.PI * 1.3f * t), 0.035f * Mathf.Sin(2f * Mathf.PI * 1.7f * t + 1f));   // 待つ間の呼吸
        if (t >= 0.27f && t < tBite) v += new Vector2(-0.06f, 0.18f);       // 噛みつきは弧を描いて上から
        if (t >= tBite && t < tHoldEnd) v += new Vector2(0.07f, -0.12f);   // 噛んだ衝撃で押し下げられる
        if (t >= tHoldEnd && t < tWrapEnd)
        {
            float u = t - tHoldEnd, amp = 0.17f * (1f - 0.55f * Squeeze(t));
            v += new Vector2(amp * Mathf.Sin(2f * Mathf.PI * 2.3f * u), 0.7f * amp * Mathf.Sin(2f * Mathf.PI * 3.1f * u + 0.8f));   // 中で暴れる
        }
        if (t >= tWrapEnd && t < tWiggleEnd) v += new Vector2(0.05f, 0.03f);
        if (t >= tWiggleEnd && t < tOverEnd) v += new Vector2(0.02f, 0.14f);  // 引っこ抜くと弧を描いて跳ね上がる
        if (t >= tOverEnd && t < tGulpEnd) v += new Vector2(0f, -0.05f);
        return v;
    }
    static Vector2 SwayAt(float t, int key = 0)
    {
        if (!Loose || t <= 0f) return Vector2.zero;
        return new Vector2(SpringSimC(key * 2, x => SwayTarget(x).x, t, 3.0f, 0.33f), SpringSimC(key * 2 + 1, x => SwayTarget(x).y, t, 3.0f, 0.33f));
    }

    // ---------------------------------------------------------------- 組み立て
    public static GameObject Build(float t, DrainMawConcept.Frame h, Vector3 elbow, Vector3 wrist, out Vector3 firePos, out float fireScale)
    {
        EnsureVariation();
        var root = new GameObject("DrainMawAnim") { hideFlags = HideFlags.DontSave };
        var tr = root.transform;
        // 飲んだ魔法の色に染まる: 噛んだ瞬間から染まり始め、ゴクンで一番濃く、しまう間に少し戻る（撃ち返せる印として残す）
        float tintK = Seg(t, tBite, tGulpEnd) * (1f - 0.35f * Seg(t, tRetract0, Duration));
        DrainMawConcept.SetTint(AbsorbColor, TintOverride >= 0f ? TintOverride : Mathf.SmoothStep(0f, 1f, tintK));
        float L = Length(t);
        // 巻きつきの太さ: ふだん太い → ラッパが出ている間は細く締まる（体がほどけて材料になっている）→ 飲んだ後に太く戻る
        float outK = Mathf.Clamp01(L / 0.78f);
        float wrapThick = Mathf.Lerp(0.017f, 0.009f, outK) * (1f + 0.35f * Seg(t, tGulpEnd, tClimbEnd) * (1f - Seg(t, tRetract1, Duration)));
        float climb = (t > tGulpEnd - 0.02f && t < tClimbEnd) ? Mathf.Lerp(1f, 0f, EInOut(Seg(t, tGulpEnd - 0.02f, tClimbEnd))) : -1f;
        float bodyGlowAll = Seg(t, tClimbEnd - 0.05f, tClimbEnd + 0.05f) * 0.8f;
        BodyWrap(tr, Shoulder, elbow, wrist, t, wrapThick, climb, bodyGlowAll);
        var hr = HasRest ? Rest : h;
        firePos = hr.o + hr.f * FireDist(t);
        // 噛みついている間は、体が動いても口は噛んだ場所に留まる（首が伸び縮みして体が引っ張られる）
        if (Loose && HasRest)
        {
            float wA = Seg(t, 0.30f, tBite) * (1f - Seg(t, tWiggleEnd, tPullEnd));
            if (wA > 0.001f)
            {
                Vector3 P = Vector3.Lerp(h.o + h.f * L, hr.o + hr.f * L + RestOffset, wA);
                Vector3 nf = P - h.o;
                L = nf.magnitude; h.f = nf / Mathf.Max(1e-4f, L);
                h.r = Vector3.Cross(Vector3.up, h.f).normalized; h.u = Vector3.Cross(h.f, h.r);
            }
        }
        fireScale = t < tBite ? 1f : Mathf.Lerp(1f, 0f, Seg(t, tBite, tClose));
        float armGlow = 0f;   // 前腕の灯りは体の巻きつきへ移した
        float sq = Squeeze(t);

        // 中で暴れる（巻きつく間）・最後の粘り
        Vector3 shake = Vector3.zero;
        if (!Loose && t > tHoldEnd && t < tWrapEnd) shake = (h.r * Mathf.Sin(t * 97f) + h.u * Mathf.Cos(t * 83f)) * 0.025f * (1f - sq * 0.6f);
        if (t > tWrapEnd && t < tWiggleEnd) shake = (h.r * Mathf.Sin(t * 420f) + h.u * Mathf.Cos(t * 360f)) * (Loose ? 0.012f : 0.03f);
        var h0 = h;   // 首の根元の座標系（花びらから先は首の先の向きに付け替える）
        // 首のしなり: 先の振れを、根元ほど遅れて伝える（鞭）。6 段の遅れを先に計算しておく
        var swL = new Vector2[6];
        for (int j = 0; j < 6; j++) swL[j] = SwayAt(t - 0.09f * (j / 5f), j);
        System.Func<float, Vector3> Bend = s01 =>
        {
            float jf = (1f - s01) * 5f; int j0 = Mathf.Clamp(Mathf.FloorToInt(jf), 0, 4);
            Vector2 sw = Vector2.Lerp(swL[j0], swL[j0 + 1], jf - j0);
            float wgt = s01 * s01 * (3f - 2f * s01);
            Vector3 b = (h0.r * sw.x + h0.u * sw.y) * wgt * Mathf.Clamp01(L / 0.5f);
            // 綱引き: 真ん中ほどたわむ・張ると細かく震える（根元と口は動かさない）
            float mid = Mathf.Sin(Mathf.PI * s01);
            if (NeckBow.sqrMagnitude > 1e-8f) b += NeckBow * mid;
            if (NeckTremble > 0.001f)
            {
                float rt = Time.unscaledTime;
                b += (h0.r * Mathf.Sin(rt * 61f + s01 * 9f) + h0.u * Mathf.Cos(rt * 53f + s01 * 7f)) * (NeckTremble * 0.03f * mid);
            }
            return b;
        };

        if (L > 0.02f)
        {
            float lungeK = Mathf.Clamp01((L - 0.78f) / Mathf.Max(0.01f, LungeL - 0.78f));
            float prof = Mathf.Lerp(1.7f, 3.4f, lungeK);
            float R0 = 0.035f, R1 = Mathf.Lerp(0.36f, 0.33f, lungeK) * Mathf.Clamp01(L / 0.35f) * HeadScale;
            float bulgeAt = Bulge(t, out float bulgeAmp);
            System.Func<float, float, float> Rb = (s, Lr) =>
            {
                float r = Mathf.Lerp(R0, R1, Mathf.Pow(s, prof));
                if (bulgeAt >= 0f) r *= 1f + bulgeAmp * Mathf.Exp(-Mathf.Pow((s - bulgeAt) / 0.11f, 2f));
                if (ExtraBulgeAt >= 0f) r *= 1f + ExtraBulgeAmp * Mathf.Exp(-Mathf.Pow((s - ExtraBulgeAt) / 0.1f, 2f));
                return r;
            };
            Vector3 start = wrist;
            System.Func<float, float, Vector3> Axis = (s, Ls) => Vector3.Lerp(start, h0.o, Mathf.Clamp01(s * 6f)) + h0.f * (Ls * s) + shake * s + Bend(s);
            Vector3 mouth = Axis(1f, L);

            // 触手（ばらつき付き）
            for (int i = 0; i < 14; i++)
            {
                var st = s_strands[i];
                float Li = Mathf.Max(L * 0.88f, Length(Mathf.Max(0f, t - st.lag)));
                var pts = new List<Vector3>();
                for (int k = 0; k <= 40; k++)
                {
                    float s = k / 40f;
                    float turns = Mathf.Lerp(0.55f, 1.1f, lungeK) * st.twist;
                    float a = st.ph + st.sign * turns * Mathf.PI * 2f * s;
                    float weave = 0.06f * Mathf.Sin(s * 14f + (st.sign > 0 ? 0f : Mathf.PI) + i * 0.4f);
                    float wob = st.wobA * Mathf.Sin(t * st.wobF * 6.28f + st.wobPh - s * 5f) * Mathf.Sin(Mathf.PI * s);
                    Vector3 radial = h0.r * Mathf.Cos(a) + h0.u * Mathf.Sin(a);
                    pts.Add(Axis(s, Li) + radial * Rb(s, Li) * st.radMul * (1f + weave + wob));
                }
                float th = st.thick;
                DrainMawConcept.MeshObj(tr, "strand", DrainMawConcept.Tube(pts, s => Mathf.Lerp(0.024f, 0.017f, s) * th, 7), DrainMawConcept.Body);
                // 飲んだ物の光が通る区間
                float glowAt = bulgeAt >= 0f && t > tPullEnd ? bulgeAt : ExtraBulgeAt;   // 綱引きで引き戻したふくらみも光らせる
                if (glowAt >= 0f && (t > tPullEnd || ExtraBulgeAt >= 0f))
                {
                    int a0 = Mathf.Clamp(Mathf.RoundToInt((glowAt - 0.12f) * 40f), 0, 39), a1 = Mathf.Clamp(Mathf.RoundToInt((glowAt + 0.12f) * 40f), a0 + 1, 40);
                    var seg = pts.GetRange(a0, a1 - a0 + 1);
                    if (seg.Count >= 2)
                        DrainMawConcept.MeshObj(tr, "strandGlow", DrainMawConcept.Tube(seg, s => 0.012f * th * Mathf.Sin(Mathf.PI * Mathf.Clamp(s, 0.1f, 0.9f)), 6), DrainMawConcept.GlowMat(AC(0.95f, 1f)));
                }
            }
            // 膜
            {
                int rings = 24, sides = 36;
                var v = new List<Vector3>(); var tri = new List<int>();
                for (int k = 0; k <= rings; k++)
                {
                    float s = k / (float)rings;
                    for (int q = 0; q <= sides; q++)
                    {
                        float a = q / (float)sides * Mathf.PI * 2f;
                        v.Add(Axis(s, L) + (h0.r * Mathf.Cos(a) + h0.u * Mathf.Sin(a)) * Rb(s, L) * 0.92f);
                    }
                }
                for (int k = 0; k < rings; k++) for (int q = 0; q < sides; q++)
                {
                    int a = k * (sides + 1) + q, b = a + 1, c = a + sides + 1, d = c + 1;
                    tri.Add(a); tri.Add(c); tri.Add(b); tri.Add(b); tri.Add(c); tri.Add(d);
                }
                var m = DrainMawConcept.Tmp(new Mesh { hideFlags = HideFlags.DontSave });
                m.SetVertices(v); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
                DrainMawConcept.MeshObj(tr, "web", m, DrainMawConcept.Dark);
            }
            // 首の先の向きの座標系に付け替える（花びら・喉・縁・巻きつく触手は、しなった首の先に付く）
            {
                Vector3 tf = (Axis(1f, L) - Axis(0.94f, L)).normalized;
                if (tf.sqrMagnitude > 0.5f)
                {
                    h.f = tf; h.r = Vector3.Cross(Vector3.up, tf).normalized; h.u = Vector3.Cross(tf, h.r); h.o = mouth;
                }
            }
            LastMouth = mouth; LastMouthF = h.f; LastSqueeze = sq; LastRimR = R1;
            // 花びら（ばらつき付き）
            bool anyOpen = false;
            for (int k = 0; k < 5; k++)
            {
                var pv = s_petals[k];
                var pp = PetalAt(Mathf.Max(0f, t - pv.lag));
                if (Loose)
                {
                    float lagP = pv.lag;
                    pp.curl = SpringSimC(20 + k, x => PetalAt(Mathf.Max(0f, x - lagP)).curl, t, 10f, 0.36f);   // 開閉が少し行き過ぎて戻る
                }
                if (t > 0.08f && t < 0.27f) pp.curl += 0.12f * Mathf.Sin(t * 9f + pv.flutPh);          // 待つ間の呼吸
                if (OpenGrab)
                {
                    // 開いたまま掴む間: 締めるたびに花びらがぴくっと外へ反る。閉じた後は前と同じく締まる
                    if (t > 0.38f && t < tShut0 + 0.05f) pp.curl += 0.35f * sq * (1f - Seg(t, tShut0, tShut0 + 0.05f)) + 0.05f * Mathf.Sin(t * 70f + pv.flutPh);
                    else if (t > tShut1 && t < tBloom0) { pp.len *= 1f - 0.10f * sq; pp.w *= 1f - 0.12f * sq; pp.curl -= 0.15f * sq; }
                }
                else if (t > tClose && t < tBloom0) { pp.len *= 1f - 0.10f * sq; pp.w *= 1f - 0.12f * sq; pp.curl -= 0.15f * sq; }   // 締まる
                if (pp.curl > 0.5f) anyOpen = true;
                float a = (k + 0.15f) * Mathf.PI * 2f / 5f + pv.ang;
                Vector3 radial = h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a);
                Vector3 basePos = mouth + radial * R1 * 0.95f - h.f * 0.03f;
                Vector3 dir = (h.f + radial * pp.dm).normalized;
                float sc = pv.size * Mathf.Clamp01(L / 0.5f) * HeadScale;
                DrainMawConcept.Petal(tr, basePos, dir, radial, pp.len * sc, pp.w * sc, pp.curl + pv.curlJ, 0.75f, 8, pp.curl > 0 ? 0.45f : -0.55f);
            }
            // 喉の渦（開いている間）
            if (anyOpen && DrainMawConcept.throatMat != null)
            {
                var q = DrainMawConcept.MeshObj(tr, "throat", DrainMawConcept.BuildDisc(), DrainMawConcept.ThroatTinted);
                q.transform.position = mouth - h.f * 0.05f;
                q.transform.rotation = Quaternion.LookRotation(-h.f, h.u);
                q.transform.localScale = Vector3.one * R1 * 1.9f;
            }
            // 縁の光る輪
            {
                var pts = new List<Vector3>();
                for (int k = 0; k <= 64; k++) { float a = k / 64f * Mathf.PI * 2f; pts.Add(mouth + (h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a)) * R1 * 0.98f); }
                DrainMawConcept.MeshObj(tr, "rimglow", DrainMawConcept.Tube(pts, s => 0.013f, 6, false), DrainMawConcept.GlowMat(DrainMawConcept.RimGlowColor));
            }
            // はぐれた細い触手 3 本（縁から、それぞれ勝手に揺れる。首を伸ばすときは暴れる）
            for (int w = 0; w < 3; w++)
            {
                float a = w * 2.1f + 0.7f;
                Vector3 radial = h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a);
                Vector3 b = mouth + radial * R1 * 0.9f - h.f * 0.08f;
                float wild = (t > 0.27f && t < tWiggleEnd) ? 2.2f : 1f;
                var pts = new List<Vector3>();
                for (int k = 0; k <= 16; k++)
                {
                    float s = k / 16f;
                    Vector3 side = Vector3.Cross(h.f, radial);
                    pts.Add(b + radial * 0.22f * s + h.f * 0.1f * s + side * 0.06f * wild * Mathf.Sin(t * (7f + w * 2f) * 6.28f * 0.5f + s * 6f + s_whiskPh[w]) * s);
                }
                DrainMawConcept.MeshObj(tr, "whisker", DrainMawConcept.Tube(pts, s => Mathf.Lerp(0.008f, 0.002f, s), 5), DrainMawConcept.Body);
            }
            // 閉じたつぼみの中の光（噛んでから、ふくらみが口を離れるまで）
            float core = (OpenGrab ? Seg(t, tShut0 + 0.1f, tShut1) : Seg(t, tBite, tClose)) * (1f - Seg(t, tOverEnd, tOverEnd + 0.08f));
            if (core > 0.01f)
            {
                Vector3 cp = mouth + h.f * 0.14f;
                float boost = 0.8f + 0.7f * sq;
                DrainMawConcept.Halo(tr, cp, 0.75f * core * boost, AC(1f, 0.9f));
                DrainMawConcept.Halo(tr, cp, 0.35f * core * boost, ACw(0.9f));
            }
            // 巻きつく触手 8 本: 口の縁からつぼみの上を這い、らせんに巻きついて締め上げる
            if (!OpenGrab && t > tHoldEnd && t < tPullEnd + 0.05f)
            {
                Vector3 bc = mouth + h.f * 0.16f * HeadScale;
                float br = 0.30f * HeadScale * (1.02f - 0.10f * sq);
                for (int k = 0; k < 8; k++)
                {
                    float lagk = k * 0.035f;
                    float e = EOut(Seg(t, tHoldEnd + lagk, tWrapEnd - 0.12f + lagk * 0.5f));
                    if (t > tPullEnd) e *= 1f - Seg(t, tPullEnd, tPullEnd + 0.05f);
                    if (e < 0.02f) continue;
                    float a0 = k * Mathf.PI * 2f / 8f + 0.2f + (k % 2) * 0.25f;
                    float dirS = (k % 2 == 0) ? 1f : -1f;
                    var pts = new List<Vector3>();
                    Vector3 rim = mouth + (h.r * Mathf.Cos(a0) + h.u * Mathf.Sin(a0)) * R1 * 0.95f;
                    pts.Add(rim);
                    int steps = 28;
                    for (int q = 1; q <= steps; q++)
                    {
                        float s = q / (float)steps * e;
                        // 緯度: 後ろ（手の側）から前へ、経度: 1.3 周回り込む
                        float lat = Mathf.Lerp(-55f, 72f, s) * Mathf.Deg2Rad;
                        float lon = a0 + dirS * 1.3f * Mathf.PI * 2f * s;
                        Vector3 radial = h.r * Mathf.Cos(lon) + h.u * Mathf.Sin(lon);
                        float r = br * (1.03f + 0.04f * Mathf.Sin(s * 20f + k));
                        pts.Add(bc + (radial * Mathf.Cos(lat) + h.f * Mathf.Sin(lat)) * r);
                    }
                    float thk = 0.014f * (k % 3 == 0 ? 1.3f : 1f);
                    DrainMawConcept.MeshObj(tr, "wrapTight", DrainMawConcept.Tube(pts, s => Mathf.Lerp(thk, thk * 0.45f, s), 6), DrainMawConcept.Body);
                }
                // 締まるたびに漏れる光の輪
                if (sq > 0.5f)
                {
                    var c = AC(1f, 1f) * (sq - 0.5f) * 1.6f; c.a = 1f;
                    DrainMawConcept.Ring(tr, bc, h.f, br * 1.12f, 0.006f, c);
                }
            }
            // ふくらみの光
            if (bulgeAt >= 0f && t > tWiggleEnd)
                DrainMawConcept.Halo(tr, Axis(bulgeAt, L), Mathf.Max(0.25f, Rb(bulgeAt, L) * 4f), AC(1f, 0.8f));
            // 噛んだ瞬間の衝撃の輪（広がって消える）
            float ringK = Seg(t, 0.36f, tHoldEnd);
            if (t > 0.36f && t < tHoldEnd)
            {
                var c = new Color(1.6f, 0.5f, 3.4f, 1f) * (1f - ringK); c.a = 1f;
                DrainMawConcept.Ring(tr, mouth + h.f * 0.15f * HeadScale, h.f, Mathf.Lerp(0.35f, 0.8f, EOut(ringK)) * HeadScale, 0.006f, c);
            }
            // ゴクンが手首に着いた輪
            float gk = Seg(t, tGulpEnd - 0.03f, tGulpEnd + 0.09f);
            if (t > tGulpEnd - 0.03f && t < tGulpEnd + 0.09f)
            {
                var c = AC(1f, 1f) * (1f - gk); c.a = 1f;
                DrainMawConcept.Ring(tr, wrist + h0.f * 0.05f, h0.f, Mathf.Lerp(0.06f, 0.22f, EOut(gk)), 0.006f, c);
                DrainMawConcept.Halo(tr, h0.o, 0.5f * (1f - gk), AC(1.05f, 0.9f));
            }
            // 紫の息
            float puff = Seg(t, tBloom0 + 0.02f, tBloom1 + 0.1f);
            if (t > tBloom0 + 0.02f && t < tBloom1 + 0.17f)
            {
                float fade = 1f - Seg(t, tBloom1 + 0.06f, tBloom1 + 0.17f);
                for (int k = 0; k < 16; k++)
                {
                    float a = k / 16f * Mathf.PI * 2f + k * 0.37f;
                    Vector3 rad = h.r * Mathf.Cos(a) + h.u * Mathf.Sin(a);
                    Vector3 p0 = mouth + h.f * 0.12f + rad * R1 * 0.5f;
                    float len = (0.18f + 0.14f * Mathf.Sin(k * 1.7f)) * EOut(puff);
                    var sp = new List<Vector3> { p0, p0 + (rad * 0.8f + h.f * 0.6f).normalized * len * 0.5f, p0 + (rad + h.f * 0.4f).normalized * len };
                    var col = new Color(1.8f, 0.7f, 3.4f, 1f) * fade; col.a = 1f;
                    DrainMawConcept.MeshObj(tr, "puff", DrainMawConcept.Tube(sp, s => 0.011f * (1f - s), 5), DrainMawConcept.GlowMat(col));
                }
            }
        }
        // 前腕の光（持っている印）
        if (armGlow > 0.01f)
        {
            Vector3 ax = (wrist - elbow).normalized;
            Vector3 b1 = Vector3.Cross(ax, Vector3.up).normalized; Vector3 b2 = Vector3.Cross(ax, b1);
            for (int i = 0; i < 4; i++)
            {
                var pts = new List<Vector3>();
                float ph = i * Mathf.PI * 2f / 4;
                for (int k = 0; k <= 40; k++) { float s = k / 40f; float a = ph + 1.6f * Mathf.PI * 2f * s; pts.Add(Vector3.Lerp(elbow, wrist, s) + (b1 * Mathf.Cos(a) + b2 * Mathf.Sin(a)) * 0.045f * (1f + 0.15f * Mathf.Sin(s * 9f + i))); }
                var c = AC(0.95f, 1f) * armGlow; c.a = 1f;
                DrainMawConcept.MeshObj(tr, "armGlow", DrainMawConcept.Tube(pts, s => 0.006f, 5, false), DrainMawConcept.GlowMat(c));
            }
        }
        return root;
    }
}
