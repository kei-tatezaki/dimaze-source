using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スイッチの陣（2026-10-18・3 層）。
///
/// ・<b>踏む</b>か、<b>魔法が当たる</b>（弾・光線が陣を通る）と、<b>同じ部屋の罠を全部</b>起動する
/// ・起動の信号は赤い稲妻で床を走る（<see cref="RedLightningBolt"/>）。届いた陣から予兆に入る
/// ・<b>一度起動したら止まらない。</b>吸っても信号はもう送られている
/// ・起動した直後（陣が光っている間）は吸える → <b>スイッチ魔法を覚える</b>
/// ・起動のあと <see cref="cooldownSeconds"/> 秒休んで、また起きられる
/// ・プレイヤーのスイッチ魔法で狙って起こすこともできる（<see cref="ISwitchableSigil"/>）
/// 設計: design/3層_魔法仕掛けの層_罠と敵の配分.md
/// </summary>
[DisallowMultipleComponent]
public sealed class SwitchSigil : MonoBehaviour, ISwitchableSigil
{
    public const string StealAttackId = "SwitchSigil";

    [Header("形")]
    [SerializeField, Min(0.3f)] float sigilRadius = 0.9f;
    [Tooltip("踏んだ・当たったと見なす高さ（m）。")]
    [SerializeField, Min(0.3f)] float senseHeight = 1.6f;

    [Header("起動")]
    [SerializeField, Min(1f)] float cooldownSeconds = 6f;
    [Tooltip("部屋が分からないときに起こす範囲（m）。")]
    [SerializeField, Min(2f)] float fallbackRadius = 12f;
    [Tooltip("信号が 1 m 進むのにかかる秒数。")]
    [SerializeField, Min(0f)] float signalSecondsPerMeter = 0.12f; // 波のように順に起きる（2026-10-19。前は 0.035 でほぼ同時）

    [Header("吸う")]
    [SerializeField] MagicCircleStyle circleStyle;
    [Tooltip("吸うと覚えるスイッチ魔法。")]
    [SerializeField] PlayerSkillDefinition switchSkill;
    [Tooltip("起動したあと、吸える（陣が光っている）秒数。")]
    [SerializeField, Min(0.2f)] float absorbWindowSeconds = 1.4f;
    [SerializeField, Min(0.2f)] float catchRadius = 1.0f;

    [Header("見た目・音")]
    [SerializeField] Color engravedColor = new Color(1f, 0.12f, 0.1f, 0.35f);
    [ColorUsage(true, true)] [SerializeField] Color litColor = new Color(4f, 0.25f, 0.18f, 1f);
    [SerializeField] AudioClip triggerClip;
    [SerializeField, Range(0f, 1f)] float volume = 0.85f;
    [SerializeField, Min(5f)] float wakeDistance = 32f;

    Bounds _room;
    float _cooldownUntil;
    float _litUntil;
    bool _absorbedThisCycle;
    bool _circleShown;
    MagicCircleController _circle;
    LineRenderer _ring, _diamond, _eye;
    Material _mat;
    AudioSource _audio;
    EnemySkillRewardOnDeath _reward;
    SigilFeedback _fb;
    float _nextEnemyCheck, _nextProjectileCheck;
    readonly List<ISwitchableSigil> _targets = new List<ISwitchableSigil>();
    static readonly List<EnemyRangedProjectile> s_projectiles = new List<EnemyRangedProjectile>();
    static readonly Collider[] s_overlap = new Collider[32];

    // ---------------------------------------------------------------- ISwitchableSigil

    public Vector3 SigilCenter => transform.position + transform.up * 0.05f;
    public Vector3 SigilNormal => transform.up;
    public float SigilRadius => sigilRadius;
    public bool CanBeSwitched => Time.time >= _cooldownUntil;
    public Bounds RoomBounds => _room;
    public void ActivateBySignal()
    {
        bool can = CanBeSwitched;
        Fire("signal");
        if (can && _fb != null)
            _fb.FlashActivated();
    }

    public void SetSound(AudioClip clip) => triggerClip = clip;

    public void Configure(Bounds room, MagicCircleStyle style, PlayerSkillDefinition skill)
    {
        _room = room;
        if (style != null) circleStyle = style;
        if (skill != null) switchSkill = skill;
        EnsureReward();
        ApplyStyle();
    }

    void ApplyStyle()
    {
        _fb = SigilFeedback.For(this, circleStyle, sigilRadius);
        bool lines = circleStyle == null; // 魔法陣の設定があれば線の刻みは隠す
        if (_ring != null) _ring.enabled = lines;
        if (_diamond != null) _diamond.enabled = lines;
        if (_eye != null) _eye.enabled = lines;
    }

