using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 爆裂の陣（炎の柱）（2026-10-18・3 層）。
///
/// 敷いた面（transform.up が面の向き）から、まっすぐ炎の柱が噴く。床なら上へ、壁なら横へ。
///   休み（うっすら光る刻み）
///     → 起動（踏まれる／スイッチの信号）
///     → 予兆 <see cref="telegraphSeconds"/> 秒（陣が灯り、柱の通り道に光の線。<b>この間は吸える</b>）
///     → 噴く <see cref="eruptSeconds"/> 秒（柱の中は焼ける。敵も焼ける）
///     → 休み <see cref="cooldownSeconds"/> 秒 → また起きられる
///
/// ・自分では起きない（設置魔法）。踏むかスイッチで起きる
/// ・床の陣だけ「踏む」で起きる。壁・天井の陣はスイッチ（スイッチの陣・糸・スイッチ魔法）でだけ起きる
/// ・吸うと止まって魔力が入る（覚える技は後で：今は stolenSkill が空なら魔力だけ）
/// 設計: design/3層_魔法仕掛けの層_罠と敵の配分.md
/// </summary>
[DisallowMultipleComponent]
public sealed class FlamePillarTrap : MonoBehaviour, ISwitchableSigil
{
    public const string StealAttackId = "FlamePillarTrap";

    enum Phase { Idle, Telegraph, Erupt, Cooldown }

    [Header("流れ（秒）")]
    [Tooltip("スイッチ・糸の信号で起きたときの予兆の秒数。2026-10-20 0.9 → 1.1（光ったのを見てからよけられるように）。")]
    [SerializeField, Min(0.2f)] float telegraphSeconds = 1.1f;
    [Tooltip("プレイヤーが踏んだ・炎の通り道を横切ったときの予兆の秒数。2026-10-20 0.5 → 0.9（本人「ちゃんと光ったの見て回避できるくらいのスピードに」）。")]
    [SerializeField, Min(0.15f)] float proximityTelegraphSeconds = 0.9f;
    [SerializeField, Min(0.1f)] float eruptSeconds = 0.9f;
    [SerializeField, Min(0.5f)] float cooldownSeconds = 4f;

    [Header("形")]
    [Tooltip("陣の半径（m）。")]
    [SerializeField, Min(0.3f)] float sigilRadius = 1.0f;
    [Tooltip("柱の長さ（m）。床の柱は高さ、壁の柱は横に噴く距離。")]
    [SerializeField, Min(0.5f)] float pillarLength = 5f;
    [Tooltip("柱の太さ（半径 m）。当たりの太さ。")]
    [SerializeField, Min(0.2f)] float pillarRadius = 0.85f;

    [Header("痛さ")]
    [SerializeField, Min(0f)] float playerDamage = 80f;
    [SerializeField, Min(0f)] float enemyDamage = 200f;

    [Header("吹き飛ばしてダウン（2026-10-19）")]
    [SerializeField] bool knockdownPlayer = true;
    [Tooltip("柱の通り道から外へ飛ばす速さ。")]
    [SerializeField, Min(0f)] float knockbackHorizontalSpeed = 9f;
    [SerializeField, Min(0f)] float knockbackVerticalSpeed = 7f;
    [Tooltip("倒れたまま起き上がれない秒数（焼かれて痛い）。")]
    [SerializeField, Min(0f)] float downSeconds = 1.1f;
    [Tooltip("焼かれたあと、体から煙と火の粉が上がり、体が焦げる演出。")]
    [SerializeField] bool scorchFx = true;
    [SerializeField] Texture2D scorchSmokeTexture;

    [Header("起動")]
    [Tooltip("床の陣は踏むと起きる。壁・天井の陣は踏めない（自動で切る）。")]
    [SerializeField] bool stepTrigger = true;
    [Tooltip("踏んだと見なす高さ（陣の面からの高さ m）。")]
    [SerializeField, Min(0.2f)] float stepHeight = 1.0f;
    [Tooltip("壁の陣: プレイヤーが炎の通り道の下を横切ったら起きる（2026-10-19。ゼルダの矢の罠のように、線を越えた瞬間に）。")]
    [SerializeField] bool lineTrigger = true;
    [Tooltip("壁の陣: 陣からこの距離（m）以内で横切ったときだけ起きる。0 で通り道の全部（前のまま）。2026-10-20 本人「結構離れても発動する」")]
    [SerializeField, Min(0f)] float lineTriggerReach = 2.5f;

