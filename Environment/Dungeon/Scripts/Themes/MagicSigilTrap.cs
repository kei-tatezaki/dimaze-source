using UnityEngine;

/// <summary>
/// 床の魔法陣の罠（2026-10-15・魔法仕掛けの層）。
///
///   休み（床に刻まれた輪だけ。光らない）
///     → 予兆 <see cref="telegraphSeconds"/> 秒（魔法陣が浮かんで回る。<b>この間は吸える</b>）
///     → 噴く（火柱。輪の中にいたら焼ける。敵も焼ける）
///
/// ・吸えば噴かない。火球が 1 つ手に入り、その輪は <see cref="cooldownAfterAbsorb"/> 秒黙る。
///   「魔法陣が見えている間は吸える」（10/14 の約束）を罠にもそのまま当てはめている
/// ・噴く周期は自分の時計だけで決まる（MagmaVent と同じ考え）。プレイヤーが近くにいないときは眠っている
/// ・予兆の輪と当たりの輪は同じ大きさ
/// </summary>
[DisallowMultipleComponent]
public sealed class MagicSigilTrap : MonoBehaviour
{
    public const string StealAttackId = "SigilTrap";

    enum Phase { Rest, Telegraph, Erupt }

    [Header("周期")]
    [SerializeField, Min(1f)] float periodSeconds = 5.5f;
    [SerializeField, Min(0.3f)] float telegraphSeconds = 1.1f;
    [SerializeField, Min(0.05f)] float eruptSeconds = 0.35f;
    [Tooltip("プレイヤーがこれより遠いと眠っている（周期は進むが噴かない）。")]
    [SerializeField, Min(4f)] float wakeDistance = 20f;

    [Header("当たり")]
    [SerializeField, Min(0.3f)] float radius = 1.7f;
    [SerializeField, Min(0f)] float playerDamage = 16f;
    [SerializeField, Min(0f)] float enemyDamage = 30f;

    [Header("吸う")]
    [SerializeField] MagicCircleStyle circleStyle;
    [SerializeField] PlayerSkillDefinition stolenSkill;
    [SerializeField, Min(0.2f)] float catchRadius = 1.0f;
    [SerializeField, Min(0f)] float cooldownAfterAbsorb = 8f;

    [Header("見た目")]
    [SerializeField] GameObject eruptVfxPrefab;
    [SerializeField] Color engravedColor = new Color(0.42f, 0.24f, 0.12f, 0.45f);

    Phase _phase = Phase.Rest;
    float _clock;
    float _silentUntil;
    bool _hitThisErupt;
    MagicCircleController _circle;
    LineRenderer _engraving;
    Material _engravingMat;
    EnemySkillRewardOnDeath _reward;
    static Transform s_player;
    static Health s_playerHealth;
    static float s_nextPlayerLookup;
    static PlayerDrainHoleSkill s_hole;
    static float s_nextHoleLookup;

    /// <summary>周期をずらす（隣の輪と同時に噴かないように）。</summary>
    public void Configure(MagicCircleStyle style, PlayerSkillDefinition skill, GameObject vfx, float phaseOffset01)
    {
        circleStyle = style;
        stolenSkill = skill;
        eruptVfxPrefab = vfx;
        _clock = Mathf.Repeat(phaseOffset01, 1f) * periodSeconds;
        EnsureReward();
    }

    /// <summary>今すぐ予兆に入る（祭壇の鍵を取ったときの一斉発動）。</summary>
    public void TriggerNow()
    {
        _silentUntil = 0f;
        _clock = periodSeconds - telegraphSeconds - eruptSeconds;
    }

    void Awake()
    {
        BuildEngraving();
        EnsureReward();
        SetDisplayName(gameObject, "hazard.sigil_trap");
    }

