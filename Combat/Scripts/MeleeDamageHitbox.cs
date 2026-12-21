using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// トリガー窓の間だけ相手の <see cref="BodyPart"/> または <see cref="Health"/> にダメージを入れる近接判定用。
/// アニメーションイベントから <see cref="BeginMeleeHitWindow"/> / <see cref="EndMeleeHitWindow"/> を呼ぶ。
/// CharacterController との組み合わせでは kinematic Rigidbody を付けた方が安定することがあります。
/// </summary>
public class MeleeDamageHitbox : MonoBehaviour
{
    public enum Role
    {
        /// <summary>敵の武器など。既定ターゲットタグは Player。</summary>
        EnemyAttacksPlayer,
        /// <summary>プレイヤーの拳・蹴りなど。既定ターゲットタグは Enemy（未登録なら Edit → Project Settings → Tags で追加）。</summary>
        PlayerAttacksEnemy,
    }

    [SerializeField] Role role = Role.EnemyAttacksPlayer;
    [Tooltip("この階層以下のコライダーは無視（自分自身の当たり判定を弾く）。")]
    [SerializeField] Transform dealerRoot;
    [SerializeField] string targetTag = "Player";
    [SerializeField] bool requireTargetTag = true;
    [Tooltip("ON のとき、当たったコライダー自身にタグが無くても親を辿って targetTag を探す（子に Hurt 用コライダーだけ置く構成向け）。")]
    [SerializeField] bool matchTargetTagOnAncestors = true;
    [Tooltip("敵→味方攻撃時に追加で許可するタグ（例: Companion）。")]
    [SerializeField] string[] additionalTargetTags = new[] { CompanionCombatBody.CompanionTag };

    [Header("Damage (Enemy → Player)")]
    [Tooltip("ON のとき dealer 上の UnitStats.Attack（× attackPowerMultiplier）を優先。無ければ fallbackEnemyDamage。")]
    [SerializeField] bool preferUnitStatsForEnemyDamage = true;
    [SerializeField, Min(0f)] float fallbackEnemyDamage = 15f;
    [Tooltip("0 より大きいと、敵→プレイヤーのダメージをこの固定値にする（Attack ステータスや倍率より優先）。0 なら従来どおり。")]
    [SerializeField, Min(0f)] float fixedEnemyDamageOverride;
    [Header("Knockback (Enemy → Player)")]
    [Tooltip("ヒットが成立したフレームに、プレイヤーを敵から離すワールドXZ押し出しを行う。")]
    [SerializeField] bool applyKnockbackOnHit = true;
    [Tooltip("PlayerKnockbackController が無いときのフォールバック: ワールド座標を一瞬だけずらす距離（m）。")]
    [SerializeField, Min(0f)] float knockbackDistance = 0.55f;
    [Tooltip("フォールバック時の Y 方向の瞬間移動量（m）。")]
    [SerializeField] float knockbackLift;
    [Tooltip("Player に PlayerKnockbackController があるときの水平初速（m/s）。0 でコントローラ既定。")]
    [SerializeField, Min(0f)] float playerKnockbackHorizontalLaunchSpeed = 11f;
    [Tooltip("Player に PlayerKnockbackController があるときの垂直初速（m/s）。0 でコントローラ既定。")]
    [SerializeField, Min(0f)] float playerKnockbackVerticalLaunchSpeed = 4.5f;
    [Tooltip("ON 推奨。Player への近接ヒットは Collider ではなく CharacterController カプセルだけで判定する。")]
    [SerializeField] bool pollPlayerCharacterControllerOverlap = true;
    [Tooltip("CharacterController カプセルと武器コライダーの許容めり込み（m）。")]
    [SerializeField, Min(0f)] float playerBodyContactMaxSeparation = 0.03f;

    [Header("Damage (Player → Enemy)")]
    [SerializeField] bool useUnitStatsAttack = true;
    [Tooltip("Player→Enemy の UnitStats 参照時、および preferUnitStatsForEnemyDamage 時の敵攻撃力に乗算。")]
    [SerializeField, Min(0f)] float attackPowerMultiplier = 1f;
    [SerializeField, Min(0f)] float fixedDamageWhenNoUnitStats = 10f;

