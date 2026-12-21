using UnityEngine;

/// <summary>
/// 詠唱（溜め）1回分の見た目。銃口の溜め球＋予兆（軌道ライン＋着弾サークル）。
///
/// <b>MonoBehaviour にしていない理由。</b>
/// 詠唱は同時に複数走る（次の技を待たずに撃てる）。コンポーネントにすると
/// 1体のプレイヤーに何個も付くことになり、どれがどの詠唱の物か辿れなくなる。
/// 撃ち手が「1発ぶんの状態」として持ち、発射か中断で確実に捨てる形にした。
///
/// <b>毎フレーム解き直す。</b>
/// 溜め中もプレイヤーは動けるので、溜め球も予兆も体に追従しないと嘘になる。
/// 位置を覚えて動かすのではなく、毎フレーム<b>撃つときと同じ式</b>で解き直すことで、
/// 「予兆が指していた所へ必ず飛ぶ」を保証する。
/// </summary>
public sealed class PlayerSkillChargeCastView
{
    readonly PlayerSkillChargedCast _settings;
    readonly IPlayerSkillAimPreviewSource _previewSource;

    GameObject _orb;
    Renderer _orbRenderer;
    Light _orbLight;

    /// <summary>
    /// 溜め球が自前で進行度を絵にする場合の受け口（<see cref="IChargeProgressVfx"/>）。
    /// 非 null のとき、この view はスケールも色も光量も<b>一切書かない</b> ――
    /// 位置合わせだけ担当し、絵の責任は全部プレハブ側へ渡す。
    /// 両方が書くと、プレハブが組んだ多段アニメが毎フレーム球の式で潰される。
    /// </summary>
    IChargeProgressVfx _orbProgressVfx;
    MaterialPropertyBlock _mpb;
    AudioSource _chargeAudio;
    PlayerSkillAimTelegraphView _telegraph;
    LaserSightTelegraph _laserSight;
    bool _disposed;

    /// <summary>「溜めに入れる」合図を鳴らしたか。1詠唱につき1回だけ。</summary>
    bool _readyChimePlayed;

    /// <summary>
    /// スタミナ溜めきりで溜め球が何倍になるか。
    /// 弾側の肥大化倍率（<c>overchargeScaleMultiplier</c>）と揃えてある ――
    /// 手元の球より小さい弾が出る／大きい弾が出る、のどちらも約束破りになる。
    /// </summary>
    const float OverchargeScaleGain = 1.8f;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    PlayerSkillChargeCastView(PlayerSkillChargedCast settings, IPlayerSkillAimPreviewSource previewSource)
    {
        _settings = settings;
        _previewSource = previewSource;
    }

    /// <summary>
    /// 溜め表示を開始する（スキル枠）。予兆を出せる効果が1つも無ければ溜め球だけになる。
    /// </summary>
    public static PlayerSkillChargeCastView Create(PlayerSkillDefinition definition)
    {
        if (definition == null || definition.chargedCast == null || !definition.chargedCast.enabled)
            return null;

        return Create(definition.chargedCast, FindPreviewSource(definition));
    }

    /// <summary>
    /// 溜め表示を開始する（撃ち手を問わない口）。杖の通常攻撃もここを通る。
    ///
    /// スキル枠の型（<see cref="PlayerSkillDefinition"/>）を要求しないのが要点。
    /// 溜めの見た目に本当に要るのは<b>設定</b>と<b>予兆を答えられる誰か</b>だけで、
    /// それが習得済みスキルなのか杖が連れてきた呪文なのかは関係ない。
    /// </summary>
    /// <param name="showTrajectoryLine">
    /// 軌道ラインを引くか。連打する通常攻撃では OFF にして着弾サークルだけにする。
    /// </param>
    public static PlayerSkillChargeCastView Create(
        PlayerSkillChargedCast settings,
        IPlayerSkillAimPreviewSource previewSource,
        bool showTrajectoryLine = true)
    {
        if (settings == null || !settings.enabled)
            return null;

        var view = new PlayerSkillChargeCastView(settings, previewSource);

        view.BuildOrb();
        if (settings.laserSight && settings.laserSightMaterial != null && previewSource != null)
            view._laserSight = LaserSightTelegraph.Create(settings.laserSightMaterial, settings.laserSightFlareMaterial);
        if (settings.showTelegraph && previewSource != null)
        {
            view._telegraph = PlayerSkillAimTelegraphView.Create(
                settings.telegraphColor, showTrajectoryLine);
        }

        return view;
    }

    static IPlayerSkillAimPreviewSource FindPreviewSource(PlayerSkillDefinition definition)
    {
        if (definition.effects == null)
            return null;

        for (int i = 0; i < definition.effects.Length; i++)
        {
            if (definition.effects[i] is IPlayerSkillAimPreviewSource source)
                return source;
        }

        return null;
    }

