using System.Collections;
using UnityEngine;

/// <summary>
/// 武器の持ち替え（キーボード Q／パッド十字左）。手の武器と控えの武器を入れ替える。
///
/// <para>
/// 押すと上半身だけ「肩越しに背中へ手を回す → 前へ抜き出す」モーション（Animator の WeaponSwap レイヤー）を再生し、
/// 手が背中に回った瞬間に武器が入れ替わる。持ち替え音は押した瞬間に 1 つ鳴らし、その山が入れ替わる瞬間に来るようにしてある。
/// 入れ替わった後は攻撃・回避・被弾でモーションを打ち切れる（武器はもう替わっているので取りこぼさない）。
/// </para>
/// <para>
/// 体が空いていないとき（攻撃・回避・スキル・被弾・ダウン・演出など）は持ち替えない。
/// 判定は <see cref="PlayerGameplayGates.GetBodyActionBlock"/> に寄せてあり、アイテム使用と同じ条件。
/// 攻撃中などで断られた入力は少しの間だけ覚えておき、体が空いた瞬間に持ち替える。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public class PlayerWeaponSwapInput : MonoBehaviour
{
    [Tooltip("持ち替えた直後、次の持ち替えを受け付けない秒数（連打で見た目が暴れないように）")]
    [SerializeField, Min(0f)] float swapCooldownSeconds = 0.25f;

    [Tooltip("攻撃中などで断られた入力を覚えておく上限秒数。攻撃の後隙が終わった瞬間に持ち替わる。0 で先行入力なし")]
    [SerializeField, Min(0f)] float bufferedInputSeconds = 1f;

    [Header("モーション")]
    [SerializeField] Animator animator;
    [SerializeField] string swapLayerName = "WeaponSwap";
    [SerializeField] string swapStateName = "WeaponSwap";
    [Tooltip("押してから武器が入れ替わるまでの秒数（手が背中に回った瞬間）")]
    [SerializeField, Min(0f)] float commitDelaySeconds = 0.12f;
    [Tooltip("モーション全体の秒数。クリップ長に合わせる")]
    [SerializeField, Min(0.05f)] float motionSeconds = 0.46f;
    [SerializeField, Min(0.001f)] float layerFadeInSeconds = 0.05f;
    [SerializeField, Min(0.001f)] float layerFadeOutSeconds = 0.1f;
    [Tooltip("攻撃などで打ち切ったときのフェード秒数")]
    [SerializeField, Min(0.001f)] float interruptFadeOutSeconds = 0.05f;

    [Header("新しい武器の出現")]
    [Tooltip("入れ替わった瞬間、武器を小さい状態から膨らませて出す")]
    [SerializeField, Range(0.1f, 1f)] float popStartScale = 0.55f;
    [SerializeField, Min(0.01f)] float popSeconds = 0.16f;
    [SerializeField, Range(0f, 0.3f)] float popOvershoot = 0.08f;

    [Header("音")]
    [Tooltip("押した瞬間に鳴らす持ち替え音。山（シャリン）が武器の入れ替わる瞬間に来るよう作ってある")]
    [SerializeField] AudioClip stowClip;
    [SerializeField, Range(0f, 2f)] float stowVolume = 0.7f;
    [Tooltip("入れ替わった瞬間に重ねる音（任意・空なら鳴らさない）。複数あればランダム")]
    [SerializeField] AudioClip[] drawClips;
    [SerializeField, Range(0f, 2f)] float drawVolume = 0.85f;
    [SerializeField, Range(0f, 0.3f)] float pitchJitter = 0.05f;

    /// <summary>持ち替えモーションの最中か。</summary>
    public static bool IsSwapMotionActive { get; private set; }

    float _cooldownUntilUnscaled;
    float _bufferedUntilUnscaled = float.NegativeInfinity;
    int _layerIndex = -1;
    /// <summary>演出から呼ばれた持ち替え（操作ロック中）。入力モードによる打ち切りを見ない。</summary>
    bool _forced;
    int _stateHash;
    Coroutine _routine;

    void Awake()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);
        _stateHash = Animator.StringToHash(swapStateName);
        ResolveLayer();
    }

    void OnDisable()
    {
        _forced = false;
        _bufferedUntilUnscaled = float.NegativeInfinity;
        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }

        ClearMotionState();
        SetLayerWeight(0f);
    }

    void ResolveLayer()
    {
        _layerIndex = -1;
        if (animator == null || string.IsNullOrEmpty(swapLayerName))
            return;

        _layerIndex = animator.GetLayerIndex(swapLayerName);
        if (_layerIndex < 0)
            Debug.LogWarning("[PlayerWeaponSwapInput] Animator にレイヤー '" + swapLayerName + "' がありません。モーション無しで持ち替えます。", this);
    }

    void Update()
    {
        if (ProjectInputActions.WasPressedThisFrame(ProjectInputActions.WeaponSwap))
        {
            // 杭を構えていたら、しまうだけ（武器は持ち替えない。2026-11-09）
            if (PlayerHeldStakeVisual.TryPutAwayFromSwap())
                return;
            if (!TrySwapNow(out PlayerGameplayGates.BodyActionBlock block)
                && block == PlayerGameplayGates.BodyActionBlock.Busy)
                _bufferedUntilUnscaled = Time.unscaledTime + bufferedInputSeconds;
            return;
        }

        if (Time.unscaledTime > _bufferedUntilUnscaled)
            return;

        if (TrySwapNow(out PlayerGameplayGates.BodyActionBlock pending))
        {
            _bufferedUntilUnscaled = float.NegativeInfinity;
            return;
        }

        // 攻撃が終わる前に吹っ飛ばされた等、覚えておく理由が無くなったら捨てる。
        if (pending != PlayerGameplayGates.BodyActionBlock.Busy)
            _bufferedUntilUnscaled = float.NegativeInfinity;
    }

    /// <summary>今すぐ持ち替えを始める。できなければ false と、止めている理由を返す。</summary>
    public bool TrySwapNow(out PlayerGameplayGates.BodyActionBlock block)
    {
        block = PlayerGameplayGates.BodyActionBlock.None;

        // メニュー・会話・持ち物を開いている間はゲーム操作として受けない（持ち物画面ではクリックで入れ替えられる）。
        if (!PlayerInputModeState.AllowsCombatInput)
        {
            block = PlayerGameplayGates.BodyActionBlock.Presentation;
            return false;
        }

        block = PlayerGameplayGates.GetBodyActionBlock();
        if (block != PlayerGameplayGates.BodyActionBlock.None)
            return false;

        // 持ち替えの最中・直後の押下は先行入力として扱う。
        if (IsSwapMotionActive || Time.unscaledTime < _cooldownUntilUnscaled)
        {
            block = PlayerGameplayGates.BodyActionBlock.Busy;
            return false;
        }

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null || !box.CanSwapActiveAndReserveWeapon())
            return false;

        _cooldownUntilUnscaled = Time.unscaledTime + swapCooldownSeconds;
        _routine = StartCoroutine(CoSwap(box));
        return true;
    }

    /// <summary>
    /// 演出から持ち替えを始める（開始時に背中の鉄剣を抜くとき）。操作ロック中でも動く。
    /// 死亡中・持ち替え中・持ち替える物が無いときは false。
    /// </summary>
    public bool TryForceDraw()
    {
        if (IsSwapMotionActive || _routine != null)
            return false;

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null || !box.CanSwapActiveAndReserveWeapon())
            return false;

        _forced = true;
        _cooldownUntilUnscaled = Time.unscaledTime + swapCooldownSeconds;
        _routine = StartCoroutine(CoSwap(box));
        return true;
    }

    IEnumerator CoSwap(ItemBox box)
    {
        IsSwapMotionActive = true;
        PlayerGameplayGates.WeaponSwapCommitPending = true;
        bool committed = false;

        PlaySfx(stowClip, stowVolume);
        bool hasMotion = BeginMotion();

        float elapsed = 0f;
        float weight = 0f;
        bool interrupted = false;

        while (elapsed < motionSeconds)
        {
            // Animator と同じく時間の流れ（ヒットストップ・スロー）に従う。
            float dt = Time.deltaTime;
            elapsed += dt;

            if (!committed && elapsed >= commitDelaySeconds)
            {
                committed = true;
                Commit(box);
            }

            if (!_forced && ShouldInterrupt())
            {
                interrupted = true;
                break;
            }

            if (hasMotion)
            {
                float fadeOutStart = motionSeconds - layerFadeOutSeconds;
                float target = elapsed < fadeOutStart ? 1f : Mathf.Clamp01((motionSeconds - elapsed) / layerFadeOutSeconds);
                weight = elapsed < fadeOutStart
                    ? Mathf.MoveTowards(weight, 1f, dt / layerFadeInSeconds)
                    : Mathf.Min(weight, target);
                SetLayerWeight(weight);
            }

            yield return null;
        }

        // 打ち切られても、押した持ち替え自体は取りこぼさない。
        if (!committed)
            Commit(box);

        if (hasMotion && interrupted)
        {
            while (weight > 0f)
            {
                weight = Mathf.MoveTowards(weight, 0f, Time.unscaledDeltaTime / interruptFadeOutSeconds);
                SetLayerWeight(weight);
                yield return null;
            }
        }

        SetLayerWeight(0f);
        ClearMotionState();
        _forced = false;
        _routine = null;
    }

    void Commit(ItemBox box)
    {
        PlayerGameplayGates.WeaponSwapCommitPending = false;
        if (box == null || !box.SwapActiveAndReserveWeapon())
            return;

        PlaySfx(PickDrawClip(), drawVolume);

        PlayerEquipmentSync sync = PlayerEquipmentSync.Instance;
        GameObject visual = sync != null ? sync.ActiveWeaponVisual : null;
        if (visual != null)
            StartCoroutine(CoPop(visual.transform));
    }

    /// <summary>攻撃・回避・被弾・死亡・スキルが始まったら、持ち替えモーションは譲る。</summary>
    static bool ShouldInterrupt() =>
        SimpleSwordAttack.IsAttackMotionActive
        || PlayerGameplayGates.DodgeLockActive
        || PlayerGameplayGates.KnockbackLockActive
        || PlayerGameplayGates.SkillLocomotionLockActive
        || PlayerPlungeAttack.IsPlungeActive
        || !PlayerInputModeState.IsGameplay;

    bool BeginMotion()
    {
        if (animator == null)
            return false;
        if (_layerIndex < 0 || _layerIndex >= animator.layerCount)
            ResolveLayer();
        if (_layerIndex < 0)
            return false;

        animator.Play(_stateHash, _layerIndex, 0f);
        return true;
    }

    void SetLayerWeight(float w)
    {
        if (animator != null && _layerIndex >= 0 && _layerIndex < animator.layerCount)
            animator.SetLayerWeight(_layerIndex, w);
    }

    static void ClearMotionState()
    {
        IsSwapMotionActive = false;
        PlayerGameplayGates.WeaponSwapCommitPending = false;
    }

    IEnumerator CoPop(Transform target)
    {
        Vector3 finalScale = target.localScale;
        float t = 0f;
        while (t < popSeconds && target != null)
        {
            t += Time.deltaTime;
            float n = Mathf.Clamp01(t / popSeconds);
            // 0 → 行き過ぎ → 1。最後は必ず元の大きさに戻す。
            float eased = 1f - Mathf.Pow(1f - n, 3f);
            float overshoot = Mathf.Sin(n * Mathf.PI) * popOvershoot;
            float s = Mathf.LerpUnclamped(popStartScale, 1f, eased) + overshoot;
            target.localScale = finalScale * s;
            yield return null;
        }

        if (target != null)
            target.localScale = finalScale;
    }

    /// <summary>
    /// 演出用: 持ち替えのモーション（手が背中へ回る）と音だけを使って、武器を収める／抜く（2026-10-17 取得演出）。
    /// 武器の入れ替えはしない。実時間で進む（世界の時間を止めた演出の中で使う）。
    /// </summary>
    public IEnumerator CoCinematicStow(GameObject weaponRoot, bool stow)
    {
        PlaySfx(stow ? stowClip : PickDrawClip(), stow ? stowVolume : drawVolume);
        bool hasMotion = BeginMotion();
        float e = 0f, w = 0f;
        bool done = false;
        while (e < motionSeconds)
        {
            float dt = Time.unscaledDeltaTime;
            e += dt;
            if (!done && e >= commitDelaySeconds)
            {
                done = true;
                if (weaponRoot != null)
                {
                    weaponRoot.SetActive(!stow);
                    if (!stow)
                        StartCoroutine(CoPopUnscaled(weaponRoot.transform));
                }
            }
            if (hasMotion)
            {
                float fadeOutStart = motionSeconds - layerFadeOutSeconds;
                w = e < fadeOutStart
                    ? Mathf.MoveTowards(w, 1f, dt / layerFadeInSeconds)
                    : Mathf.Min(w, Mathf.Clamp01((motionSeconds - e) / layerFadeOutSeconds));
                SetLayerWeight(w);
            }
            yield return null;
        }
        if (!done && weaponRoot != null)
            weaponRoot.SetActive(!stow);
        SetLayerWeight(0f);
    }

    IEnumerator CoPopUnscaled(Transform target)
    {
        Vector3 finalScale = target.localScale;
        float t = 0f;
        while (t < popSeconds && target != null)
        {
            t += Time.unscaledDeltaTime;
            float n = Mathf.Clamp01(t / popSeconds);
            float eased = 1f - Mathf.Pow(1f - n, 3f);
            float overshoot = Mathf.Sin(n * Mathf.PI) * popOvershoot;
            target.localScale = finalScale * (Mathf.LerpUnclamped(popStartScale, 1f, eased) + overshoot);
            yield return null;
        }
        if (target != null)
            target.localScale = finalScale;
    }

    AudioClip PickDrawClip()
    {
        if (drawClips == null || drawClips.Length == 0)
            return null;
        return drawClips[Random.Range(0, drawClips.Length)];
    }

    void PlaySfx(AudioClip clip, float volume)
    {
        if (clip == null)
            return;
        float pitch = 1f + Random.Range(-pitchJitter, pitchJitter);
        GameSfx.PlayAtPoint(clip, transform.position + Vector3.up * 1.2f, volume, pitch);
    }
}
