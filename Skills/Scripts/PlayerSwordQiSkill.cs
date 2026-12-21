using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

/// <summary>
/// スロット1スキル：水平方向に剣気を放つ（<see cref="PlayerSkillSlotId.Slot1"/>）。
/// 将来 Tab パネルで枠とスキルの対応を入れ替え可能にする想定。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-36)]
public class PlayerSwordQiSkill : MonoBehaviour
{
    const string DefaultInputActionPath = "Player/Skill1";
#if UNITY_EDITOR
    const string DefaultWavePrefabPath = "Assets/_Project/RogueAI/Skills/Prefabs/PlayerSwordQiWave.prefab";
#endif

    [Header("スキル枠")]
    [SerializeField] PlayerSkillSlotId slot = PlayerSkillSlotId.Slot1;
    [SerializeField] InputActionReference skillAction;
    [SerializeField] bool allowKeyboardFallback = true;

    [Header("参照")]
    [SerializeField] UnitStats unitStats;
    [SerializeField] Health playerHealth;
    [SerializeField] Camera aimCamera;
    [SerializeField] Transform launchAnchor;
    [FormerlySerializedAs("projectileWavePrefab")]
    [SerializeField] PlayerSwordQiProjectile projectilePrefab;

    [Header("剣気")]
    [SerializeField, Min(1f)] float crosshairAimMaxDistance = 120f;
    [SerializeField] LayerMask crosshairAimMask = ~0;
    [SerializeField] Vector3 spawnLocalOffset = new Vector3(0f, 1.15f, 0.65f);
    [SerializeField, Min(0.1f)] float projectileSpeed = 22f;
    [SerializeField, Min(0.2f)] float projectileLifetimeSeconds = 2.4f;
    [Tooltip("skillDefinition 未設定時のクールダウン（秒）")]
    [SerializeField, Min(0f)] float cooldownSeconds = 0.32f;
    [Tooltip("skillDefinition 未設定時の魔力消費")]
    [SerializeField, Min(0.05f)] float minDamage = 1f;
    [Tooltip("skillDefinition 未設定時のみ使う固定ダメージ。スキルの威力は Attack に依存しない。")]
    [SerializeField, Min(0f)] float noDefinitionFallbackDamage = 22f;
    [SerializeField] bool rotateBodyTowardFireDirection = true;

    [Header("上下の照準")]
    [Tooltip("ON: カーソルが指す方向へ<b>上下も含めて</b>撃つ。空へ撃てるし、"
        + "高い足場の敵へ撃ち上げ・撃ち下ろしもできる。\n\n"
        + "OFF にすると水平固定（従来の挙動）。体ごと向き直る近接寄りの技を"
        + "この経路に載せたときだけ、こちらに戻す。")]
    [SerializeField] bool allowVerticalAim = true;

    [Tooltip("上下に向けられる限界（度）。89 で真上・真下まで。"
        + " 大きくしすぎると自分の足元へ撃ててしまう。")]
    [SerializeField, Range(0f, 89f)] float maxPitchDegrees = 80f;

    [Tooltip("カーソルのレイが物に当たっても、狙点は<b>カメラからこれだけ先</b>に置く（m）。\n\n"
        + "レイはカメラ（目の高さ）から出るが、弾は手元から出る。"
        + "目の前の敵にレイが当たると狙点が発射基点のすぐ前に来て、"
        + "わずかな高さの差が短い水平距離で割られて大きな仰角に化ける ――"
        + "近くの敵を狙ったのに弾が真上へ飛ぶ、という壊れ方をする。\n\n"
        + "同じレイの十分先へ狙点を置けば、向きはカーソルが指す方向そのものに収束する。"
        + "水平固定のときは起きない問題なので、縦を通すならここは必ず要る。")]
    [SerializeField, Min(0f)] float minAimRayDistanceMeters = 8f;

    [Header("発動 VFX（Free Slash）")]
    [Tooltip("Player 子に Slash VFX を置いた PlayerSlashCastVfx。あればこちらを優先")]
    [SerializeField] PlayerSlashCastVfx castSlashVfx;
    [Tooltip("castSlashVfx 未設定時に Instantiate する Slash VFX プレハブ")]
    [SerializeField] Object castVfxPrefab;
    [SerializeField, Min(0.2f)] float castVfxLifetimeSeconds = 0.85f;
    [SerializeField] Vector3 castVfxLocalOffset = new Vector3(0f, 1.1f, 0.55f);
    [SerializeField] Vector3 castVfxLocalScale = new Vector3(1f, 1f, 1f);

    [Header("スキル定義（習得・枠割当）")]
    [SerializeField] PlayerSkillDefinition skillDefinition;
    [Tooltip("ON: 習得済みかつホットキー枠に割当済みのときだけ発動")]
    [SerializeField] bool requireLearnedAndEquipped = true;

    [Header("Animator（skillDefinition 未設定時のフォールバック）")]
    [SerializeField] Animator animator;
    [SerializeField] SkillPlayablePlayer skillPlayablePlayer;
    [SerializeField] string castTriggerName = "Skill";

    /// <summary>
    /// 発動してから弾が出るまでの1発ぶん。
    ///
    /// <b>なぜ「詠唱中の1件」ではなく一覧なのか。</b>
    /// 前の弾が出るまで次を撃てないと、技を並べて撃つテンポが
    /// 一番遅い技の詠唱で決まってしまう。詠唱は同時に何本でも走らせ、
    /// 連打の上限はスキルごとの再入力間隔だけで決める。
    ///
    /// SE・溜め表示・発射スキルを1件ずつ抱えているのは、
    /// 途中で装備枠の選択が変わっても、その発射は最後まで発動時のスキルとして扱うため。
    /// </summary>
    sealed class PendingCast
    {
        public PlayerSkillDefinition definition;
        public float startedAtUnscaled;
        public float fireAtUnscaled;
        public float sfxAtUnscaled;
        public bool sfxPlayed;
        public Vector3 sfxPosition;
        public PlayerSkillChargeCastView chargeView;
        /// <summary>長押し連射の 2 発目以降。構えを待たずにすぐ放つ。</summary>
        public bool rapid;
        /// <summary>離して発動する技（fireOnRelease）で、まだボタンが押されている。離すまで撃たない。</summary>
        public bool holdUntilRelease;
        /// <summary>長押しでストックを注ぎ込む技（holdToChargeStacks）。押している間、段階が上がる。</summary>
        public bool chargeStacks;
        /// <summary>注ぎ込んだ段階（1 = 押した瞬間の 1 つだけ）。</summary>
        public int chargeLevel = 1;
        /// <summary>次に段階が上がる実時刻。</summary>
        public float nextChargeAtUnscaled;
        /// <summary>魔力制（2026-10-16）: 押している間に注いだ魔力（発射の 1 回ぶんは含まない）。</summary>
        public float pouredMana;
        /// <summary>次の段階までの端数（0〜1）。離したとき、威力を少しだけ上げる。</summary>
        public float chargeFraction;
        /// <summary>溜めている間、魔法陣の前に浮かべる魔法の実物（段階ごとにファンッと大きくなる）。</summary>
        public PlayerSkillChargeVisual chargeVisual;
        public IPlayerSkillChargeVisualSource chargeVisualSource;
        /// <summary>浮かべた実物の中心（離したら、ここから撃つ）。</summary>
        public Vector3 chargeAnchorPos;
        public bool hasChargeAnchor;
        /// <summary>溜めている間、手元の魔法から鳴り続ける音。</summary>
        public AudioSource holdLoop;

        public float Progress01
        {
            get
            {
                float span = fireAtUnscaled - startedAtUnscaled;
                if (span <= 1e-4f)
                    return 1f;

                return Mathf.Clamp01((Time.unscaledTime - startedAtUnscaled) / span);
            }
        }
    }

    InputAction resolvedSkillAction;
    PlayerSkillRegistry skillRegistry;
    float cooldownUntil;
    readonly List<PendingCast> pendingCasts = new();
    /// <summary>発動時点で固定したスキル。ストック消費で枠から消えても発射まで保持する。</summary>
    PlayerSkillDefinition pendingShotDefinition;
    /// <summary>次の発動が許される実時刻。スキルごとの再入力間隔で決まる。</summary>
    float nextCastAllowedAtUnscaled;
    bool skillSpawnEventsBound;
    Coroutine legacyCastLocomotionLockRoutine;

    [Header("発動中は動けない（2026-11-04）")]
    [Tooltip("撃った後も、これだけの秒数は足を止めたまま（撃ち終わりの硬直）。")]
    [SerializeField, Min(0f)] float castRecoverRootSeconds = 0.25f;
    float skillRootUntilUnscaled;
    System.Func<bool> skillCastRootProvider;

    /// <summary>
    /// この技が発動中か（詠唱・溜め・構え・置き場所選び・連射・照射・撃った後の硬直）。
    /// 本人 11/04「スキルは全部発動中は動けなくしよう」。PlayerGameplayGates.SkillCastRooted へ登録する。
    /// </summary>
    bool IsSkillCastRootedNow()
    {
        if (!isActiveAndEnabled)
            return false;
        if (pendingCasts.Count > 0 || rapidDefinition != null || legacyCastLocomotionLockRoutine != null)
            return true;
        if (PlayerSustainedLaserBeam.AnyActive)
            return true;
        return Time.unscaledTime < skillRootUntilUnscaled;
    }
    UnitCombatActionGate combatGate;
    GameObject activeCastAuraVfx;

    void Awake()
    {
        if (unitStats == null)
            unitStats = GetComponent<UnitStats>();
        if (playerHealth == null)
            playerHealth = GetComponent<Health>();
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        EnsureSkillPlayablePlayer();
        if (launchAnchor == null)
            launchAnchor = transform;
        if (skillRegistry == null)
            skillRegistry = GetComponent<PlayerSkillRegistry>();

        combatGate = UnitCombatActionGate.EnsureOn(transform.root);

        if (castSlashVfx == null)
            castSlashVfx = GetComponentInChildren<PlayerSlashCastVfx>(true);

        ResolveSkillAction();
        EnsureProjectilePrefab();
        EnsureCastVfxPrefab();
        if (projectilePrefab != null)
            SwordQiWaveFactory.RegisterDefaultPrefab(projectilePrefab);
    }

    void EnsureProjectilePrefab()
    {
        if (projectilePrefab != null)
            return;

#if UNITY_EDITOR
        GameObject prefabRoot = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(DefaultWavePrefabPath);
        if (prefabRoot != null)
            projectilePrefab = prefabRoot.GetComponent<PlayerSwordQiProjectile>();
#endif
    }

    /// <summary>シーン上でコンポーネントが外れていたときなど、実行時に参照を補う。</summary>
    public void EnsureRuntimeDefaults()
    {
        if (unitStats == null)
            unitStats = GetComponent<UnitStats>();
        if (playerHealth == null)
            playerHealth = GetComponent<Health>();
        if (launchAnchor == null)
            launchAnchor = transform;
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        EnsureSkillPlayablePlayer();
        if (skillRegistry == null)
            skillRegistry = GetComponent<PlayerSkillRegistry>();

        EnsureProjectilePrefab();
        EnsureCastVfxPrefab();
        ResolveSkillAction();
        if (projectilePrefab != null)
            SwordQiWaveFactory.RegisterDefaultPrefab(projectilePrefab);
    }

    void EnsureCastVfxPrefab()
    {
        if (castVfxPrefab != null)
            return;

#if UNITY_EDITOR
        castVfxPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(FreeSlashVfxUtility.SlashVfxPrefabPath);
#endif
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AttachToTaggedPlayerIfMissing()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player == null)
            return;

        PlayerSwordQiSkill skill = player.GetComponent<PlayerSwordQiSkill>();
        if (skill == null)
            skill = player.AddComponent<PlayerSwordQiSkill>();

        skill.EnsureRuntimeDefaults();
        if (!skill.enabled)
            skill.enabled = true;

