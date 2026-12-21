using UnityEngine;

/// <summary>
/// 火傷（2026-11-16 本人「炎状態を相手にも付与できる様にしよう。燃えてるとちゃんと燃えるように。
/// 炎に当たったら火傷状態にして炎から離れても数秒は喰らう様にしたい。もっと痛そうに。プレイヤーも敵もそう」）。
///
/// <para>
/// 炎の属性が付いたダメージ（燃える床・炎の突進・火球・炎の技）を受けたら、プレイヤーも敵も火傷になる。
/// 火傷の間は体が燃え、離れても数秒は刻みでダメージが入る（敵: <see cref="EnemyElementStatus"/>、プレイヤー: 状態異常の Burn）。
/// 炎タイプの体（炎の鎧の敵・焔晶石のバフ中のプレイヤー）は火傷にならない。
/// </para>
/// 属性の付いていない炎（敵の炎の突進の体当たり・ウィザードの火球）は、それぞれの側から <see cref="Apply"/> を呼ぶ。
/// </summary>
public static class FireBurn
{
    /// <summary>OFF で火傷を付けない（前のまま）。</summary>
    public static bool Enabled = true;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        Health.AnyDamageApplied -= OnAnyDamage;
        Health.AnyDamageApplied += OnAnyDamage;
    }

    static void OnAnyDamage(Health h, float dealt, DamageHitContext context)
    {
        if (!Enabled || h == null || h.IsDead || dealt <= 0f || context.IsDamageOverTime)
            return;
        if ((context.Elements & ElementMask.Fire) == 0)
            return;
        Apply(h, context.DamageSource);
    }

    /// <summary>火傷にする（もう火傷なら延ばす）。新しく火傷になったら true。</summary>
    public static bool Apply(Health h, Transform source)
    {
        if (!Enabled || h == null || h.IsDead || ElementTypeRules.IsFireBody(h))
            return false;
        if (h.transform.root.CompareTag("Player"))
        {
            GameObject player = h.transform.root.gameObject;
            bool fresh = !PlayerStatusAilments.IsActive(PlayerStatusAilmentKind.Burn, player);
            PlayerStatusAilments.Apply(PlayerStatusAilmentKind.Burn, player, 1);
            PlayerBurnPain.Ensure(player);
            if (fresh)
                ElementHitVfx.SpawnIgnite(h.transform.position + Vector3.up * 1f);
            return fresh;
        }
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Fire);
        bool f = EnemyElementStatus.ApplyBurn(h, source, e.burnTickDamage, e.burnTickInterval, e.burnSeconds);
        if (f)
            ElementHitVfx.SpawnIgnite(h.transform.position + Vector3.up * 0.8f);
        return f;
    }
}

