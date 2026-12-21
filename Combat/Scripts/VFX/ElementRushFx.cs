using System.Collections.Generic;
using UnityEngine;

/// <summary>突進の属性（2026-10-22）。風 = 突風突進（今までの WindRushFx）、炎 = 炎の突進、水 = 水のジェット突進。</summary>
public enum RushElement
{
    Wind = 0,
    Fire = 1,
    /// <summary>氷（2026-10-28 本人「水ごろつきじゃなくて氷ごろつきに」。値 2 は前の水。シリアライズ済みの値をそのまま氷として読む）。</summary>
    Ice = 2,
    /// <summary>白（無属性）。2026-11-15 本人「白い無属性の突進を覚える」。形は風と同じで、色だけ白。体に属性（魂・鉱石）が付いていればその属性の突進になる。</summary>
    White = 3,
}

/// <summary>
/// 風の突進の見た目（WindRushFx・WindRushStrokes・風の材質）を炎・水の色に塗り替える（2026-10-22 本人「風突進をコピーして、水と炎にシェーダーを合わせる」）。
/// 形・動き・シェーダーは風と同じ。材質は風の材質を複製して色だけ変える（実行時に作って使い回す）。
/// </summary>
public static class RushPalette
{
    static readonly Dictionary<long, Material> s_variants = new Dictionary<long, Material>();

    /// <summary>風の色（緑〜白）を、同じ明るさの炎・水の色に置き換える。白い芯は白っぽいまま（炎は黄白・水は青白）。</summary>
    /// <summary>
    /// 緑の突進（RushElement.Wind）を草の色（若葉の緑）に寄せる（2026-11-16）。風の色は青緑で、氷の水色と並ぶと見分けにくかった。
    /// 緑の突進は今は草の突進なので、草の色にする。OFF で前の風の色。
    /// </summary>
    public static bool GrassGreen = true;

    public static Color Recolor(Color c, RushElement e)
    {
        if (e == RushElement.Wind && !GrassGreen) return c;
        float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        float min = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
        if (max <= 1e-4f) return c;
        float white = Mathf.Clamp01(min / max);      // 1 = 白い芯、0 = 濃い色
        // 氷（2026-10-28 水 → 氷）は水より白っぽく・淡い水色
        Color hue = e == RushElement.Fire ? new Color(1f, 0.3f, 0.04f) : e == RushElement.White ? new Color(0.78f, 0.82f, 0.9f) : e == RushElement.Wind ? new Color(0.32f, 0.85f, 0.12f) : new Color(0.3f, 0.66f, 1f);
        Color core = e == RushElement.Fire ? new Color(1f, 0.66f, 0.3f) : e == RushElement.White ? new Color(1f, 1f, 1f) : e == RushElement.Wind ? new Color(0.88f, 1f, 0.68f) : new Color(0.86f, 0.95f, 1f);
        Color k = Color.Lerp(hue, core, white * white * 0.85f);
        float boost = e == RushElement.Fire ? 1.15f : 1.05f;
        return new Color(k.r * max * boost, k.g * max * boost, k.b * max * boost, c.a);
    }

    static readonly string[] ColorProps = { "_CoreColor", "_EdgeColor", "_RimColor", "_BaseColor", "_Color", "_TintColor", "_EmissionColor" };