        EnsureSpinChargeDriver(player);
    }

    static void EnsureSpinChargeDriver(GameObject player)
    {
        if (player.GetComponent<PlayerSpinChargeSkill>() == null)
            player.AddComponent<PlayerSpinChargeSkill>();
    }

    /// <summary>突進の部品（無ければ付ける）。PlayerHeldSpell が突風突進を撃ち返すときに使う。</summary>
    public PlayerSpinChargeSkill GetOrCreateSpinChargeDriver() => EnsureSpinChargeDriver();

    PlayerSpinChargeSkill EnsureSpinChargeDriver()
    {
        EnsureSpinChargeDriver(gameObject);
        return GetComponent<PlayerSpinChargeSkill>();
    }

    void OnEnable()
    {
        skillCastRootProvider ??= IsSkillCastRootedNow;
        PlayerGameplayGates.RegisterSkillCastRoot(skillCastRootProvider);
        resolvedSkillAction?.Enable();
        BindSkillSpawnEvents();
        if (skillPlayablePlayer != null)
            skillPlayablePlayer.SkillGraphEnded += OnSkillGraphEnded;
        if (playerHealth != null)
            playerHealth.DamageApplied += HandleDamagedDuringCast;
    }

    void OnDisable()
    {
        PlayerGameplayGates.UnregisterSkillCastRoot(skillCastRootProvider);
        resolvedSkillAction?.Disable();
        rapidDefinition = null;
        ClearAllPendingCasts();
        pendingShotDefinition = null;
        StopLegacyCastLocomotionLock();
        ClearCastAuraVfx();
        UnbindSkillSpawnEvents();
        if (skillPlayablePlayer != null)
            skillPlayablePlayer.SkillGraphEnded -= OnSkillGraphEnded;
        if (playerHealth != null)
            playerHealth.DamageApplied -= HandleDamagedDuringCast;
        combatGate?.EndSkill();
    }

    /// <summary>
    /// 詠唱アニメ中（効果発動前）に被弾したら、cancelOnDamageDuringCast なスキルは効果を中断する。
    /// クールダウン・魔力は発動入力時点で消費済みなので、演出（詠唱オーラ）だけ止めて効果は出さない。
    /// </summary>
    void HandleDamagedDuringCast(float amount, DamageHitContext context)
    {
        if (pendingCasts.Count == 0)
            return;

        bool cancelledAny = false;
        for (int i = pendingCasts.Count - 1; i >= 0; i--)
        {
            PlayerSkillDefinition def = pendingCasts[i].definition;
            if (def == null || !def.cancelOnDamageDuringCast)
                continue;

            if (pendingCasts[i].chargeStacks)
                Debug.Log($"[ChargeStack] 被弾で溜めを中断（撃たずに終了） skill={def.displayName} 段階={pendingCasts[i].chargeLevel}");
            DisposePendingCast(pendingCasts[i]);
            pendingCasts.RemoveAt(i);
            cancelledAny = true;
        }

        if (!cancelledAny)
            return;

        pendingShotDefinition = null;
        ClearCastAuraVfx();
    }

    /// <summary>詠唱を全部畳む。無効化・死亡・シーン遷移で溜め球や予兆を残さないための1箇所。</summary>
    void ClearAllPendingCasts()
    {
        for (int i = 0; i < pendingCasts.Count; i++)
        {
            if (pendingCasts[i].chargeStacks)
                Debug.Log($"[ChargeStack] 詠唱を全部畳んだ（撃たずに終了） skill={pendingCasts[i].definition?.displayName} 段階={pendingCasts[i].chargeLevel}");
            DisposePendingCast(pendingCasts[i]);
        }

        pendingCasts.Clear();
    }

    static void DisposePendingCast(PendingCast cast)
    {
        cast?.chargeView?.Dispose();
        if (cast != null && cast.holdLoop != null)
        {
            AudioFadeOutAndDestroy.Begin(cast.holdLoop, 0.12f);
            cast.holdLoop = null;
        }
        if (cast != null && cast.chargeVisual != null)
        {
            cast.chargeVisual.Dispose();
            cast.chargeVisual = null;
        }
        HideHoldPreview(cast != null ? cast.definition : null);
        if (cast != null)
            cast.chargeView = null;
    }

    void OnSkillGraphEnded()
    {
        combatGate?.EndSkill();
    }

    [Header("キャンセル（近接 ⇄ スキル）")]
    [Tooltip("ON: スキルの後隙（弾が出たあと）に近接入力で割り込める。近接の後隙→スキルも同時に有効（SimpleSwordAttack 側の allowSkillCancel も必要）。")]
    [SerializeField] bool allowMeleeCancelAfterShot = true;
    [Tooltip("スキル入力を覚えておく秒数（実時間）。近接の当たり判定が閉じる直前に押しても、閉じた瞬間に出る。")]
    [SerializeField, Min(0f)] float skillInputBufferSeconds = 0.25f;

    float bufferedSkillUntilUnscaled;
    SimpleSwordAttack swordForCancel;

    /// <summary>近接が後隙に入っていて、スキル入力（バッファ含む）があり、出せるスキルがあるときだけ近接を切る。</summary>
    void TryCancelMeleeForSkill(bool skillBuffered)
    {
        if (!skillBuffered || combatGate == null || !combatGate.IsMeleeActive)
            return;
        if (swordForCancel == null)
            swordForCancel = GetComponent<SimpleSwordAttack>();
        if (swordForCancel == null || !swordForCancel.CanCancelIntoSkill)
            return;
        if (PlayerGameplayGates.KnockbackLockActive || PlayerGameplayGates.DodgeLockActive || PlayerDodgeController.IsDodging)
            return;

        PlayerSkillDefinition active = ResolveActiveSkillDefinition();
        if (active == null || IsSkillOnCooldown(active) || Time.unscaledTime < nextCastAllowedAtUnscaled)
            return;

        swordForCancel.CancelAttackForSkill();
    }

    /// <summary>
    /// スキルの弾が出終わったあとの後隙を、近接で切る。切れたら true。
    /// 構え中・溜め中・長押し連射中は切らない（撃つ前に消えてしまうため）。
    /// </summary>
    public bool TryCancelRecoveryForMelee()
    {
        if (!allowMeleeCancelAfterShot || combatGate == null || !combatGate.IsSkillCasting)
            return false;
        if (pendingCasts.Count > 0 || rapidDefinition != null || IsSkillButtonHeld())
            return false;
        if (PlayerGameplayGates.KnockbackLockActive)
            return false;

        ClearCastAuraVfx();
        if (skillPlayablePlayer != null && skillPlayablePlayer.IsPlaying)
            skillPlayablePlayer.CancelImmediate();
        combatGate.EndSkill();
        return true;
    }

    [Header("長押しで連続発動")]
    [Tooltip("ON: V を押しっぱなしにしていると、1つ発動し終わった瞬間に"
        + "ホットバーの次のスキルがそのまま発動する。\n\n"
        + "単押しは今までどおり1つだけ。指を離した時点で連鎖は終わる。")]
    [SerializeField] bool allowHoldChain = true;

    [Tooltip("連鎖の最短間隔（実時間）。発動が一瞬で終わるスキルが並んだとき、"
        + "1フレームずつ全部消費してしまわないための下限。")]
    [SerializeField, Min(0.02f)] float chainIntervalSeconds = 0.12f;

    /// <summary>V を押し始めてから離すまで立ち続ける。連鎖を続けてよいかの旗。</summary>
    bool chainArmed;

    /// <summary>最後に発動した枠。ストック切れで選択が勝手に移ったかを見分けるのに使う。</summary>
    int lastCastWheelIndex = -1;

    float nextChainAtUnscaled;

    [Header("長押し連射・空撃ち（2026-10-03）")]
    [Tooltip("スキル枠が空のとき／連射でストックが尽きたときに鳴らす「スカッ」。")]
    [SerializeField] AudioClip emptyFizzleClip;
    [SerializeField, Range(0f, 1f)] float emptyFizzleVolume = 0.75f;
    [Tooltip("空撃ちの煙の粒に使う材質（白い柔らかい粒。色はコードで灰色にする）。")]
    [SerializeField] Material emptyFizzleMaterial;
    [Tooltip("空撃ちを続けて鳴らさない間隔（秒・実時間）。")]
    [SerializeField, Min(0f)] float emptyFizzleCooldownSeconds = 0.3f;

    [Header("空振りの構え")]
    [Tooltip("スキルが無いのに押したとき、上半身だけで一瞬構える絵（構えのクリップ）。空なら構えない。\n\n"
        + "音と煙だけだと、押した入力が届いたのか分からない。手を出して何も出ないところまで見せると『空だった』と読める。")]
    [SerializeField] AnimationClip emptyFizzleAnimation;

    [Tooltip("構えている秒数（実時間）。過ぎたら腕を戻す。")]
    [SerializeField, Min(0.1f)] float emptyFizzleAnimationSeconds = 0.4f;

    [Tooltip("上半身だけで構えるときに背骨を戻す向き（体が開く・前へ倒れるのを防ぐ）。メニュー『RogueAI/Skills/上半身のひねり補正を測り直す』で測る。")]
    [SerializeField] UpperBodyPoseCurve emptyFizzlePose = new UpperBodyPoseCurve();

    float emptyFizzleAnimEndsAtUnscaled = -1f;

    /// <summary>いま長押しで連射している技（holdToRapidFire）。null なら連射していない。</summary>
    PlayerSkillDefinition rapidDefinition;
    float nextRapidShotAtUnscaled;
    /// <summary>連射を押し始めた時刻。加速する連射の「経過」の起点。</summary>
    float rapidStartedAtUnscaled;
    float nextRapidSfxAtUnscaled;
    float nextRapidRingAtUnscaled;
    float nextFizzleAllowedAtUnscaled;

    void Update()
    {
        TickEmptyFizzleStance();
        TickPendingCasts();

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DiagnoseCastInputIfPressed();
#endif

        // 長押し連射の最中は、連射側が入力も構えも持つ。通常の発動経路には入らない。
        if (TickRapidFire())
            return;

        TickHoldChain();

        PlayerSkillDefinition activeForRoute = ResolveActiveSkillDefinition();
        if (IsSpinChargeSkill(activeForRoute))
        {
            EnsureSpinChargeDriver()?.ProcessSlotInput();
            return;
        }

        ReconcileCombatGateBeforeCast();

        if (TryFizzleOnEmptyPress())
            return;

        // 近接の後隙にスキルを押したら、振り終わりを待たず割り込む。
        // 押した瞬間に切れない（まだ当たる前など）場合でも、入力を少し覚えておいて切れる時点で出す。
        if (WasSkillPressedThisFrame())
            bufferedSkillUntilUnscaled = Time.unscaledTime + skillInputBufferSeconds;
        bool skillBuffered = Time.unscaledTime <= bufferedSkillUntilUnscaled;

        // 長押しで連射する技（holdToRapidFire）は、押している間は「押された」扱いにする。
        // 連打の 1 発が再入力間隔に掛かって出なかったとき、押したままなら間隔が明けた瞬間に出る（2026-10-08）。
        // 直前に撃った技と同じときだけ。撃ち尽くして選択が次の技へ移った後まで撃ち続けないように。
        if (!skillBuffered && IsSkillButtonHeld())
        {
            PlayerSkillDefinition heldDefinition = ResolveActiveSkillDefinition();
            if (heldDefinition != null && heldDefinition.holdToRapidFire && heldDefinition == pendingShotDefinition)
                skillBuffered = true;
        }
        TryCancelMeleeForSkill(skillBuffered);

        if (!CanCastSkill())
            return;

        PlayerSkillDefinition active = ResolveActiveSkillDefinition();
        if (IsSkillOnCooldown(active))
            return;

        // 前の弾が出るのは待たない。待つのは<b>スキルごとの再入力間隔</b>だけ。
        if (Time.unscaledTime < nextCastAllowedAtUnscaled)
            return;
        if (!skillBuffered && !WasSkillPressedThisFrame() && !PlayerSkillInputUtility.IsChainTriggerArmed)
            return;
        bufferedSkillUntilUnscaled = 0f;

        // 魔力制: 1 回ぶんの魔力が無ければ撃たない（スカッ）。以前は CanCastSkill が「MP 判定は廃止」のままで、
        // 発射時の支払い（PlayerMana.TrySpend）が失敗しても弾は出ていた ＝ 魔力 0 でも無限に撃てた
        // （2026-10-16 自分「なぜかファイアボールが無限に打てる」）。
        if (!CanAffordCast(active))
        {
            PlayEmptyFizzle(false);
            return;
        }

        chainArmed = true;
        lastCastWheelIndex = skillRegistry != null ? skillRegistry.SelectedWheelIndex : -1;


        // 溜め付きの技は combatGate を取らない。取ると「詠唱中」が立ち、
        // 次の技も剣も出せなくなる ―― 溜めながら動いて撃つという設計そのものを塞ぐ。
        // 離して発動する技も同じ ―― 構えている間に歩いて置き場所を選ぶので、詠唱で縛らない。
        bool charged = UsesChargedCast(active)
            || (active != null && (active.fireOnRelease || active.holdToChargeStacks));
        if (!charged && combatGate != null && !combatGate.TryBeginSkill())
            return;

        // ここで発動スキルを確定させる。以降 SFX・詠唱アニメ・オーラ・遅延発射は全てこれを使う。
        // ストックはこの直後の消費で 0 になり得て、その瞬間レジストリの枠から消えるため、
        // 後で引き直すと null になり既定の剣気に化ける。
        pendingShotDefinition = active;

        StartCooldownForSkill(active);
        if (UsesCastOnRelease(active))
            BeginReleaseStance(active);
        else
            PlayCastAnimator();
        PlayerStolenSkillCompanionVisual.TrySpawnForSkill(transform, active);
        QueueShotByAnimationTiming();

        nextCastAllowedAtUnscaled = Time.unscaledTime + ResolveRecastIntervalSeconds(active);

        BeginRapidFireIfNeeded(active);
    }

    // ------------------------------------------------------------------
    // 長押し連射（PlayerSkillDefinition.holdToRapidFire）
    //
    // 押している間: ストック 1 つにつき 1 発、rapidFireIntervalSeconds おきに撃つ。
    // 撃っていない間は holdStanceClip（hero_spellCastB）で腕を前に構え続け、
    // 撃つ瞬間はその技の castAnimation を流す。ストックが尽きたら「スカッ」で止まる。
    // 1 発目は通常の発動経路で出る（ここはその後を持つ）。
    // ------------------------------------------------------------------

    void BeginRapidFireIfNeeded(PlayerSkillDefinition active)
    {
        if (active == null || !active.holdToRapidFire)
            return;

        rapidDefinition = active;
        rapidStartedAtUnscaled = Time.unscaledTime;
        nextRapidShotAtUnscaled = Time.unscaledTime + active.ResolveRapidFireInterval(0f);
        // 押しっぱなしで次のスキルへ進む連鎖とは両立しない。連射が終わったら止まる。
        chainArmed = false;
    }

    /// <summary>連射中なら 1 フレーム進めて true（通常の発動経路を飛ばす）。</summary>
    bool TickRapidFire()
    {
        if (rapidDefinition == null)
            return false;

        if (!IsSkillButtonHeld()
            || !isActiveAndEnabled
            || (playerHealth != null && playerHealth.IsDead)
            || PlayerGameplayGates.KnockbackLockActive
            || PlayerGameplayGates.DodgeLockActive
            || PlayerDodgeController.IsDodging)
        {
            EndRapidFire();
            return false;
        }

        float now = Time.unscaledTime;

        // 長押しで連射している間は、体を前（照準の向き）へ向け続ける。
        PlayerGameplayGates.RequestCastFacing(0.15f);

        // 長押しで連射している間は、発と発のあいだも魔法陣を出しておく（離したら最後の 1 発の余韻で消える）。
        if (rapidDefinition.magicCircle != null)
            MagicCircleController.TryGet(transform)?.Sustain(0.03f);

        // 撃ち終わって手が空いたら構える（腕を前に出したまま）。
        // 詠唱のクリップが戻り始めたら、もう構えへ移ってよい（腕を一度下ろさないため）。
        bool casting = pendingCasts.Count > 0
            || (skillPlayablePlayer != null && skillPlayablePlayer.IsPlaying
                && !skillPlayablePlayer.IsPlayingStance && !skillPlayablePlayer.IsBlendingOut);
        if (!casting)
            EnsureRapidStance();

        if (now < nextRapidShotAtUnscaled || pendingCasts.Count > 0)
            return true;

        // ストックが尽きると枠から消えて選択が移る ―― 選ばれている技が変わった＝撃ち尽くした。
        PlayerSkillDefinition selected = ResolveSelectedSkillDefinition();
        if (selected != rapidDefinition)
        {
            PlayEmptyFizzle(true);
            EndRapidFire();
            return true;
        }

        // 加速する連射（ガトリング）は、間隔そのものを自分で決めている。再入力用のクールダウンで待たせない。
        if (!selected.RapidFireAccelerates && IsSkillOnCooldown(selected))
            return true;

        // 魔力が 1 回ぶんを切ったら連射をやめる（枠は空かないので、上の「選択が変わった」では止まらない）
        if (!CanAffordCast(selected))
        {
            PlayEmptyFizzle(true);
            EndRapidFire();
            return true;
        }

        FireRapidShot(selected, now);
        return true;
    }

    void EnsureRapidStance()
    {
        if (rapidDefinition == null || rapidDefinition.holdStanceClip == null)
            return;

        EnsureSkillPlayablePlayer();
        if (skillPlayablePlayer == null || skillPlayablePlayer.IsPlayingStance)
            return;

        // 上半身だけの技は、構えの間も歩ける。
        skillPlayablePlayer.UpperBodyOnly = rapidDefinition.castUpperBodyOnly;
        skillPlayablePlayer.UpperBodyPose = rapidDefinition.castUpperBodyOnly ? rapidDefinition.stanceUpperBodyPose : null;
        skillPlayablePlayer.ArmOutwardDegrees = rapidDefinition.castUpperBodyOnly ? rapidDefinition.castArmOutwardDegrees : 0f;
        skillPlayablePlayer.PlayStance(rapidDefinition.holdStanceClip, rapidDefinition.holdStanceBlendSeconds);
    }

    void FireRapidShot(PlayerSkillDefinition definition, float now)
    {
        // 加速する連射（ガトリング）では、押し始めからの経過で次の間隔が決まる。加速しない技は一定。
        float interval = definition.ResolveRapidFireInterval(now - rapidStartedAtUnscaled);

        // アニメの発射タイミングより速い段階: アニメは流さず、構え（holdStanceClip）のまま直接撃つ。
        // 毎発アニメを頭から流し直すと、速いほど腕がばたつき、アニメの発射待ちが連射の上限になってしまう。
        if (definition.RapidFireAccelerates && interval <= ResolveCastSpawnDelaySeconds() + 0.01f)
        {
            FireRapidShotImmediately(definition, now, interval);
            return;
        }

        // 前の 1 発の詠唱がまだ終わっていなければ、その「詠唱中」の札をそのまま引き継ぐ。
        if (combatGate != null && !combatGate.IsSkillCasting && !combatGate.TryBeginSkill())
            return;

        pendingShotDefinition = definition;

        if (definition.RapidFireAccelerates)
            StartRapidCooldown(definition, interval);
        else
            StartCooldownForSkill(definition);
        PlayCastAnimator();
        PlayerStolenSkillCompanionVisual.TrySpawnForSkill(transform, definition);
        QueueShotByAnimationTiming();
        if (pendingCasts.Count > 0)
            pendingCasts[pendingCasts.Count - 1].rapid = true;

        nextRapidShotAtUnscaled = now + interval;
        nextCastAllowedAtUnscaled = now + ResolveRecastIntervalSeconds(definition);
    }

    void EndRapidFire()
    {
        rapidDefinition = null;
        chainArmed = false;

        // 構えだけが残っていれば下ろす。撃っている途中の詠唱アニメはそのまま最後まで流す。
        if (skillPlayablePlayer != null && skillPlayablePlayer.IsPlayingStance)
            skillPlayablePlayer.Stop();
    }

    // ------------------------------------------------------------------
    // 空撃ち（スカッ）
    // ------------------------------------------------------------------

    /// <summary>スキル枠が空のままボタンを押した。</summary>
    bool TryFizzleOnEmptyPress()
    {
        if (!WasSkillPressedThisFrame())
            return false;
        if (ResolveActiveSkillDefinition() != null)
            return false;
        if (!isActiveAndEnabled
            || (playerHealth != null && playerHealth.IsDead)
            || PlayerGameplayGates.KnockbackLockActive
            || PlayerGameplayGates.DodgeLockActive
            || PlayerDodgeController.IsDodging)
            return false;

        PlayEmptyFizzle(false);
        return true;
    }

    /// <summary>
    /// 「スカッ」: 乾いた空気の音と、手元から灰色の煙が少し漏れて落ちる。
    /// 構えていたときは、構えた手の先から出す。
    /// </summary>
    void PlayEmptyFizzle(bool fromStance)
    {
        float now = Time.unscaledTime;
        if (now < nextFizzleAllowedAtUnscaled)
            return;
        nextFizzleAllowedAtUnscaled = now + emptyFizzleCooldownSeconds;

        Vector3 pos = transform.TransformPoint(fromStance ? spawnLocalOffset + new Vector3(0f, 0.05f, 0.15f) : spawnLocalOffset);

        if (emptyFizzleClip != null)
            CombatOneShotAudio.PlayAtPoint(emptyFizzleClip, pos, emptyFizzleVolume, 0.94f, 1.06f);

        SpawnEmptyFizzleVfx(pos);

        // 構えていないときに押したら、上半身だけで一瞬構えて、何も出ないところを見せる。
        if (!fromStance)
            PlayEmptyFizzleStance();
    }

    /// <summary>空振りの構え。上半身だけで流すので足は止めない。本物の詠唱・連射の最中には割り込まない。</summary>
    void PlayEmptyFizzleStance()
    {
        if (emptyFizzleAnimation == null)
            return;

        EnsureSkillPlayablePlayer();
        if (skillPlayablePlayer == null)
            return;
        if (rapidDefinition != null || (skillPlayablePlayer.IsPlaying && !skillPlayablePlayer.IsPlayingStance))
            return;

        skillPlayablePlayer.UpperBodyOnly = true;
        skillPlayablePlayer.UpperBodyPose = emptyFizzlePose != null && emptyFizzlePose.IsValid ? emptyFizzlePose : null;
        skillPlayablePlayer.ArmOutwardDegrees = 0f;
        if (!skillPlayablePlayer.PlayStance(emptyFizzleAnimation, 0.08f))
            return;

        emptyFizzleAnimEndsAtUnscaled = Time.unscaledTime + emptyFizzleAnimationSeconds;
        // 構えている間は、撃つときと同じく体を前（照準の向き）へ。
        PlayerGameplayGates.RequestCastFacing(emptyFizzleAnimationSeconds);
    }

    /// <summary>空振りの構えの時間が過ぎたら腕を戻す。その間に本物の詠唱・連射へ移っていたら、そちらを止めない。</summary>
    void TickEmptyFizzleStance()
    {
        if (emptyFizzleAnimEndsAtUnscaled < 0f || Time.unscaledTime < emptyFizzleAnimEndsAtUnscaled)
            return;

        emptyFizzleAnimEndsAtUnscaled = -1f;
        if (rapidDefinition == null && skillPlayablePlayer != null && skillPlayablePlayer.IsPlayingStance)
            skillPlayablePlayer.Stop();
    }

    void SpawnEmptyFizzleVfx(Vector3 pos)
    {
        var go = new GameObject("SkillEmptyFizzleVfx");
        go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(transform.forward, Vector3.up));

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.3f;
        main.loop = false;
        main.playOnAwake = false;
        main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.9f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.2f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.62f, 0.64f, 0.7f, 0.75f), new Color(0.45f, 0.47f, 0.52f, 0.6f));
        main.gravityModifier = 0.35f;
        main.maxParticles = 24;

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 10, 14) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 35f;
        shape.radius = 0.04f;

        var sizeOverLife = ps.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(1f, 1.4f)));

        var colorOverLife = ps.colorOverLifetime;
        colorOverLife.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0f, 1f) });
        colorOverLife.color = gradient;

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        if (emptyFizzleMaterial != null)
            renderer.sharedMaterial = emptyFizzleMaterial;

        ps.Play(true);
        Destroy(go, 1.2f);
    }

    /// <summary>この技は溜めてから撃つか。</summary>
    static bool UsesChargedCast(PlayerSkillDefinition definition) =>
        definition != null && definition.chargedCast != null && definition.chargedCast.enabled;

    /// <summary>
    /// 次の発動までの最短間隔。
    ///
    /// クールダウン（同じ技をもう一度撃てるまで）とは別物。こちらは「手が空くまで」で、
    /// ホットバーを回して<b>別の技</b>を撃つテンポを決める。
    /// 一緒にすると、テンポが一番重い技のクールダウンに引きずられる。
    /// </summary>
    float ResolveRecastIntervalSeconds(PlayerSkillDefinition definition)
    {
        if (UsesChargedCast(definition))
            return definition.chargedCast.ResolveRecastIntervalSeconds();

        return Mathf.Max(0.02f, chainIntervalSeconds);
    }

    /// <summary>
    /// V の押しっぱなしで、前の発動が終わり次第そのまま次のスキルを出す。
    ///
    /// 「前の発動が終わったか」を新しく検出する必要はない。
    /// SkillLocomotionLock も combatGate も発動中はずっと閉じているので、
    /// <see cref="IsChainReady"/> が true に戻る瞬間＝発動が終わった瞬間。
    /// </summary>
    void TickHoldChain()
    {
        if (rapidDefinition != null)
        {
            chainArmed = false;
            return;
        }

        if (!allowHoldChain)
        {
            chainArmed = false;
            return;
        }

        // 長押しで連射する技（holdToRapidFire）は、押しっぱなしで次のスキルへ進めない。
        // 連打の 1 発が再入力間隔に掛かって通常経路で出なかったとき、ここで旗だけ立ち、
        // そのまま押していると次のスキルへ回っていた（2026-10-08・火球の連打で「たまに次へ切り替わる」）。
        PlayerSkillDefinition selectedForChain = ResolveSelectedSkillDefinition();
        if (selectedForChain != null && (selectedForChain.holdToRapidFire || selectedForChain.holdToChargeStacks))
        {
            chainArmed = false;
            return;
        }

        // 指を離したら連鎖は終わり。押し直せばまた1つ目から。
        if (!PlayerSkillInputUtility.IsSkill1Held())
        {
            chainArmed = false;
            return;
        }

        // 押した最初の1回は通常経路に任せる。ここでは旗を立てるだけ。
        if (PlayerSkillInputUtility.WasSkill1PressedThisFrame())
        {
            chainArmed = true;
            nextChainAtUnscaled = Time.unscaledTime + Mathf.Max(0.02f, chainIntervalSeconds);
            lastCastWheelIndex = skillRegistry != null ? skillRegistry.SelectedWheelIndex : -1;
            return;
        }

        if (!chainArmed)
            return;
        if (Time.unscaledTime < nextChainAtUnscaled)
            return;
        if (!IsChainReady())
            return;

        // 次に出すものが無ければ連鎖終了。押しっぱなしでも何も起きない。
        if (!TryAdvanceWheelForChain())
        {
            chainArmed = false;
            return;
        }

        lastCastWheelIndex = skillRegistry != null ? skillRegistry.SelectedWheelIndex : -1;
        nextChainAtUnscaled = Time.unscaledTime + Mathf.Max(0.02f, chainIntervalSeconds);

        // 各ドライバーには「このフレームは押されたのと同じ」とだけ伝える。
        // 発動そのものの手順は通常経路と完全に同じものを通す。
        PlayerSkillInputUtility.ArmChainTriggerThisFrame();
    }

    /// <summary>前の発動が完全に終わって、次を出せる状態か。</summary>
    bool IsChainReady()
    {
        if (!isActiveAndEnabled)
            return false;
        if (playerHealth != null && playerHealth.IsDead)
            return false;
        if (PlayerGameplayGates.KnockbackLockActive)
            return false;
        if (PlayerGameplayGates.DodgeLockActive || PlayerDodgeController.IsDodging)
            return false;
        if (PlayerGameplayGates.SkillLocomotionLockActive)
            return false;
        if (PlayerGameplayGates.ShouldBlockPrimaryAttackInput)
            return false;
        if (combatGate != null && combatGate.BlocksSkill)
            return false;

        // 詠唱中でも次は撃てる。連鎖の間隔は再入力間隔（nextCastAllowedAtUnscaled）が持つ。
        if (Time.unscaledTime < nextCastAllowedAtUnscaled)
            return false;

        PlayerSpinChargeSkill spin = EnsureSpinChargeDriver();
        if (spin != null && spin.IsBusy)
            return false;

        return true;
    }

    /// <summary>
    /// 連鎖の次の枠へ移す。
    ///
    /// ストックが 0 になった枠は ConsumeStockAfterSuccessfulUse が既に選択を移している。
    /// そこで更に回すと 1 つ飛ばしになるので、勝手に動いていたら回さない。
    /// </summary>
    bool TryAdvanceWheelForChain()
    {
        if (skillRegistry == null)
            return false;

        if (skillRegistry.SelectedWheelIndex != lastCastWheelIndex)
            return skillRegistry.GetSelectedWheelSkill() != null;

        return skillRegistry.CycleWheelNext();
    }

    /// <summary>足元の輪と発動 SE を、この1発ぶんに紐づけて予約する。</summary>
    void ScheduleCastSfx(PendingCast cast)
    {
        // 足元の輪。全スキル共通の「今、技が出た」の記号（SkillGroundRing）。
        // 音は素材ごとに遅延が要るが、輪は撃った瞬間に出す ――
        // 入力に対する返事なので、遅らせると押した手応えが消える。
        SkillGroundRing.Play(this, transform.position);

        cast.sfxPosition = launchAnchor != null ? launchAnchor.position : transform.position;

        if (cast.definition == null)
        {
            cast.sfxPlayed = true;
            return;
        }

        float delay = cast.definition.ResolveCastSfxDelaySeconds(ResolveCastAnimation());
        if (delay <= 0f)
        {
            cast.definition.TryPlayCastSfx(cast.sfxPosition);
            cast.sfxPlayed = true;
            return;
        }

        cast.sfxPlayed = false;
        cast.sfxAtUnscaled = Time.unscaledTime + delay;
    }

    /// <summary>
    /// 1発ぶんの詠唱を積む。
    ///
    /// 溜め付きの技は <see cref="PlayerSkillChargedCast.chargeSeconds"/> がそのまま待ち時間になる。
    /// 溜めが無い技は従来どおりアニメの発射タイミングに従う ――
    /// 既存の技の間合いを、この改修で勝手に変えないため。
    /// </summary>
    void QueueShotByAnimationTiming()
    {
        // pendingShotDefinition は詠唱開始時（TryCast）に確定済み。
        // 万一未設定で入ってきた場合だけ、ここで拾い直す。
        PlayerSkillDefinition definition = pendingShotDefinition ?? ResolveSelectedSkillDefinition();

        var cast = new PendingCast
        {
            definition = definition,
            startedAtUnscaled = Time.unscaledTime,
        };

        if (UsesChargedCast(definition))
        {
            cast.fireAtUnscaled = cast.startedAtUnscaled + definition.chargedCast.ResolveChargeSeconds();
            cast.chargeView = PlayerSkillChargeCastView.Create(definition);
        }
        else
        {
            PlayerSkillCastAnimation castAnim = ResolveCastAnimation();
            cast.fireAtUnscaled = cast.startedAtUnscaled
                + (castAnim != null ? castAnim.ResolveSpawnDelaySeconds() : 0f);
        }

        cast.holdUntilRelease = definition != null && (definition.fireOnRelease || definition.holdToChargeStacks);
        if (definition != null && definition.holdToChargeStacks)
        {
            // 押した瞬間のストック 1 つで段階 1。ここから押している間、chargeStepSeconds ごとに足していく。
            cast.chargeStacks = true;
            cast.chargeLevel = 1;
            cast.pouredMana = 0f;
            cast.chargeFraction = 0f;
            cast.nextChargeAtUnscaled = cast.startedAtUnscaled + Mathf.Max(0.05f, definition.chargeStepSeconds);
            // 魔法陣の前に、これから撃つ魔法の実物を浮かべる（実弾と同じ見た目・同じ大きさから）。
            cast.chargeVisualSource = ResolveChargeVisualSource(definition);
            if (cast.chargeVisualSource != null)
            {
                cast.chargeVisual = PlayerSkillChargeVisual.Create(cast.chargeVisualSource);
                cast.chargeVisual?.SetSize(ResolveHeldVisualSize(cast), punch: true);
            }
            cast.holdLoop = CreateHoldLoop(definition);
        }
        // 前の溜めで大きくした魔法陣を元の大きさへ（溜めない技も、溜めた直後に撃つと大きいまま出るため）。
        MagicCircleController.TryGet(transform)?.SetSizeMultiplier(1f, immediate: true);
        skillPlayablePlayer?.ResetArmRaise();

        ScheduleCastSfx(cast);
        pendingCasts.Add(cast);

        ShowMagicCircle(definition);
    }

    /// <summary>
    /// 詠唱を1フレーム進める。溜め球と予兆はここで毎フレーム解き直され、
    /// プレイヤーが動いてもカーソルを振っても付いてくる。
    /// </summary>
    void TickPendingCasts()
    {
        if (pendingCasts.Count == 0)
            return;

        float now = Time.unscaledTime;

        TryReleaseWindupByLongPress(now);

        for (int i = 0; i < pendingCasts.Count; i++)
        {
            PendingCast cast = pendingCasts[i];

            if (!cast.sfxPlayed && now >= cast.sfxAtUnscaled)
            {
                cast.definition?.TryPlayCastSfx(cast.sfxPosition);
                cast.sfxPlayed = true;
            }

            if (cast.holdUntilRelease)
                TickHoldUntilRelease(cast, now);

            if (cast.chargeView == null)
                continue;

            cast.chargeView.Tick(
                BuildEffectContext(cast.definition, Vector3.zero, 0f).ToAimPreviewContext(),
                cast.Progress01);

            // 魔方陣は溜まるほど回って明るくなる。
            if (cast.definition != null && cast.definition.magicCircle != null)
                MagicCircleController.TryGet(transform)?.SetCharge(cast.Progress01);
        }

        // 発射はリストを変えるので、進行の更新と分けて回す。
        // 積んだ順に撃つ（先に溜め始めた物が先に出る）。
        for (int i = 0; i < pendingCasts.Count;)
        {
            if (Time.unscaledTime < pendingCasts[i].fireAtUnscaled)
            {
                i++;
                continue;
            }

            PendingCast cast = pendingCasts[i];
            pendingCasts.RemoveAt(i);
            FirePendingShot(cast);
        }
    }

    void OnSkillAnimSpawnPoint(int spawnIndex)
    {
        if (spawnIndex != 0 || pendingCasts.Count == 0)
            return;

        // 溜め付きの技は「溜め切ったら撃つ」。アニメの発射点で撃つと、
        // 予兆が満ちる前に飛んで予兆が嘘になる。
        for (int i = 0; i < pendingCasts.Count; i++)
        {
            if (UsesChargedCast(pendingCasts[i].definition) || pendingCasts[i].holdUntilRelease)
                continue;

            PendingCast cast = pendingCasts[i];
            pendingCasts.RemoveAt(i);
            FirePendingShot(cast);
            return;
        }
    }

    void FirePendingShot(PendingCast cast)
    {
        if (cast == null)
            return;

        // 溜め球と予兆は<b>撃つ前に</b>畳む。1フレームでも残ると、
        // 弾が出た後に予兆だけ空中に残って見える。
        DisposePendingCast(cast);
        skillRootUntilUnscaled = Mathf.Max(skillRootUntilUnscaled, Time.unscaledTime + castRecoverRootSeconds);

        try
        {
            // 発射するのはこの1発ぶんのスキル。枠の選択が変わっていても引きずられない。
            pendingShotDefinition = cast.definition;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[SkillDiag] FirePendingShot skill='{cast.definition?.displayName ?? "null"}' " +
                      $"effects={cast.definition?.effects?.Length ?? 0}");
#endif
            if (playerHealth != null && playerHealth.IsDead)
                return;

            if (!TryResolveFireDirection(out Vector3 fireDir))
            {
                Debug.LogWarning($"[ChargeStack] 撃つ向きが決まらず撃てなかった skill={cast.definition?.displayName}");
                return;
            }

            if (rotateBodyTowardFireDirection)
                FaceFireDirection(fireDir);

            PlayerSkillDefinition active = cast.definition;
            if (active == null || !active.suppressDefaultCastVfx)
                PlayCastVfx(fireDir);

            ClearCastAuraVfx();
            bool fired = ExecuteConfiguredEffects(active, fireDir, cast.chargeLevel, cast.hasChargeAnchor, cast.chargeAnchorPos, cast.chargeStacks ? cast.chargeFraction : 0f);
            // 大輪「二輪咲き」（2026-11-13 夜）: 同じ魔法陣を 2 回食べた魔法は、少し遅れてもう 1 発（少し横へずらす・魔力は 1 回ぶん）
            if (fired && active != null && SpellEaterMinimalRules.Enabled
                && SpellEaterTree.CapstoneOn(SpellEaterTree.Branch.Buds) && SpellEaterGrowth.IsTwin(active.skillId))
                StartCoroutine(CoTwinShot(active, fireDir, cast.chargeLevel, cast.chargeStacks ? cast.chargeFraction : 0f));
            // 共鳴「満腹」（2026-11-14）: 吸って貯めた弾を、この魔法と一緒に撃ち返す
            if (fired && active != null && SpellEaterMinimalRules.Enabled)
            {
                int extra = PlayerDrainHoleSkill.TakeSatiatedShots();
                for (int i = 0; i < extra; i++)
                    StartCoroutine(CoSatiatedShot(active, fireDir, cast.chargeLevel, i, extra));
            }
            if (!fired)
            {
                // 効果未設定＋デフォルトVFX抑制 = 枠だけのスタブ（弾を出さない）
                if (active != null && active.suppressDefaultCastVfx)
                    return;

                FireProjectile(fireDir);
            }
        }
        finally
        {
            // 発射が終わったら固定を解除し、次回はレジストリの選択を見る
            pendingShotDefinition = null;
        }
    }

    /// <summary>
    /// 効果へ渡す文脈。<b>予兆も発射もこれで作る。</b>
    /// 別々に組み立てると、片方だけ launchAnchor やカメラを取り違えても気づけない。
    /// </summary>
    PlayerSkillEffectContext BuildEffectContext(
        PlayerSkillDefinition definition, Vector3 fireDir, float damage) =>
        new(
            this,
            definition,
            transform,
            launchAnchor,
            aimCamera,
            unitStats,
            playerHealth,
            fireDir,
            damage);

    System.Collections.IEnumerator CoTwinShot(PlayerSkillDefinition active, Vector3 fireDir, int chargeLevel, float chargeFraction)
    {
        yield return new WaitForSeconds(0.14f);
        if (playerHealth != null && playerHealth.IsDead) yield break;
        Vector3 dir = Quaternion.AngleAxis(7f, Vector3.up) * fireDir;
        var keep = pendingShotDefinition;
        pendingShotDefinition = active;
        try { ExecuteConfiguredEffects(active, dir, chargeLevel, false, default, chargeFraction); }
        finally { pendingShotDefinition = keep; }
        Debug.Log($"[SpellEaterTree] 二輪咲き: {active.ResolveDisplayName()} の 2 発目");
    }

    System.Collections.IEnumerator CoSatiatedShot(PlayerSkillDefinition active, Vector3 fireDir, int chargeLevel, int index, int total)
    {
        yield return new WaitForSeconds(0.22f + 0.1f * index);
        if (playerHealth != null && playerHealth.IsDead) yield break;
        float yaw = (index % 2 == 0 ? -1f : 1f) * (10f + 6f * (index / 2));
        Vector3 dir = Quaternion.AngleAxis(yaw, Vector3.up) * fireDir;
        var keep = pendingShotDefinition;
        pendingShotDefinition = active;
        try { ExecuteConfiguredEffects(active, dir, chargeLevel, false, default, 0f); }
        finally { pendingShotDefinition = keep; }
        Debug.Log($"[SpellEaterTree] 満腹: {active.ResolveDisplayName()} の撃ち返し {index + 1}/{total}");
    }

    bool ExecuteConfiguredEffects(PlayerSkillDefinition active, Vector3 fireDir, int chargeLevel = 1, bool hasMuzzleOverride = false, Vector3 muzzleOverride = default, float chargeFraction = 0f)
    {
        if (active == null || active.effects == null || active.effects.Length == 0)
            return false;

        // 長押しで注ぎ込んだ段階ぶん、威力と大きさを上げる（段階 1 ならそのまま）。
        int level = !active.holdToChargeStacks ? 1
            : active.ChargeIsUnlimited ? Mathf.Max(1, chargeLevel)
            : Mathf.Clamp(chargeLevel, 1, active.maxChargeLevel);
        float damage = ResolveDamage() * (level > 1 ? active.ResolveChargeDamageScale(level) : 1f);
        // 次の段階に届かなかった端数の魔力は、威力だけ少し上げる（最大 +chargeRemainderDamageBonus）
        float remainderBonus = active.holdToChargeStacks ? 1f + chargeRemainderDamageBonus * Mathf.Clamp01(chargeFraction) : 1f;
        damage *= remainderBonus;
        float size = level > 1 ? active.ResolveChargeSizeScale(level) : 1f;
        if (level > 1 || chargeFraction > 0.01f)
            Debug.Log($"[ChargeStack] {active.displayName} 段階 {level} ＋端数 {chargeFraction:F2}（威力 ×{remainderBonus:F2}）威力 ×{active.ResolveChargeDamageScale(level):F2} = {damage:F1} 大きさ ×{size:F2}");

        PlayerSkillEffectContext context = new(
            this, active, transform, launchAnchor, aimCamera, unitStats, playerHealth, fireDir, damage, level, size,
            hasMuzzleOverride, muzzleOverride);

        // 溜めた一発は、撃った瞬間から手応えを返す（光・カメラの押し・必殺は一瞬止める）。
        if (level >= ChargeImpactPayoff.ShockwaveLevel)
        {
            Vector3 at = hasMuzzleOverride ? muzzleOverride : (launchAnchor != null ? launchAnchor.position : transform.position + Vector3.up * 1.4f);
            Color color = active.magicCircle != null ? active.magicCircle.flashColor : new Color(1f, 0.6f, 0.25f);
            ChargeImpactPayoff.PlayRelease(at, level, color);
        }

        bool executedAny = false;
        for (int i = 0; i < active.effects.Length; i++)
        {
            PlayerSkillEffect effect = active.effects[i];
            if (effect == null)
                continue;

            using (PlayerSkillElementScope.Push(active.element))
                effect.Execute(in context);
            executedAny = true;
        }

        return executedAny;
    }

    static bool IsSpinChargeSkill(PlayerSkillDefinition definition) =>
        definition != null && definition.behaviourKey == PlayerSpinChargeSkill.BehaviourKey;

    bool CanCastSkill()
    {
        if (!isActiveAndEnabled)
            return false;
        if (playerHealth != null && playerHealth.IsDead)
            return false;
        if (PlayerGameplayGates.KnockbackLockActive)
            return false;
        if (PlayerGameplayGates.DodgeLockActive || PlayerDodgeController.IsDodging)
            return false;
        if (PlayerGameplayGates.SkillLocomotionLockActive)
            return false;
        if (PlayerGameplayGates.ShouldBlockPrimaryAttackInput)
            return false;
        if (combatGate != null && combatGate.BlocksSkill)
            return false;

        PlayerSkillDefinition active = ResolveActiveSkillDefinition();
        if (active == null)
            return false;

        if (IsSpinChargeSkill(active))
            return false;

        // MP 判定は廃止。習得・装備の判定だけ残す。
        if (skillRegistry != null && requireLearnedAndEquipped
            && !skillRegistry.CanUseSkillInSlot(slot, active))
            return false;

        return true;
    }





    bool IsSkillOnCooldown(PlayerSkillDefinition definition)
    {
        if (skillRegistry != null && definition != null)
            return skillRegistry.IsOnCooldown(definition);

        return Time.time < cooldownUntil;
    }

    void StartCooldownForSkill(PlayerSkillDefinition definition)
    {
        if (skillRegistry != null && definition != null)
        {
            skillRegistry.StartCooldown(definition, cooldownSeconds);
            return;
        }

        cooldownUntil = Time.time + ResolveCooldownSeconds(definition);
    }

    /// <summary>連射用のクールダウン。間隔そのものを「クールダウン」にして、再入力の待ちが連射の上限にならないようにする。ストックの消費もここ。</summary>
    void StartRapidCooldown(PlayerSkillDefinition definition, float intervalSeconds)
    {
        if (skillRegistry != null && definition != null)
        {
            skillRegistry.StartCooldown(definition, intervalSeconds);
            return;
        }

        cooldownUntil = Time.time + intervalSeconds;
    }

    /// <summary>詠唱アニメが発射点（弾が出る瞬間）に達するまでの秒数。アニメが無ければ 0。</summary>
    float ResolveCastSpawnDelaySeconds()
    {
        PlayerSkillCastAnimation castAnim = ResolveCastAnimation();
        return castAnim != null ? castAnim.ResolveSpawnDelaySeconds() : 0f;
    }

    /// <summary>
    /// 加速しきった連射の 1 発。<b>アニメを流さず、詠唱中の札にも触れず</b>、構えのまま直接撃つ。
    ///
    /// 札（combatGate）に触れないのは、解放のきっかけがアニメの終わりだから。アニメ無しで札を取ると、
    /// 誰も解放せず、剣も次のスキルも出せなくなる。札は、アニメで撃つ前半の弾が取って、アニメの終わりに返す。
    /// </summary>
    void FireRapidShotImmediately(PlayerSkillDefinition definition, float now, float intervalSeconds)
    {
        // 1 発につきストック 1 つ。払った結果この技が枠から消えても、この 1 発は撃つ（次のフレームで空撃ちになる）。
        StartRapidCooldown(definition, intervalSeconds);

        PlayRapidShotFeedback(definition, now);
        ShowMagicCircle(definition);

        var cast = new PendingCast
        {
            definition = definition,
            startedAtUnscaled = now,
            fireAtUnscaled = now,
            sfxPlayed = true,
            rapid = true,
        };
        FirePendingShot(cast);

        nextRapidShotAtUnscaled = now + intervalSeconds;
        nextCastAllowedAtUnscaled = now + ResolveRecastIntervalSeconds(definition);
    }

    /// <summary>連射の発動音と足元の輪。毎発鳴らすと潰れて濁るので、間引く。</summary>
    void PlayRapidShotFeedback(PlayerSkillDefinition definition, float now)
    {
        if (now >= nextRapidRingAtUnscaled)
        {
            SkillGroundRing.Play(this, transform.position);
            nextRapidRingAtUnscaled = now + 0.3f;
        }

        if (now >= nextRapidSfxAtUnscaled)
        {
            definition.TryPlayCastSfx(launchAnchor != null ? launchAnchor.position : transform.position);
            nextRapidSfxAtUnscaled = now + 0.09f;
        }
    }

    /// <summary>
    /// 魔法陣を出す（スキル定義が持っていれば）。出す位置と向きは、その技の予兆と<b>同じ式</b>（効果の TryBuildAimPreview）から取る ――
    /// 弾が出る銃口と魔法陣の中心がずれない。連射中は毎発呼ばれるので、出ていれば延命するだけで作り直さない。
    /// </summary>
    void ShowMagicCircle(PlayerSkillDefinition definition)
    {
        // 構えカメラは魔法陣の有無に関係なく、技の設定で決める。
        if (definition != null && definition.castStanceCamera)
            SpellCastStanceCamera.Hold(SpellCastStanceCamera.ReleaseSeconds, definition.castStanceShoulderMeters);

        if (definition == null || definition.magicCircle == null)
            return;

        MagicCircleController circle = MagicCircleController.For(transform);
        if (circle == null)
            return;

        // 詠唱のアニメが弾を出すまでは出しておく。撃った瞬間に魔法陣側が短い余韻へ打ち切る。
        // 溜め付きの技は、溜めている間ずっと出しておく（アニメの発射タイミングではなく溜め時間に合わせる）。
        float castWindow = UsesChargedCast(definition)
            ? Mathf.Max(0.2f, definition.chargedCast.ResolveChargeSeconds() + 0.15f)
            : Mathf.Max(0.2f, ResolveCastSpawnDelaySeconds() + 0.15f);

        if (circle.IsShowing(definition.magicCircle))
        {
            circle.Extend(castWindow);
            return;
        }

        IPlayerSkillAimPreviewSource source = null;
        if (definition.effects != null)
        {
            for (int i = 0; i < definition.effects.Length && source == null; i++)
                source = definition.effects[i] as IPlayerSkillAimPreviewSource;
        }

        if (source == null)
            return;

        circle.Show(
            definition.magicCircle,
            source,
            () => BuildEffectContext(definition, Vector3.zero, 0f).ToAimPreviewContext(),
            charging: false,
            minVisibleSeconds: castWindow);
    }

    float ResolveCooldownSeconds(PlayerSkillDefinition definition) =>
        definition != null ? definition.ResolveCooldownSeconds(cooldownSeconds) : cooldownSeconds;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>スキルキー押下時、なぜ発動しないのかを Console に1行で出す（原因切り分け用）。</summary>
    void DiagnoseCastInputIfPressed()
    {
        if (!RawSkillPressedThisFrame())
            return;

        PlayerSkillDefinition active = ResolveActiveSkillDefinition();
        if (IsSpinChargeSkill(active))
        {
            Debug.Log("[SkillDiag] slot=Slot1 skill='突進' → PlayerSpinChargeSkill が処理します", this);
            return;
        }

        string reason = null;

        if (!isActiveAndEnabled)
            reason = "コンポーネントが無効";
        else if (playerHealth != null && playerHealth.IsDead)
            reason = "プレイヤー死亡中";
        else if (PlayerGameplayGates.KnockbackLockActive)
            reason = "ノックバック硬直中";
        else if (PlayerGameplayGates.DodgeLockActive || PlayerDodgeController.IsDodging)
            reason = "回避中";
        else if (PlayerGameplayGates.SkillLocomotionLockActive)
            reason = "スキル移動ロック中";
        else if (PlayerGameplayGates.ShouldBlockPrimaryAttackInput)
            reason = "攻撃入力ブロック中（UI/ポーズ等）";
        else if (combatGate != null && combatGate.BlocksSkill)
            reason = "combatGate がスキルをブロック中";
        else if (active == null)
            reason = skillRegistry != null
                ? $"{slot} にスキル未装備"
                : "アクティブスキル=null（skillDefinition 未設定）";
        else if (requireLearnedAndEquipped && (skillRegistry == null || !skillRegistry.CanUseSkillInSlot(slot, active)))
            reason = $"requireLearnedAndEquipped=ON: '{active.displayName}' が {slot} に未習得/未割当";
        else if (skillRegistry != null && !skillRegistry.IsSlotActive(slot))
            reason = $"{slot} が未解放（activeSlotCount 不足）";
        else if (IsSkillOnCooldown(active))
            reason = "クールダウン中";
        else if (Time.unscaledTime < nextCastAllowedAtUnscaled)
            reason = "再入力間隔の待機中（詠唱中でも間隔さえ空けば撃てる）";

        if (reason == null)
            Debug.Log($"[SkillDiag] slot={slot} skill='{active?.displayName}' → 発動条件クリア");
        else
            Debug.LogWarning($"[SkillDiag] slot={slot} skill='{active?.displayName ?? "null"}' → 発動不可: {reason}");
    }

    /// <summary>IsSlotActive 等のゲートを通さない生の押下判定（診断専用）。</summary>
    bool RawSkillPressedThisFrame()
    {
        // アクションが解決できていれば、それが割当の正。設定画面でのキー変更を効かせるため
        // 既定キーの直接判定へはフォールバックしない。
        if (resolvedSkillAction != null)
            return resolvedSkillAction.WasPressedThisFrame();

        if (!allowKeyboardFallback || Keyboard.current == null)
            return false;

        // スロット 2〜4 は「発動ボタン1つ＋Previous/Next で切替」に統合済みのため廃止。
        // 既定キーの直接判定は Slot1 のみ残す。
        return slot switch
        {
            PlayerSkillSlotId.Slot1 => Keyboard.current.vKey.wasPressedThisFrame,
            _ => false,
        };
    }