/// <summary>
/// プレイヤーが燃えている見た目と痛み（2026-11-16）。火傷の間、体から炎が上がって明かりが揺れ、
/// 刻みのたびにジュッという音・軽い被弾音・小さな揺れ。のけぞりはしない（毎秒よろけると操作できない）。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerBurnPain : MonoBehaviour
{
    PlayerStatusAilmentController _ailments;
    GameObject _fx;
    Light _light;
    Transform _hips, _chest;

    public static void Ensure(GameObject player)
    {
        if (player != null && player.GetComponent<PlayerBurnPain>() == null)
            player.AddComponent<PlayerBurnPain>();
    }

    void Awake()
    {
        _ailments = GetComponentInChildren<PlayerStatusAilmentController>(true);
        var an = GetComponentInChildren<Animator>();
        if (an != null && an.isHuman)
        {
            _hips = an.GetBoneTransform(HumanBodyBones.Hips);
            _chest = an.GetBoneTransform(HumanBodyBones.Chest) ?? an.GetBoneTransform(HumanBodyBones.Spine);
        }
        if (_hips == null) foreach (var t in GetComponentsInChildren<Transform>(true)) { if (t.name == "hips") _hips = t; if (t.name == "chest") _chest = t; }
    }

    void OnEnable()
    {
        if (_ailments != null) _ailments.AilmentTickDamage += OnTick;
    }

    void OnDisable()
    {
        if (_ailments != null) _ailments.AilmentTickDamage -= OnTick;
        StopFx();
    }

    void Update()
    {
        bool burning = _ailments != null && _ailments.IsActive(PlayerStatusAilmentKind.Burn);
        if (burning && _fx == null) BuildFx();
        else if (!burning && _fx != null) StopFx();
        if (_light != null)
            _light.intensity = 1.6f + Mathf.PerlinNoise(Time.time * 9f, 0.3f) * 1.4f;
    }

    void OnTick(PlayerStatusAilmentKind kind, int level, float damage)
    {
        if (kind != PlayerStatusAilmentKind.Burn)
            return;
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Fire);
        Vector3 at = transform.position + Vector3.up * 1.1f;
        if (e.procClip != null)
            CombatOneShotAudio.PlayAtPoint(e.procClip, at, e.procVolume * 0.9f, 0.9f, 1.1f);
        PlayerHurtSfx.PlayLightOnce(0.55f);
        GameplayCameraShake.Impulse(0.035f, 0.12f, 30f, 0.5f);
        ElementHitVfx.SpawnIgnite(at + Random.insideUnitSphere * 0.25f);
    }

    void BuildFx()
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(ElementKind.Fire);
        _fx = new GameObject("PlayerBurning");
        _fx.transform.SetParent(transform, false);
        _fx.transform.localPosition = Vector3.up * 0.9f;

        ElementFx.Recipe flame = ElementFx.Defaults;
        flame.rate = 22f;
        flame.life = new Vector2(0.35f, 0.65f);
        flame.speed = new Vector2(0f, 0.25f);
        flame.size = new Vector2(0.18f, 0.38f);
        flame.colorA = ElementFx.WithAlpha(new Color(1f, 0.75f, 0.25f), 0.7f);
        flame.colorB = ElementFx.WithAlpha(new Color(1f, 0.28f, 0.05f), 0.6f);
        flame.drift = new Vector3(0f, 1.6f, 0f);
        flame.noise = 0.5f;
        flame.sizeEnd = 0.15f;
        flame.shape = ParticleSystemShapeType.Box;
        flame.box = new Vector3(0.45f, 1.5f, 0.35f);
        flame.local = false;
        // 炎そのものは体の表面から（PlayerElementBodyAura）。ここは足もとの小さな火だけ
        flame.box = new Vector3(0.35f, 0.3f, 0.3f);
        ElementFx.Build("Flames", _fx.transform, Vector3.down * 0.7f, flame);

        ElementFx.Recipe embers = ElementFx.Defaults;
        embers.rate = 22f;
        embers.life = new Vector2(0.6f, 1.2f);
        embers.speed = new Vector2(0.2f, 0.7f);
        embers.size = new Vector2(0.02f, 0.05f);
        embers.colorA = new Color(1f, 0.85f, 0.4f);
        embers.colorB = e.color;
        embers.drift = new Vector3(0f, 1.4f, 0f);
        embers.noise = 0.7f;
        embers.shape = ParticleSystemShapeType.Box;
        embers.box = flame.box;
        embers.local = false;
        ElementFx.Build("Embers", _fx.transform, Vector3.zero, embers);

        ElementFx.Recipe smoke = ElementFx.Defaults;
        smoke.rate = 8f;
        smoke.life = new Vector2(1f, 1.6f);
        smoke.speed = new Vector2(0.1f, 0.3f);
        smoke.size = new Vector2(0.3f, 0.5f);
        smoke.colorA = new Color(0.15f, 0.12f, 0.1f, 0.35f);
        smoke.colorB = new Color(0.3f, 0.27f, 0.25f, 0.25f);
        smoke.drift = new Vector3(0f, 1.2f, 0f);
        smoke.alphaBlend = true;
        smoke.sizeEnd = 2.2f;
        smoke.shape = ParticleSystemShapeType.Box;
        smoke.box = new Vector3(0.35f, 0.6f, 0.3f);
        smoke.local = false;
        ElementFx.Build("Smoke", _fx.transform, Vector3.up * 0.6f, smoke);

        PlayerElementBodyAura.SetBurning(gameObject, true);   // 体の表面全体から炎（焔晶石のバフと同じ見た目）

        var lg = new GameObject("BurnLight");
        lg.transform.SetParent(_fx.transform, false);
        _light = lg.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = new Color(1f, 0.5f, 0.15f);
        _light.range = 3.5f;
        _light.shadows = LightShadows.None;
    }

    void StopFx()
    {
        if (_fx != null) PlayerElementBodyAura.SetBurning(gameObject, false);
        if (_fx != null) ElementFx.StopAndDestroy(_fx, 1.5f);
        if (_light != null) Destroy(_light.gameObject);
        _fx = null;
        _light = null;
    }
}