    /// <summary>材質の風以外の版（色だけ変えた複製）。風ならそのまま返す。</summary>
    public static Material Variant(Material baseMat, RushElement e, Texture overrideBaseMap = null)
    {
        if (baseMat == null || (e == RushElement.Wind && !GrassGreen)) return baseMat;
        long key = ((long)baseMat.GetInstanceID() << 4) | (long)e;
        if (s_variants.TryGetValue(key, out Material m) && m != null) return m;
        m = new Material(baseMat) { name = baseMat.name + "_" + e, hideFlags = HideFlags.DontSave };
        foreach (string p in ColorProps)
            if (m.HasProperty(p)) m.SetColor(p, Recolor(m.GetColor(p), e));
        if (e == RushElement.Fire)
        {
            // 炎はちらつきを強く・速く流す
            if (m.HasProperty("_NoiseAmount")) m.SetFloat("_NoiseAmount", Mathf.Min(1f, m.GetFloat("_NoiseAmount") * 1.3f));
            if (m.HasProperty("_ScrollSpeed")) m.SetFloat("_ScrollSpeed", m.GetFloat("_ScrollSpeed") * 1.7f);
        }
        else if (e != RushElement.Wind && m.HasProperty("_ScrollSpeed")) m.SetFloat("_ScrollSpeed", m.GetFloat("_ScrollSpeed") * 1.25f);
        if (overrideBaseMap != null && m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", overrideBaseMap);
        s_variants[key] = m;
        return m;
    }
}

/// <summary>
/// 炎の突進・氷の突進（10/28 まで水のジェット突進）の見た目（2026-10-22 本人「炎の突進（通った跡がしばらく燃える）と水のジェット突進」）。
/// <see cref="WindRushFx"/> が属性を持つと、溜め・発進・突進中の呼び出しをこちらへ回す（風の刃は出さない）。
/// 敵（ゴロツキ）とプレイヤー（奪った技）の両方が同じ呼び出しで使う。
/// <para>
/// ・炎: 溜めで体のまわりに炎が立ちのぼり、発進で背中へ炎が噴き出す。突進中は体が炎に包まれ、通った床に炎の帯が残ってしばらく燃える（<see cref="ElementRushTrail"/>）。<br/>
/// ・水: 溜めで水が体のまわりを渦巻き、発進で背中へ水が噴き出す（ジェット）。突進中は背中から水の噴流と飛沫が出続ける。
/// </para>
/// 物理の判定・ダメージは突進の部品側（敵 = EnemyTelegraphedSpinCharge、プレイヤー = PlayerSpinChargeSkill）のまま。炎の帯の焼けるダメージだけここ（帯）が持つ。
/// </summary>
[DisallowMultipleComponent]
public sealed class ElementRushFx : MonoBehaviour
{
    public RushElement element = RushElement.Fire;
    public float bodyRadius = 0.8f;
    public float centerHeight = 0.7f;
    [Tooltip("true = プレイヤーの技（帯は敵を焼く）。false = 敵の技（帯はプレイヤーを焼く）。")]
    public bool ownerIsPlayer;
    [Tooltip("炎の帯が 0.5 秒ごとに与えるダメージ。")]
    public float trailDamage = 12f;
    [Tooltip("炎の帯が燃えている秒数。")]
    public float trailSeconds = 3.2f;

    ParticleSystem _body;    // 体のまわり（溜め・突進中）
    ParticleSystem _jet;     // 背中の噴き出し（伸ばした筋）
    ParticleSystem _spray;   // 水の飛沫・火の粉（重力あり）
    ParticleSystem _burst;   // 発進の一発
    readonly List<Material> _ownedMats = new List<Material>();
    bool _gathering, _dashing;
    float _gather01;
    Vector3 _dir = Vector3.forward;
    Vector3 _lastTrailPos;
    bool _hasTrailPos;
    float _accBody, _accJet, _accSpray;

    public static ElementRushFx For(Transform host, RushElement e, bool ownerIsPlayer)
    {
        if (host == null) return null;
        var fx = host.GetComponent<ElementRushFx>();
        if (fx == null) fx = host.gameObject.AddComponent<ElementRushFx>();
        if (fx.element != e || fx._body == null)
        {
            fx.element = e;
            fx.Rebuild();
        }
        fx.ownerIsPlayer = ownerIsPlayer;
        // プレイヤーの炎の突進の跡は早く消す（2026-11-14 本人「突進の炎はけっこう早く消える」）。敵の突進は今まで通り
        fx.trailSeconds = ownerIsPlayer ? PlayerTrailSeconds : EnemyTrailSeconds;
        return fx;
    }