    [Header("Collider")]
    [SerializeField] Collider hitCollider;
    [SerializeField] bool disableColliderWhenInactive = true;
    [SerializeField] bool ensureKinematicRigidbodyForTriggers = true;

    [Header("環境ヒット（壁・地形）")]
    [Tooltip("壁や地面など、ダメージ対象ではないものに当たったとき、材質に応じたエフェクトと SE を出す。")]
    [SerializeField] bool spawnSurfaceImpactEffects = true;
    [Tooltip("環境ヒットエフェクトの強さ。")]
    [SerializeField] SurfaceImpactStrength surfaceImpactStrength = SurfaceImpactStrength.Normal;

    readonly HashSet<int> damagedInstanceIdsThisWindow = new HashSet<int>();
    readonly HashSet<int> surfaceImpactIdsThisWindow = new HashSet<int>();
    static readonly List<MeleeDamageHitbox> s_activeEnemyPlayerThreats = new();
    bool windowActive;

    /// <summary>
    /// false: 窓が開いていても、コライダーの接触ではダメージを出さない。
    /// 当たったかどうかは持ち主（AI）が範囲で判定し、<see cref="TryApplyToPlayerExternally"/> で通す。
    /// 剣のコライダーで取ると『振り始めに剣がかすって急に食らう／扇の中にいても剣に触れなければ食らわない』になるため。
    /// 窓自体は開くので、パリィ・吸収が見る『今来ている攻撃』の登録はそのまま残る。
    /// </summary>
    bool contactDamageEnabled = true;

    public void SetContactDamageEnabled(bool enabled) => contactDamageEnabled = enabled;

    /// <summary>
    /// 範囲判定など、接触以外で当たりを決めた攻撃のダメージを通す。窓が開いているときだけ。
    /// 同じ窓で二度は当たらない（接触と同じ除外・無敵・吸収・パリィの判定を通る）。
    /// </summary>
    public bool TryApplyToPlayerExternally(Health health, Transform hitTransform)
    {
        if (!windowActive || health == null)
            return false;
        TryApplyEnemyHitOnPlayer(health, hitTransform != null ? hitTransform : health.transform);
        return damagedInstanceIdsThisWindow.Contains(health.GetInstanceID());
    }
    CharacterController cachedPlayerCharacterController;
    float nextPlayerCharacterControllerResolveAt;

    public static void CopyActiveEnemyPlayerThreats(List<MeleeDamageHitbox> destination)
    {
        destination.Clear();
        for (int i = s_activeEnemyPlayerThreats.Count - 1; i >= 0; i--)
        {
            MeleeDamageHitbox hitbox = s_activeEnemyPlayerThreats[i];
            if (hitbox == null)
            {
                s_activeEnemyPlayerThreats.RemoveAt(i);
                continue;
            }

            if (hitbox.IsHitWindowActive && hitbox.CurrentRole == Role.EnemyAttacksPlayer)
                destination.Add(hitbox);
        }
    }

    /// <summary>外部（アニメ同期など）がロールを参照するため。</summary>
    public Role CurrentRole => role;

    /// <summary>現在ヒット窓が開いているか（アニメ同期とイベントの併用時の確認用）。</summary>
    public bool IsHitWindowActive => windowActive;

    /// <summary>今のヒット窓で誰かにダメージを与えたか。</summary>
    public bool DamagedAnyTargetThisWindow => damagedInstanceIdsThisWindow.Count > 0;

    public Collider HitCollider => hitCollider;

