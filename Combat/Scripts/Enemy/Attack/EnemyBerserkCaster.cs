using System.Collections;
using UnityEngine;

/// <summary>
/// ボス Banja 用: プレイヤーと交戦したら少し歩いてから「スペルA」(Skill トリガー) を再生し、
/// 詠唱が通ったら自分をバーサーク状態にする。
/// 通常の Banja では m_Enabled=OFF にして無効化し、ボス側だけ有効にする想定。
///
/// <para>
/// <b>前身は Banjaシールドだった。</b>
/// あちらは「被ダメ 50% カット＋怯まない」で、8 秒間ただの壁になるだけだった。
/// プレイヤーにできることが「効果が切れるまで待つ」しかないので、
/// 一番長い時間、一番何も起きない。
/// バーサークは逆に、攻撃力・攻撃速度・移動速度を上げる代わりに<b>多く食らう</b>。
/// 待つフェーズが殴り合いのフェーズに変わる。
/// </para>
///
/// <para>
/// <b>詠唱中だけ奪える。</b>
/// 詠唱の間だけ <see cref="EnemySkillRewardOnDeath.BeginAttack"/> を立てるので、
/// その窓の中でドレインホールを当てればバーサークを奪える。同時に
/// <see cref="OnPlayerAbsorbedMyAttack"/> が呼ばれて<b>詠唱が潰れる</b>。
/// 詠唱が通り切ったあとは ID を落とすので、もう奪えない ―― 殴り合うしかない。
/// これが「壁フェーズ」に対する攻略法になっている。
/// バフを剥がす汎用機構（ディスペル）は作っていない。
/// 発動前に潰す、という一点に絞れば要らないため。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public class EnemyBerserkCaster : MonoBehaviour, IEnemyAbsorbCancelReceiver
{
    [Header("参照（空なら自動取得）")]
    [SerializeField] EnemyEngagementBrain engagementBrain;
    [SerializeField] Animator animator;
    [SerializeField] EnemyCombatVitality vitality;
    [Tooltip("奪取の窓を開けるための参照。空なら自動取得。無ければ奪えないだけで発動はする。")]
    [SerializeField] EnemySkillRewardOnDeath skillReward;
    [Tooltip("突進。空なら自動取得。\n\n"
        + "突進中は詠唱を始めない。これが無いと、ダッシュの真ん中で詠唱トリガーが飛んで"
        + " 走りながら構えるという絵になる。")]
    [SerializeField] EnemyTelegraphedSpinCharge spinCharge;

    [Header("発動タイミング")]
    [Tooltip("交戦開始からこの秒数（Unscaled）だけ歩いてから初回発動する。")]
    [SerializeField, Min(0f)] float walkBeforeCastSeconds = 1.2f;
    [Tooltip("発動後、次に発動できるまでのクールダウン秒。")]
    [SerializeField, Min(0f)] float cooldownSeconds = 18f;
    [Tooltip("Skill トリガーを鳴らしてから効果を適用するまでの秒（アニメ中盤想定）。\n\n"
        + "この長さが<b>そのまま奪取の窓</b>になる。短くすると奪うのがシビアになり、"
        + " 長くすると『詠唱を見てから渦を置けば必ず止まる』になる。"
        + " 0.4 前後で、予兆に気づいていれば間に合う程度。")]
    [SerializeField, Min(0f)] float castEffectDelaySeconds = 0.4f;
    [Tooltip("Animator の発動トリガー名。")]
    [SerializeField] string skillTriggerName = "Skill";

    [Header("奪取")]
    [Tooltip("この詠唱の attackId。EnemySkillRewardOnDeath の Steal Skills に"
        + " 同じ ID で Skill_Berserk を登録しておくと、詠唱中に奪えるようになる。")]
    [SerializeField] string berserkAttackId = "Berserk";
    [Tooltip("詠唱を奪われたとき、頭上に「？」を出す。潰せたことが伝わらないと"
        + " プレイヤーは自分が何をしたのか分からない。")]
    [SerializeField] bool showConfusedMarkOnAbsorb = true;
    [Tooltip("奪われて詠唱が潰れたあと、次に詠唱できるまでの秒。\n\n"
        + " 通常クールダウンをそのまま使うと、潰した見返りが大きすぎて"
        + " ボスが何もしない置物になる。短めにして「潰しても、また来る」にする。")]
    [SerializeField, Min(0f)] float cooldownAfterAbsorbedSeconds = 6f;

    [Header("効果")]
    [Tooltip("効果の継続秒数。")]
    [SerializeField, Min(0f)] float buffDurationSeconds = 8f;
    [Tooltip("攻撃力への加算。")]
    [SerializeField, Min(0f)] float attackBonus = 10f;
    [Tooltip("被ダメージ倍率。1.3 なら 30% 多く食らう。"
        + " ここが 1 だと「硬くて怯まない壁」に逆戻りするので、必ず 1 より大きくすること。")]
    [SerializeField, Range(1f, 3f)] float incomingDamageMultiplier = 1.3f;
    [Tooltip("効果中、メッシュを赤く発光させる。")]
    [SerializeField] bool enableGlow = true;

    [Header("息切れ（狂化が切れた直後の大きな隙）")]
    [Tooltip("狂化が切れたあと、その場で動けない秒数。0 で無し。\n"
        + "狂化を『しのいだ見返り』。ここで奪う・殴る・魔法を撃つ。")]
    [SerializeField, Min(0f)] float exhaustSeconds = 2.5f;
    [Tooltip("息切れの間に再生する Animator ステート（Base Layer）。空なら姿勢はそのまま。")]
    [SerializeField] string exhaustStateName = "Exhausted";
    [Tooltip("息切れが終わって戻すステート。")]
    [SerializeField] string exhaustExitStateName = "Idle";
    [SerializeField] AudioClip[] exhaustSfxClips;
    [SerializeField, Range(0f, 1f)] float exhaustSfxVolume = 0.8f;

    [Header("演出: 腹のオーラ VFX")]
    [SerializeField] GameObject buffAuraPrefab;
    [SerializeField] Vector3 buffAuraLocalOffset = new Vector3(0f, 1f, 0f);

    [Header("演出: 頭上マーク")]
    [SerializeField] Texture2D overheadMarkTexture;
    [SerializeField] float overheadMarkHeight = 2.1f;
    [SerializeField, Min(0.01f)] float overheadMarkSize = 0.7f;

    EnemyMagicGuardStance magicGuard;
    IEnemyEngagementSource _engagementSource;
    float _engagedSinceUnscaled = float.NaN;
    float _nextCastAllowedUnscaled;
    bool _casting;
    Coroutine _castRoutine;
    Coroutine _exhaustRoutine;
    bool _exhausted;

    /// <summary>狂化が切れた直後の息切れ中か（動かない・構えない・魔法が通る）。</summary>
    public bool IsExhausted => _exhausted;

    /// <summary>詠唱中（＝奪える窓が開いている）か。</summary>
    public bool IsCasting => _casting;

    void Awake()
    {
        if (engagementBrain == null)
            engagementBrain = this.GetComponentOrNull<EnemyEngagementBrain>() ?? GetComponentInChildren<EnemyEngagementBrain>(true);
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (vitality == null)
            vitality = this.GetComponentOrNull<EnemyCombatVitality>() ?? GetComponentInChildren<EnemyCombatVitality>(true);
        if (skillReward == null)
            skillReward = EnemySkillRewardOnDeath.FindOn(transform);
        if (spinCharge == null)
            spinCharge = GetComponent<EnemyTelegraphedSpinCharge>();
        magicGuard = GetComponent<EnemyMagicGuardStance>();
    }

    void OnDisable()
    {
        _exhausted = false;
        _exhaustRoutine = null;
        _engagedSinceUnscaled = float.NaN;
        EndCastWindow();
        _casting = false;
        _castRoutine = null;
    }

    void Update()
    {
        if (_casting || _exhausted)
            return;

        if (vitality != null && (vitality.IsDead || vitality.IsStunned))
        {
            _engagedSinceUnscaled = float.NaN;
            return;
        }

        if (_engagementSource == null && engagementBrain == null)
            _engagementSource = GetComponent<IEnemyEngagementSource>();
        bool engaged = engagementBrain != null
            ? engagementBrain.IsEngagement
            : _engagementSource != null && _engagementSource.IsEngagedWithPlayer;
        if (!engaged)
        {
            _engagedSinceUnscaled = float.NaN;
            return;
        }

        float now = Time.unscaledTime;
        if (float.IsNaN(_engagedSinceUnscaled))
            _engagedSinceUnscaled = now;

        if (now < _engagedSinceUnscaled + walkBeforeCastSeconds)
            return;
        if (now < _nextCastAllowedUnscaled)
            return;

        // 攻撃モーション中はスキルで中断しないよう、攻撃が終わってから発動する。
        if (IsPlayingAttackAnimation())
            return;

        // 突進の最中も同じ。溜め・ダッシュ・硬直のどこで割り込んでも、
        // 走りながら構えるちぐはぐな絵になる。
        if (spinCharge != null && spinCharge.IsBusy)
            return;

        // 構えている間も詠唱しない。構えは「離れて魔法を撃つ相手」への答えで、
        // 狂化は斬り合いの中で使う技 ―― 同時に出すと、どちらの問いか読めなくなる。
        if (magicGuard != null && magicGuard.IsGuarding)
            return;

        BeginCast();
    }

    void BeginCast()
    {
        _casting = true;
        _nextCastAllowedUnscaled = Time.unscaledTime + cooldownSeconds;

        if (animator != null && HasTrigger(animator, skillTriggerName))
        {
            animator.ResetTrigger(skillTriggerName);
            animator.SetTrigger(skillTriggerName);
        }

        // ここから効果適用までが奪取の窓。
        // BeginAttack は ActiveAttackId を立てると同時に、
        // Skill_Berserk の carriesMagic を見て吸引シャードの予兆も出す。
        // 予兆が出ないと「今なら奪える」が読めないので、この2つは必ず同時に始める。
        if (skillReward != null && !string.IsNullOrEmpty(berserkAttackId))
            skillReward.BeginAttack(berserkAttackId);

        _castRoutine = StartCoroutine(CoApplyAfterDelay());
    }

    IEnumerator CoApplyAfterDelay()
    {
        if (castEffectDelaySeconds > 0f)
            yield return new WaitForSecondsRealtime(castEffectDelaySeconds);

        // 窓を閉じてから効果を出す。順序が逆だと、
        // バフが乗った1フレームのあいだにまだ奪えてしまう。
        EndCastWindow();

        // 待機中に死亡・無効化されたら効果は出さない。
        if (this != null && isActiveAndEnabled && (vitality == null || !vitality.IsDead))
            ApplyBerserk();

        _casting = false;
        _castRoutine = null;
    }

    /// <summary>
    /// 詠唱中に吸収（奪取）された。<b>発動前なのでバフは出さずに潰す。</b>
    ///
    /// 奪取そのものは既に済んでいる ―― <see cref="EnemyAbsorbCancelDispatcher"/> は
    /// スキル奪取の購読より後に呼ばれるので、ここで ID を消しても手遅れにならない。
    /// </summary>
    public void OnPlayerAbsorbedMyAttack(in EnemyAbsorbCancelInfo info)
    {
        if (!_casting)
            return;

        // 別の攻撃を吸われただけなら詠唱は畳まない。
        // ID 不明（近接など）のときは自分の詠唱と見なさない ―― 素振りを吸っただけで
        // 詠唱が消えると、渦を置いておくだけでボスが何もできなくなる。
        if (string.IsNullOrEmpty(info.AttackId)
            || !string.Equals(info.AttackId, berserkAttackId, System.StringComparison.Ordinal))
        {
            return;
        }

        if (_castRoutine != null)
        {
            StopCoroutine(_castRoutine);
            _castRoutine = null;
        }

        EndCastWindow();
        _casting = false;

        // 潰した見返りは「今回の発動が消える」までにして、恒久的に封じさせない。
        _nextCastAllowedUnscaled = Time.unscaledTime + cooldownAfterAbsorbedSeconds;

        if (showConfusedMarkOnAbsorb)
            EnemyAbsorbCancelUtility.ShowConfusedMark(EnemyAbsorbCancelUtility.ResolveSingleEnemyRoot(transform));
    }

    /// <summary>奪取の窓を閉じる（予兆も止まる）。二重に呼んでも安全。</summary>
    void EndCastWindow()
    {
        if (skillReward == null || string.IsNullOrEmpty(berserkAttackId))
            return;

        skillReward.EndAttack(berserkAttackId);
    }

    void ApplyBerserk()
    {
        if (buffDurationSeconds <= 0f)
            return;

        // 怯み（のけぞり）無効。ダウンは通常どおり発生してよい ――
        // 全部無効にすると、こちらの攻撃が当たっている手応えまで消える。
        if (vitality != null)
            vitality.SuppressStunFor(buffDurationSeconds);

        // 攻撃力アップと被ダメージ増。プレイヤー側と同じ BerserkState を使う。
        BerserkState berserk = BerserkState.ResolveOn(gameObject);
        berserk?.Begin(buffDurationSeconds, incomingDamageMultiplier, attackBonus);

        if (enableGlow)
        {
            PlayerBerserkGlow glow =
                this.GetComponentOrNull<PlayerBerserkGlow>()
                ?? gameObject.AddComponent<PlayerBerserkGlow>();
            glow.Activate(buffDurationSeconds);
        }

        SpawnBuffAura();
        SpawnOverheadMark();

        if (exhaustSeconds > 0f)
        {
            if (_exhaustRoutine != null) StopCoroutine(_exhaustRoutine);
            _exhaustRoutine = StartCoroutine(CoExhaustAfterBuff());
        }
    }

    IEnumerator CoExhaustAfterBuff()
    {
        yield return new WaitForSeconds(buffDurationSeconds);
        if (vitality != null && vitality.IsDead) { _exhaustRoutine = null; yield break; }

        // 振りの途中で息切れに入ると、振りが消えて当たりだけ残る。振り終わるまで待つ
        IEnemyAttackBusySource busy = GetComponent<IEnemyAttackBusySource>();
        float waited = 0f;
        while (busy != null && busy.IsAttackBusy && waited < 3f)
        {
            waited += Time.deltaTime;
            yield return null;
        }

        _exhausted = true;
        if (animator != null && animator.isActiveAndEnabled && !string.IsNullOrEmpty(exhaustStateName)
            && animator.HasState(0, Animator.StringToHash(exhaustStateName)))
            animator.CrossFadeInFixedTime(exhaustStateName, 0.15f, 0);
        if (exhaustSfxClips != null && exhaustSfxClips.Length > 0)
        {
            AudioClip c = exhaustSfxClips[Random.Range(0, exhaustSfxClips.Length)];
            if (c != null) GameSfx.PlayAtPoint(c, transform.position + Vector3.up, exhaustSfxVolume);
        }

        float t = 0f;
        while (t < exhaustSeconds)
        {
            if (vitality != null && vitality.IsDead) break;
            t += Time.deltaTime;
            yield return null;
        }

        _exhausted = false;
        _exhaustRoutine = null;
        if (animator != null && animator.isActiveAndEnabled && !string.IsNullOrEmpty(exhaustExitStateName)
            && (vitality == null || !vitality.IsDead)
            && animator.HasState(0, Animator.StringToHash(exhaustExitStateName)))
            animator.CrossFadeInFixedTime(exhaustExitStateName, 0.25f, 0);
    }

    void SpawnBuffAura()
    {
        if (buffAuraPrefab == null)
            return;

        GameObject aura = VfxPrefabUtility.Instantiate(buffAuraPrefab, transform);
        if (aura == null)
            return;

        aura.transform.localPosition = buffAuraLocalOffset;
        aura.transform.localRotation = Quaternion.identity;
        Object.Destroy(aura, buffDurationSeconds);
    }

    void SpawnOverheadMark()
    {
        if (overheadMarkTexture == null)
            return;

        BuffOverheadBillboard.Spawn(
            transform,
            overheadMarkTexture,
            overheadMarkHeight,
            overheadMarkSize,
            buffDurationSeconds);
    }

    bool IsPlayingAttackAnimation()
    {
        if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
            return false;
        if (animator.layerCount <= 0)
            return false;

        if (ClipsLookLikeAttack(animator.GetCurrentAnimatorClipInfo(0)))
            return true;
        if (animator.IsInTransition(0) && ClipsLookLikeAttack(animator.GetNextAnimatorClipInfo(0)))
            return true;
        return false;
    }

    static bool ClipsLookLikeAttack(AnimatorClipInfo[] clips)
    {
        if (clips == null)
            return false;
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip c = clips[i].clip;
            if (c == null)
                continue;
            string n = c.name ?? string.Empty;
            if (n.IndexOf("spell", System.StringComparison.OrdinalIgnoreCase) >= 0)
                continue;
            if (n.IndexOf("skill", System.StringComparison.OrdinalIgnoreCase) >= 0)
                continue;
            if (n.IndexOf("attack", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (n.IndexOf("bow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    static bool HasTrigger(Animator anim, string triggerName)
    {
        if (anim == null || anim.runtimeAnimatorController == null || string.IsNullOrEmpty(triggerName))
            return false;

        foreach (AnimatorControllerParameter p in anim.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == triggerName)
                return true;
        }

        return false;
    }
}