    // ------------------------------------------------------------------ 呼び出し（WindRushFx と同じ名前）

    // 魔法陣に溜める（2026-10-28）: 置き場所があれば、溜めの粒は陣のまわりから陣へ集まる
    bool _hasAnchor;
    Vector3 _anchorC, _anchorN = Vector3.forward;
    float _anchorR = 1f;
    public void SetGatherAnchor(Vector3 center, Vector3 normal, float radius)
    {
        _hasAnchor = true; _anchorC = center; _anchorN = normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector3.forward; _anchorR = Mathf.Max(0.2f, radius);
    }

    public void BeginGather(Vector3 dir)
    {
        _hasAnchor = false;
        _gathering = true;
        _gather01 = 0f;
        _dir = Flat(dir);
    }

    public void TickGather(float t01, Vector3 dir)
    {
        _gather01 = Mathf.Clamp01(t01);
        _dir = Flat(dir);
    }

    public void ChargeStep(float sizeScale)
    {
        Vector3 c = Center();
        EmitBurst(c, Vector3.up, 24, 3f, 0.35f, 360f);
    }

    public void CancelGather() => _gathering = false;

    public void Launch(Vector3 dir)
    {
        _gathering = false;
        _dir = Flat(dir);
        Vector3 c = Center();
        // 背中へ噴き出す（炎の噴射・水の噴射）
        EmitBurst(c - _dir * (bodyRadius * 0.5f), -_dir, element == RushElement.Ice ? 55 : 60, element == RushElement.Ice ? 6.5f : 8f, 0.4f, 40f);
        EmitBurst(transform.position + Vector3.up * 0.1f, Vector3.up, 30, 4f, 0.3f, 360f);
    }

    public void BeginDash(Vector3 dir)
    {
        _dashing = true;
        _dir = Flat(dir);
        _hasTrailPos = false;
    }

    public void TickDash(Vector3 dir)
    {
        if (dir.sqrMagnitude > 1e-6f) _dir = Flat(dir);
    }

    public void EndDash()
    {
        _dashing = false;
        if (element == RushElement.Fire)
            DropTrail(true);
    }

    public void StopAll()
    {
        _gathering = false;
        _dashing = false;
    }

    void OnDisable() => StopAll();

    void OnDestroy()
    {
        foreach (Material m in _ownedMats) if (m != null) Destroy(m);
    }