    /// <summary>攻撃者ルート（吸収が成立したとき「誰の攻撃を吸ったか」として渡す先）。</summary>
    public Transform DealerRoot
    {
        get
        {
            // 吸収で「誰の攻撃か」として渡す先は、敵 1 体の本体に絞る（2026-10-16）。
            // dealerRoot は既定で transform.root ＝ 部屋やダンジョンの親になり得る。それを渡すと、
            // 1 体の攻撃を吸っただけで部屋じゅうの敵がグリッチし、「？」が出て攻撃が中断されていた。
            Transform from = _dealerConfigured && dealerRoot != null ? dealerRoot : transform;
            Transform single = EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(from);
            if (single != null && single != from)
                return single;
            if (_dealerConfigured && dealerRoot != null)
                return dealerRoot;
            // 敵の本体が見つからない（プレイヤー側の判定など）は従来どおり
            return dealerRoot != null ? dealerRoot : transform.root;
        }
    }

    bool _dealerConfigured;

    void Awake()
    {
        if (dealerRoot == null)
            dealerRoot = transform.root;

        if (hitCollider == null)
            hitCollider = GetComponent<Collider>();

        if (string.IsNullOrEmpty(targetTag))
            targetTag = role == Role.EnemyAttacksPlayer ? "Player" : "Enemy";


        if (ensureKinematicRigidbodyForTriggers && hitCollider != null && hitCollider.isTrigger)
        {
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb == null)
                rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
        }

        if (disableColliderWhenInactive && hitCollider != null)
            hitCollider.enabled = false;

