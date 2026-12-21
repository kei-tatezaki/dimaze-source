using UnityEngine;

/// <summary>
/// 敵に付く「燃焼」と「毒」。属性鉱石の武器エンチャントから付く。設計: 属性鉱石_設計.md §4
///
/// <para>
/// 燃焼 … <b>固定ダメージ</b>を短い間隔で。<br/>
/// 毒 … <b>最大HPの割合</b>を長い間隔で（1 回が重い）。ボスは倍率で弱める。<br/>
/// 重ねがけは延長だけ（強さは足さない）。防御は無視する。
/// </para>
///
/// <para>
/// ダメージは <see cref="DamageHitContext.DamageOverTime"/> で入れる ―― 凍結を割らない・のけぞらない・
/// 敵の被弾演出が出ない。代わりにここで小さな色付きの数字と、燃えている／毒が回っている粒を出す。
/// </para>
///
/// <para>
/// 既存の <see cref="EnemyPoisonDot"/>（ヘドロ弾の毒）とは別物として並べてある。
/// 敵の状態異常を共通化するのは、ステータスの見直し（ステータス設計_見直し_引き継ぎ.md）で決める。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyElementStatus : MonoBehaviour
{
    struct Dot
    {
        public float TickDamage;
        public float Interval;
        public float ExpireAt;
        public float NextTickAt;
        public bool Active;
    }

    Health _health;
    Transform _source;
    Dot _burn;
    Dot _poison;
    GameObject _burnFx;
    GameObject _poisonFx;

    public bool IsBurning => _burn.Active;
    public bool IsPoisoned => _poison.Active;

    /// <returns>新しく燃えはじめたら true（延長なら false）。</returns>
    public static bool ApplyBurn(Health target, Transform source, float tickDamage, float interval, float seconds)
    {
        EnemyElementStatus s = Resolve(target);
        if (s == null || tickDamage <= 0f || seconds <= 0f)
            return false;
        s._source = source;
        return s.Arm(ref s._burn, tickDamage, interval, seconds);
    }

    /// <returns>新しく毒が回ったら true（延長なら false）。</returns>
    public static bool ApplyPoison(Health target, Transform source, float maxHpRatio, float interval, float seconds, float bossScale)
    {
        EnemyElementStatus s = Resolve(target);
        if (s == null || maxHpRatio <= 0f || seconds <= 0f)
            return false;

        float scale = IsBoss(target) ? Mathf.Clamp01(bossScale) : 1f;
        float tick = Mathf.Max(0.1f, target.maxHealth * maxHpRatio * scale);
        s._source = source;
        return s.Arm(ref s._poison, tick, interval, seconds);
    }

    static EnemyElementStatus Resolve(Health target)
    {
        if (target == null || target.IsDead || target.CompareTag("Player"))
            return null;
        var s = target.GetComponent<EnemyElementStatus>();
        if (s == null)
            s = target.gameObject.AddComponent<EnemyElementStatus>();
        s._health = target;
        return s;
    }

    static bool IsBoss(Health target) =>
        target.GetComponentInParent<BossScreenHealthBar>() != null
        || target.GetComponentInChildren<BossScreenHealthBar>(true) != null;

    bool Arm(ref Dot dot, float tickDamage, float interval, float seconds)
    {
        bool fresh = !dot.Active;
        dot.TickDamage = tickDamage;
        dot.Interval = Mathf.Max(0.05f, interval);
        dot.ExpireAt = Mathf.Max(dot.ExpireAt, Time.time + seconds);
        // 掛け直しで刻みを先送りしない（EnemyPoisonDot と同じ理由）。
        if (fresh || dot.NextTickAt <= Time.time)
            dot.NextTickAt = Time.time + dot.Interval;
        dot.Active = true;
        return fresh;
    }

    void Update()
    {
        if (SceneTravelCombatSuspend.IsActive)
        {
            float dt = Time.deltaTime;
            _burn.ExpireAt += dt; _burn.NextTickAt += dt;
            _poison.ExpireAt += dt; _poison.NextTickAt += dt;
            return;
        }

        if (_health == null || _health.IsDead)
        {
            StopAll();
            return;
        }

        Tick(ref _burn, ElementKind.Fire);
        Tick(ref _poison, ElementKind.Poison);
        SyncFx();
        if (_burnLight != null)
            _burnLight.intensity = 1.6f + Mathf.PerlinNoise(Time.time * 9f, transform.position.x) * 1.6f;

        if (!_burn.Active && !_poison.Active && _burnFx == null && _poisonFx == null)
            Destroy(this);
    }

    void Tick(ref Dot dot, ElementKind kind)
    {
        if (!dot.Active)
            return;

        float now = Time.time;
        if (now >= dot.ExpireAt)
        {
            dot.Active = false;
            return;
        }

        if (now < dot.NextTickAt)
            return;
        dot.NextTickAt = now + dot.Interval;

        Vector3 at = BodyCenter();
        var context = new DamageHitContext(at, true, -1, _source, false, 0f, true);
        _health.TakeDamageIgnoringDefense(dot.TickDamage, in context);

        ElementCatalog.Entry e = ElementCatalog.Instance.Get(kind);
        DamagePopupSpawner spawner = DamagePopupSpawner.Ensure();
        if (spawner != null)
            spawner.TrySpawn(dot.TickDamage, at + Random.insideUnitSphere * 0.2f, 0.72f, e.color);

        // 火傷は痛そうに（2026-11-16 本人「もっと痛そうにしないと燃えてるからわからない」）:
        // 刻みのたびに体が光り、ジュッと鳴って火の粉が弾ける
        if (kind == ElementKind.Fire)
        {
            if (_flash == null) _flash = GetComponentInChildren<EnemyHitFlash>(true);
            if (_flash != null) _flash.Flash(0.85f, 0.22f);
            if (e.procClip != null)
                CombatOneShotAudio.PlayAtPoint(e.procClip, at, e.procVolume * 0.7f, 0.85f, 1.1f);
            ElementHitVfx.SpawnIgnite(at + Random.insideUnitSphere * 0.3f);
        }
    }

    EnemyHitFlash _flash;
    Light _burnLight;

    void SyncFx()
    {
        if (_burn.Active && _burnFx == null)
        {
            _burnFx = BuildBurnFx();
            PlayerElementBodyAura.SetBurning(gameObject, true);   // 体の表面全体から炎（2026-11-16）
        }
        else if (!_burn.Active && _burnFx != null)
        {
            if (_burnLight != null) { Destroy(_burnLight.gameObject); _burnLight = null; }
            PlayerElementBodyAura.SetBurning(gameObject, false);
            ElementFx.StopAndDestroy(_burnFx, 1.5f);
            _burnFx = null;
        }

        if (_poison.Active && _poisonFx == null)
            _poisonFx = BuildPoisonFx();
        else if (!_poison.Active && _poisonFx != null)
        {
            ElementFx.StopAndDestroy(_poisonFx, 1.5f);
            _poisonFx = null;
        }
    }

    void StopAll()
    {
        PlayerElementBodyAura.SetBurning(gameObject, false);
        _burn.Active = false;
        _poison.Active = false;
        if (_burnFx != null) { ElementFx.StopAndDestroy(_burnFx, 1.5f); _burnFx = null; }
        if (_poisonFx != null) { ElementFx.StopAndDestroy(_poisonFx, 1.5f); _poisonFx = null; }
        enabled = false;
        Destroy(this, 0.1f);
    }

    void OnDisable()
    {
        PlayerElementBodyAura.SetBurning(gameObject, false);
        if (_burnFx != null) { ElementFx.StopAndDestroy(_burnFx, 1f); _burnFx = null; }
        if (_poisonFx != null) { ElementFx.StopAndDestroy(_poisonFx, 1f); _poisonFx = null; }
    }

    Bounds BodyBounds()
    {
        EnemyHurtVolume hurt = GetComponentInChildren<EnemyHurtVolume>(true);
        if (hurt != null && hurt.HurtCollider != null)
            return hurt.HurtCollider.bounds;

        Renderer[] rs = GetComponentsInChildren<SkinnedMeshRenderer>(false);
        if (rs.Length > 0)
        {
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }
        return new Bounds(transform.position + Vector3.up, new Vector3(0.8f, 1.8f, 0.8f));
    }

    Vector3 BodyCenter() => BodyBounds().center;

    GameObject BuildBurnFx()
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Fire);
        Bounds b = BodyBounds();
        var root = new GameObject("Burning");
        root.transform.SetParent(transform, false);
        root.transform.position = b.center;
        float w = Mathf.Max(0.2f, Mathf.Min(b.extents.x, b.extents.z));

        ElementFx.Recipe flame = ElementFx.Defaults;
        // 体全体が炎に包まれる（2026-11-16 本人「燃えてるとちゃんと燃えるように」。前は小さな火がちらつくだけだった）
        flame.rate = 30f;
        flame.life = new Vector2(0.35f, 0.7f);
        flame.speed = new Vector2(0f, 0.3f);
        flame.size = new Vector2(0.25f, 0.5f);
        flame.colorA = ElementFx.WithAlpha(new Color(1f, 0.75f, 0.25f), 0.7f);
        flame.colorB = ElementFx.WithAlpha(new Color(1f, 0.28f, 0.05f), 0.6f);
        flame.drift = new Vector3(0f, 1.7f, 0f);
        flame.noise = 0.5f;
        flame.sizeEnd = 0.15f;
        flame.shape = ParticleSystemShapeType.Box;
        flame.box = new Vector3(w * 1.4f, b.size.y * 0.7f, w * 1.4f);
        ElementFx.Build("Flames", root.transform, Vector3.zero, flame);

        ElementFx.Recipe embers = ElementFx.Defaults;
        embers.rate = 26f;
        embers.life = new Vector2(0.6f, 1.1f);
        embers.speed = new Vector2(0.1f, 0.4f);
        embers.size = new Vector2(0.02f, 0.05f);
        embers.colorA = e.color;
        embers.colorB = e.accentColor;
        embers.drift = new Vector3(0f, 1.1f, 0f);
        embers.noise = 0.4f;
        embers.shape = ParticleSystemShapeType.Box;
        embers.box = flame.box;
        ElementFx.Build("Embers", root.transform, Vector3.zero, embers);

        ElementFx.Recipe smoke = ElementFx.Defaults;
        smoke.rate = 9f;
        smoke.life = new Vector2(1f, 1.6f);
        smoke.speed = new Vector2(0.1f, 0.3f);
        smoke.size = new Vector2(0.35f, 0.6f);
        smoke.colorA = new Color(0.15f, 0.12f, 0.1f, 0.35f);
        smoke.colorB = new Color(0.3f, 0.27f, 0.25f, 0.25f);
        smoke.drift = new Vector3(0f, 1.3f, 0f);
        smoke.alphaBlend = true;
        smoke.sizeEnd = 2.2f;
        smoke.shape = ParticleSystemShapeType.Box;
        smoke.box = flame.box * 0.7f;
        ElementFx.Build("Smoke", root.transform, Vector3.up * b.extents.y * 0.6f, smoke);

        var lg = new GameObject("BurnLight");
        lg.transform.SetParent(root.transform, false);
        _burnLight = lg.AddComponent<Light>();
        _burnLight.type = LightType.Point;
        _burnLight.color = new Color(1f, 0.5f, 0.15f);
        _burnLight.range = 3.5f;
        _burnLight.intensity = 2f;
        _burnLight.shadows = LightShadows.None;
        return root;
    }

    GameObject BuildPoisonFx()
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Poison);
        Bounds b = BodyBounds();
        var root = new GameObject("Poisoned");
        root.transform.SetParent(transform, false);
        root.transform.position = b.center;
        float w = Mathf.Max(0.2f, Mathf.Min(b.extents.x, b.extents.z));

        ElementFx.Recipe bubbles = ElementFx.Defaults;
        bubbles.rate = 10f;
        bubbles.life = new Vector2(0.6f, 1f);
        bubbles.speed = new Vector2(0f, 0.1f);
        bubbles.size = new Vector2(0.05f, 0.1f);
        bubbles.colorA = ElementFx.WithAlpha(e.accentColor, 0.75f);
        bubbles.colorB = ElementFx.WithAlpha(e.color, 0.75f);
        bubbles.drift = new Vector3(0f, 0.5f, 0f);
        bubbles.sizeEnd = 1.4f;
        bubbles.shape = ParticleSystemShapeType.Box;
        bubbles.box = new Vector3(w * 1.4f, b.size.y * 0.7f, w * 1.4f);
        ElementFx.Build("Bubbles", root.transform, Vector3.zero, bubbles);

        ElementFx.Recipe drips = ElementFx.Defaults;
        drips.rate = 6f;
        drips.life = new Vector2(0.6f, 0.9f);
        drips.speed = Vector2.zero;
        drips.size = new Vector2(0.04f, 0.07f);
        drips.colorA = ElementFx.WithAlpha(e.accentColor, 0.95f);
        drips.colorB = ElementFx.WithAlpha(e.color, 0.95f);
        drips.gravity = 1.2f;
        drips.alphaBlend = true;
        drips.shape = ParticleSystemShapeType.Box;
        drips.box = bubbles.box;
        ElementFx.Build("Drips", root.transform, Vector3.zero, drips);

        ElementFx.Recipe haze = ElementFx.Defaults;
        haze.rate = 4f;
        haze.life = new Vector2(1f, 1.6f);
        haze.speed = new Vector2(0f, 0.1f);
        haze.size = new Vector2(0.4f, 0.7f);
        haze.colorA = ElementFx.WithAlpha(e.color, 0.16f);
        haze.colorB = ElementFx.WithAlpha(e.accentColor * 0.7f, 0.1f);
        haze.alphaBlend = true;
        haze.sizeEnd = 1.5f;
        haze.shape = ParticleSystemShapeType.Box;
        haze.box = bubbles.box;
        ElementFx.Build("Haze", root.transform, Vector3.zero, haze);
        return root;
    }
}