    void Awake()
    {
        _audio = gameObject.AddComponent<AudioSource>();
        _audio.playOnAwake = false;
        _audio.spatialBlend = 1f;
        _audio.minDistance = 3f;
        _audio.maxDistance = 30f;
        _audio.rolloffMode = AudioRolloffMode.Linear;
        BuildEngraving();
        EnsureReward();
        ApplyStyle(); // 置いてある間・狙い（白の点滅）・起動（赤）を魔法陣で 2026-10-18
    }

    void OnEnable()
    {
        SigilRegistry.Register(this);
        MagicImpactSignal.Segment += OnMagicSegment;
    }

    void OnDisable()
    {
        SigilRegistry.Unregister(this);
        MagicImpactSignal.Segment -= OnMagicSegment;
    }

    void EnsureReward()
    {
        if (switchSkill == null)
            return;
        if (_reward == null)
            _reward = this.GetComponentOrNull<EnemySkillRewardOnDeath>() ?? gameObject.AddComponent<EnemySkillRewardOnDeath>();
        _reward.RegisterStealSkill(StealAttackId, switchSkill);
    }

    // ---------------------------------------------------------------- 感知

    void OnMagicSegment(Vector3 a, Vector3 b, float radius, Transform source)
    {
        if (!CanBeSwitched)
            return;
        if (SegmentTouches(a, b, radius))
            Fire("magic");
    }