#endif

    void ReconcileCombatGateBeforeCast()
    {
        if (combatGate == null)
            return;

        bool skillCastMotionActive = pendingCasts.Count > 0
            || (skillPlayablePlayer != null && skillPlayablePlayer.IsPlaying);

        combatGate.ReconcileStaleLocks(SimpleSwordAttack.IsAttackMotionActive, skillCastMotionActive);
    }

    /// <summary>
    /// 構えで止めている最中にスキルボタンが押されたままなら、構えを飛ばしてすぐ撃つ
    /// （castAnimation.holdButtonSkipsWindup の技だけ）。短く押したときは今までどおり構える。
    /// </summary>
    /// <summary>
    /// 離して発動する技（<see cref="PlayerSkillDefinition.fireOnRelease"/>）を、押している間 1 フレーム進める。
    /// 押している間は発射を先へ送り続け、構え（holdStanceClip）と『ここに出る』の予兆を出す。
    /// 離したら予定どおり撃つ（予定の時刻を過ぎていれば、すぐ）。
    /// </summary>
    void TickHoldUntilRelease(PendingCast cast, float now)
    {
        bool dead = playerHealth != null && playerHealth.IsDead;
        if (!dead && IsSkillButtonHeld())
        {
            cast.fireAtUnscaled = Mathf.Max(cast.fireAtUnscaled, now + 0.02f);
            if (cast.chargeStacks)
                TickChargeStacks(cast, now);
            PlayerGameplayGates.RequestCastFacing(0.15f);
            if (cast.definition != null && cast.definition.magicCircle != null)
                MagicCircleController.TryGet(transform)?.Sustain(0.15f);
            EnsureHoldStance(cast.definition);
            UpdateHoldPreview(cast.definition);
            return;
        }

        cast.holdUntilRelease = false;
        HideHoldPreview(cast.definition);
        // 掲げた腕は、離した瞬間から下ろし始める（撃つのは下ろしながら）。
        if (skillPlayablePlayer != null)
            skillPlayablePlayer.ArmRaiseDegrees = 0f;

        // 離した瞬間に投げる・叩きつける技（castOnRelease）: 構えから詠唱へ差し替え、その発射点で撃つ。
        if (!dead && UsesCastOnRelease(cast.definition))
        {
            pendingShotDefinition = cast.definition;
            PlayCastAnimator();
            PlayerSkillCastAnimation releaseAnim = cast.definition.castAnimation;
            float delay = releaseAnim != null ? releaseAnim.ResolveSpawnDelaySeconds() / releaseAnim.ResolvedPlaybackSpeed : 0f;
            cast.fireAtUnscaled = now + delay;
            return;
        }

        // 構えを解く（離した瞬間に出るので、腕を下ろしながら出す）。
        if (skillPlayablePlayer != null && skillPlayablePlayer.IsPlayingStance)
            skillPlayablePlayer.Stop();
    }

    // ------------------------------------------------------------------
    // 長押しでストックを注ぎ込む（PlayerSkillDefinition.holdToChargeStacks・2026-10-14）
    //
    // 押した瞬間にストック 1 つ（通常の発動と同じ）。押している間は chargeStepSeconds ごとに
    // ストックを 1 つずつ足して段階を上げ、魔法陣を大きくする。離した瞬間に、その段階の 1 発を撃つ。
    // ストックが尽きたら、その段階で止まる（押し続けても減らない）。
    // ------------------------------------------------------------------

    [Header("長押しでストックを注ぎ込む")]
    [Tooltip("段階が 1 つ上がったときの音（空なら鳴らさない）。段階ごとに少しずつ高くする。")]
    [SerializeField] AudioClip chargeStepClip;
    [SerializeField, Range(0f, 1f)] float chargeStepVolume = 0.6f;
    [Tooltip("段階が上限まで上がったとき、撃つ腕を上へ上げる角度（度）。段階 1 は 0、上限でこの角度。溜まっていくのが体で分かるように。")]
    [SerializeField, Range(0f, 150f)] float chargeArmRaiseMaxDegrees = 95f;

    void TickChargeStacks(PendingCast cast, float now)
    {
        PlayerSkillDefinition definition = cast.definition;
        if (definition == null)
            return;

        // max = 腕を上げきる段階（見た目の基準）。注げる上限は cap（0 なら上限なし）。
        int max = Mathf.Max(2, definition.fullChargeLevel);
        int cap = definition.ChargeIsUnlimited ? int.MaxValue : definition.maxChargeLevel;
        MagicCircleController circle = MagicCircleController.TryGet(transform);
        TickChargeVisual(cast);
        TickHoldLoop(cast, now, cap);
        float levelF = cast.chargeLevel + cast.chargeFraction;
        circle?.SetCharge(Mathf.Clamp01(levelF / max));

        // 注いだ魔力ぶん腕を高く掲げる（魔法陣は手に付いてくるので、一緒に上がって大きくなる）。
        if (skillPlayablePlayer != null)
            skillPlayablePlayer.ArmRaiseDegrees = (definition.castUpperBodyOnly ? chargeArmRaiseMaxDegrees : definition.fullBodyChargeArmRaiseDegrees)
                * Mathf.Clamp01((levelF - 1f) / (max - 1f));

        // ---- 魔力制（2026-10-16）: 押している間、魔力をどんどん注ぐ。段階は注いだ量で決まる ----
        // 1 回ぶん（unit）注ぐごとに段階が 1 つ上がる。端数は離したときに威力を少しだけ上げる。
        // 発射の 1 回ぶんは押した瞬間（StartCooldownForSkill）に払い済み。残りの魔力は最後まで全部注げる
        // （以前は「離したときに払う」前提で 1 回ぶん残していて、溜めても魔力が 25 余っていた）。
        if (cast.chargeLevel >= cap)
        {
            cast.chargeFraction = 0f;
            return;
        }
        if (now < cast.startedAtUnscaled + chargePourDelaySeconds)
            return;   // 短く押しただけなら注がない（普通の 1 発）
        float unit = definition.ManaUnit;
        float available = PlayerMana.Current;
        if (available <= 0.001f)
            return;
        float rate = unit / Mathf.Max(0.05f, definition.chargeStepSeconds) * chargePourSpeed;
        float pour = Mathf.Min(available, rate * GameplayWorldPause.DeltaTime);
        if (cap != int.MaxValue)
            pour = Mathf.Min(pour, (cap - 1) * unit - cast.pouredMana);
        if (pour <= 0f || !PlayerMana.TrySpend(pour, PlayerMana.Reason.Pour))
            return;
        cast.pouredMana += pour;
        int newLevel = 1 + Mathf.FloorToInt((cast.pouredMana + 0.001f) / unit);
        if (newLevel >= cap)
        {
            newLevel = cap;
            cast.chargeFraction = 0f;
        }
        else
        {
            cast.chargeFraction = Mathf.Clamp01((cast.pouredMana - (newLevel - 1) * unit) / unit);
        }
        // 段階の間も、注いだぶんだけ少しずつ膨らむ（ファンッは段階が上がった瞬間だけ）
        cast.chargeVisual?.SetSize(ResolveHeldVisualSize(cast), punch: false);
        // HUD: リングから流れ出る魔力の行き先＝手元で育っている魔法
        PlayerMana.PourTarget = cast.chargeVisual != null && cast.chargeVisual.IsAlive ? cast.chargeVisual.LastCenter
            : cast.hasChargeAnchor ? cast.chargeAnchorPos
            : (launchAnchor != null ? launchAnchor.position : transform.position + Vector3.up * 1.4f);
        PlayerMana.PourTargetTime = Time.unscaledTime;
        circle?.SetSizeMultiplier(Mathf.Lerp(definition.ResolveChargeSizeScale(cast.chargeLevel), definition.ResolveChargeSizeScale(cast.chargeLevel + 1), cast.chargeFraction * 0.6f));
        if (newLevel <= cast.chargeLevel)
            return;

        cast.chargeLevel = newLevel;
        int level = cast.chargeLevel;
        int fromSlot = skillRegistry != null ? skillRegistry.FindSlotIndexBySkillId(definition.skillId) : -1;

        // 枠のアイコンが、手元の魔法へ吸い込まれる。着いた瞬間にファンッと大きくなる。
        PlayerStolenSkillAcquireFx.PlayStockIntoCharge(
            definition, fromSlot,
            () => cast.hasChargeAnchor ? cast.chargeAnchorPos : (launchAnchor != null ? launchAnchor.position : transform.position + Vector3.up * 1.4f),
            chargeIconFlightSeconds,
            () => OnChargeStockArrived(cast, level, max));
    }

    [Tooltip("魔力を注ぐ速さ。1 回ぶん ÷ chargeStepSeconds にこれを掛けた量を毎秒注ぐ。")]
    [SerializeField, Min(0.1f)] float chargePourSpeed = 0.5f;   // 2026-10-17: 1.6 だと 75 を 0.8 秒で注ぎ切って「一気に使われる」。1 回ぶん約 0.9 秒に
    [Tooltip("押してからこの秒数は注がない（短く押した 1 発で魔力を余計に使わないため）。")]
    [SerializeField, Min(0f)] float chargePourDelaySeconds = 0.18f;
    [Tooltip("次の段階に届かなかった端数の魔力で、威力をどれだけ上げるか（端数 1 で ×(1+これ)）。")]
    [SerializeField, Range(0f, 1f)] float chargeRemainderDamageBonus = 0.2f;

    [Tooltip("注いだストックのアイコンが、枠から手元の魔法へ飛ぶ秒数。着いた瞬間に魔法が大きくなる。")]
    [SerializeField, Min(0.05f)] float chargeIconFlightSeconds = 0.26f;

    /// <summary>溜めている間の音（ループ）を作る。手元の魔法に付いて鳴る。</summary>
    AudioSource CreateHoldLoop(PlayerSkillDefinition definition)
    {
        if (definition == null || definition.chargeHoldLoopClip == null)
            return null;
        var go = new GameObject("ChargeHoldLoop");
        go.transform.position = launchAnchor != null ? launchAnchor.position : transform.position + Vector3.up * 1.4f;
        var source = go.AddComponent<AudioSource>();
        source.clip = definition.chargeHoldLoopClip;
        source.loop = true;
        source.volume = 0f;
        source.spatialBlend = 0.45f;
        source.dopplerLevel = 0f;
        source.time = Random.Range(0f, Mathf.Max(0f, definition.chargeHoldLoopClip.length - 0.05f));
        source.Play();
        return source;
    }

    /// <summary>
    /// 溜めている間の音を進める。段階が上がるほど大きく・高く、段階と段階の間はだんだん高まる
    /// （次のファンッへ向けて張りつめていく）。ストックが尽きたら高まりは止まり、その高さで鳴り続ける。
    /// </summary>
    void TickHoldLoop(PendingCast cast, float now, int cap)
    {
        AudioSource loop = cast.holdLoop;
        PlayerSkillDefinition d = cast.definition;
        if (loop == null || d == null)
            return;

        loop.transform.position = cast.hasChargeAnchor ? cast.chargeAnchorPos
            : (launchAnchor != null ? launchAnchor.position : transform.position + Vector3.up * 1.4f);

        int lv = cast.chargeLevel;
        float step = Mathf.Max(0.05f, d.chargeStepSeconds);
        bool canGrow = lv < cap && HasStockFor(d);
        float rise = canGrow ? Mathf.Clamp01(cast.chargeFraction) : 0f;

        float basePitch = 0.85f + 0.025f * Mathf.Min(lv - 1, 10);
        loop.pitch = basePitch + 0.1f * rise * rise;
        float targetVolume = d.chargeHoldLoopVolume * Mathf.Min(1.6f, 0.55f + 0.08f * (lv - 1) + 0.15f * rise);
        loop.volume = Mathf.MoveTowards(loop.volume, Mathf.Clamp01(targetVolume), GameplayWorldPause.DeltaTime * 4f);
    }

    bool HasStockFor(PlayerSkillDefinition d)
    {
        if (skillRegistry == null || d == null)
            return false;
        int slot = skillRegistry.FindSlotIndexBySkillId(d.skillId);
        // 魔力制: 発射の 1 回ぶんは押したときに払い済み。魔力が少しでも残っていれば、まだ注げる
        return slot >= 0 && (skillRegistry.IsSlotInfinite(slot) || PlayerMana.Current > 0.01f);
    }

    /// <summary>この技を 1 回撃てる魔力があるか。テスト用の無限枠と、枠に入っていない既定の技は常に撃てる。</summary>
    bool CanAffordCast(PlayerSkillDefinition definition)
    {
        if (definition == null || !definition.HasValidId)
            return true;
        if (skillRegistry == null)
            skillRegistry = PlayerSkillRegistry.FindPlayerInstance();
        if (skillRegistry == null)
            return true;
        int s = skillRegistry.FindSlotIndexBySkillId(definition.skillId);
        if (s < 0 || skillRegistry.IsSlotInfinite(s))
            return true;
        return PlayerMana.CanAfford(definition.ManaUnit);
    }

    /// <summary>注いだストック（アイコン）が手元の魔法に着いた。ここで大きくなり、ファンッと鳴る。</summary>
    void OnChargeStockArrived(PendingCast cast, int level, int max)
    {
        if (cast == null || cast.definition == null)
            return;
        cast.chargeVisual?.SetSize(ResolveHeldVisualSize(cast, level), punch: true);
        MagicCircleController circle = MagicCircleController.TryGet(transform);
        if (circle != null)
        {
            circle.SetSizeMultiplier(cast.definition.ResolveChargeSizeScale(level));
            circle.Pulse(0.45f);
        }
        if (chargeStepClip != null)
        {
            Vector3 at = cast.hasChargeAnchor ? cast.chargeAnchorPos : (launchAnchor != null ? launchAnchor.position : transform.position + Vector3.up * 1.2f);
            PlayChargeStepSound(at, level, max);
        }
    }

    /// <summary>
    /// 手元に浮かべる実物の大きさ（実弾の visualScale に掛ける倍率）。
    /// 段階の大きさ × 手元の割合（段階 1 で ChargeVisualStartFraction、上限で 1 ＝ 実弾と同じ）。
    /// </summary>
    float ResolveHeldVisualSize(PendingCast cast, int level = -1)
    {
        PlayerSkillDefinition d = cast.definition;
        if (d == null)
            return 1f;
        int lv = level > 0 ? level : cast.chargeLevel;
        float frac = level > 0 ? 0f : Mathf.Clamp01(cast.chargeFraction);
        int max = Mathf.Max(2, d.fullChargeLevel);
        float t01 = Mathf.Clamp01((lv + frac - 1f) / (max - 1f));
        float start = cast.chargeVisualSource != null ? Mathf.Clamp(cast.chargeVisualSource.ChargeVisualStartFraction, 0.05f, 1f) : 1f;
        float scale = Mathf.Lerp(d.ResolveChargeSizeScale(lv), d.ResolveChargeSizeScale(lv + 1), frac * 0.6f);
        return scale * Mathf.Lerp(start, 1f, t01);
    }

    /// <summary>
    /// 腕の姿勢（上げる・開く）が決まった直後。溜めている魔法の実物と魔法陣を、手のひらに付け直す。
    /// 腕を前へ出していれば手のひらの前、頭上へ掲げていれば頭の上に来る。
    /// </summary>
    void OnArmPoseApplied()
    {
        if (pendingCasts.Count == 0 || skillPlayablePlayer == null)
            return;
        if (!skillPlayablePlayer.TryGetCastPalm(out Vector3 palm, out Vector3 armDirection))
            return;

        for (int i = 0; i < pendingCasts.Count; i++)
        {
            PendingCast cast = pendingCasts[i];
            if (!cast.chargeStacks || cast.chargeVisual == null)
                continue;

            // 向きは狙う向き（槍の穂先が狙いを指す）。置く場所は手のひらから腕の向きへ。
            Vector3 facing = armDirection;
            if (cast.chargeVisualSource != null)
            {
                PlayerAimPreviewContext aim = BuildEffectContext(cast.definition, Vector3.zero, 0f).ToAimPreviewContext();
                if (cast.chargeVisualSource.TryResolveChargeVisualPose(in aim, out _, out Vector3 aimDirection))
                    facing = aimDirection;
            }

            cast.chargeVisual.Tick(palm, facing, armDirection, GameplayWorldPause.DeltaTime);
            cast.chargeAnchorPos = cast.chargeVisual.LastCenter;
            cast.hasChargeAnchor = true;

            // 魔法陣は手のひらに、腕の向きへ開く（実物はその前に浮かぶ）。
            if (cast.holdUntilRelease)
                MagicCircleController.TryGet(transform)?.SetPoseOverride(palm, armDirection);
        }
    }

    /// <summary>手元に浮かべる実物の元（吸って含んだ魔法を手元に見せる PlayerHeldSpell も使う）。</summary>
    public static IPlayerSkillChargeVisualSource FindChargeVisualSource(PlayerSkillDefinition definition) =>
        ResolveChargeVisualSource(definition);

    /// <summary>
    /// 吸った魔法をそのまま撃ち返す（2026-10-21、PlayerHeldSpell から）。
    /// 魔力・ストック・クールダウンを使わず、溜め・長押しも挟まずに、詠唱の動きの発射点で 1 発出す。
    /// </summary>
    public bool TryCastHeldReturn(PlayerSkillDefinition definition)
    {
        if (definition == null || !isActiveAndEnabled)
            return false;
        if (playerHealth != null && playerHealth.IsDead)
            return false;
        if (PlayerGameplayGates.KnockbackLockActive || PlayerGameplayGates.DodgeLockActive || PlayerDodgeController.IsDodging)
            return false;
        if (rapidDefinition != null || pendingCasts.Count > 0)
            return false;
        if (definition.effects == null || definition.effects.Length == 0)
            return false;
        if (combatGate != null && !combatGate.TryBeginSkill())
            return false;

        pendingShotDefinition = definition;
        PlayCastAnimator();
        var cast = new PendingCast
        {
            definition = definition,
            startedAtUnscaled = Time.unscaledTime,
        };
        PlayerSkillCastAnimation castAnim = ResolveCastAnimation();
        cast.fireAtUnscaled = cast.startedAtUnscaled + (castAnim != null ? castAnim.ResolveSpawnDelaySeconds() : 0f);
        ScheduleCastSfx(cast);
        pendingCasts.Add(cast);
        nextCastAllowedAtUnscaled = Time.unscaledTime + 0.25f;
        Debug.Log($"[HeldSpell] 撃ち返し: {definition.displayName}");
        return true;
    }

    static IPlayerSkillChargeVisualSource ResolveChargeVisualSource(PlayerSkillDefinition definition)
    {
        if (definition == null || definition.effects == null)
            return null;
        for (int i = 0; i < definition.effects.Length; i++)
        {
            if (definition.effects[i] is IPlayerSkillChargeVisualSource source && source.ChargeVisualPrefab != null)
                return source;
        }
        return null;
    }

    /// <summary>浮かべた実物を、実弾が出る位置（魔法陣の前）へ置き直す。</summary>
    void TickChargeVisual(PendingCast cast)
    {
        if (cast.chargeVisual == null || cast.chargeVisualSource == null)
            return;
        // 手のひらが取れるときは、腕の姿勢が決まった後（OnArmPoseApplied）で置く。ここで置くと二重に進む。
        if (skillPlayablePlayer != null && skillPlayablePlayer.TryGetCastPalm(out _, out _))
            return;
        PlayerAimPreviewContext aim = BuildEffectContext(cast.definition, Vector3.zero, 0f).ToAimPreviewContext();
        if (cast.chargeVisualSource.TryResolveChargeVisualPose(in aim, out Vector3 muzzle, out Vector3 direction))
            cast.chargeVisual.Tick(muzzle, direction, GameplayWorldPause.DeltaTime);
    }

    /// <summary>段階が上がったときの「ファンッ」。段階が上がるほど少しずつ高く。</summary>
    void PlayChargeStepSound(Vector3 at, int level, int max)
    {
        var go = new GameObject("ChargeStepSfx");
        go.transform.position = at;
        var source = go.AddComponent<AudioSource>();
        source.clip = chargeStepClip;
        source.volume = chargeStepVolume;
        source.spatialBlend = 0.4f;
        // 高くしすぎると耳に刺さる（2026-10-14 自分「カッって音で耳が痛い」）。少しずつ、1.25 倍まで。
        source.pitch = Mathf.Min(1.25f, 1f + 0.03f * Mathf.Max(0, level - 2));
        source.Play();
        Destroy(go, chargeStepClip.length / Mathf.Max(0.1f, source.pitch) + 0.1f);
    }

    /// <summary>この技のストックを 1 つ足す（使う）。残りが無ければ false。</summary>
    bool TryConsumeChargeStock(PlayerSkillDefinition definition, out int slotBeforeConsume)
    {
        slotBeforeConsume = -1;
        if (skillRegistry == null)
            skillRegistry = PlayerSkillRegistry.FindPlayerInstance();
        if (skillRegistry == null || definition == null || !definition.HasValidId)
            return false;

        int slot = skillRegistry.FindSlotIndexBySkillId(definition.skillId);
        if (slot < 0)
            return false;
        if (!skillRegistry.IsSlotInfinite(slot) && skillRegistry.GetStockAt(slot) <= 0)
            return false;

        // 0 になると枠が空くので、アイコンが飛び立つ枠は消費の前に取っておく。
        slotBeforeConsume = slot;
        skillRegistry.ConsumeStockAfterSuccessfulUse(definition);
        return true;
    }

    void EnsureHoldStance(PlayerSkillDefinition definition)
    {
        if (definition == null || definition.holdStanceClip == null)
            return;

        EnsureSkillPlayablePlayer();
        if (skillPlayablePlayer == null || skillPlayablePlayer.IsPlayingStance)
            return;

        // 押した瞬間の詠唱クリップが流れている間は待つ（腕を前に出し切ってから構えへ）。
        if (skillPlayablePlayer.IsPlaying && !skillPlayablePlayer.IsBlendingOut)
            return;

        skillPlayablePlayer.UpperBodyOnly = definition.castUpperBodyOnly;
        skillPlayablePlayer.UpperBodyPose = definition.castUpperBodyOnly ? definition.stanceUpperBodyPose : null;
        skillPlayablePlayer.ArmOutwardDegrees = definition.castUpperBodyOnly ? definition.castArmOutwardDegrees : 0f;
        skillPlayablePlayer.PlayStance(definition.holdStanceClip, definition.holdStanceBlendSeconds);
    }

    void UpdateHoldPreview(PlayerSkillDefinition definition)
    {
        if (definition == null || definition.effects == null)
            return;

        PlayerAimPreviewContext context = BuildEffectContext(definition, Vector3.zero, 0f).ToAimPreviewContext();
        for (int i = 0; i < definition.effects.Length; i++)
        {
            if (definition.effects[i] is IPlayerSkillHoldPreview preview)
                preview.UpdateHoldPreview(in context);
        }
    }

    static void HideHoldPreview(PlayerSkillDefinition definition)
    {
        if (definition == null || definition.effects == null)
            return;

        for (int i = 0; i < definition.effects.Length; i++)
        {
            if (definition.effects[i] is IPlayerSkillHoldPreview preview)
                preview.HideHoldPreview();
        }
    }

    void TryReleaseWindupByLongPress(float now)
    {
        if (skillPlayablePlayer == null || !skillPlayablePlayer.IsHoldingWindup || pendingCasts.Count == 0)
            return;

        PendingCast cast = pendingCasts[0];
        PlayerSkillCastAnimation anim = cast.definition != null ? cast.definition.castAnimation : null;
        if (anim == null || !anim.holdButtonSkipsWindup)
            return;
        if (!cast.rapid && now - cast.startedAtUnscaled < anim.holdButtonSkipSeconds)
            return;
        if (!IsSkillButtonHeld())
            return;

        skillPlayablePlayer.ReleaseWindupNow();

        // 構えを飛ばしたぶん、発射も前へ詰める。fireAtUnscaled は構えの溜め（windupHoldSeconds）込みで
        // 予約してあるので、そのままだと腕を振り終わってから槍が出る（2026-10-03）。
        if (anim.clip != null && anim.spawnNormalizedTimes != null && anim.spawnNormalizedTimes.Length > 0)
        {
            float clipSecondsToSpawn = anim.clip.length
                * Mathf.Max(0f, Mathf.Clamp01(anim.spawnNormalizedTimes[0]) - anim.windupHoldNormalizedTime);
            float fireAt = now + clipSecondsToSpawn / anim.ResolvedPlaybackSpeed;
            if (fireAt < cast.fireAtUnscaled)
            {
                float shift = cast.fireAtUnscaled - fireAt;
                cast.fireAtUnscaled = fireAt;
                if (!cast.sfxPlayed)
                    cast.sfxAtUnscaled = Mathf.Max(now, cast.sfxAtUnscaled - shift);
            }
        }
    }

    /// <summary>スキルのボタンを今押しているか（照射レーザーが押しっぱなしを見る, 2026-10-28）。</summary>
    public bool IsSkillButtonHeldNow => IsSkillButtonHeld();

    bool IsSkillButtonHeld()
    {
        if (resolvedSkillAction != null)
            return resolvedSkillAction.IsPressed();
        if (!allowKeyboardFallback || Keyboard.current == null)
            return false;
        return slot == PlayerSkillSlotId.Slot1 && Keyboard.current.vKey.isPressed;
    }

    bool WasSkillPressedThisFrame()
    {
        if (skillRegistry != null && !skillRegistry.IsSlotActive(slot))
            return false;

        // アクションが解決できていれば、それが割当の正。設定画面でのキー変更を効かせるため
        // 既定キー（V）の直接判定へはフォールバックしない。
        if (resolvedSkillAction != null)
            return resolvedSkillAction.WasPressedThisFrame();

        if (!allowKeyboardFallback || Keyboard.current == null)
            return false;

        // スロット 2〜4 は「発動ボタン1つ＋Previous/Next で切替」に統合済みのため廃止。
        // 既定キーの直接判定は Slot1 のみ残す。
        return slot switch
        {
            PlayerSkillSlotId.Slot1 => Keyboard.current.vKey.wasPressedThisFrame,
            _ => false,
        };
    }

    void ResolveSkillAction()
    {
        resolvedSkillAction = skillAction != null ? skillAction.action : null;
        if (resolvedSkillAction != null)
            return;

        InputActionAsset asset = InputSystem.actions;
        if (asset == null)
            return;

        string path = slot switch
        {
            PlayerSkillSlotId.Slot1 => "Player/Skill1",
            PlayerSkillSlotId.Slot2 => "Player/Skill2",
            PlayerSkillSlotId.Slot3 => "Player/Skill3",
            PlayerSkillSlotId.Slot4 => "Player/Skill4",
            _ => DefaultInputActionPath,
        };

        resolvedSkillAction = asset.FindAction(path, false);
    }

    /// <summary>
    /// 発射方向。呼び出した瞬間のカーソル（照準）が指す方向を返す。
    /// FirePendingShot（＝弾を生成する直前）から呼ぶことで
    /// 「発射寸前に見ていた方向」に飛ぶ。詠唱開始時の向きは使わない。
    /// </summary>
    bool TryResolveFireDirection(out Vector3 direction)
    {
        ResolveAimCamera();

        Transform origin = launchAnchor != null ? launchAnchor : transform;

        // 上下を保ったまま狙う。空へ撃てる、足元の敵へ撃ち下ろせる。
        // 水平固定に戻したい技は Allow Vertical Aim を OFF にする。
        if (allowVerticalAim)
        {
            if (PlayerAimUtility.TryResolveCursorAimDirection3D(
                    aimCamera,
                    origin.position,
                    transform,
                    crosshairAimMaxDistance,
                    crosshairAimMask,
                    out direction,
                    maxPitchDegrees,
                    minAimRayDistanceMeters))
                return true;
        }
        else if (PlayerAimUtility.TryResolveCursorAimDirection(
                     aimCamera,
                     origin,
                     transform,
                     crosshairAimMaxDistance,
                     crosshairAimMask,
                     out direction))
        {
            return true;
        }

        // カメラが取れない等の異常時のみ体の向きにフォールバック。
        direction = transform.forward;
        direction.y = 0f;
        if (direction.sqrMagnitude < 1e-6f)
            return false;

        direction.Normalize();
        return true;
    }

    /// <summary>互換用。実処理は PlayerAimUtility に集約済み。</summary>
    bool TryGetCrosshairAimDirection(out Vector3 direction) =>
        PlayerAimUtility.TryResolveCursorAimDirection(
            aimCamera,
            launchAnchor != null ? launchAnchor : transform,
            transform,
            crosshairAimMaxDistance,
            crosshairAimMask,
            out direction);

    void ResolveAimCamera()
    {
        aimCamera = PlayerAimUtility.ResolveAimCamera(aimCamera);
    }

    /// <summary>
    /// 発射方向へ体を即座に向ける。1フレームだけの RotateTowards では
    /// ほとんど回らず、見た目と弾の飛ぶ向きがズレるためスナップさせる。
    /// </summary>
    void FaceFireDirection(Vector3 fireDir)
    {
        if (fireDir.sqrMagnitude < 1e-6f)
            return;

        Vector3 flat = fireDir;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f)
            return;

        transform.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
    }

    float ResolveDamage()
    {
        // unitStats は見ない。スキルの威力は撃ち手のステータスから独立している。
        //
        // ただし「その場の倍率」――流れ（コンボ）の伸びと層の修飾（「狂乱」など）――は
        // 剣と同じように乗せる。ここ 1 つに限るのは、効果（火球・氷槍・斬撃…）が
        // 全部この値を resolvedDamage として受け取るから。
        PlayerSkillDefinition active = ResolveActiveSkillDefinition();
        if (active != null)
        {
            float rawDamage = active.ResolveOutgoingDamage(minDamage);
            float resolved = PlayerSkillCombatDamage.ApplyPlayerOutgoingMultipliers(rawDamage);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            var sc = active.damageScaling;
            Debug.Log($"[SkillDiag] ResolveDamage skill='{active.displayName}' " +
                      $"baseDamage={(sc != null ? sc.baseDamage : -1f)} " +
                      $"minDamage={minDamage} 素点={rawDamage} => {resolved} " +
                      $"(流れ×{ComboFlowState.DamageMultiplier:F2} 層×{LayerRunState.OutgoingDamageMultiplier:F2}、Attack 非依存)");
#endif
            return resolved;
        }

        // スキルデータ未設定のときだけ通る。ここも Attack は見ない ――
        // 片方だけ Attack 依存にすると「データを付け忘れた技だけ強い／弱い」が起きる。
        float fallback = PlayerSkillCombatDamage.ApplyPlayerOutgoingMultipliers(
            Mathf.Max(minDamage, noDefinitionFallbackDamage));
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"[SkillDiag] ResolveDamage skill=null(fallback) => {fallback}");
#endif
        return fallback;
    }

    void FireProjectile(Vector3 fireDir)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // ここに来たということは「効果未設定のスキル」として既定の剣気を撃つということ。
        // effects を持つスキルがここに落ちてきたら設定ミスなので大きく報せる。
        PlayerSkillDefinition diag = ResolveActiveSkillDefinition();
        int diagEffects = diag != null && diag.effects != null ? diag.effects.Length : 0;
        if (diagEffects > 0)
        {
            Debug.LogError(
                $"[SkillDiag] 既定の剣気を発射しようとしています: skill='{diag.displayName}' " +
                $"effects={diagEffects} → effects が実行されなかった可能性。", this);
        }
        else
        {
            Debug.Log($"[SkillDiag] FireProjectile(default wave) skill='{diag?.displayName ?? "null"}' effects=0");
        }
