using UnityEngine;
using System.Collections;

/// <summary>
/// Health の OnDeath を受けて、Animator の Death モーションを再生する。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Health))]
public class PlayerDeathAnimationOnHealthZero : MonoBehaviour
{
    [SerializeField] Animator animator;
    [SerializeField] string deathTriggerName = "Death";
    [SerializeField] string deathStateName = "Death";
    [SerializeField, Min(0f)] float crossFadeSeconds = 0.05f;
    [SerializeField] int animatorLayer = 0;
    [Header("Death Ground Align")]
    [SerializeField] bool alignToGroundOnceAfterDeath = true;
    [SerializeField, Min(0f)] float alignDelaySeconds = 0.1f;
    [SerializeField] float extraGroundOffsetY = 0f;
    [SerializeField, Min(0.1f)] float maxAlignMoveDistance = 1.0f;    [Header("Revive Animation（復活アイテム）")]
    [Tooltip("死亡モーションをここまで見せてから起き上がりへ移る（秒）。")]
    [SerializeField, Min(0f)] float deathHoldBeforeReviveSeconds = 1.7f;
    [SerializeField] string reviveTriggerName = "Revive";
    [Tooltip("起き上がりクリップ名。長さから操作ロック時間を自動算出する。")]
    [SerializeField] string reviveClipName = "hero_revive";
    [Tooltip("0 より大きいとき、クリップ長ではなくこの秒数だけ操作を止める。")]
    [SerializeField, Min(0f)] float reviveLockSecondsOverride = 0f;
    [Tooltip("起き上がりクリップが見つからないときのロック秒数。")]
    [SerializeField, Min(0f)] float reviveLockFallbackSeconds = 2.4f;


    [Header("倒れる前のよろけ")]
    [Tooltip("致命の一撃のあと、倒れるまでによろける秒数。0 で従来どおり即座に倒れる。\n"
        + "ヒットストップ中は時間が止まるので、実際の見た目はこれより少し長い。")]
    [SerializeField, Min(0f)] float staggerBeforeDeathSeconds = 0.45f;
    [Tooltip("よろけに使う Animator ステート名。")]
    [SerializeField] string staggerStateName = "Stun";
    [Tooltip("よろけクリップのどこから再生するか。")]
    [SerializeField, Range(0f, 0.5f)] float staggerEntryNormalizedTime = 0.1f;

    Health health;
    bool deathPlayed;    bool reviveSequenceRunning;
    Coroutine reviveSequence;

    CharacterController characterController;
    MonoBehaviour playerControllerBehaviour;
    SimpleSwordAttack swordAttack;

    void Awake()
    {
        health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>(true);
        Transform root = transform.root;

        if (animator == null)
            animator = root.GetComponentOrNull<Animator>() ?? root.GetComponentInChildren<Animator>(true);
        if (characterController == null)
            characterController = root.GetComponentOrNull<CharacterController>() ?? root.GetComponentInChildren<CharacterController>(true);
        if (playerControllerBehaviour == null)
            playerControllerBehaviour = root.GetComponent<SimplePlayerController>() as MonoBehaviour;
        swordAttack = root.GetComponentOrNull<SimpleSwordAttack>() ?? root.GetComponentInChildren<SimpleSwordAttack>(true);
    }

    void OnEnable()
    {
        if (health != null)
        {
            health.OnDeath.RemoveListener(HandleDeath);
            health.OnDeath.AddListener(HandleDeath);
            health.OnRevive.RemoveListener(HandleRevive);
            health.OnRevive.AddListener(HandleRevive);
        }

        // Revive が OnRevive より先に済んだ／購読が外れたなどで「HPは生きているのに操作が死んだまま」を直す
        if (health != null && !health.IsDead && deathPlayed)
            HandleRevive();
    }

    void OnDisable()
    {
        if (health != null)
        {
            health.OnDeath.RemoveListener(HandleDeath);
            health.OnRevive.RemoveListener(HandleRevive);
        }

        // 演出途中で無効化されても「操作できないまま」にならないように戻す。
        if (reviveSequenceRunning)
        {
            reviveSequenceRunning = false;
            reviveSequence = null;
            RestorePlayerControl();
        }
    }

    void HandleDeath()
    {
        if (deathPlayed)
            return;

        deathPlayed = true;
        // Animator が無い／無効でも入力と移動は止める（従来は return して動けるままになっていた）。
        DisablePlayerControlOnly();

        if (animator == null || !animator.isActiveAndEnabled)
            animator = transform.root.GetComponentOrNull<Animator>() ?? transform.root.GetComponentInChildren<Animator>(true);

        // よろけてから倒れる。ここを飛ばすと立ったまま急に倒れるので、
        // 何にやられたのか読む前に画面が終わってしまう。
        StartCoroutine(CoStaggerThenDeath());
    }