        if (role == Role.EnemyAttacksPlayer)
            EnsureDefaultCompanionTargetTag();
    }

    void EnsureDefaultCompanionTargetTag()
    {
        if (HasAdditionalTargetTag(CompanionCombatBody.CompanionTag))
            return;

        int oldLen = additionalTargetTags?.Length ?? 0;
        string[] next = new string[oldLen + 1];
        for (int i = 0; i < oldLen; i++)
            next[i] = additionalTargetTags[i];
        next[oldLen] = CompanionCombatBody.CompanionTag;
        additionalTargetTags = next;
    }

    bool HasAdditionalTargetTag(string tag)
    {
        if (additionalTargetTags == null || string.IsNullOrEmpty(tag))
            return false;

        for (int i = 0; i < additionalTargetTags.Length; i++)
        {
            if (additionalTargetTags[i] == tag)
                return true;
        }

        return false;
    }

    /// <summary>アニメーションイベント用。窓開始時に呼ぶ。</summary>
    public void BeginMeleeHitWindow() => SetWindowActive(true);

    /// <summary>アニメーションイベント用。窓終了時に呼ぶ。</summary>
    public void EndMeleeHitWindow() => SetWindowActive(false);

    public float AttackPowerMultiplier => attackPowerMultiplier;

    /// <summary>敵→プレイヤーのダメージを固定値にする。0 以下で解除（Attack×倍率に戻る）。</summary>
    public void SetFixedEnemyDamage(float damage) => fixedEnemyDamageOverride = Mathf.Max(0f, damage);

    public void SetAttackPowerMultiplier(float multiplier) =>
        attackPowerMultiplier = Mathf.Max(0f, multiplier);

    public void ConfigureDealerRoot(Transform root)
    {
        dealerRoot = root;
        _dealerConfigured = root != null;
    }

    public void ConfigurePlayerBodyContactMaxSeparation(float maxSeparation) =>
        playerBodyContactMaxSeparation = Mathf.Max(0f, maxSeparation);

    public void SetWindowActive(bool active)
    {
        if (windowActive == active)
        {
            if (disableColliderWhenInactive && hitCollider != null)
                hitCollider.enabled = active;
            return;
        }

        windowActive = active;
        if (active)
            damagedInstanceIdsThisWindow.Clear();
            surfaceImpactIdsThisWindow.Clear();

        if (disableColliderWhenInactive && hitCollider != null)
            hitCollider.enabled = active;

        UpdateActiveThreatRegistry(active);
    }

    void OnDisable()
    {
        if (role == Role.EnemyAttacksPlayer)
            s_activeEnemyPlayerThreats.Remove(this);
    }

    void FixedUpdate()
    {
        if (SceneTravelCombatSuspend.IsActive)
            return;

        PollPlayerOverlapIfNeeded();
    }

    void Update()
    {
        if (SceneTravelCombatSuspend.IsActive)
            return;

        PollPlayerOverlapIfNeeded();
    }

    void PollPlayerOverlapIfNeeded()
    {
        if (!windowActive || !contactDamageEnabled || role != Role.EnemyAttacksPlayer || !pollPlayerCharacterControllerOverlap)
            return;

        PollPlayerCharacterControllerOverlap();
    }

    /// <summary>高速移動中の突進など、同一フレーム内で当たりを取りたいときに外部から呼ぶ。</summary>
    public void PollPlayerOverlapNow() => PollPlayerOverlapIfNeeded();

    void PollPlayerCharacterControllerOverlap()
    {
        Collider threatCollider = hitCollider != null ? hitCollider : GetComponent<Collider>();
        if (threatCollider == null || !threatCollider.enabled)
            return;

        CharacterController playerCc = ResolvePlayerCharacterController();
        if (playerCc == null || !playerCc.enabled)
            return;

        if (!PlayerTrapBodyContact.IsTouching(playerCc, threatCollider, playerBodyContactMaxSeparation))
            return;

        Health health = playerCc.GetComponentOrNull<Health>() ?? playerCc.GetComponentInParent<Health>();
        TryApplyEnemyHitOnPlayer(health, playerCc.transform);
    }

    CharacterController ResolvePlayerCharacterController()
    {
        if (Time.time < nextPlayerCharacterControllerResolveAt && cachedPlayerCharacterController != null)
            return cachedPlayerCharacterController;

        nextPlayerCharacterControllerResolveAt = Time.time + 0.5f;
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        cachedPlayerCharacterController = player != null
            ? player.GetComponent<CharacterController>()
            : null;
        return cachedPlayerCharacterController;
    }

    void UpdateActiveThreatRegistry(bool active)
    {
        if (role != Role.EnemyAttacksPlayer)
            return;

        if (active)
        {
            if (!s_activeEnemyPlayerThreats.Contains(this))
                s_activeEnemyPlayerThreats.Add(this);
        }
        else
        {
            s_activeEnemyPlayerThreats.Remove(this);
        }
    }

    float ResolveDamage()
    {
        if (role == Role.EnemyAttacksPlayer)
        {
            if (fixedEnemyDamageOverride > 0f)
                return fixedEnemyDamageOverride;
            if (preferUnitStatsForEnemyDamage)
            {
                IUnitCombatStats stats = dealerRoot != null
                    ? dealerRoot.GetComponentInChildren<IUnitCombatStats>(true)
                    : GetComponentInParent<IUnitCombatStats>(true);
                if (stats != null)
                    return Mathf.Max(0f, stats.Attack * attackPowerMultiplier);
            }
            return Mathf.Max(0f, fallbackEnemyDamage);
        }

        if (useUnitStatsAttack)
        {
            IUnitCombatStats stats = dealerRoot != null
                ? dealerRoot.GetComponentInChildren<IUnitCombatStats>(true)
                : GetComponentInParent<IUnitCombatStats>(true);
            if (stats != null)
                return Mathf.Max(0f, stats.Attack * attackPowerMultiplier);
        }

        return Mathf.Max(0f, fixedDamageWhenNoUnitStats);
    }

    bool IsUnderDealer(Transform t)
    {
        if (dealerRoot == null || t == null)
            return false;
        return t == dealerRoot || t.IsChildOf(dealerRoot);
    }

    bool PassesTagFilter(Collider other)
    {
        if (!requireTargetTag)
            return true;

        if (PassesSingleTag(other, targetTag))
            return true;

        if (additionalTargetTags != null)
        {
            for (int i = 0; i < additionalTargetTags.Length; i++)
            {
                if (PassesSingleTag(other, additionalTargetTags[i]))
                    return true;
            }
        }

        return false;
    }

    bool PassesSingleTag(Collider other, string tag)
    {
        if (string.IsNullOrEmpty(tag))
            return false;

        if (other.CompareTag(tag))
            return true;

        Rigidbody ar = other.attachedRigidbody;
        if (ar != null && ar.CompareTag(tag))
            return true;

        if (!matchTargetTagOnAncestors)
            return false;

        for (Transform t = other.transform.parent; t != null; t = t.parent)
        {
            if (t.CompareTag(tag))
                return true;
        }

        return false;
    }

    bool IsCompanionTarget(Collider other) =>
        PassesSingleTag(other, CompanionCombatBody.CompanionTag);

    bool IsValidEnemyMeleeDamageCollider(Collider other)
    {
        if (other == null)
            return false;

        if (IsCompanionTarget(other))
            return AllyHurtVolume.IsDamageTarget(other);

        return true;
    }

    bool IsPlayerBodyCollider(Collider other)
    {
        if (other == null || role != Role.EnemyAttacksPlayer || IsCompanionTarget(other))
            return false;

        if (PlayerAbsorbZone.IsDangerZoneCollider(other))
            return true;

        return PassesSingleTag(other, targetTag);
    }

    /// <summary>壁・地形など非ダメージ対象に当たったときの材質エフェクト。1 ヒット窓につき 1 コライダー 1 回。</summary>
    void TrySpawnSurfaceImpact(Collider other)
    {
        if (!spawnSurfaceImpactEffects || other == null)
            return;

        Transform attackerRoot = DealerRoot;
        if (!SurfaceImpactSystem.IsImpactableSurface(other, attackerRoot))
            return;

        if (!surfaceImpactIdsThisWindow.Add(other.GetInstanceID()))
            return;

        Vector3 sourceCenter = hitCollider != null
            ? hitCollider.bounds.center
            : transform.position;

        SurfaceImpactSystem.TryPlay(other, sourceCenter, surfaceImpactStrength, attackerRoot);
    }

    void TryApply(Collider other)
    {
        if (!windowActive || !contactDamageEnabled || other == null)
            return;

        if (PlayerAbsorbZone.IsDangerZoneCollider(other))
            return;

        if (role == Role.EnemyAttacksPlayer && IsPlayerBodyCollider(other))
            return;

        if (IsUnderDealer(other.transform))
            return;

        // 壁・地形など、ダメージ対象ではないものに当たったときは材質エフェクトだけ出す。
        TrySpawnSurfaceImpact(other);

        if (!PassesTagFilter(other))
            return;

        if (role == Role.EnemyAttacksPlayer && !IsValidEnemyMeleeDamageCollider(other))
            return;

        if (role == Role.PlayerAttacksEnemy)
        {
            if (EnemySolidBody.IsBlockingCollider(other))
                return;
            if (!EnemyHurtVolume.IsWeaponDamageTarget(other)
                && other.GetComponent<BodyPart>() == null
                && other.GetComponentInParent<BodyPart>() == null)
                return;
        }

        // 壁越し（プレイヤーが壁に張り付いている等）は当たらない
        if (role == Role.EnemyAttacksPlayer)
        {
            Transform attacker = dealerRoot != null ? dealerRoot : transform;
            Transform target = other.attachedRigidbody != null
                ? other.attachedRigidbody.transform
                : other.transform;
            Health losHealth = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();
            if (losHealth != null)
                target = losHealth.transform;
            if (!CombatLineOfSightUtility.HasClearCombatHitLine(attacker, target))
                return;
        }

        float amount = ResolveDamage();
        if (amount <= 0f)
            return;

        if (role == Role.PlayerAttacksEnemy)
            amount = RollPlayerAttackDamage(amount);
        if (amount <= 0f)
            return;

        Transform otherRoot = other.transform.root;
        if (IsUnderDealer(otherRoot))
            return;

        DamageHitContext hitContext = BuildHitContext(other);

        BodyPart bodyPart = other.GetComponentOrNull<BodyPart>() ?? other.GetComponentInParent<BodyPart>();
        if (bodyPart != null)
        {
            int bodyId = bodyPart.GetInstanceID();
            if (!damagedInstanceIdsThisWindow.Add(bodyId))
                return;
            Health partHealth = bodyPart.GetComponentInParent<Health>();
            if (role == Role.EnemyAttacksPlayer)
            {
                if (IsCompanionTarget(other))
                {
                    var allyCtx = BuildEnemyMeleeHitContext(other);
                    bodyPart.OnHit(amount, in allyCtx);
                    TryApplyKnockbackFromHit(other.transform);
                    return;
                }

                if (!ShouldAcceptEnemyHitOnPlayer(partHealth, amount, other.transform, out _))
                    return;
                // 貫通以外は既定値のまま（従来の bodyPart.OnHit(amount) と同じ文脈）。
                var penOnly = PenetrationOnlyContext();
                bodyPart.OnHit(amount, in penOnly);
                TryApplyKnockbackFromHit(other.transform);
                return;
            }

            bodyPart.OnHit(amount, in hitContext);
            return;
        }

        Health health = other.GetComponentOrNull<Health>() ?? other.GetComponentInParent<Health>();
        if (health == null || health.IsDead)
            return;

        if (role == Role.EnemyAttacksPlayer)
        {
            if (IsCompanionTarget(other))
            {
                int allyHealthId = health.GetInstanceID();
                if (!damagedInstanceIdsThisWindow.Add(allyHealthId))
                    return;

                var allyCtx = BuildEnemyMeleeHitContext(other);
                health.TakeDamage(amount, in allyCtx);
                TryApplyKnockbackFromHit(other.transform);
                return;
            }

            return;
        }

        int healthId = health.GetInstanceID();
        if (!damagedInstanceIdsThisWindow.Add(healthId))
            return;

        health.TakeDamage(amount, in hitContext);
    }

    void TryApplyEnemyHitOnPlayer(Health health, Transform hitTransform)
    {
        if (SceneTravelCombatSuspend.IsActive)
            return;

        if (health == null || health.IsDead || hitTransform == null)
            return;

        Transform attacker = dealerRoot != null ? dealerRoot : transform;
        if (!CombatLineOfSightUtility.HasClearCombatHitLine(attacker, health.transform))
            return;

        int healthId = health.GetInstanceID();
        if (damagedInstanceIdsThisWindow.Contains(healthId))
            return;

        float amount = ResolveDamage();
        if (amount <= 0f)
            return;

        // 無敵・吸収などで弾かれた接触は「与ダメ済み」に登録しない。
        // こうすると突進側が空振り扱いにでき、無敵が切れれば同じ窓で再ヒットできる。
        if (!ShouldAcceptEnemyHitOnPlayer(health, amount, hitTransform, out _))
            return;

        damagedInstanceIdsThisWindow.Add(healthId);
        // 貫通以外は既定値のまま（従来の health.TakeDamage(amount) と同じ文脈）。
        // ＋だれが当てたか（2026-11-14 自動点検）: 前は出どころが空で、ゴロツキの噛みつきで倒れても
        // ゲームオーバーの画面が「力尽きた」になり、敵の名前が出なかった（いちばん多い死因なのに）
        var penOnly = new DamageHitContext(null, false, 0, attacker, false, ResolvePenetration());

        // **実際に減った HP** を測る。要求値ではなく結果を配るのが大事で、
        // 防御や軽減で減った分まで吸わせると「硬い相手ほど得をする」逆転が起きる。
        float beforeHp = health.CurrentHealth;
        health.TakeDamage(amount, in penOnly);
        float dealt = Mathf.Max(0f, beforeHp - health.CurrentHealth);
        if (dealt > 0f)
            EnemyHitPlayer?.Invoke(attacker, health, dealt);

        TryApplyKnockbackFromHit(hitTransform);
    }

    /// <summary>
    /// 敵がプレイヤーに実際にダメージを通した瞬間。
    /// 引数は (攻撃した敵のルート, 殴られた側の Health, 実際に減った HP)。
    ///
    /// ドレイン（吸血）のように「与えたぶんだけ何かする」挙動をここに繋ぐ。
    /// 無敵・吸収で弾かれた接触では**発火しない**（上で弾かれて到達しない）ので、
    /// 「吸収したのに吸われた」が起きない。
    /// </summary>
    public static event System.Action<Transform, Health, float> EnemyHitPlayer;

    float RollPlayerAttackDamage(float baseDamage)
    {
        Transform dealer = dealerRoot != null ? dealerRoot : transform;
        PlayerCombatDamageVariance variance = PlayerCombatDamageVariance.FindFor(dealer);
        if (variance == null || !variance.UseVariance)
            return baseDamage;

        int stage = PlayerCombatDamageVariance.ResolveComboStageFromDealer(dealer);
        return variance.Roll(baseDamage, stage);
    }

    DamageHitContext BuildHitContext(Collider other)
    {
        if (role != Role.PlayerAttacksEnemy || other == null)
            return role == Role.EnemyAttacksPlayer ? BuildEnemyMeleeHitContext(other) : default;

        Transform from = dealerRoot != null ? dealerRoot : transform;
        int stage = PlayerCombatDamageVariance.ResolveComboStageFromDealer(from);
        return DamageHitContext.AtPoint(
            DamageHitContext.ResolveHitPoint(other, from),
            stage,
            from).WithPenetration(ResolvePenetration());
    }

    DamageHitContext BuildEnemyMeleeHitContext(Collider other)
    {
        Transform from = dealerRoot != null ? dealerRoot : transform;
        return DamageHitContext.AtPoint(
            other != null ? DamageHitContext.ResolveHitPoint(other, from) : from.position,
            -1,
            from).WithPenetration(ResolvePenetration());
    }

    /// <summary>
    /// この攻撃者の貫通力。装備武器の weaponPenetration が UnitStats / EnemyCombatVitality 経由で入る。
    /// ステータスを参照しない設定（固定ダメージ運用）のときは 0＝従来どおり。
    /// </summary>
    float ResolvePenetration()
    {
        bool usesStats = role == Role.EnemyAttacksPlayer
            ? preferUnitStatsForEnemyDamage
            : useUnitStatsAttack;
        if (!usesStats)
            return 0f;

        IUnitCombatStats stats = ResolveDealerStats();
        return stats != null ? Mathf.Max(0f, stats.Penetration) : 0f;
    }

    /// <summary>貫通力だけを載せた既定文脈。従来 context なしで呼んでいた箇所の互換用。</summary>
    DamageHitContext PenetrationOnlyContext() =>
        default(DamageHitContext).WithPenetration(ResolvePenetration());

    IUnitCombatStats ResolveDealerStats() =>
        dealerRoot != null
            ? dealerRoot.GetComponentInChildren<IUnitCombatStats>(true)
            : GetComponentInParent<IUnitCombatStats>(true);

    bool ShouldAcceptEnemyHitOnPlayer(Health health, float amount, Transform hitTransform, out PlayerDamageReceiveResult result)
    {
        Collider threatCollider = hitCollider != null ? hitCollider : GetComponent<Collider>();
        var ctx = new PlayerDamageHitContext
        {
            Channel = PlayerDamageChannel.MeleeHitbox,
            Target = health,
            DealerRoot = DealerRoot,
            Source = this,
            ThreatCollider = threatCollider,
            DamageAmount = amount,
            ApplyKnockback = applyKnockbackOnHit,
        };
        return PlayerDamageReceiveGate.ShouldAcceptDamage(in ctx, out result);
    }

    void TryApplyKnockbackFromHit(Transform hitColliderTransform)
    {
        if (!applyKnockbackOnHit || role != Role.EnemyAttacksPlayer)
            return;

        Transform playerMove = ResolvePlayerMotionTransform(hitColliderTransform);
        if (playerMove == null)
            return;

        if (!TryResolveKnockbackAwayFromThreat(playerMove, hitColliderTransform, out Vector3 dir))
            return;

        NpcCompanionKnockbackReceiver companionKnockback = playerMove.GetComponentOrNull<NpcCompanionKnockbackReceiver>()
            ?? playerMove.GetComponentInChildren<NpcCompanionKnockbackReceiver>(true);
        if (companionKnockback != null)
        {
            float hs = Mathf.Max(0f, playerKnockbackHorizontalLaunchSpeed);
            float vs = Mathf.Max(0f, playerKnockbackVerticalLaunchSpeed);
            if (companionKnockback.TryBeginKnockback(dir, hs, vs))
                return;
        }

        PlayerKnockbackController knockback = playerMove.GetComponentOrNull<PlayerKnockbackController>()
            ?? playerMove.GetComponentInParent<PlayerKnockbackController>(true);
        if (knockback != null)
        {
            float hs = Mathf.Max(0f, playerKnockbackHorizontalLaunchSpeed);
            float vs = Mathf.Max(0f, playerKnockbackVerticalLaunchSpeed);
            if (knockback.TryBeginKnockback(dir, hs, vs))
                return;
        }

        float push = Mathf.Max(0f, knockbackDistance);
        if (push <= 0f && Mathf.Abs(knockbackLift) <= 1e-5f)
            return;

        CharacterController cc = playerMove.GetComponent<CharacterController>();
        bool wasEnabled = false;
        if (cc != null)
        {
            wasEnabled = cc.enabled;
            if (wasEnabled)
                cc.enabled = false;
        }

        playerMove.position += dir * push + Vector3.up * Mathf.Max(0f, knockbackLift);

        if (cc != null)
            cc.enabled = wasEnabled;
    }

    bool TryResolveKnockbackAwayFromThreat(Transform playerMove, Transform hitColliderTransform, out Vector3 awayDir)
    {
        awayDir = Vector3.zero;
        if (playerMove == null)
            return false;

        Transform dealer = dealerRoot != null ? dealerRoot : transform;

        Vector3 dealerAway = playerMove.position - dealer.position;
        dealerAway.y = 0f;

        Vector3 resolved = dealerAway;
        Collider threatCollider = hitColliderTransform != null
            ? hitColliderTransform.GetComponentOrNull<Collider>() ?? hitColliderTransform.GetComponentInParent<Collider>()
            : hitCollider != null ? hitCollider : GetComponent<Collider>();

        if (threatCollider != null)
        {
            Vector3 threatAway = playerMove.position - threatCollider.ClosestPoint(playerMove.position);
            threatAway.y = 0f;
            if (threatAway.sqrMagnitude > 1e-4f
                && (dealerAway.sqrMagnitude <= 1e-4f
                    || Vector3.Dot(threatAway.normalized, dealerAway.normalized) > -0.15f))
            {
                resolved = threatAway;
            }
        }

        if (resolved.sqrMagnitude <= 1e-4f)
        {
            resolved = playerMove.position - transform.position;
            resolved.y = 0f;
        }

        if (resolved.sqrMagnitude <= 1e-6f)
            return false;

        awayDir = resolved.normalized;
        return true;
    }

    static Transform ResolvePlayerMotionTransform(Transform hitColliderTransform)
    {
        if (hitColliderTransform == null)
            return null;

        AllyHurtVolume allyHurt = hitColliderTransform.GetComponentOrNull<AllyHurtVolume>()
            ?? hitColliderTransform.GetComponentInParent<AllyHurtVolume>(true);
        if (allyHurt != null)
        {
            Transform body = CompanionMotorUtility.ResolveMovementBody(allyHurt.transform.root);
            if (body != null)
                return body;
        }

        CharacterController cc = hitColliderTransform.GetComponentOrNull<CharacterController>()
            ?? hitColliderTransform.GetComponentInParent<CharacterController>();
        if (cc != null)
            return cc.transform;
        GameObject go = GameObject.FindGameObjectWithTag("Player");
        return go != null ? go.transform : hitColliderTransform.root;
    }

    void OnTriggerEnter(Collider other) => TryApply(other);

    void OnTriggerStay(Collider other) => TryApply(other);

    void OnCollisionEnter(Collision collision)
    {
        if (collision != null && collision.collider != null)
            TryApply(collision.collider);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (hitCollider == null)
            hitCollider = GetComponent<Collider>();
        if (hitCollider != null && !hitCollider.isTrigger)
            Debug.LogWarning($"[{nameof(MeleeDamageHitbox)}] {name}: 近接判定は通常 Is Trigger のコライダーに付けます。", this);
    }
#endif
}