    [Header("吸う")]
    [SerializeField] MagicCircleStyle circleStyle;
    [Tooltip("吸うと覚える技（空なら魔力だけ入る）。")]
    [SerializeField] PlayerSkillDefinition stolenSkill;
    [SerializeField, Min(0f)] float manaOnAbsorb = 12f;
    [SerializeField, Min(0.2f)] float catchRadius = 1.0f;

    [Header("見た目")]
    [SerializeField] GameObject eruptVfxPrefab;
    [Tooltip("VFX の柱の素の長さ（m）。pillarLength に合わせて縦に伸ばす。")]
    [SerializeField, Min(0.5f)] float vfxBaseLength = 5f;
    [SerializeField] Color engravedColor = new Color(1f, 0.45f, 0.15f, 0.22f);
    [ColorUsage(true, true)] [SerializeField] Color litColor = new Color(3.5f, 1.2f, 0.25f, 1f);
    [SerializeField] AudioClip telegraphClip;
    [SerializeField] AudioClip eruptClip;
    [SerializeField, Range(0f, 1f)] float volume = 0.8f;

    [Header("眠る")]
    [Tooltip("プレイヤーがこれより遠いと何もしない（重さ対策）。")]
    [SerializeField, Min(5f)] float wakeDistance = 32f;

    Phase _phase = Phase.Idle;
    float _phaseTime;
    Bounds _room;
    MagicCircleController _circle;
    LineRenderer _engraving;
    LineRenderer _pathLine;
    Material _engravingMat;
    Material _pathMat;
    GameObject _vfx;
    AudioSource _audio;
    float _nextEnemyStepCheck;
    readonly HashSet<Health> _hitThisErupt = new HashSet<Health>();
    EnemySkillRewardOnDeath _reward;
    SigilDangerTelegraph _danger;
    SigilFeedback _fb;
    static readonly Collider[] s_overlap = new Collider[48];

    // ---------------------------------------------------------------- ISwitchableSigil

    public Vector3 SigilNormal => transform.up;
    public Vector3 SigilCenter => transform.position + transform.up * 0.05f;
    public float SigilRadius => sigilRadius;
    public bool CanBeSwitched => _phase == Phase.Idle;
    public Bounds RoomBounds => _room;
    public void ActivateBySignal()
    {
        if (Trigger() && _fb != null)
            _fb.FlashActivated();
    }

    public bool IsFloor => transform.up.y > 0.7f;

    /// <summary>置くときの設定（置き場が呼ぶ）。</summary>
    public void SetScorchTexture(Texture2D t) { if (t != null) scorchSmokeTexture = t; }

    public void Configure(Bounds room, MagicCircleStyle style, GameObject vfx, float length, PlayerSkillDefinition skill = null)
    {
        _room = room;
        if (style != null) circleStyle = style;
        if (vfx != null) eruptVfxPrefab = vfx;
        pillarLength = Mathf.Max(0.5f, length);
        stolenSkill = skill;
        stepTrigger = IsFloor;
        EnsureReward();
        RebuildVisuals();
    }

    public void SetSounds(AudioClip telegraph, AudioClip erupt)
    {
        telegraphClip = telegraph;
        eruptClip = erupt;
    }

    /// <summary>今すぐ起動（予兆に入る）。休み中・予兆中・噴いている間は何もしない。</summary>
    public bool Trigger() => Trigger(false);

    float _curTelegraph;

    /// <summary>起こす。proximity なら短い予兆（踏まれた・横切られた）。</summary>
    public bool Trigger(bool proximity)
    {
        if (_phase != Phase.Idle)
            return false;
        _curTelegraph = proximity ? Mathf.Min(proximityTelegraphSeconds, telegraphSeconds) : telegraphSeconds;
        Enter(Phase.Telegraph);
        return true;
    }