    /// <summary>
    /// よろけてから倒れる。カービィが死ぬ前にふらつくのと同じ一拍。
    ///
    /// <para>
    /// 待ちは <c>WaitForSeconds</c>（スケール時間）。致命の一撃には最大のヒットストップが
    /// 掛かっているので、止まっている間はよろけの絵で固まり、明けてから倒れ始める。
    /// </para>
    /// </summary>
    IEnumerator CoStaggerThenDeath()
    {
        float stagger = Mathf.Max(0f, staggerBeforeDeathSeconds);
        if (stagger > 0f && TryPlayStateInstant(staggerStateName, staggerEntryNormalizedTime))
            yield return new WaitForSeconds(stagger);

        PlayDeathState();

        if (alignToGroundOnceAfterDeath)
            yield return CoAlignToGroundOnce();
    }

    /// <summary>遷移時間ゼロでステートへ飛ばし、その姿勢をこのフレームのうちに確定させる。</summary>
    bool TryPlayStateInstant(string stateName, float normalizedTime)
    {
        if (string.IsNullOrEmpty(stateName))
            return false;
        if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
            return false;

        int layer = Mathf.Clamp(animatorLayer, 0, Mathf.Max(0, animator.layerCount - 1));
        int hash = Animator.StringToHash(stateName);
        if (!animator.HasState(layer, hash))
            return false;

        animator.Play(hash, layer, Mathf.Clamp01(normalizedTime));
        animator.Update(0f);
        return true;
    }

    void PlayDeathState()
    {
        if (animator == null || !animator.isActiveAndEnabled)
            animator = transform.root.GetComponentOrNull<Animator>() ?? transform.root.GetComponentInChildren<Animator>(true);

        if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
            return;

        int layer = Mathf.Clamp(animatorLayer, 0, Mathf.Max(0, animator.layerCount - 1));
        int stateHash = Animator.StringToHash(deathStateName);

        // hero_hit（よろけ）から倒れるモーションへ、のけぞりを流したまま溶かす。
        // ステートへ直接 CrossFade できたときはトリガを投げない。
        // 投げると AnyState -> Death（0.03 秒）が次のフレームで割り込み、溶かしが一瞬で切れる。
        if (!string.IsNullOrEmpty(deathStateName) && animator.HasState(layer, stateHash))
        {
            animator.CrossFadeInFixedTime(stateHash, crossFadeSeconds, layer, 0f);
            return;
        }

        if (!string.IsNullOrEmpty(deathTriggerName))
            animator.SetTrigger(deathTriggerName);
    }

    void HandleRevive()
    {
        deathPlayed = false;

        // 復活アイテムの演出中はここで戻さない。
        // ここで Rebind すると起き上がりモーションが初期ステートへ飛んで潰れる。
        if (reviveSequenceRunning)
            return;

        RestorePlayerControl();
        RebindAnimator();
    }

    void RestorePlayerControl()
    {
        if (playerControllerBehaviour != null)
            playerControllerBehaviour.enabled = true;

        if (characterController != null)
            characterController.enabled = true;

        if (swordAttack != null)
            swordAttack.enabled = true;

        SimplePlayerController spc = playerControllerBehaviour as SimplePlayerController;
        if (spc != null)
            spc.ResetMovementHarnessAfterRevive();
    }

    void RebindAnimator()
    {
        if (animator != null && animator.runtimeAnimatorController != null && animator.isActiveAndEnabled)
        {
            animator.Rebind();
            animator.Update(0f);
        }
    }

        /// <summary>死亡モーションを見せる秒数（起き上がりまでの間）。演出の尺合わせに使う。</summary>
    public float DeathHoldBeforeReviveSeconds => deathHoldBeforeReviveSeconds;

/// <summary>復活演出を再生中か。</summary>
    public bool IsReviveSequenceRunning => reviveSequenceRunning;

    /// <summary>
    /// 復活アイテム用の演出。死亡モーションを見せてから起き上がりモーションへ繋ぐ。
    /// <paramref name="applyRevive"/> は起き上がり開始の瞬間に呼ばれる（HP 回復・VFX など）。
    /// </summary>
    /// <returns>演出を開始できたら true。false なら呼び出し側が即時復活させる。</returns>
    /// <summary>
    /// 復活アイテム用の演出。死亡モーションを見せてから起き上がりモーションへ繋ぐ。
    /// <paramref name="applyRevive"/> は起き上がり開始の瞬間に呼ばれ、
    /// 引数には「この後操作できない秒数（起き上がりモーション長）」が入る。
    /// </summary>
    /// <returns>演出を開始できたら true。false なら呼び出し側が即時復活させる。</returns>
    public bool TryPlayReviveSequence(System.Action<float> applyRevive)
    {
        if (!isActiveAndEnabled || reviveSequenceRunning)
            return false;

        reviveSequence = StartCoroutine(CoReviveSequence(applyRevive));
        return true;
    }

