using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敵の <see cref="Health.OnDeath"/> で当たりと AI を止め、Animator の死亡モーションが終わってからオブジェクトを破棄する。
/// </summary>
public class EnemyDeathHandler : MonoBehaviour
{
    [Header("死亡アニメ")]
    [Tooltip("空なら自身または子から Animator を探す。")]
    [SerializeField] Animator deathAnimator;
    [Tooltip("ON: deathTriggerName を SetTrigger（Animator に同名トリガーがあるときのみ）。無い場合は deathStateName を Play。")]
    [SerializeField] bool useDeathTrigger = false;
    [SerializeField] string deathTriggerName = "Death";
    [SerializeField] string deathStateName = "Death";
    [SerializeField, Min(0)] int deathAnimatorLayer;
    [Tooltip("死亡ステートの正規化が 1 になるまで待つ上限（秒・実時間）。")]
    [SerializeField, Min(0.5f)] float maxWaitDeathAnimationSeconds = 45f;
    [Tooltip("Animator が無い／死亡ステートに入れないとき、この秒後に破棄（実時間）。")]
    [SerializeField, Min(0f)] float destroyIfNoAnimatorSeconds = 2f;

    Health health;
    Coroutine destroyRoutine;

    void Awake()
    {
        ApplyLegacyDeathNamesFromOldDefaults();
        health = GetComponent<Health>();
        if (health != null)
            health.OnDeath.AddListener(OnEnemyDeath);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        ApplyLegacyDeathNamesFromOldDefaults();
    }
#endif

    /// <summary>旧版の既定「Dead」がシリアライズで残っているプレハブ向けに「Death」へ寄せる。</summary>
    void ApplyLegacyDeathNamesFromOldDefaults()
    {
        if (string.Equals(deathStateName, "Dead", StringComparison.Ordinal))
            deathStateName = "Death";
        if (string.Equals(deathTriggerName, "Dead", StringComparison.Ordinal))
            deathTriggerName = "Death";
    }

    void OnDestroy()
    {
        if (health != null)
            health.OnDeath.RemoveListener(OnEnemyDeath);
    }

    void OnEnemyDeath()
    {
        if (destroyRoutine != null)
            return;

        CancelAllHitStunOnThisEnemy();
        EnemyCombatDriverShutdown.Apply(transform);

        Collider rootCol = GetComponent<Collider>();
        if (rootCol != null)
            rootCol.enabled = false;

        foreach (Collider c in GetComponentsInChildren<Collider>(true))
        {
            if (c != null)
                c.enabled = false;
        }

        if (deathAnimator == null)
            deathAnimator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);

