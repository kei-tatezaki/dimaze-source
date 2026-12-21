using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 属性の魂（2026-11-15 本人「鉱石を破壊したらじゃなくて、倒したごろつきの属性に合わして魂を落とすようにして、それを取ったら属性が体につくようにしない？カービィのコピー能力も死ななければずっとつくし」）。
///
/// <para>
/// ・属性のゴロツキ（炎・氷）を倒すと、その属性の魂がその場に浮かぶ。ふつうのゴロツキは落とさない。<br/>
/// ・近づくと吸い寄せられて体に入り、その属性が<b>死ぬまで</b>付く（<see cref="PlayerElementBuffController.ApplySoul"/>）。<br/>
/// ・新しい魂を取ると入れ替わる（持てるのは 1 つ）。鉱石の時間制の属性はそのまま残す。
/// </para>
/// 奪った突進の属性はこの体の属性で決まる（<see cref="PlayerSpinChargeSkill"/>）。
/// </summary>
public static class ElementSoulDrop
{
    /// <summary>OFF で魂を落とさない（前のまま）。</summary>
    public static bool Enabled = true;

    /// <summary>ゴロツキに付ける。倒れたら（Health.OnDeath）属性の魂を落とす。属性の無いゴロツキには何もしない。</summary>
    public static void Attach(Component enemy)
    {
        if (!Enabled || enemy == null)
            return;
        Health h = enemy.GetComponentInParent<Health>();
        if (h == null)
            h = enemy.GetComponentInChildren<Health>(true);
        if (h == null || h.GetComponent<ElementSoulDropper>() != null)
            return;
        h.gameObject.AddComponent<ElementSoulDropper>();
    }

    /// <summary>突進の属性 → 魂の属性。炎 → 炎、氷 → 氷、緑（草ゴロツキ）→ 草。白（無属性ゴロツキ）は魂なし。</summary>
    public static bool TryGetSoulElement(RushElement rush, out ElementKind kind)
    {
        switch (rush)
        {
            case RushElement.Fire: kind = ElementKind.Fire; return true;
            case RushElement.Ice: kind = ElementKind.Ice; return true;
            case RushElement.Wind: kind = ElementKind.Grass; return true;   // 草ゴロツキ（緑の突進）→ 草の魂（2026-11-16）
            default: kind = default; return false;
        }
    }
}

/// <summary>倒れたら魂を落とす係（<see cref="ElementSoulDrop.Attach"/> が付ける）。</summary>
[DisallowMultipleComponent]
public sealed class ElementSoulDropper : MonoBehaviour
{
    Health _health;
    bool _dropped;

    void Awake()
    {
        _health = GetComponent<Health>();
        if (_health == null)
            return;
        if (_health.OnDeath == null)
            _health.OnDeath = new UnityEngine.Events.UnityEvent();
        _health.OnDeath.AddListener(OnDied);
    }

    void OnDestroy()
    {
        if (_health != null && _health.OnDeath != null)
            _health.OnDeath.RemoveListener(OnDied);
    }

    void OnDied()
    {
        if (_dropped || !ElementSoulDrop.Enabled)
            return;
        EnemyTelegraphedSpinCharge rush = GetComponentInChildren<EnemyTelegraphedSpinCharge>(true);
        if (rush == null)
            rush = GetComponentInParent<EnemyTelegraphedSpinCharge>();
        if (rush == null || !ElementSoulDrop.TryGetSoulElement(rush.RushElementKind, out ElementKind kind))
            return;
        _dropped = true;
        Vector3 at = transform.position + Vector3.up * 1.1f;
        ElementSoulPickup.Spawn(at, kind);
    }
}

/// <summary>
/// 浮かぶ魂。属性の色に光る玉で、ゆっくり上下しながら回る。プレイヤーが近づくと吸い寄せられ、触れたら体に入る。
/// </summary>
[DisallowMultipleComponent]
public sealed class ElementSoulPickup : MonoBehaviour
{
    [Tooltip("ここまで近づくと吸い寄せられ始める（m）。")]
    public float magnetRadius = 2.6f;
    [Tooltip("ここまで来たら体に入る（m）。")]
    public float collectRadius = 0.7f;
    [Tooltip("出てから取れるようになるまで（秒）。倒した瞬間に勝手に入らないように。")]
    public float armDelay = 0.6f;
    [Tooltip("取られないまま、これだけ経つと消える（秒）。0 で消えない。")]
    public float lifetime = 15f;   // 2026-11-20 本人「属性の魂は一定時間で消えるようにしよう」（前は 60 秒で、ほぼ消えないのと同じだった）
    /// <summary>消える前に点滅して知らせる長さ（秒）。</summary>
    public static float WarnSeconds = 4f;