    // ------------------------------------------------------------------ 毎フレーム

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (_body == null) return;
        Vector3 c = Center();
        float r = bodyRadius;
        if (_gathering)
        {
            // 溜め: 炎は体のまわりから立ちのぼる／水は体のまわりを渦巻いて集まる。満ちるほど多く
            float rate = Mathf.Lerp(20f, 90f, _gather01);
            _accBody += rate * dt;
            while (_accBody >= 1f)
            {
                _accBody -= 1f;
                if (_hasAnchor)
                {
                    // 陣の面の外側から、陣の縁へ吸い込まれる
                    Vector3 n = _anchorN;
                    Vector3 u1 = Vector3.Cross(n, Mathf.Abs(n.y) > 0.9f ? Vector3.right : Vector3.up).normalized;
                    Vector3 u2 = Vector3.Cross(n, u1);
                    float ang = Random.value * Mathf.PI * 2f;
                    Vector3 radial = u1 * Mathf.Cos(ang) + u2 * Mathf.Sin(ang);
                    Vector3 pa = _anchorC + radial * _anchorR * Random.Range(1.8f, 2.6f) + n * Random.Range(-0.4f, 0.4f) * _anchorR;
                    Vector3 tangent = Vector3.Cross(n, radial);
                    Vector3 va = -radial * Random.Range(2.2f, 3.6f) * _anchorR + tangent * Random.Range(1f, 2f) * _anchorR;
                    Emit(_body, pa, va, Random.Range(0.3f, 0.45f));
                    continue;
                }
                Vector3 off = Random.onUnitSphere; off.y = Mathf.Abs(off.y) * 0.6f - 0.2f;
                Vector3 p = c + off.normalized * r * Random.Range(0.9f, 1.4f);
                Vector3 v;
                if (element == RushElement.Fire)
                    v = Vector3.up * Random.Range(1.2f, 2.4f) - off * 0.4f;
                else
                {
                    Vector3 rad = p - c; rad.y = 0f;
                    Vector3 tan = Vector3.Cross(Vector3.up, rad.normalized);
                    v = tan * Random.Range(2.5f, 4f) - rad.normalized * 1.2f + Vector3.up * 0.3f;
                }
                Emit(_body, p, v, -1f);
            }
        }
        if (_dashing)
        {
            // 体を包む（World なので通った後ろへ流れて尾になる）
            _accBody += (element == RushElement.Fire ? 120f : 80f) * dt;
            while (_accBody >= 1f)
            {
                _accBody -= 1f;
                Vector3 off = Random.onUnitSphere;
                Vector3 p = c + off * r * Random.Range(0.6f, 1.05f);
                Vector3 v = element == RushElement.Fire ? Vector3.up * Random.Range(1f, 2.2f) + off * 0.5f : off * 0.8f - _dir * 2f;
                Emit(_body, p, v, -1f);
            }
            // 背中の噴流
            _accJet += (element == RushElement.Ice ? 45f : 60f) * dt;   // 氷: 背中に冷気の靄（少なく・ゆっくり）
            while (_accJet >= 1f)
            {
                _accJet -= 1f;
                Vector3 side = Random.insideUnitSphere * r * 0.35f;
                Vector3 p = c - _dir * r * 0.7f + side;
                Vector3 v = -_dir * Random.Range(element == RushElement.Ice ? 2.5f : 5f, element == RushElement.Ice ? 5f : 8f) + side * 2f;
                Emit(_jet, p, v, -1f);
            }
            _accSpray += (element == RushElement.Ice ? 55f : 30f) * dt;   // 氷: きらめく氷の粒
            while (_accSpray >= 1f)
            {
                _accSpray -= 1f;
                Vector3 p = c + Random.insideUnitSphere * r * 0.8f;
                Vector3 v = (-_dir * Random.Range(1f, 3f)) + Random.insideUnitSphere * 2f + Vector3.up * Random.Range(1f, 3f);
                Emit(_spray, p, v, -1f);
            }
            if (element == RushElement.Fire)
                DropTrail(false);
        }
    }

    /// <summary>プレイヤーの突進の跡: 消えるまでの秒・体の何 m 後ろに置くか（2026-11-14 本人「着弾地点より少し後ろにしないと、使っただけなのにダメージを喰らう」）。</summary>
    public static float PlayerTrailSeconds = 1.3f, PlayerTrailLag = 1.2f, EnemyTrailSeconds = 3.2f;
    Vector3 _trailStart;
    bool _trailStartPending;

    /// <summary>炎の帯を床に置く（0.7m ごと）。</summary>
    void DropTrail(bool force)
    {
        Vector3 here = transform.position;
        if (ownerIsPlayer)
        {
            // 体の真下ではなく少し後ろに置く。突進の止まった所（自分の足もと）には置かない
            if (!_hasTrailPos) { _trailStart = here; _hasTrailPos = true; _lastTrailPos = here; _trailStartPending = true; return; }
            Vector3 moved = here - _trailStart; moved.y = 0f;
            if (moved.magnitude < PlayerTrailLag) return;
            here -= _dir * PlayerTrailLag;
            if (_trailStartPending) { _trailStartPending = false; PlaceTrail(_trailStart); _lastTrailPos = _trailStart; }
        }
        else if (!_hasTrailPos)
        {
            _lastTrailPos = here;
            _hasTrailPos = true;
            PlaceTrail(here);
            return;
        }
        Vector3 d = here - _lastTrailPos; d.y = 0f;
        float len = d.magnitude;
        if (len < 0.7f && !(force && len > 0.2f)) return;
        // 速い突進で 1 フレームに何 m も進んでも、0.7m ごとに間を埋めて置く
        int n = Mathf.Max(1, Mathf.FloorToInt(len / 0.7f));
        for (int i = 1; i <= n; i++)
            PlaceTrail(Vector3.Lerp(_lastTrailPos, here, i / (float)n));
        _lastTrailPos = here;
    }