    /// <summary>死亡画面の死因に出す名前（無いと親の名前「DungeonRun…」が出る）。</summary>
    public static void SetDisplayName(GameObject go, string key)
    {
        var named = go.GetComponentOrNull<CombatDisplayName>() ?? go.AddComponent<CombatDisplayName>();
        var f = typeof(CombatDisplayName).GetField("displayNameKey",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (f != null)
            f.SetValue(named, key);
    }

    void EnsureReward()
    {
        if (_reward == null)
            _reward = this.GetComponentOrNull<EnemySkillRewardOnDeath>() ?? gameObject.AddComponent<EnemySkillRewardOnDeath>();
        if (stolenSkill != null)
            _reward.RegisterStealSkill(StealAttackId, stolenSkill);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        _clock += dt;
        float restEnd = periodSeconds - telegraphSeconds - eruptSeconds;
        float teleEnd = periodSeconds - eruptSeconds;
        if (_clock >= periodSeconds)
            _clock -= periodSeconds;

        Phase next = _clock < restEnd ? Phase.Rest : _clock < teleEnd ? Phase.Telegraph : Phase.Erupt;

        bool awake = Time.time >= _silentUntil && PlayerWithin(wakeDistance);
        if (!awake)
            next = Phase.Rest;

        if (next != _phase)
            Enter(next);

        if (_phase == Phase.Telegraph)
        {
            float t01 = Mathf.InverseLerp(restEnd, teleEnd, _clock);
            if (_circle != null)
            {
                _circle.SetFixedPose(transform.position + Vector3.up * 0.06f, Vector3.up);
                _circle.SetCharge(t01);
                _circle.Sustain(0.1f);
            }

            if (TryAbsorb())
                return;
        }
        else if (_phase == Phase.Erupt && !_hitThisErupt)
        {
            _hitThisErupt = true;
            HitPlayer();
            HitEnemies();
        }

        if (_engraving != null)
        {
            float glow = _phase == Phase.Telegraph ? 1f : 0f;
            Color c = Color.Lerp(engravedColor, new Color(1f, 0.55f, 0.2f, 0.95f), glow);
            if (_engravingMat != null)
                _engravingMat.SetColor("_BaseColor", c);
        }
    }

    void Enter(Phase next)
    {
        _phase = next;
        switch (next)
        {
            case Phase.Telegraph:
                if (circleStyle != null)
                {
                    if (_circle == null)
                        _circle = gameObject.AddComponent<MagicCircleController>();
                    _circle.FadeNearCrosshair = false;
                    _circle.Show(circleStyle, null, null, charging: true, minVisibleSeconds: 0.2f);
                    _circle.SetSizeMultiplier(radius / 1.0f, immediate: true);
                    _circle.SetFixedPose(transform.position + Vector3.up * 0.06f, Vector3.up);
                }
                break;

            case Phase.Erupt:
                _hitThisErupt = false;
                if (_circle != null)
                {
                    _circle.Pulse(1f);
                    _circle.EndCharge();
                }
                if (eruptVfxPrefab != null)
                {
                    GameObject fx = Instantiate(eruptVfxPrefab, transform.position + Vector3.up * 0.1f, Quaternion.identity);
                    Destroy(fx, 4f);
                }
                break;

            case Phase.Rest:
                if (_circle != null)
                    _circle.EndCharge(fadeNow: true);
                break;
        }
    }

    // ---------------------------------------------------------------- 吸う

    bool TryAbsorb()
    {
        PlayerDrainHoleSkill hole = ResolveDrainHole();
        if (hole == null || !hole.IsNetActive)
            return false;

        Vector3 center = transform.position + Vector3.up * 0.4f;
        Vector3 local = Quaternion.Inverse(hole.CastRotation) * (center - hole.CurrentBoxCenter);
        Vector3 half = hole.CurrentBoxSize * 0.5f;
        float r = catchRadius + radius * 0.5f;
        if (Mathf.Abs(local.x) > half.x + r || Mathf.Abs(local.y) > half.y + r || Mathf.Abs(local.z) > half.z + r)
            return false;

        if (_reward == null || !_reward.TryResolveStolenSkill(StealAttackId, out PlayerSkillDefinition skill) || skill == null)
            return false;

        if (!PlayerAbsorbState.IsAbsorbWindowActive())
        {
            PlayerAbsorbState.OpenAbsorbWindowWithMovingBox(
                AbsorbCastSource.DrainHole, hole.CurrentBoxCenter, hole.CastRotation, hole.CurrentBoxSize);
        }

        Debug.Log("[SigilTrap] 罠の魔法陣を吸った: " + name + " → " + skill.displayName, this);
        PlayerAbsorbState.NotifyAbsorbSuccess(transform, StealAttackId, this, AbsorbKind.Circle);

        _silentUntil = Time.time + cooldownAfterAbsorb;
        Enter(Phase.Rest);
        return true;
    }

    static PlayerDrainHoleSkill ResolveDrainHole()
    {
        if (s_hole != null && s_hole.isActiveAndEnabled)
            return s_hole;
        if (Time.unscaledTime < s_nextHoleLookup)
            return null;
        s_nextHoleLookup = Time.unscaledTime + 1f;
        s_hole = FindFirstObjectByType<PlayerDrainHoleSkill>();
        return s_hole;
    }

    // ---------------------------------------------------------------- 当たり

    static bool ResolvePlayer()
    {
        if (s_player != null && s_playerHealth != null)
            return true;
        if (Time.unscaledTime < s_nextPlayerLookup)
            return false;
        s_nextPlayerLookup = Time.unscaledTime + 0.5f;
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p == null)
            return false;
        s_player = p.transform;
        s_playerHealth = p.GetComponentOrNull<Health>() ?? p.GetComponentInChildren<Health>();
        return s_playerHealth != null;
    }