    ElementKind _kind;
    Transform _orb;
    Transform _halo;
    Light _light;
    Material _coreMat;
    Material _haloMat;
    float _born;
    Vector3 _home;
    bool _taken;
    Transform _player;
    float _pull;

    static Material s_unlit;
    ParticleSystem _beacon;

    public ElementKind Kind => _kind;

    // ── スペルイーターで吸う（2026-11-19）──
    /// <summary>ON: スペルイーターを持っていれば、近づいても入らず、口で吸って食べる。OFF で前のまま（近づくと吸い寄せられる）。</summary>
    public static bool EatWithSpellEater = true;

    static readonly List<ElementSoulPickup> s_active = new List<ElementSoulPickup>();
    /// <summary>今いる魂（オートエイムが探す）。</summary>
    public static IReadOnlyList<ElementSoulPickup> Active => s_active;

    /// <summary>取れる状態か（出てから armDelay 経った・まだ取られていない）。</summary>
    public bool IsArmed => !_taken && !_swallowing && Time.time - _born >= armDelay && !(lifetime > 0f && Time.time - _born > lifetime);   // 消えかけは狙わない

    /// <summary>狙う点（魂の今の位置）。</summary>
    public Vector3 AimPoint => transform.position;

    PlayerDrainHoleSkill _hole;
    float _holeRetryAt;

    // 吸われて口へ飛ぶ間の見た目（2026-11-19）
    /// <summary>口に入ってから力が体に入るまでの間（秒・実時間）。飲み込む「ゴクン」に合わせる。</summary>
    public static float SwallowToGainSeconds = 0.8f;   // 口が閉じて、ふくらみが首を下って手元に着く頃（花の動きの尺に合わせた）
    float _pullSpeed;
    float _suctionAccum;
    Vector3 _pullDir;
    TrailRenderer _trail;
    bool _swallowing;

    void OnEnable()
    {
        if (!s_active.Contains(this))
            s_active.Add(this);
    }

    void OnDisable() => s_active.Remove(this);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_active.Clear();

    public static ElementSoulPickup Spawn(Vector3 at, ElementKind kind)
    {
        var go = new GameObject("ElementSoul_" + kind);
        go.transform.position = at;
        var p = go.AddComponent<ElementSoulPickup>();
        p._kind = kind;
        p.Build();
        return p;
    }

    void Build()
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(_kind);
        Color col = e.glowColor.maxColorComponent > 0.01f ? e.glowColor : e.color;
        _born = Time.time;
        _home = transform.position;

        if (s_unlit == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            s_unlit = new Material(sh) { hideFlags = HideFlags.DontSave };
        }

        // 芯（明るい玉）
        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        core.name = "Core";
        Object.Destroy(core.GetComponent<Collider>());
        core.transform.SetParent(transform, false);
        core.transform.localScale = Vector3.one * 0.32f;
        _coreMat = new Material(s_unlit) { hideFlags = HideFlags.DontSave };
        SetColor(_coreMat, Color.Lerp(col, Color.white, 0.55f) * 2.2f);
        var cr = core.GetComponent<Renderer>();
        cr.sharedMaterial = _coreMat;
        cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _orb = core.transform;

        // まわりの薄い光（半透明の大きな玉）
        GameObject halo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        halo.name = "Halo";
        Object.Destroy(halo.GetComponent<Collider>());
        halo.transform.SetParent(transform, false);
        halo.transform.localScale = Vector3.one * 0.62f;
        _haloMat = new Material(s_unlit) { hideFlags = HideFlags.DontSave };
        MakeTransparent(_haloMat);
        SetColor(_haloMat, new Color(col.r * 1.4f, col.g * 1.4f, col.b * 1.4f, 0.28f));
        var hr = halo.GetComponent<Renderer>();
        hr.sharedMaterial = _haloMat;
        hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _halo = halo.transform;

        _light = gameObject.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = col;
        _light.range = 3.2f;
        _light.intensity = 2.2f;
        _light.shadows = LightShadows.None;

        // 目印（2026-11-16 夜の作業）: 魂から光の粒が細い柱のように立ちのぼる。床に落ちていても遠くから見つけやすく
        ElementFx.Recipe beacon = ElementFx.Defaults;
        beacon.rate = 22f;
        beacon.life = new Vector2(1.2f, 1.8f);
        beacon.speed = Vector2.zero;
        beacon.size = new Vector2(0.035f, 0.07f);
        beacon.colorA = Color.Lerp(col, Color.white, 0.5f);
        beacon.colorB = col;
        beacon.drift = new Vector3(0f, 1.6f, 0f);
        beacon.shape = ParticleSystemShapeType.Circle;
        beacon.radius = 0.12f;
        beacon.local = false;
        _beacon = ElementFx.Build("SoulBeacon", transform, Vector3.zero, beacon);
        _beacon.Play(true);