    /// <summary>壁の陣の通り道を、プレイヤーが下から横切っているか。</summary>
    bool IsCrossingLine(Transform player)
    {
        if (IsFloor) return false;
        Vector3 a = SigilCenter, b = a + transform.up * pillarLength;
        Vector3 p = player.position;
        float ph = a.y - p.y;
        if (ph < -0.2f || ph > 2.4f) return false; // 炎の高さがプレイヤーの体の範囲
        Vector2 a2 = new Vector2(a.x, a.z), b2 = new Vector2(b.x, b.z), p2 = new Vector2(p.x, p.z);
        Vector2 ab = b2 - a2;
        float t = Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
        if (t < 0.02f) return false;
        if (lineTriggerReach > 0f && t * pillarLength > lineTriggerReach) return false;
        return (a2 + ab * t - p2).sqrMagnitude <= (pillarRadius * 0.7f) * (pillarRadius * 0.7f);
    }

    void Awake()
    {
        stepTrigger = stepTrigger && IsFloor;
        _audio = gameObject.AddComponent<AudioSource>();
        _audio.playOnAwake = false;
        _audio.spatialBlend = 1f;
        _audio.minDistance = 3f;
        _audio.maxDistance = 30f;
        _audio.rolloffMode = AudioRolloffMode.Linear;
        TrapRefs.SetDisplayName(gameObject, "hazard.flame_pillar");
        EnsureReward();
        RebuildVisuals();
    }

    void OnEnable() => SigilRegistry.Register(this);
    void OnDisable() => SigilRegistry.Unregister(this);

    void EnsureReward()
    {
        if (stolenSkill == null)
            return;
        if (_reward == null)
            _reward = this.GetComponentOrNull<EnemySkillRewardOnDeath>() ?? gameObject.AddComponent<EnemySkillRewardOnDeath>();
        _reward.RegisterStealSkill(StealAttackId, stolenSkill);
    }

    // ---------------------------------------------------------------- 毎フレーム

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;
        if (!TrapRefs.TryPlayer(out Transform player, out Health hp))
            return;
        if ((player.position - transform.position).sqrMagnitude > wakeDistance * wakeDistance && _phase == Phase.Idle)
            return;

        _phaseTime += dt;
        switch (_phase)
        {
            case Phase.Idle:
                if (stepTrigger && IsSteppedOn(player))
                    Trigger(true);
                else if (lineTrigger && IsCrossingLine(player))
                    Trigger(true);
                break;

            case Phase.Telegraph:
            {
                float t01 = Mathf.Clamp01(_phaseTime / Mathf.Max(0.05f, _curTelegraph));
                if (_circle != null)
                {
                    _circle.SetFixedPose(SigilCenter + transform.up * 0.02f, transform.up);
                    _circle.SetCharge(t01);
                    _circle.Sustain(0.1f);
                }
                if (_pathMat != null)
                {
                    float flick = 0.55f + 0.45f * Mathf.PerlinNoise(Time.time * 18f, 0.3f);
                    _pathMat.SetColor("_BaseColor", litColor * (0.25f + 0.55f * t01) * flick);
                }
                if (TryAbsorb())
                    return;
                if (_phaseTime >= _curTelegraph)
                    Enter(Phase.Erupt);
                break;
            }

            case Phase.Erupt:
                HitAll(player, hp);
                if (_phaseTime >= eruptSeconds)
                    Enter(Phase.Cooldown);
                break;

            case Phase.Cooldown:
                if (_phaseTime >= cooldownSeconds)
                    Enter(Phase.Idle);
                break;
        }