    void PlaceTrail(Vector3 at)
    {
        Vector3 ground = at + Vector3.up * 0.05f;
        // 自分の体（敵・プレイヤーの当たり）に当たったら飛ばして、その下の床を探す
        RaycastHit[] hits = Physics.RaycastAll(at + Vector3.up * 1f, Vector3.down, 3f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
            if (h.collider.GetComponentInParent<Health>() != null) continue;
            if (h.distance < best) { best = h.distance; ground = h.point + Vector3.up * 0.04f; }
        }
        ElementRushTrail.Spawn(ground, transform, ownerIsPlayer, trailDamage, trailSeconds, bodyRadius);
    }

    // ------------------------------------------------------------------ 粒

    Vector3 Center() => transform.position + Vector3.up * centerHeight;

    static Vector3 Flat(Vector3 d)
    {
        d.y = 0f;
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }

    static void Emit(ParticleSystem ps, Vector3 p, Vector3 v, float life)
    {
        if (ps == null) return;
        var ep = new ParticleSystem.EmitParams { position = p, velocity = v, applyShapeToPosition = false };
        if (life > 0f) ep.startLifetime = life;
        ps.Emit(ep, 1);
    }

    void EmitBurst(Vector3 at, Vector3 dir, int count, float speed, float life, float coneDeg)
    {
        if (_burst == null) return;
        for (int i = 0; i < count; i++)
        {
            Vector3 d = coneDeg >= 359f ? Random.onUnitSphere : Vector3.Slerp(dir, Random.onUnitSphere, coneDeg / 180f * Random.value);
            if (coneDeg >= 359f && d.y < 0f) d.y = -d.y * 0.3f;
            var ep = new ParticleSystem.EmitParams
            {
                position = at + Random.insideUnitSphere * 0.15f,
                velocity = d.normalized * Random.Range(speed * 0.5f, speed),
                startLifetime = Random.Range(life * 0.7f, life * 1.4f),
                applyShapeToPosition = false,
            };
            _burst.Emit(ep, 1);
        }
    }