    bool PlayerWithin(float distance)
    {
        if (!ResolvePlayer())
            return false;
        return (s_player.position - transform.position).sqrMagnitude <= distance * distance;
    }

    void HitPlayer()
    {
        if (playerDamage <= 0f || !ResolvePlayer() || s_playerHealth.IsDead)
            return;
        Vector3 d = s_player.position - transform.position;
        if (Mathf.Abs(d.y) > 2.2f)
            return;
        d.y = 0f;
        if (d.sqrMagnitude > radius * radius)
            return;
        var ctx = DamageHitContext.AtPoint(s_player.position, -1, transform);
        s_playerHealth.TakeDamage(playerDamage, in ctx);
    }

    void HitEnemies()
    {
        if (enemyDamage <= 0f)
            return;
        Collider[] hits = Physics.OverlapSphere(transform.position + Vector3.up * 0.8f, radius + 0.4f, ~0, QueryTriggerInteraction.Collide);
        var done = new System.Collections.Generic.HashSet<Health>();
        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i];
            if (col == null || col.transform.root.CompareTag("Player"))
                continue;
            Health h = col.GetComponentInParent<Health>();
            if (h == null || h.IsDead || !done.Add(h) || h.CompareTag("Player"))
                continue;
            if (h.GetComponent<EnemyCombatVitality>() == null && h.GetComponentInParent<EnemyCombatVitality>() == null)
                continue;
            Vector3 d = h.transform.position - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude > (radius + 0.4f) * (radius + 0.4f))
                continue;
            var ctx = DamageHitContext.AtPoint(h.transform.position + Vector3.up, -1, transform);
            if (h.WouldBlockIncomingDamage(in ctx))
                continue;
            h.TakeDamage(enemyDamage, in ctx);
        }
    }

    // ---------------------------------------------------------------- 床の刻み

    void BuildEngraving()
    {
        var go = new GameObject("Engraving");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 0.03f, 0f);
        _engraving = go.AddComponent<LineRenderer>();
        _engraving.useWorldSpace = false;
        _engraving.loop = true;
        _engraving.widthMultiplier = 0.05f;
        _engraving.numCornerVertices = 2;
        const int n = 56;
        _engraving.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i / (float)n * Mathf.PI * 2f;
            _engraving.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
        }
        Shader s = Shader.Find("Universal Render Pipeline/Unlit");
        var mat = new Material(s != null ? s : Shader.Find("Sprites/Default"));
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.renderQueue = 3000;
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.SetColor("_BaseColor", engravedColor);
        _engravingMat = mat;
        _engraving.sharedMaterial = mat;
        _engraving.startColor = _engraving.endColor = engravedColor;
        _engraving.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _engraving.receiveShadows = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_player = null;
        s_playerHealth = null;
        s_hole = null;
    }
}