        // 出た瞬間: 属性の弾け
        ElementHitVfx.SpawnElementBurst(_kind, transform.position, 0.8f);
    }

    static void SetColor(Material m, Color c)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    static void MakeTransparent(Material m)
    {
        if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
        if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }

    void Update()
    {
        if (_taken || _swallowing)
            return;
        float age = Time.time - _born;

        // 見た目: 上下にゆれて、光が脈打つ
        float bob = Mathf.Sin(age * 2.4f) * 0.12f;
        float pulse = 1f + Mathf.Sin(age * 5.3f) * 0.08f;
        if (_orb != null) _orb.localScale = Vector3.one * 0.32f * pulse;
        if (_halo != null) { _halo.localScale = Vector3.one * 0.62f * (2f - pulse); _halo.Rotate(0f, 90f * Time.deltaTime, 0f, Space.Self); }
        if (_light != null) _light.intensity = 2.2f * pulse;

        // もうすぐ消える: だんだん速く点滅する
        if (lifetime > 0f && WarnSeconds > 0f && age > lifetime - WarnSeconds && age <= lifetime)
        {
            float warn = Mathf.InverseLerp(lifetime - WarnSeconds, lifetime, age);
            float blink = 0.4f + 0.6f * Mathf.Abs(Mathf.Sin(age * Mathf.PI * Mathf.Lerp(2f, 7f, warn)));
            if (_orb != null) _orb.localScale *= blink;
            if (_halo != null) _halo.localScale *= Mathf.Lerp(1f, blink, 0.6f);
            if (_light != null) _light.intensity *= blink;
        }

        if (lifetime > 0f && age > lifetime)
        {
            float k = Mathf.Clamp01((age - lifetime) / 1.5f);
            transform.localScale = Vector3.one * (1f - k);
            if (k >= 1f) Destroy(gameObject);
            return;
        }

        if (_player == null)
        {
            GameObject pg = GameObject.FindGameObjectWithTag("Player");
            if (pg != null) _player = pg.transform;
        }
        // スペルイーターを持っているなら、近づいても入らない。口で吸って食べる（2026-11-19）
        if (EatWithSpellEater && TickEatWithSpellEater(age, bob))
            return;

        Vector3 target = _player != null ? _player.position + Vector3.up * 1.0f : _home;
        float d = Vector3.Distance(transform.position, target);
        if (_player != null && age >= armDelay && d <= magnetRadius)
        {
            Health ph = _player.GetComponent<Health>();
            if (ph == null || !ph.IsDead)
            {
                // 吸い寄せ: 近いほど速く
                _pull = Mathf.Min(1f, _pull + Time.deltaTime * 2.5f);
                float speed = Mathf.Lerp(2f, 11f, _pull) * Mathf.Lerp(1.6f, 1f, d / magnetRadius);
                transform.position = Vector3.MoveTowards(transform.position, target, speed * Time.deltaTime);
                if (Vector3.Distance(transform.position, target) <= collectRadius)
                    Collect();
                return;
            }
        }
        _pull = 0f;
        transform.position = Vector3.Lerp(transform.position, _home + Vector3.up * bob, 1f - Mathf.Exp(-Time.deltaTime * 4f));
    }

    /// <summary>
    /// スペルイーターで吸う側の動き（DrainFairy.TickHover / TryCatchByPlayerHole と同じ決まり）。
    /// 使えるときは true を返し、前の「近づくと入る」は通らない。持っていない・使えないときは false（前のまま）。
    /// </summary>
    bool TickEatWithSpellEater(float age, float bob)
    {
        if (_player == null)
            return false;
        if (_hole == null && Time.unscaledTime >= _holeRetryAt)
        {
            _holeRetryAt = Time.unscaledTime + 1f;
            _hole = _player.GetComponentInChildren<PlayerDrainHoleSkill>(true);
        }
        PlayerDrainHoleSkill hole = _hole;
        if (hole == null || !hole.isActiveAndEnabled || !hole.IsUsable)
            return false;

        bool pulled = false;
        if (hole.IsNetActive && age >= armDelay)
        {
            Vector3 to = hole.CurrentBoxCenter - transform.position;
            float dist = to.magnitude;
            // 口が開いていて範囲の中なら、口へ引き寄せる。動きは実時間（口も実時間で動く。ヒットストップ中に止まらない）
            if (SpellEaterMinimalRules.Enabled)
            {
                if (hole.IsWithinSuction(transform.position, out float sd, out float radius) && dist > 0.05f)
                {
                    float dt = Time.unscaledDeltaTime;
                    // じわっと動き出して、口に近いほど速く（最初から最高速だと「吸われた」より「消えた」に見える）
                    float want = SpellEaterTree.SuctionSpeed * Mathf.Lerp(2.2f, 0.9f, Mathf.Clamp01(sd / radius));
                    _pullSpeed = Mathf.MoveTowards(_pullSpeed, want, 34f * dt);
                    _pullDir = to / dist;
                    transform.position += _pullDir * Mathf.Min(dist, _pullSpeed * dt);
                    hole.NotifySuctionPulling();   // 届くまで口を開けておいてもらう
                    pulled = true;
                    TickPulledLook(hole, dt);
                }
            }

            // 口の箱に入ったら食べる（妖精と同じ向き付きの箱・同じ余白）
            Vector3 local = Quaternion.Inverse(hole.CastRotation) * (transform.position - hole.CurrentBoxCenter);
            Vector3 half = hole.CurrentBoxSize * 0.5f;
            const float margin = 0.55f;
            bool inside = Mathf.Abs(local.x) <= half.x + margin
                && Mathf.Abs(local.y) <= half.y + margin
                && Mathf.Abs(local.z) <= half.z + margin + 0.4f;
            // 吸われて口のそばまで来た時だけ食べる（箱が広がって遠くの魂に触れた瞬間に消える、を防ぐ）
            inside = inside && (pulled ? (hole.CurrentBoxCenter - transform.position).magnitude <= 0.55f : true);
            if (inside && PlayerElementBuffController.ResolveForPlayer(_player) != null)
            {
                if (!PlayerAbsorbState.IsAbsorbWindowActive())
                {
                    PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
                        AbsorbCastSource.DrainHole, hole.CurrentBoxCenter, hole.CastRotation, hole.CurrentBoxSize);
                }
                // 食べたことにする（クールタイムが短くなる）。口の光は属性の色。力が体に入るのは飲み込んだ後
                ElementCatalog.Entry ce = ElementCatalog.Instance.Get(_kind);
                Color cc = ce.glowColor.maxColorComponent > 0.01f ? ce.glowColor : ce.color;
                PlayerDrainHoleSkill.NextEatColorOverride = cc * 2.2f;
                PlayerAbsorbState.NotifyAbsorbSuccess(transform, null, this);
                _swallowing = true;
                StartCoroutine(CoSwallow(hole));
                return true;
            }
        }

        if (!pulled)
        {
            // 口が閉じた・範囲の外: 元の場所へ戻って漂う
            _pull = 0f;
            _pullSpeed = 0f;
            EndPulledLook();
            transform.position = Vector3.Lerp(transform.position, _home + Vector3.up * bob, 1f - Mathf.Exp(-Time.deltaTime * 4f));
        }
        return true;
    }

    /// <summary>吸われている間の見た目: 進む向きへ伸びる・尾を引く・口へ流れる筋。</summary>
    void TickPulledLook(PlayerDrainHoleSkill hole, float dt)
    {
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(_kind);
        Color col = e.glowColor.maxColorComponent > 0.01f ? e.glowColor : e.color;
        if (_trail == null)
        {
            _trail = gameObject.AddComponent<TrailRenderer>();
            _trail.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            _trail.time = 0.16f;
            _trail.minVertexDistance = 0.03f;
            _trail.numCapVertices = 3;
            _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _trail.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
            _trail.widthMultiplier = 0.14f;
            Color c0 = Color.Lerp(col, Color.white, 0.5f); c0.a = 0.9f;
            Color c1 = col; c1.a = 0f;
            _trail.startColor = c0;
            _trail.endColor = c1;
        }
        _trail.emitting = true;
        // 速いほど進む向きへ細長く
        float k = Mathf.Clamp01(_pullSpeed / 14f);
        if (_orb != null && _pullDir.sqrMagnitude > 1e-4f)
        {
            _orb.rotation = Quaternion.LookRotation(_pullDir);
            _orb.localScale = new Vector3(0.32f * (1f - 0.35f * k), 0.32f * (1f - 0.35f * k), 0.32f * (1f + 1.5f * k));
        }
        if (_beacon != null && _beacon.isEmitting) _beacon.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        PlayerDrainHoleSkill h = hole;
        SpellEaterSuctionFx.Pull(transform.position, () => h != null ? h.CurrentBoxCenter : Vector3.zero, col, dt, ref _suctionAccum);
    }

    void EndPulledLook()
    {
        if (_trail != null) _trail.emitting = false;
        if (_orb != null) _orb.localRotation = Quaternion.identity;
        if (_beacon != null && !_beacon.isEmitting) _beacon.Play(true);
    }

    /// <summary>
    /// 口に入った後: 口の中へ縮んで消える → 飲み込む間を待つ → 力が体に入る（2026-11-19）。
    /// 前は口に触れた瞬間に体で属性が弾けて、口がまだ開いているのに「もう入った」になっていた。
    /// </summary>
    System.Collections.IEnumerator CoSwallow(PlayerDrainHoleSkill hole)
    {
        Vector3 start = transform.position;
        Vector3 s0 = transform.localScale;
        float t = 0f;
        const float shrink = 0.12f;
        ElementHitVfx.SpawnElementBurst(_kind, hole != null ? SpellEaterSuctionFx.Mouth(hole.CurrentBoxCenter) : start, 0.45f);
        while (t < shrink)
        {
            t += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(t / shrink);
            Vector3 mouth = hole != null ? SpellEaterSuctionFx.Mouth(hole.CurrentBoxCenter) : start;
            transform.position = Vector3.Lerp(start, mouth, u);
            transform.localScale = s0 * (1f - u * u);
            if (_light != null) _light.intensity = 2.2f * (1f + 1.5f * u);
            yield return null;
        }
        // 見えなくして、飲み込む間を待つ
        if (_orb != null) _orb.gameObject.SetActive(false);
        if (_halo != null) _halo.gameObject.SetActive(false);
        if (_light != null) _light.enabled = false;
        if (_trail != null) _trail.emitting = false;
        if (_beacon != null) _beacon.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        float wait = Mathf.Max(0f, SwallowToGainSeconds - shrink);
        t = 0f;
        if (SpellEaterSuctionFx.GainOnGulp)
        {
            // ゴクンが手元に着くまで待つ（着いた瞬間に力が入る）。口の見た目が無い時は前と同じ尺
            float waited = 0f; bool saw = false;
            while (waited < 3f)
            {
                bool eating = SpellEaterVisual.AwaitingGulp;
                if (eating) saw = true;
                if (saw && !eating) break;
                if (!saw && waited >= wait) break;
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
        }
        else
        {
            while (t < wait) { t += Time.unscaledDeltaTime; yield return null; }
        }
        _swallowing = false;
        // 力は手元（飲み込んだ先）から体へ入る
        Collect(hole != null ? hole.HandWorldPosition : transform.position);
        if (!_taken) Destroy(gameObject);   // 体が無い等で入らなかった時も、見えない魂を残さない
    }

    void Collect() => Collect(transform.position);

    void Collect(Vector3 from)
    {
        if (_taken || _player == null)
            return;
        PlayerElementBuffController buff = PlayerElementBuffController.ResolveForPlayer(_player);
        if (buff == null)
            return;
        _taken = true;
        ElementCatalog.Entry e = ElementCatalog.Instance.Get(_kind);
        buff.ApplySoul(_kind);
        ElementAbsorbStream.Spawn(from, buff.transform, e);
        ElementHitVfx.SpawnElementBurst(_kind, from, 1f);
        // 体に入った瞬間（2026-11-16 夜の作業）: 足もとに属性色の輪が広がり、体で弾けて、少し揺れる
        Vector3 feet = buff.transform.position + Vector3.up * 0.05f;
        ElementShockRing.Spawn(feet, e.glowColor.maxColorComponent > 0.01f ? e.glowColor : e.color, 2.2f, 0.45f);
        ElementHitVfx.SpawnElementBurst(_kind, buff.transform.position + Vector3.up * 1f, 1.2f);
        GameplayCameraShake.Impulse(0.05f, 0.18f, 26f, 0.6f);
        if (e.gainClip != null)
            CombatOneShotAudio.PlayAtPoint(e.gainClip, feet, e.gainVolume, 1f, 1.05f);
        if (e.breakClip != null)
            CombatOneShotAudio.PlayAtPoint(e.breakClip, from, e.breakVolume * 0.8f, 1.1f, 1.2f);
        Debug.Log($"[ElementSoul] {_kind} の魂を取った → 死ぬまで体に {_kind} が付く");
        Destroy(gameObject);
    }

    void OnDestroy()
    {
        if (_trail != null && _trail.sharedMaterial != null) Destroy(_trail.sharedMaterial);
        if (_coreMat != null) Destroy(_coreMat);
        if (_haloMat != null) Destroy(_haloMat);
    }
}
