using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 吸えた魔法が、細かい光の粒にほどけてドレインホールの渦の奥へ流れ込む（2026-10-21）。
/// 本人「吸うことが成功した魔法は全部細かいパーティクルになってドレインホールに吸われるのがいい」。
///
/// ・粒は「吸えたものが崩れるときだけ」出る（渦の側には付けない ―― 10/8・10/19 に渦の飾りの粒は安っぽいと外した）
/// ・外側から先に崩れる（出す位置の半径が、時間とともに外→内へ縮む）
/// ・まっすぐ飛ばさず、らせんを描いて加速しながら渦の奥へ。色は元の魔法の色
/// ・止め・スロー・初めて覚える演出の停止中も見えるよう、実時間で進む
/// 粒ごとの出発点は randomSeed を鍵に自分で持つ（CustomData は保たれず、粒が止まったまま残った）。
/// 呼び方: PlayerDrainHoleSkill.PlayAbsorbDissolve（火球・魔法陣から）
/// </summary>
public sealed class AbsorbDissolveFx : MonoBehaviour
{
    public static bool Enabled = true;
    /// <summary>
    /// ON: 吸えた魔法は、止め（ヒットストップ）の瞬間にその形のまま細かい粒に変わり、<see cref="ShatterHoldSeconds"/> 止まってから
    /// 口の奥へ吸い込まれる（2026-10-28）。OFF で前の「口の前で粘ってから崩れる」に戻る。
    /// </summary>
    public static bool ShatterOnAbsorb = true;
    /// <summary>粒になってから飛び立つまで止まっている時間（実時間）。止めの長さに合わせる。</summary>
    public static float ShatterHoldSeconds = 0.12f;
    /// <summary>遠い粒から近い粒まで、飛び立つ時刻をずらす幅（実時間）。</summary>
    public static float ShatterStaggerSeconds = 0.14f;
    /// <summary>粒が口の奥へ着くまでの時間（実時間）。「すぐ吸収される」ように短く。</summary>
    public static float ShatterFlySeconds = 0.3f;
    /// <summary>形 1 つあたりの粒の数の目安。</summary>
    public static int ShatterPointCount = 340;
    /// <summary>確認用: 粒の進みを遅くする（撮影で瞬間を見るため）。1 が普段。</summary>
    public static float DebugTimeScale = 1f;
    /// <summary>形の粒の明るさ（材質の色に掛ける HDR）。粒の色は 0〜1 にしか持てないので、明るさはここで出す。</summary>
    public static float ShatterGlow = 3.2f;