#endif
        Vector3 spawnPos = ResolveSpawnWorldPosition(fireDir);
        Quaternion rot = Quaternion.LookRotation(fireDir, Vector3.up);
        PlayerSwordQiProjectile projectile = SpawnProjectile(spawnPos, rot);
        if (projectile == null)
            return;

        projectile.Launch(transform, fireDir, ResolveDamage(), projectileSpeed, projectileLifetimeSeconds);
    }

    Vector3 ResolveSpawnWorldPosition(Vector3 fireDir)
    {
        if (launchAnchor == null)
            return transform.position;

        Vector3 dir = fireDir;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            dir = launchAnchor.forward;
        else
            dir.Normalize();

        Quaternion aimRotation = Quaternion.LookRotation(dir, Vector3.up);
        return launchAnchor.position + aimRotation * spawnLocalOffset;
    }

    PlayerSwordQiProjectile SpawnProjectile(Vector3 spawnPos, Quaternion rot)
    {
        EnsureProjectilePrefab();
        // 未設定時に SwordQiWaveFactory へ落とすのは禁止（無言で別技に化けるため）。
        if (projectilePrefab == null)
        {
            Debug.LogError(
                "[PlayerSwordQiSkill] Projectile Prefab が未設定です。発射を中止しました。", this);
            return null;
        }

        return Instantiate(projectilePrefab, spawnPos, rot);
    }

    void PlayCastVfx(Vector3 fireDir)
    {
        if (launchAnchor == null)
            return;

        if (castSlashVfx != null)
        {
            castSlashVfx.PlayAt(launchAnchor, castVfxLocalOffset, fireDir);
            return;
        }

        if (castVfxPrefab == null)
            return;

        Vector3 dir = fireDir;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            dir = launchAnchor.forward;
        else
            dir.Normalize();

        Quaternion aimRotation = Quaternion.LookRotation(dir, Vector3.up);
        Vector3 pos = launchAnchor.position + aimRotation * castVfxLocalOffset;
        FreeSlashVfxUtility.SpawnSlashEffect(
            castVfxPrefab,
            pos,
            aimRotation,
            castVfxLocalScale,
            castVfxLifetimeSeconds);
    }

    bool armPoseBound;

    void EnsureSkillPlayablePlayer()
    {
        if (skillPlayablePlayer == null)
        {
            skillPlayablePlayer = GetComponent<SkillPlayablePlayer>();
            if (skillPlayablePlayer == null && animator != null && ResolveCastAnimation()?.clip != null)
                skillPlayablePlayer = gameObject.AddComponent<SkillPlayablePlayer>();
        }

        if (skillPlayablePlayer != null && !armPoseBound)
        {
            skillPlayablePlayer.ArmPoseApplied -= OnArmPoseApplied;
            skillPlayablePlayer.ArmPoseApplied += OnArmPoseApplied;
            armPoseBound = true;
        }

        BindSkillSpawnEvents();
    }

    void BindSkillSpawnEvents()
    {
        if (skillPlayablePlayer == null || skillSpawnEventsBound)
            return;

        skillPlayablePlayer.OnSpawnPoint += OnSkillAnimSpawnPoint;
        skillSpawnEventsBound = true;
    }

    void UnbindSkillSpawnEvents()
    {
        if (skillPlayablePlayer == null || !skillSpawnEventsBound)
            return;

        skillPlayablePlayer.OnSpawnPoint -= OnSkillAnimSpawnPoint;
        skillSpawnEventsBound = false;
    }

    /// <summary>
    /// いま解決すべきスキル。詠唱〜発射の間は発動時点のスキルを返す。
    /// （ストック消費で枠から消えても、その発射は最後まで元のスキルとして扱う）
    /// </summary>
    PlayerSkillDefinition ResolveActiveSkillDefinition()
    {
        if (pendingShotDefinition != null)
            return pendingShotDefinition;

        return ResolveSelectedSkillDefinition();
    }

    /// <summary>レジストリの選択枠から引く生の解決。発動判定時に使う。</summary>
    PlayerSkillDefinition ResolveSelectedSkillDefinition()
    {
        if (skillRegistry != null)
            return skillRegistry.GetSelectedWheelSkill();

        return skillDefinition;
    }

    /// <summary>長押しの間は構え、離した瞬間に詠唱を流して撃つ技か（2026-11-04）。</summary>
    static bool UsesCastOnRelease(PlayerSkillDefinition d) =>
        d != null && d.castOnRelease && (d.fireOnRelease || d.holdToChargeStacks)
        && d.holdStanceClip != null && d.castAnimation != null && d.castAnimation.clip != null;

    /// <summary>押した瞬間: 詠唱は流さず、構え（holdStanceClip）へ入る。撃つ動きは離したときに流す。</summary>
    void BeginReleaseStance(PlayerSkillDefinition definition)
    {
        PlayerGameplayGates.RequestCastFacing(0.3f);
        SpawnCastAuraVfx();
        EnsureSkillPlayablePlayer();
        if (skillPlayablePlayer == null)
            return;
        skillPlayablePlayer.UpperBodyOnly = definition.castUpperBodyOnly;
        skillPlayablePlayer.UpperBodyPose = definition.castUpperBodyOnly ? definition.stanceUpperBodyPose : null;
        skillPlayablePlayer.ArmOutwardDegrees = definition.castUpperBodyOnly ? definition.castArmOutwardDegrees : 0f;
        skillPlayablePlayer.PlayStance(definition.holdStanceClip, definition.holdStanceBlendSeconds);
    }

    void PlayCastAnimator()
    {
        // 詠唱から弾が出るまでは、体を前（照準の向き）へ向ける。
        PlayerGameplayGates.RequestCastFacing(Mathf.Max(0.3f, ResolveCastSpawnDelaySeconds() + 0.2f));

        SpawnCastAuraVfx();
        EnsureSkillPlayablePlayer();
        PlayerSkillCastAnimation castAnim = ResolveCastAnimation();

        // 上半身だけの技は、足を普段の移動のまま残す（撃ちながら歩ける）。
        PlayerSkillDefinition castDefinition = pendingShotDefinition != null ? pendingShotDefinition : ResolveActiveSkillDefinition();
        bool upperBodyOnly = castDefinition != null && castDefinition.castUpperBodyOnly;
        if (skillPlayablePlayer != null)
        {
            skillPlayablePlayer.UpperBodyOnly = upperBodyOnly;
            // 上半身だけのとき、マスクで抜ける胴のひねりを戻す（戻さないと体が開いて腕が横へ流れる）。
            skillPlayablePlayer.UpperBodyPose = upperBodyOnly ? castDefinition.castUpperBodyPose : null;
            skillPlayablePlayer.ArmOutwardDegrees = upperBodyOnly ? castDefinition.castArmOutwardDegrees : 0f;
        }

        bool played = PlayerSkillAnimator.PlayCast(animator, castAnim, skillPlayablePlayer);

        // 溜め付きの技は足を止めない。溜めながら回り込む・下がるができないと、
        // 「予兆を見せてから撃つ」が一方的に撃たれるだけの時間になる。
        if (UsesChargedCast(ResolveActiveSkillDefinition()))
            return;

        // 上半身だけの技は、詠唱の間も足を止めない。
        if (played && !upperBodyOnly && (skillPlayablePlayer == null || !skillPlayablePlayer.IsPlaying))
            BeginLegacyCastLocomotionLock(castAnim);
    }

    void SpawnCastAuraVfx()
    {
        ClearCastAuraVfx();

        PlayerSkillDefinition active = ResolveActiveSkillDefinition();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"[SkillDiag] SpawnCastAuraVfx active='{active?.displayName ?? "null"}' " +
                  $"castAura='{(active != null && active.castAuraVfxPrefab != null ? active.castAuraVfxPrefab.name : "null")}'");