        destroyRoutine = StartCoroutine(CoDeathAnimationThenDestroy());
    }

    void CancelAllHitStunOnThisEnemy()
    {
        foreach (EnemyCombatVitality v in GetComponentsInChildren<EnemyCombatVitality>(true))
        {
            if (v != null)
                v.CancelStunImmediately();
        }
    }

    IEnumerator CoDeathAnimationThenDestroy()
    {
        Animator anim = deathAnimator ?? this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (anim != null && anim.isActiveAndEnabled && anim.runtimeAnimatorController != null)
        {
            int deadHash = Animator.StringToHash(deathStateName);
            bool resolved = TryResolveAnimatorAndLayerForDeath(ref anim, deadHash, out int layer);

            // 死亡ステートが特定できるなら常にハードカットする（攻撃モーションを挟ませない）
            bool forcedHardCut = false;
            if (resolved)
            {
                EnemyDeathAnimatorForce.PlayDeathStateNow(anim, deadHash, layer);
                forcedHardCut = true;
            }
            else
            {
                bool startedWithTrigger = useDeathTrigger
                    && !string.IsNullOrEmpty(deathTriggerName)
                    && TrySetDeathTriggerIfPresent(anim, deathTriggerName);

                if (!startedWithTrigger && !string.IsNullOrEmpty(deathStateName))
                    Debug.LogWarning(
                        $"EnemyDeathHandler: ステート '{deathStateName}' がどの Animator にも見つかりません ({name})。ルートに Body 用 Animator を付けるか、Inspector で deathAnimator を本体に割り当ててください。",
                        this);
            }

            yield return null;

            float waited = 0f;
            bool sawDeadState = false;
            const float deathClipFallbackSeconds = 1.6f;
            // 死亡ステートに入れないケースで maxWait 全部待つと死体が長く残る
            const float deathStateEnterGraceSeconds = 1f;
            float deathStateSeenAt = -1f;
            int deathReforceCount = 0;
            float lastDeathNormalizedTime = 0f;

            while (waited < maxWaitDeathAnimationSeconds)
            {
                if (anim == null || !anim.isActiveAndEnabled)
                    break;

                if (anim.IsInTransition(layer))
                {
                    AnimatorStateInfo next = anim.GetNextAnimatorStateInfo(layer);
                    if (next.shortNameHash == deadHash || next.IsName(deathStateName) || next.IsName(anim.GetLayerName(layer) + "." + deathStateName))
                    {
                        sawDeadState = true;
                        if (deathStateSeenAt < 0f)
                            deathStateSeenAt = waited;
                    }
                }
                else
                {
                    AnimatorStateInfo cur = anim.GetCurrentAnimatorStateInfo(layer);
                    if (cur.shortNameHash == deadHash || cur.IsName(deathStateName) || cur.IsName(anim.GetLayerName(layer) + "." + deathStateName))
                    {
                        sawDeadState = true;
                        if (deathStateSeenAt < 0f)
                            deathStateSeenAt = waited;
                        lastDeathNormalizedTime = cur.normalizedTime;
                        if (cur.normalizedTime >= 0.95f)
                            break;
                    }
                    else if (forcedHardCut)
                    {
                        // 死亡ステートから外に出された。進行度を保ったまま毎フレーム戻す。
                        deathReforceCount++;
                        if (deathReforceCount == 10)
                            Debug.LogWarning(
                                $"死亡モーションが繰り返し奪われています ({name})。奪っているクリップ: "
                                + EnemyDeathAnimatorForce.DescribeCurrentClip(anim, layer)
                                + "。EnemyCombatDriverShutdown に停止漏れのドライバがあります。",
                                this);

                        EnemyDeathAnimatorForce.PlayDeathStateNow(anim, deadHash, layer, lastDeathNormalizedTime);
                    }
                }

                if (sawDeadState && deathStateSeenAt >= 0f && waited - deathStateSeenAt >= deathClipFallbackSeconds)
                    break;

                if (!sawDeadState && waited >= deathStateEnterGraceSeconds)
                    break;

                waited += GameplayWorldPause.DeltaTime;
                yield return null;
            }

            if (!sawDeadState && destroyIfNoAnimatorSeconds > 0f)
                yield return new WaitForSecondsRealtime(destroyIfNoAnimatorSeconds);
        }
        else if (destroyIfNoAnimatorSeconds > 0f)
            yield return new WaitForSecondsRealtime(destroyIfNoAnimatorSeconds);

        yield return EnemyAshDissolveEffect.CoPlayAndDestroy(gameObject);
    }

    /// <summary>
    /// 存在しないパラメータで SetTrigger すると例外になるため、定義があるときだけ送る。
    /// </summary>
    static bool TrySetDeathTriggerIfPresent(Animator anim, string triggerName)
    {
        if (anim == null || anim.runtimeAnimatorController == null)
            return false;

        foreach (AnimatorControllerParameter p in anim.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == triggerName)
            {
                anim.SetTrigger(triggerName);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 子に複数 Animator があると誤ったコントローラへ Play して「State could not be found」になるため、
    /// 敵ルート配下を走査し HasState で Death が存在するレイヤーと Animator を選ぶ。
    /// </summary>
    bool TryResolveAnimatorAndLayerForDeath(ref Animator anim, int deathShortNameHash, out int resolvedLayer)
    {
        resolvedLayer = 0;
        if (string.IsNullOrEmpty(deathStateName))
            return false;

        var candidates = new List<Animator>(8);

        if (deathAnimator != null)
            candidates.Add(deathAnimator);

        Animator rootAnim = GetComponent<Animator>();
        if (rootAnim != null && !candidates.Contains(rootAnim))
            candidates.Add(rootAnim);

        foreach (Animator a in GetComponentsInChildren<Animator>(true))
        {
            if (a != null && !candidates.Contains(a))
                candidates.Add(a);
        }

        int preferredLayer = Mathf.Clamp(deathAnimatorLayer, 0, int.MaxValue);

        foreach (Animator candidate in candidates)
        {
            if (candidate == null || candidate.runtimeAnimatorController == null)
                continue;

            int maxLayer = candidate.layerCount;
            if (maxLayer <= 0)
                continue;

            int pref = Mathf.Clamp(preferredLayer, 0, maxLayer - 1);
            if (candidate.HasState(pref, deathShortNameHash))
            {
                anim = candidate;
                resolvedLayer = pref;
                return true;
            }

            for (int i = 0; i < maxLayer; i++)
            {
                if (candidate.HasState(i, deathShortNameHash))
                {
                    anim = candidate;
                    resolvedLayer = i;
                    return true;
                }
            }
        }

        anim = deathAnimator ?? this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        if (anim != null && anim.layerCount > 0)
            resolvedLayer = Mathf.Clamp(preferredLayer, 0, anim.layerCount - 1);
        return false;
    }
}