    static float Smooth01(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    static Texture2D s_dot;
    static Texture2D DotTex()
    {
        if (s_dot != null) return s_dot;
        const int N = 32;
        s_dot = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "AbsorbShatterDot", hideFlags = HideFlags.DontSave };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float d2 = dx * dx + dy * dy;
                float a = Mathf.Clamp01(Mathf.Exp(-d2 * 9f) * 1.15f - 0.02f);
                px[y * N + x] = new Color(1f, 1f, 1f, a);
            }
        s_dot.SetPixels(px);
        s_dot.Apply();
        return s_dot;
    }

    static Material s_boosted;
    static Material s_boostedFrom;
    /// <summary>粒の色（色合い）に HDR の明るさを掛けられる加算の材質（URP Particles/Unlit）。テクスチャは元の材質のもの。</summary>
    static Material Boosted(Material src)
    {
        if (s_boosted != null && s_boostedFrom == src)
        {
            s_boosted.SetColor("_BaseColor", new Color(ShatterGlow, ShatterGlow, ShatterGlow, 1f));
            return s_boosted;
        }
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null || src == null)
            return src;
        var m = new Material(sh) { name = "AbsorbShatter (runtime)", hideFlags = HideFlags.DontSave };
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 2f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        m.SetFloat("_ZWrite", 0f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3100;
        // 元の材質のテクスチャは 1 チャンネル（赤）なので使えない。白い芯から柔らかく消える丸を作る（伸ばすと筋になる）
        m.SetTexture("_BaseMap", DotTex());
        m.SetColor("_BaseColor", new Color(ShatterGlow, ShatterGlow, ShatterGlow, 1f));
        s_boosted = m;
        s_boostedFrom = src;
        return m;
    }
    /// <summary>検証用: 最後に動かした粒の数。</summary>
    public static int LastAlive;
    /// <summary>最後に形のまま粒にした魔法（魔法陣など）の中心と、そのときの実時間。後から続く魔力の流れが、ここを通って口へ入る（2026-11-10）。</summary>
    public static Vector3 LastPointsCenter;
    public static float LastPointsTime = -99f;

    struct Meta { public Vector3 from; public float born, phase, spiral, life, size; }

    ParticleSystem _ps;
    ParticleSystem.Particle[] _buf;
    readonly Dictionary<uint, Meta> _meta = new Dictionary<uint, Meta>();
    Func<Vector3> _target;
    Vector3 _center;
    float _radius;
    Color _color;
    float _t, _delay, _emitSeconds, _flyTime;
    int _total, _emitted;
    uint _nextSeed = 1;
    // 形のまま止まって粒になる（2026-10-28 本人「吸う時に、ヒットストップで止めて、その瞬間にエフェクトが細かい魔力の粒になって、
    // 次にすぐ、ドレインホールに吸収される感じにしたい」）。点の位置に一度に出し、hold の間はその場で光り、
    // 口から遠い粒から順に飛び立つ。
    Vector3[] _points;
    float _hold;
    float _stagger;
    // 魔法陣の後ろに吸い付いていく魔力（2026-11-10 本人「魔方陣の後ろに魔力が吸い付いてく感じね」）。
    // 敵の体から出た粒が、先に吸われていく魔法陣の位置（_via）を通ってから口へ入る。体→魔法陣→口が一本の流れに見える
    bool _trail;
    Func<Vector3> _source;
    Vector3 _via;

    /// <summary>
    /// 体（source）から粒を少しずつ出し、via（先に吸われた魔法陣の位置）を通る曲線で口の奥へ流す。
    /// </summary>
    public static void PlayTrail(Material material, Func<Vector3> source, float radius, Vector3 via, Color color, Func<Vector3> target,
        float delay, float emitSeconds, float flyTime, float density = 1f)
    {
        if (!Enabled || material == null || target == null || source == null || !Application.isPlaying)
            return;
        material = Boosted(material);   // 魔法陣の粒と同じ光り方（色は 0〜1 の色合い、明るさは材質側）
        var go = new GameObject("AbsorbDissolveFx_Trail");
        var fx = go.AddComponent<AbsorbDissolveFx>();
        fx._trail = true;
        fx._source = source;
        fx._via = via;
        fx.Init(material, source(), radius, color, target, delay, emitSeconds, flyTime, density);
    }

    /// <summary>
    /// エフェクトの形（点の並び）のまま一瞬で粒にし、hold 秒（実時間）止まってから、遠い粒から順に口の奥へ吸い込む。
    /// </summary>
    public static void PlayFromPoints(Material material, Vector3[] points, Color color, Func<Vector3> target,
        float hold, float stagger, float flyTime)
    {
        if (!Enabled || material == null || target == null || points == null || points.Length == 0 || !Application.isPlaying)
            return;
        material = Boosted(material);
        var go = new GameObject("AbsorbDissolveFx_Points");
        var fx = go.AddComponent<AbsorbDissolveFx>();
        fx._points = points;
        fx._hold = Mathf.Max(0f, hold);
        fx._stagger = Mathf.Max(0f, stagger);
        Vector3 c = Vector3.zero;
        for (int i = 0; i < points.Length; i++) c += points[i];
        c /= points.Length;
        LastPointsCenter = c;
        LastPointsTime = Time.unscaledTime;
        fx.Init(material, c, 1f, color, target, 0f, 0.02f, flyTime, 1f);
        fx._total = Mathf.Min(points.Length, 900);
        fx._buf = new ParticleSystem.Particle[fx._total];
        var main = fx._ps.main;
        main.maxParticles = fx._total;
    }

    public static void Play(Material material, Vector3 center, float radius, Color color, Func<Vector3> target,
        float delay, float emitSeconds, float flyTime, float density = 1f)
    {
        if (!Enabled || material == null || target == null || !Application.isPlaying)
            return;
        var go = new GameObject("AbsorbDissolveFx");
        go.AddComponent<AbsorbDissolveFx>().Init(material, center, radius, color, target, delay, emitSeconds, flyTime, density);
    }

    void Init(Material material, Vector3 center, float radius, Color color, Func<Vector3> target,
        float delay, float emitSeconds, float flyTime, float density)
    {
        _center = center;
        _radius = Mathf.Clamp(radius, 0.08f, 2.5f);
        _color = color;
        _target = target;
        _delay = Mathf.Max(0f, delay);
        _emitSeconds = Mathf.Max(0.02f, emitSeconds);
        _flyTime = Mathf.Max(0.08f, flyTime);
        _total = Mathf.Clamp(Mathf.RoundToInt((110f + _radius * 320f) * Mathf.Max(0.1f, density)), 20, 500);
        _buf = new ParticleSystem.Particle[_total];

        _ps = gameObject.AddComponent<ParticleSystem>();
        _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = _ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 5f;
        main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = _total;
        main.startLifetime = 10f;
        main.startSpeed = 0f;
        main.gravityModifier = 0f;
        var em = _ps.emission; em.enabled = false;
        var shape = _ps.shape; shape.enabled = false;
        var r = GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.018f;
        r.lengthScale = 1.6f;
        r.sortingOrder = 300; // 渦（透明）より手前に描く
        r.minParticleSize = 0f;
        r.maxParticleSize = 1f;
        _ps.Play();
    }

    void EmitPointsOnce(float now)
    {
        if (_emitted >= _total)
            return;
        Vector3 target = _target();
        // 口から遠い順に飛び立つ（近い粒が先に消えると、形が手前から欠けて見える）
        float maxD = 0.01f;
        for (int i = 0; i < _total; i++) maxD = Mathf.Max(maxD, Vector3.Distance(_points[i], target));
        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < _total; i++)
        {
            Vector3 p = _points[i];
            float far01 = Vector3.Distance(p, target) / maxD;
            float size = UnityEngine.Random.Range(0.045f, 0.11f);
            uint seed = _nextSeed++;
            ep.position = p;
            ep.startSize = size;
            ep.startColor = _color;
            ep.startLifetime = 10f;
            ep.velocity = Vector3.zero;
            ep.randomSeed = seed;
            _ps.Emit(ep, 1);
            _meta[seed] = new Meta
            {
                from = p,
                born = now + _hold + (1f - far01) * _stagger + UnityEngine.Random.Range(0f, 0.04f),
                size = size,
                phase = UnityEngine.Random.Range(0f, Mathf.PI * 2f),
                spiral = UnityEngine.Random.Range(0.06f, 0.3f),
                life = _flyTime * UnityEngine.Random.Range(0.8f, 1.2f),
            };
        }
        _emitted = _total;
        _delay = _hold + _stagger;
    }

    void LateUpdate()
    {
        if (_ps == null) { Destroy(gameObject); return; }
        // 普段は実時間。コマ撮り中は 1 コマ = 1/fps で数える（HitStopClock と同じ。画面ごと止める長さと揃い、動画でも本当の速さで写る）
        float dt = HitStopClock.Delta * Mathf.Max(0.01f, DebugTimeScale);
        _t += dt;
        float now = _t;

        if (_points != null)
        {
            EmitPointsOnce(now);
            goto Move;
        }

        // 出す（外側から先に）
        float e01 = Mathf.Clamp01((_t - _delay) / _emitSeconds);
        int want = _t < _delay ? 0 : Mathf.RoundToInt(_total * e01);
        if (want > _emitted)
        {
            var ep = new ParticleSystem.EmitParams();
            for (int i = _emitted; i < want; i++)
            {
                float k = i / (float)_total; // 0 外側 → 1 内側
                float shell = _radius * Mathf.Lerp(1f, 0.15f, k) * UnityEngine.Random.Range(0.75f, 1.05f);
                Vector3 p = _trail
                    ? _source() + UnityEngine.Random.insideUnitSphere * _radius
                    : _center + UnityEngine.Random.onUnitSphere * shell;
                float size = _trail
                    ? UnityEngine.Random.Range(0.05f, 0.11f)
                    : UnityEngine.Random.Range(0.07f, 0.16f) * Mathf.Lerp(1f, 1.5f, Mathf.Clamp01(_radius));
                uint seed = _nextSeed++;
                ep.position = p;
                ep.startSize = size;
                ep.startColor = _color;
                ep.startLifetime = 10f;
                ep.velocity = Vector3.zero;
                ep.randomSeed = seed;
                _ps.Emit(ep, 1);
                _meta[seed] = new Meta
                {
                    from = p, born = now, size = size,
                    phase = UnityEngine.Random.Range(0f, Mathf.PI * 2f),
                    spiral = _trail ? UnityEngine.Random.Range(0.03f, 0.14f) : Mathf.Max(0.12f, _radius * UnityEngine.Random.Range(0.5f, 1.1f)),
                    life = _flyTime * UnityEngine.Random.Range(0.75f, 1.25f),
                };
            }
            _emitted = want;
        }

        Move:
        // 動かす
        Vector3 target = _target();
        int c = _ps.GetParticles(_buf);
        int alive = 0;
        for (int i = 0; i < c; i++)
        {
            if (!_meta.TryGetValue(_buf[i].randomSeed, out Meta m))
            {
                _buf[i].remainingLifetime = 0f;
                continue;
            }
            bool waiting = now < m.born;
            float u = Mathf.Clamp01((now - m.born) / Mathf.Max(0.01f, m.life));
            // 流れ（_trail）は体を離れてすぐ魔法陣へ向かい、口の手前で速くなる
            float e = _points != null ? u * u : (_trail ? u * (0.55f + 0.45f * u) : u * u * u);
            Vector3 dir = target - m.from;
            float dist = dir.magnitude;
            Vector3 axis = dist > 1e-4f ? dir / dist : Vector3.forward;
            Vector3 side = Vector3.Cross(axis, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(axis, Vector3.right);
            side.Normalize();
            Vector3 up = Vector3.Cross(side, axis);
            float ang = m.phase + e * Mathf.PI * 3f;
            float sr = m.spiral * Mathf.Sin(Mathf.PI * Mathf.Min(1f, u * 1.4f)) * (1f - e);
            Vector3 basePos;
            if (_trail)
            {
                // via を e=0.5 で通る 2 次ベジェ（制御点 = 2·via − (from+target)/2）
                Vector3 ctrl = 2f * _via - 0.5f * (m.from + target);
                float ie = 1f - e;
                basePos = ie * ie * m.from + 2f * ie * e * ctrl + e * e * target;
            }
            else
                basePos = Vector3.Lerp(m.from, target, e);
            Vector3 pos = basePos + (side * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * sr;
            // 伸びの長さは画面上の速さで決める（確認用の遅回しでも同じ見た目）。口がカメラの近くにあるので、伸びすぎないよう頭打ちにする
            float rdt = HitStopClock.Delta;
            Vector3 vel = rdt > 1e-5f ? (pos - _buf[i].position) / rdt : Vector3.zero;
            if ((_points != null || _trail) && vel.sqrMagnitude > 14f * 14f) vel = vel.normalized * 14f;
            // 止まっている間も向きを持たせる（伸ばす描き方は速さ 0 だと描かれない）。口の方を向いた短い粒にする
            if (_points != null && vel.sqrMagnitude < 0.25f)
            {
                Vector3 toT = target - pos;
                vel = (toT.sqrMagnitude > 1e-4f ? toT.normalized : Vector3.up) * 0.5f;
            }
            _buf[i].position = pos;
            _buf[i].velocity = vel;
            _buf[i].startSize = m.size * Mathf.Lerp(1f, 0.35f, e);
            float alpha = _points != null
                ? (waiting ? Mathf.Lerp(0.8f, 1f, 0.5f + 0.5f * Mathf.Sin(now * 60f + m.phase)) : (1f - Smooth01((u - 0.8f) / 0.2f)))
                : Mathf.Clamp01(u / 0.08f) * (1f - Smooth01((u - 0.8f) / 0.2f));
            // （2026-10-28 直し: 前は Mathf.SmoothStep(0.8, 1, u) を「0.8〜1 の間で 0→1」と思って使っていたが、Unity のそれは
            //  0.8 と 1 の間を補間する関数なので、粒の濃さがずっと 0〜0.2 しかなく、薄く灰色に見えていた）
            Color col = _color; col.a *= alpha;
            _buf[i].startColor = col;
            if (u >= 1f)
            {
                _buf[i].remainingLifetime = 0f;
                _meta.Remove(_buf[i].randomSeed);
            }
            else
            {
                _buf[i].remainingLifetime = 10f;
                alive++;
            }
        }
        _ps.SetParticles(_buf, c);
        LastAlive = alive;

        if (_emitted >= _total && alive == 0 && _t > _delay + _emitSeconds + 0.05f)
            Destroy(gameObject);
        if (_t > 6f)
            Destroy(gameObject);
    }
}