    IEnumerator CoReviveSequence(System.Action<float> applyRevive)
    {
        reviveSequenceRunning = true;

        // 1) 死亡モーション（OnDeath で既に再生済み）を最後まで見せる。
        if (deathHoldBeforeReviveSeconds > 0f)
            yield return new WaitForSeconds(deathHoldBeforeReviveSeconds + Mathf.Max(0f, staggerBeforeDeathSeconds));

        if (animator == null || !animator.isActiveAndEnabled)
            animator = transform.root.GetComponentOrNull<Animator>() ?? transform.root.GetComponentInChildren<Animator>(true);

        bool animatorReady = animator != null
            && animator.isActiveAndEnabled
            && animator.runtimeAnimatorController != null;

        float lockSeconds = reviveLockSecondsOverride > 0f
            ? reviveLockSecondsOverride
            : (animatorReady ? ResolveReviveClipLength() : reviveLockFallbackSeconds);

                // Death ステートは CrossFade で入るため、SetTrigger(Death) が遷移に消費されずに残る。
        // そのまま起き上がると AnyState -> Death が再発火して倒れ直すので、ここで破棄する。
        if (animatorReady && !string.IsNullOrEmpty(deathTriggerName))
            animator.ResetTrigger(deathTriggerName);

// 2) 起き上がりモーションを開始。
        if (animatorReady && !string.IsNullOrEmpty(reviveTriggerName))
            animator.SetTrigger(reviveTriggerName);

        // 3) HP 回復と演出。OnRevive 経由で HandleRevive が走るが、
        //    reviveSequenceRunning 中は操作復帰も Rebind もしない（起き上がりを潰さないため）。
        if (applyRevive != null)
            applyRevive.Invoke(lockSeconds);

        if (lockSeconds > 0f)
            yield return new WaitForSeconds(lockSeconds);

        // 4) 起き上がった姿勢から Idle へ繋げるので Rebind はしない。
        reviveSequenceRunning = false;
        reviveSequence = null;
        RestorePlayerControl();
    }

    float ResolveReviveClipLength()
    {
        if (animator == null || animator.runtimeAnimatorController == null || string.IsNullOrEmpty(reviveClipName))
            return reviveLockFallbackSeconds;

        AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i];
            if (clip != null && clip.name == reviveClipName)
                return clip.length;
        }

        return reviveLockFallbackSeconds;
    }

    void DisablePlayerControlOnly()
    {
        if (playerControllerBehaviour != null)
            playerControllerBehaviour.enabled = false;

        if (characterController != null)
            characterController.enabled = false;

        if (swordAttack != null)
            swordAttack.enabled = false;
    }

    IEnumerator CoAlignToGroundOnce()
    {
        if (alignDelaySeconds > 0f)
            yield return new WaitForSeconds(alignDelaySeconds);
        else
            yield return null;

        if (!TryGetPrimaryVisualBottomY(out float visualBottomY))
            yield break;

        Vector3 origin = transform.position + Vector3.up * 2f;
        if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 10f, ~0, QueryTriggerInteraction.Ignore))
            yield break;

        float delta = (hit.point.y - visualBottomY) + extraGroundOffsetY;
        delta = Mathf.Clamp(delta, -maxAlignMoveDistance, maxAlignMoveDistance);
        if (Mathf.Abs(delta) < 0.0001f)
            yield break;

        transform.position += Vector3.up * delta;
    }

    bool TryGetPrimaryVisualBottomY(out float bottomY)
    {
        bottomY = 0f;

        // 武器などの小物に引っ張られないよう、最も大きい SkinnedMeshRenderer を優先。
        SkinnedMeshRenderer[] skins = GetComponentsInChildren<SkinnedMeshRenderer>(true);
        SkinnedMeshRenderer best = null;
        float bestVolume = 0f;
        for (int i = 0; i < skins.Length; i++)
        {
            SkinnedMeshRenderer s = skins[i];
            if (s == null || !s.enabled)
                continue;

            Bounds b = s.bounds;
            float volume = b.size.x * b.size.y * b.size.z;
            if (volume > bestVolume)
            {
                bestVolume = volume;
                best = s;
            }
        }

        if (best != null)
        {
            bottomY = best.bounds.min.y;
            return true;
        }

        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return false;

        bool found = false;
        float minY = float.MaxValue;
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || !r.enabled)
                continue;

            Bounds b = r.bounds;
            if (b.min.y < minY)
            {
                minY = b.min.y;
                found = true;
            }
        }

        if (!found)
            return false;

        bottomY = minY;
        return true;
    }
}