    /// <param name="progress01">溜めの進行（0〜1）。1 で発射。</param>
    /// <param name="overcharge01">
    /// 基本詠唱の先、スタミナを払って伸ばしている量（0〜1）。杖の通常攻撃だけが使う。
    /// 溜め球の膨らみはここまで含めて解く ―― 1 で頭打ちにすると、
    /// スタミナを注いでいるのに手元が変わらず、払った実感が消える。
    /// </param>
    public void Tick(in PlayerAimPreviewContext context, float progress01, float overcharge01 = 0f)
    {
        if (_disposed)
            return;

        float t = Mathf.Clamp01(progress01);
        // 上限を消した杖では 1 を超えてくる。大きさはそのまま伸ばし、
        // 音や光のように「伸び切ったらそれ以上は変えない」ものは 1 で止める。
        float overRaw = Mathf.Max(0f, overcharge01);
        float over = Mathf.Min(overRaw, 1f);

        // 銃口は<b>予兆から貰う</b>。溜め球だけ別に解くと、球の出る位置と弾の出る位置が
        // 静かにズレる ―― 「肩に溜まったのに胸から飛ぶ」の類はここから生まれる。
        PlayerSkillAimPreview preview = default;
        bool hasPreview = _previewSource != null
            && _previewSource.TryBuildAimPreview(in context, out preview);

        Vector3 muzzle = hasPreview
            ? preview.muzzle
            : PlayerProjectileAim.ResolveMuzzle(
                context.casterTransform,
                context.launchAnchor,
                PlayerSkillMuzzleMode.Auto,
                Vector3.zero);

        // 溜め球は球なので向きが要らないが、槍のように<b>長い</b>物が溜まる技では、
        // 向いている方向がそのまま予告になる。予兆の初速から取る ――
        // 撃つ向きと別に解くと、溜めが指していない方へ飛ぶ嘘ができる。
        Vector3 aimForward = hasPreview
            ? preview.launchVelocity
            : (context.casterTransform != null ? context.casterTransform.forward : Vector3.forward);

        UpdateOrb(muzzle, aimForward, t, over, overRaw);
        UpdateChargeAudio(t, over);

        if (hasPreview && _telegraph != null)
            _telegraph.Apply(in preview, t);

        if (hasPreview && _laserSight != null)
        {
            // 手元から着弾点までの線。プレイヤーの狙いは撃つ瞬間まで動かせるので、固定ではなく「溜めが満ちた」を白い点滅で見せる。
            float lockAt = Mathf.Clamp(_settings.laserSightLockAt, 0.1f, 0.95f);
            bool locked = t >= lockAt;
            _laserSight.Tick(muzzle, preview.impactPoint, t, Mathf.Clamp01(t / lockAt), locked, Mathf.Clamp01(Mathf.InverseLerp(lockAt, 1f, t)));
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        _telegraph?.Dispose();
        _telegraph = null;

        if (_laserSight != null)
            Object.Destroy(_laserSight.gameObject);
        _laserSight = null;

        if (_chargeAudio != null)
        {
            Object.Destroy(_chargeAudio.gameObject);
            _chargeAudio = null;
        }

        if (_orb != null)
            Object.Destroy(_orb);

        _orb = null;
        _orbRenderer = null;
        _orbLight = null;
        _orbProgressVfx = null;
    }

    void BuildOrb()
    {
        _orb = _settings.chargeVfxPrefab != null
            ? Object.Instantiate(_settings.chargeVfxPrefab)
            : CreateProceduralOrb(_settings.chargeColor);

        if (_orb == null)
            return;

        _orb.name = "PlayerSkillChargeOrb";
        _orbProgressVfx = _orb.GetComponentInChildren<IChargeProgressVfx>(true);

        // 進行度を自分で絵にするプレハブは、原寸のまま置く。
        // chargeStartScale/EndScale は「球を膨らませる」ための値なので、
        // 掛けるとプレハブが持っている寸法（槍の長さ等）が丸ごと縮む。
        if (_orbProgressVfx == null)
            _orb.transform.localScale = Vector3.one * _settings.chargeStartScale;

        // 溜め球は見た目だけ。当たり判定を持ったまま出すと、
        // 詠唱しているだけで敵を削れてしまう。
        foreach (Collider col in _orb.GetComponentsInChildren<Collider>(true))
            col.enabled = false;

        if (_orbProgressVfx == null)
        {
            _orbRenderer = _orb.GetComponentInChildren<Renderer>();
            _orbLight = _orb.GetComponentInChildren<Light>();
        }

        BuildChargeAudio();
    }

    void BuildChargeAudio()
    {
        if (_settings.chargeLoopClip == null)
            return;

        var go = new GameObject("PlayerSkillChargeAudio");
        _chargeAudio = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(_chargeAudio);
        _chargeAudio.clip = _settings.chargeLoopClip;
        _chargeAudio.volume = _settings.chargeVolume;
        _chargeAudio.loop = true;
        _chargeAudio.playOnAwake = false;
        _chargeAudio.spatialBlend = 0.35f;
        _chargeAudio.pitch = _settings.chargePitchStart;
        _chargeAudio.Play();
    }

    /// <summary>
    /// 溜め音を進行に合わせて上げる。
    ///
    /// <b>ピッチが動かないループ音は「鳴っているだけ」になる。</b>
    /// 溜めの重さは絵より耳のほうが早く伝わるので、上がっていく音が無いと
    /// どれだけ球を膨らませても軽く感じる ―― 実際そう言われて直した所。
    ///
    /// 基本詠唱の 0〜1 と、その先のスタミナ溜め 0〜1 を<b>continuous に繋ぐ</b>。
    /// 満タンで一度止めてから溜めで上げ直すと、境目で段差になって
    /// 「別の音が始まった」と読まれる。
    /// </summary>
    void UpdateChargeAudio(float t, float over)
    {
        // 溜めに入れる合図。1回だけ鳴らす。
        if (!_readyChimePlayed && t >= 0.999f)
        {
            _readyChimePlayed = true;
            if (_settings.chargeReadyClip != null)
            {
                CombatOneShotAudio.PlayAtPoint(
                    _settings.chargeReadyClip,
                    _orb != null ? _orb.transform.position : Vector3.zero,
                    _settings.chargeReadyVolume,
                    1f,
                    1f);
            }
        }

        if (_chargeAudio == null)
            return;

        float pitch = over > 0f
            ? Mathf.Lerp(_settings.chargePitchFull, _settings.chargePitchOvercharged, over)
            : Mathf.Lerp(_settings.chargePitchStart, _settings.chargePitchFull, t);

        _chargeAudio.pitch = pitch;
        _chargeAudio.volume = _settings.chargeVolume * Mathf.Lerp(0.65f, 1f, Mathf.Max(t, over));
    }

    /// <param name="over">溜め量（0〜1 に丸めた値）。音や光のように伸び切ったら止まるもの用。</param>
    /// <param name="overRaw">上限を消した杖で 1 を超えて伸びる生の溜め量。大きさはこちらで解く。</param>
    void UpdateOrb(Vector3 muzzle, Vector3 aimForward, float t, float over, float overRaw)
    {
        if (_orb == null)
            return;

        _orb.transform.position = muzzle;

        if (_chargeAudio != null)
            _chargeAudio.transform.position = muzzle;

        // 絵を自前で持つプレハブには向きと進行度だけ渡して手を引く。
        if (_orbProgressVfx != null)
        {
            if (aimForward.sqrMagnitude > 1e-6f)
                _orb.transform.rotation = Quaternion.LookRotation(aimForward.normalized, Vector3.up);

            _orbProgressVfx.OnChargeProgress(t);
            _orbProgressVfx.OnOvercharge(overRaw);
            return;
        }

        // 最後に一段跳ねる曲線。等速で膨らむより「限界まで溜まった」に見える。
        float eased = t * t * (3f - 2f * t);
        float pulse = 1f + 0.07f * Mathf.Sin(Time.time * 16f) * t;
        float scale = Mathf.Lerp(_settings.chargeStartScale, _settings.chargeEndScale, eased) * pulse;

        // スタミナ溜めのぶんは満タンの先へ伸ばす。ここで頭打ちにすると
        // 「払っているのに何も変わらない」になり、消費した実感が絵に出ない。
        if (overRaw > 0f)
        {
            scale *= Mathf.LerpUnclamped(1f, OverchargeScaleGain, overRaw);
            // 溜めきりに近いほど速く脈打つ。限界が近いことを触らずに伝える。
            scale *= 1f + 0.05f * over * Mathf.Sin(Time.time * Mathf.Lerp(18f, 42f, over));
        }

        _orb.transform.localScale = Vector3.one * scale;

        if (_orbLight != null)
        {
            _orbLight.color = _settings.chargeColor;
            _orbLight.intensity = Mathf.Lerp(0.6f, 3.2f, eased) * Mathf.Lerp(1f, 2.4f, over);
            _orbLight.range = Mathf.Lerp(1.2f, 3.4f, eased) * Mathf.Lerp(1f, 1.7f, over);
        }

        if (_orbRenderer == null)
            return;

        _mpb ??= new MaterialPropertyBlock();
        _orbRenderer.GetPropertyBlock(_mpb);
        Color c = _settings.chargeColor;
        _mpb.SetColor(BaseColorId, c);
        _mpb.SetColor(ColorId, c);
        _mpb.SetColor(EmissionColorId, c * Mathf.Lerp(1.4f, 5.5f, eased) * Mathf.Lerp(1f, 2.4f, over));
        _orbRenderer.SetPropertyBlock(_mpb);
    }

    /// <summary>
    /// VFX プレハブ未設定でも「溜まっている」ことが分かるようにする逃げ道。
    /// 光る球＋点光源だけ。素材が揃うまで設計の検証を止めないための物。
    /// </summary>
    static GameObject CreateProceduralOrb(Color color)
    {
        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Collider col = sphere.GetComponent<Collider>();
        if (col != null)
            Object.Destroy(col);

        var renderer = sphere.GetComponent<Renderer>();
        if (renderer != null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Sprites/Default");
            var mat = new Material(shader) { color = color };
            renderer.material = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        var lightGo = new GameObject("ChargeLight");
        lightGo.transform.SetParent(sphere.transform, false);
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.intensity = 1f;
        light.range = 2f;
        light.shadows = LightShadows.None;

        return sphere;
    }
}