    bool SegmentTouches(Vector3 a, Vector3 b, float radius)
    {
        // 陣の上の円柱（半径 sigilRadius・高さ senseHeight）を、線分の上の数点で調べる
        Vector3 c = SigilCenter;
        Vector3 up = transform.up;
        int steps = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(a, b) / 0.25f), 1, 200);
        for (int i = 0; i <= steps; i++)
        {
            Vector3 p = Vector3.Lerp(a, b, i / (float)steps);
            Vector3 d = p - c;
            float h = Vector3.Dot(d, up);
            if (h < -0.3f || h > senseHeight + radius)
                continue;
            Vector3 flat = d - up * h;
            if (flat.magnitude <= sigilRadius + radius)
                return true;
        }
        return false;
    }

    bool PointInside(Vector3 p, float pad)
    {
        Vector3 d = p - SigilCenter;
        float h = Vector3.Dot(d, transform.up);
        if (h < -0.3f || h > senseHeight)
            return false;
        Vector3 flat = d - transform.up * h;
        return flat.magnitude <= sigilRadius + pad;
    }

    void Update()
    {
        if (!TrapRefs.TryPlayer(out Transform player, out Health hp))
            return;
        bool near = (player.position - transform.position).sqrMagnitude <= wakeDistance * wakeDistance;

        // 光っている間だけ吸える
        if (Time.time < _litUntil)
        {
            if (_circle != null)
            {
                _circle.SetFixedPose(SigilCenter + transform.up * 0.02f, transform.up);
                _circle.Sustain(0.1f);
            }
            if (!_absorbedThisCycle && TryAbsorb())
                _absorbedThisCycle = true;
        }
        else if (_circleShown)
        {
            _circleShown = false;
            if (_circle != null) _circle.EndCharge(fadeNow: true);
        }

        UpdateGlow();

        if (!near || !CanBeSwitched)
            return;

        // 踏む（プレイヤー）
        if (PointInside(player.position, 0f))
        {
            Fire("step:player");
            return;
        }

        // 踏む（地面を歩く敵）
        if (Time.time >= _nextEnemyCheck)
        {
            _nextEnemyCheck = Time.time + 0.2f;
            int n = Physics.OverlapSphereNonAlloc(SigilCenter + transform.up * 0.6f, sigilRadius, s_overlap, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Health eh = s_overlap[i].GetComponentInParent<Health>();
                if (!TrapRefs.IsEnemy(eh) || eh.IsDead || eh.GetComponent<BeholderWatcherAI>() != null)
                    continue;
                if (PointInside(eh.transform.position, 0.2f))
                {
                    Fire("step:enemy");
                    return;
                }
            }
        }

        // 飛んでいる弾（敵・プレイヤー）
        if (Time.time >= _nextProjectileCheck)
        {
            _nextProjectileCheck = Time.time + 0.05f;
            EnemyRangedProjectile.CopyActiveThreats(s_projectiles);
            for (int i = 0; i < s_projectiles.Count; i++)
            {
                EnemyRangedProjectile pr = s_projectiles[i];
                if (pr != null && PointInside(pr.transform.position, 0.3f))
                {
                    Fire("magic:enemy-projectile");
                    return;
                }
            }
            PlayerSwordQiProjectile[] mine = FindObjectsByType<PlayerSwordQiProjectile>(FindObjectsSortMode.None);
            for (int i = 0; i < mine.Length; i++)
            {
                if (mine[i] != null && PointInside(mine[i].transform.position, 0.3f))
                {
                    Fire("magic:player-projectile");
                    return;
                }
            }
        }
    }

    // ---------------------------------------------------------------- 起動

    void Fire(string why)
    {
        if (!CanBeSwitched)
            return;
        _cooldownUntil = Time.time + cooldownSeconds;
        _litUntil = Time.time + absorbWindowSeconds;
        _absorbedThisCycle = false;
        Debug.Log("[SwitchSigil] 起動 (" + why + "): " + name, this);

        if (circleStyle != null)
        {
            if (_circle == null)
                _circle = gameObject.AddComponent<MagicCircleController>();
            _circle.FadeNearCrosshair = false;
            _circle.Show(circleStyle, null, null, charging: true, minVisibleSeconds: 0.3f);
            _circle.SetSizeMultiplier(sigilRadius / Mathf.Max(0.05f, circleStyle.radius), immediate: true);
            _circle.SetFixedPose(SigilCenter + transform.up * 0.02f, transform.up);
            _circle.SetCharge(1f);
            _circle.Pulse(1f);
            _circleShown = true;
        }
        if (triggerClip != null && _audio != null)
            _audio.PlayOneShot(triggerClip, volume);

        SigilRegistry.CollectInRoom(_room, SigilCenter, fallbackRadius, this, _targets);
        Vector3 from = SigilCenter + transform.up * 0.1f;
        for (int i = 0; i < _targets.Count; i++)
        {
            ISwitchableSigil t = _targets[i];
            if (t is SwitchSigil)
                continue; // スイッチがスイッチを起こすと止まらなくなる
            Vector3 to = t.SigilCenter + t.SigilNormal * 0.1f;
            float travel = Vector3.Distance(from, to) * signalSecondsPerMeter;
            ISwitchableSigil target = t;
            RedLightningBolt.Spawn(from, to, 0.35f, 0.07f, 1, travel, null, true, () =>
            {
                if (target != null && (target as Object) != null)
                    target.ActivateBySignal();
            });
        }
    }

    bool TryAbsorb()
    {
        if (!TrapRefs.DrainHoleOverlaps(SigilCenter + transform.up * 0.4f, catchRadius + sigilRadius * 0.5f))
            return false;
        TrapRefs.OpenAbsorbWindowForHole();
        if (_reward != null && switchSkill != null)
            PlayerAbsorbState.NotifyAbsorbSuccess(transform, StealAttackId, this, AbsorbKind.Circle);
        else
            PlayerMana.Add(10f, PlayerMana.Reason.AbsorbCircle, SigilCenter);
        Debug.Log("[SwitchSigil] スイッチの陣を吸った（信号は止まらない）: " + name, this);
        _litUntil = Time.time;
        return true;
    }

    // ---------------------------------------------------------------- 見た目

    void BuildEngraving()
    {
        _mat = TrapRefs.MakeAdditiveMaterial(engravedColor);
        _ring = Line("Ring", 0.05f, true);
        _diamond = Line("Diamond", 0.045f, true);
        _eye = Line("Eye", 0.035f, true);
        Circle(_ring, sigilRadius, 64);
        float d = sigilRadius * 0.6f;
        _diamond.positionCount = 4;
        _diamond.SetPosition(0, new Vector3(0f, 0f, d));
        _diamond.SetPosition(1, new Vector3(d, 0f, 0f));
        _diamond.SetPosition(2, new Vector3(0f, 0f, -d));
        _diamond.SetPosition(3, new Vector3(-d, 0f, 0f));
        Circle(_eye, sigilRadius * 0.18f, 24);
    }

    LineRenderer Line(string n, float w, bool loop)
    {
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 0.03f, 0f);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = loop;
        lr.widthMultiplier = w;
        lr.sharedMaterial = _mat;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return lr;
    }

    static void Circle(LineRenderer lr, float r, int n)
    {
        lr.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i / (float)n * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
        }
    }

    void UpdateGlow()
    {
        if (_mat == null) return;
        Color c;
        if (Time.time < _litUntil)
            c = litColor * (0.75f + 0.25f * Mathf.PerlinNoise(Time.time * 22f, 0.1f));
        else if (!CanBeSwitched)
            c = engravedColor * 0.35f;
        else
            c = engravedColor * (0.8f + 0.2f * Mathf.Sin(Time.time * 2.2f));
        _mat.SetColor("_BaseColor", c);
    }
}