    void Rebuild()
    {
        foreach (var ps in new[] { _body, _jet, _spray, _burst })
            if (ps != null) Destroy(ps.gameObject);
        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null) return;
        if (element == RushElement.Fire)
        {
            Material flame = cat.armorFlameMaterial != null ? cat.armorFlameMaterial : cat.particleAdditive;
            Material tongue = cat.armorFlameStretchMaterial != null ? cat.armorFlameStretchMaterial : cat.particleAdditive;
            _body = Make("RushFireBody", flame, new Vector2(0.3f, 0.5f), new Vector2(0.35f, 0.6f), 0f,
                FadeKeys(new Color(1f, 0.75f, 0.3f), new Color(1f, 0.4f, 0.08f), new Color(0.6f, 0.08f, 0.02f)), 0.9f, 0f);
            _jet = Make("RushFireJet", tongue, new Vector2(0.18f, 0.32f), new Vector2(0.12f, 0.22f), 0f,
                FadeKeys(new Color(1f, 0.95f, 0.6f), new Color(1f, 0.5f, 0.1f), new Color(0.5f, 0.06f, 0.02f)), 1f, 0.06f);
            _spray = Make("RushFireEmbers", cat.particleAdditive, new Vector2(0.4f, 0.9f), new Vector2(0.03f, 0.06f), -0.3f,
                FadeKeys(new Color(1f, 0.9f, 0.6f), new Color(1f, 0.5f, 0.12f), new Color(0.8f, 0.2f, 0.05f)), 1f, 0.05f);
            _burst = Make("RushFireBurst", flame, new Vector2(0.3f, 0.5f), new Vector2(0.4f, 0.7f), 0f,
                FadeKeys(new Color(1f, 0.85f, 0.45f), new Color(1f, 0.42f, 0.08f), new Color(0.4f, 0.05f, 0.02f)), 0.9f, 0f);
        }
        else
        {
            // 氷（2026-10-28 水 → 氷）: 体のまわりに霜のきらめき、背中に冷気の靄、細かい氷の粒がこぼれ落ちる。
            // 形の主役は WindRushHeroFx（青白い鞘）。ここは脇役なので少なめ・小さめ
            _body = Make("RushIceSparkle", cat.particleAdditive, new Vector2(0.25f, 0.45f), new Vector2(0.025f, 0.05f), 0f,
                FadeKeys(new Color(1f, 1f, 1f), new Color(0.7f, 0.92f, 1f), new Color(0.4f, 0.7f, 1f)), 1f, 0f);
            _jet = Make("RushIceMist", cat.particleAdditive, new Vector2(0.35f, 0.6f), new Vector2(0.35f, 0.6f), -0.05f,
                FadeKeys(new Color(0.85f, 0.95f, 1f), new Color(0.55f, 0.8f, 1f), new Color(0.3f, 0.55f, 0.9f)), 0.22f, 0f);
            _spray = Make("RushIceCrystals", cat.particleAdditive, new Vector2(0.45f, 0.8f), new Vector2(0.03f, 0.06f), 0.9f,
                FadeKeys(new Color(1f, 1f, 1f), new Color(0.75f, 0.94f, 1f), new Color(0.45f, 0.75f, 1f)), 1f, 0f);
            _burst = Make("RushIceBurst", cat.particleAdditive, new Vector2(0.3f, 0.55f), new Vector2(0.04f, 0.08f), 0.8f,
                FadeKeys(new Color(1f, 1f, 1f), new Color(0.7f, 0.92f, 1f), new Color(0.4f, 0.7f, 1f)), 1f, 0.04f);
        }
    }

    Material DropletMaterial(ElementCatalog cat)
    {
        if (cat.waterDropletTexture == null || cat.particleAdditive == null) return null;
        var m = new Material(cat.particleAdditive) { name = "RushWaterDrop", hideFlags = HideFlags.DontSave };   // 雫の絵は黒背景なので加算
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", cat.waterDropletTexture);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", cat.waterDropletTexture);
        _ownedMats.Add(m);
        return m;
    }

    static Gradient FadeKeys(Color a, Color b, Color c)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 0.35f), new GradientColorKey(c, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(0.7f, 0.55f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    ParticleSystem Make(string name, Material mat, Vector2 life, Vector2 size, float gravity, Gradient color, float alphaScale, float stretch)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main;
        m.loop = true;
        m.playOnAwake = false;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.maxParticles = 1500;
        m.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
        m.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        m.startSpeed = 0f;
        m.gravityModifier = gravity;
        m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        m.startColor = new Color(1f, 1f, 1f, alphaScale);
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;
        var col = ps.colorOverLifetime; col.enabled = true; col.color = color;
        var sz = ps.sizeOverLifetime; sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.4f, 1f), new Keyframe(1f, 0.4f)));
        var n = ps.noise; n.enabled = true; n.strength = 0.4f; n.frequency = 1.5f; n.quality = ParticleSystemNoiseQuality.Low;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (stretch > 0f)
        {
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = stretch;
            r.lengthScale = 1.6f;
        }
        ps.Play();
        return ps;
    }
}