        if (_engravingMat != null)
        {
            Color c = _phase == Phase.Telegraph || _phase == Phase.Erupt ? litColor : engravedColor;
            if (_phase == Phase.Cooldown) c = Color.Lerp(engravedColor * 0.4f, engravedColor, Mathf.Clamp01(_phaseTime / cooldownSeconds));
            _engravingMat.SetColor("_BaseColor", c);
        }
    }

    void Enter(Phase next)
    {
        _phase = next;
        _phaseTime = 0f;
        switch (next)
        {
            case Phase.Telegraph:
                Debug.Log("[FlamePillar] 起動: " + name + " " + transform.position.ToString("F1"), this);
                if (circleStyle != null)
                {
                    if (_circle == null)
                        _circle = gameObject.AddComponent<MagicCircleController>();
                    _circle.FadeNearCrosshair = false;
                    _circle.Show(circleStyle, null, null, charging: true, minVisibleSeconds: 0.2f);
                    _circle.SetSizeMultiplier(sigilRadius / Mathf.Max(0.05f, circleStyle.radius), immediate: true);
                    _circle.SetFixedPose(SigilCenter + transform.up * 0.02f, transform.up);
                }
                if (_curTelegraph <= 0f) _curTelegraph = telegraphSeconds;
                if (_danger != null) _danger.Begin(_curTelegraph);
                else if (_pathLine != null) _pathLine.enabled = true;
                Play(telegraphClip, 0.7f);
                break;

            case Phase.Erupt:
                if (_danger != null) _danger.End();
                _hitThisErupt.Clear();
                if (_pathLine != null) _pathLine.enabled = false;
                if (_circle != null)
                {
                    _circle.Pulse(1f);
                    _circle.EndCharge();
                }
                SpawnVfx();
                Play(eruptClip, 1f);
                break;

            case Phase.Cooldown:
                if (_danger != null) _danger.End();
                if (_pathLine != null) _pathLine.enabled = false;
                if (_circle != null) _circle.EndCharge(fadeNow: true);
                break;

            case Phase.Idle:
                break;
        }
    }

    void Play(AudioClip clip, float vol)
    {
        if (clip == null || _audio == null) return;
        _audio.PlayOneShot(clip, volume * vol);
    }

    // ---------------------------------------------------------------- 起動の判定

    bool IsSteppedOn(Transform player)
    {
        Vector3 c = SigilCenter;
        Vector3 d = player.position - c;
        float h = Vector3.Dot(d, transform.up);
        if (h > -0.3f && h < stepHeight)
        {
            Vector3 flat = d - transform.up * h;
            if (flat.sqrMagnitude <= sigilRadius * sigilRadius)
                return true;
        }

        if (Time.time < _nextEnemyStepCheck)
            return false;
        _nextEnemyStepCheck = Time.time + 0.2f;
        int n = Physics.OverlapSphereNonAlloc(c + transform.up * 0.5f, sigilRadius, s_overlap, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Health eh = s_overlap[i].GetComponentInParent<Health>();
            if (!TrapRefs.IsEnemy(eh) || eh.IsDead)
                continue;
            if (eh.GetComponent<BeholderWatcherAI>() != null)
                continue; // 浮いている敵は踏まない
            Vector3 ed = eh.transform.position - c;
            if (Vector3.Dot(ed, transform.up) < stepHeight)
                return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- 吸う

    bool TryAbsorb()
    {
        if (!TrapRefs.DrainHoleOverlaps(SigilCenter + transform.up * 0.4f, catchRadius + sigilRadius * 0.5f))
            return false;

        TrapRefs.OpenAbsorbWindowForHole();
        if (_reward != null && stolenSkill != null)
            PlayerAbsorbState.NotifyAbsorbSuccess(transform, StealAttackId, this, AbsorbKind.Circle);
        else if (manaOnAbsorb > 0f)
            PlayerMana.Add(manaOnAbsorb, PlayerMana.Reason.AbsorbCircle, SigilCenter);

        Debug.Log("[FlamePillar] 爆裂の陣を吸った: " + name, this);
        Enter(Phase.Cooldown);
        return true;
    }

    // ---------------------------------------------------------------- 当たり

    void HitAll(Transform player, Health hp)
    {
        Vector3 a = SigilCenter;
        Vector3 b = a + transform.up * pillarLength;

        if (playerDamage > 0f && hp != null && !hp.IsDead && !_hitThisErupt.Contains(hp))
        {
            float best = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = player.position + Vector3.up * (0.3f + 0.65f * i);
                best = Mathf.Min(best, MagicImpactSignal.DistancePointSegment(p, a, b));
            }
            if (best <= pillarRadius + 0.25f)
            {
                _hitThisErupt.Add(hp);
                var ctx = DamageHitContext.AtPoint(player.position + Vector3.up, -1, transform);
                hp.TakeDamage(playerDamage, in ctx);
                if (knockdownPlayer && !hp.IsDead)
                {
                    // 柱の芯から外へ（真上の柱なら、立っていた所から外へ）。同じ柱へ倒れ込まない
                    Vector3 axis = (b - a).normalized;
                    Vector3 rel = player.position - a;
                    Vector3 away = rel - axis * Vector3.Dot(rel, axis);
                    away.y = 0f;
                    if (away.sqrMagnitude < 0.01f) away = Vector3.ProjectOnPlane(-player.forward, Vector3.up);
                    if (away.sqrMagnitude < 0.01f) away = Vector3.forward;
                    var kb = player.GetComponentInParent<PlayerKnockbackController>() ?? player.GetComponentInChildren<PlayerKnockbackController>();
                    if (kb != null)
                    {
                        kb.RequestDownDuration(downSeconds);
                        kb.TryBeginKnockback(away.normalized, knockbackHorizontalSpeed, IsFloor ? knockbackVerticalSpeed * 1.25f : knockbackVerticalSpeed);
                    }
                }
                if (scorchFx && !hp.IsDead)
                    PlayerScorchFx.Spawn(player, scorchSmokeTexture);
            }
        }

        if (enemyDamage <= 0f)
            return;
        int n = Physics.OverlapCapsuleNonAlloc(a, b, pillarRadius + 0.3f, s_overlap, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < n; i++)
        {
            Collider col = s_overlap[i];
            if (col == null || col.transform.root.CompareTag("Player"))
                continue;
            Health h = col.GetComponentInParent<Health>();
            if (!TrapRefs.IsEnemy(h) || h.IsDead || !_hitThisErupt.Add(h))
                continue;
            var ctx = DamageHitContext.AtPoint(col.ClosestPoint(Vector3.Lerp(a, b, 0.5f)), -1, transform);
            if (h.WouldBlockIncomingDamage(in ctx))
                continue;
            h.TakeDamage(enemyDamage, in ctx);
        }
    }

    // ---------------------------------------------------------------- 見た目

    void SpawnVfx()
    {
        if (eruptVfxPrefab == null)
            return;
        GameObject fx = Instantiate(eruptVfxPrefab, SigilCenter, transform.rotation);
        float s = pillarLength / Mathf.Max(0.5f, vfxBaseLength);
        Vector3 ls = fx.transform.localScale;
        fx.transform.localScale = new Vector3(ls.x, ls.y * s, ls.z);
        Destroy(fx, eruptSeconds + 3f);
    }

    void RebuildVisuals()
    {
        if (_engraving == null)
        {
            var go = new GameObject("Engraving");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            _engraving = go.AddComponent<LineRenderer>();
            _engraving.useWorldSpace = false;
            _engraving.loop = true;
            _engraving.widthMultiplier = 0.045f;
            _engravingMat = TrapRefs.MakeAdditiveMaterial(engravedColor);
            _engraving.sharedMaterial = _engravingMat;
            _engraving.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        const int n = 64;
        _engraving.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float ang = i / (float)n * Mathf.PI * 2f;
            _engraving.SetPosition(i, new Vector3(Mathf.Cos(ang) * sigilRadius, 0f, Mathf.Sin(ang) * sigilRadius));
        }

        if (_pathLine == null)
        {
            var go = new GameObject("PathLine");
            go.transform.SetParent(transform, false);
            _pathLine = go.AddComponent<LineRenderer>();
            _pathLine.useWorldSpace = false;
            _pathLine.widthMultiplier = 0.07f;
            _pathMat = TrapRefs.MakeAdditiveMaterial(litColor * 0.3f);
            _pathLine.sharedMaterial = _pathMat;
            _pathLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _pathLine.enabled = false;
        }
        _pathLine.positionCount = 2;
        _pathLine.SetPosition(0, new Vector3(0f, 0.05f, 0f));
        _pathLine.SetPosition(1, new Vector3(0f, pillarLength, 0f));

        // 攻撃予兆（当たる範囲そのものを見せる）と、狙い・起動の合図（2026-10-18）
        _danger = GetComponent<SigilDangerTelegraph>();
        if (_danger == null) _danger = gameObject.AddComponent<SigilDangerTelegraph>();
        _danger.Setup(sigilRadius, pillarLength, pillarRadius, litColor * 0.8f, false, circleStyle);
        _fb = SigilFeedback.For(this, circleStyle, sigilRadius);
        // 魔法陣の設定があれば、置いてある間の見た目も魔法陣で出す（線の輪は隠す）
        if (_engraving != null) _engraving.enabled = circleStyle == null;
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.5f, 0.1f, 0.6f);
        Vector3 a = SigilCenter, b = a + transform.up * pillarLength;
        Gizmos.DrawWireSphere(a, pillarRadius);
        Gizmos.DrawWireSphere(b, pillarRadius);
        Gizmos.DrawLine(a, b);
    }
#endif
}