#endif
        if (active == null || active.castAuraVfxPrefab == null)
            return;

        Transform anchor = launchAnchor != null ? launchAnchor : transform;
        activeCastAuraVfx = VfxPrefabUtility.Instantiate(active.castAuraVfxPrefab, anchor);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"[SkillDiag] castAura instantiate result='{(activeCastAuraVfx != null ? activeCastAuraVfx.name : "null")}' anchor='{anchor.name}'");
#endif
        if (activeCastAuraVfx == null)
            return;

        activeCastAuraVfx.transform.localPosition = active.castAuraLocalOffset;
        activeCastAuraVfx.transform.localRotation = Quaternion.identity;
    }

    void ClearCastAuraVfx()
    {
        if (activeCastAuraVfx == null)
            return;

        Object.Destroy(activeCastAuraVfx);
        activeCastAuraVfx = null;
    }

    void BeginLegacyCastLocomotionLock(PlayerSkillCastAnimation castAnim)
    {
        StopLegacyCastLocomotionLock();
        legacyCastLocomotionLockRoutine = StartCoroutine(LegacyCastLocomotionLockRoutine(
            ResolveLegacyCastLockSeconds(castAnim)));
    }

    void StopLegacyCastLocomotionLock()
    {
        if (legacyCastLocomotionLockRoutine != null)
        {
            StopCoroutine(legacyCastLocomotionLockRoutine);
            legacyCastLocomotionLockRoutine = null;
        }

        PlayerSkillLocomotionLock.ClearOwner(this);
    }

    IEnumerator LegacyCastLocomotionLockRoutine(float seconds)
    {
        PlayerSkillLocomotionLock.SetLocked(this, true);
        yield return new WaitForSecondsRealtime(Mathf.Max(0.05f, seconds));
        PlayerSkillLocomotionLock.SetLocked(this, false);
        combatGate?.EndSkill();
        legacyCastLocomotionLockRoutine = null;
    }

    static float ResolveLegacyCastLockSeconds(PlayerSkillCastAnimation castAnim)
    {
        if (castAnim == null)
            return 0.5f;

        if (castAnim.clip != null)
            return castAnim.clip.length + Mathf.Max(0f, castAnim.blendDuration) * 2f;

        return Mathf.Max(0.35f, castAnim.crossFadeSeconds + 0.45f);
    }

    PlayerSkillCastAnimation ResolveCastAnimation()
    {
        PlayerSkillDefinition active = ResolveActiveSkillDefinition();
        if (active != null)
            return active.castAnimation;

        return new PlayerSkillCastAnimation
        {
            triggerName = castTriggerName,
            preferDirectCrossFade = false,
        };
    }
}
