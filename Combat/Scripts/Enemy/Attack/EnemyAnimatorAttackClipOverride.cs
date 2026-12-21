using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敵 Animator の Attack 系クリップをランタイム差し替えする。
/// </summary>
public static class EnemyAnimatorAttackClipOverride
{
    public static void ApplyAttackClip(Animator animator, AnimationClip replacementClip)
    {
        if (animator == null || replacementClip == null)
            return;

        RuntimeAnimatorController current = animator.runtimeAnimatorController;
        if (current == null)
            return;

        RuntimeAnimatorController baseController = current;
        AnimatorOverrideController existingOverride = current as AnimatorOverrideController;
        if (existingOverride != null)
            baseController = existingOverride.runtimeAnimatorController;
        if (baseController == null)
            return;

        AnimatorOverrideController runtimeOverride = new AnimatorOverrideController(baseController)
        {
            name = $"{animator.gameObject.name}_AttackClipOverride"
        };

        List<KeyValuePair<AnimationClip, AnimationClip>> overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
        runtimeOverride.GetOverrides(overrides);

        bool replaced = false;
        for (int i = 0; i < overrides.Count; i++)
        {
            AnimationClip key = overrides[i].Key;
            if (key == null || !IsAttackLikeClip(key))
                continue;

            overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, replacementClip);
            replaced = true;
        }

        if (!replaced)
            return;

        runtimeOverride.ApplyOverrides(overrides);
        animator.runtimeAnimatorController = runtimeOverride;
    }

    static bool IsAttackLikeClip(AnimationClip clip)
    {
        string clipName = clip.name ?? string.Empty;
        // スペル／スキル系クリップ（例: Banja_spell_attackA）は名前に "attack" を含んでいても
        // 通常攻撃の差し替え対象から除外する。ここを除外しないとスキルモーションが通常攻撃に化ける。
        if (clipName.IndexOf("spell", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return false;
        if (clipName.IndexOf("skill", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return false;

        if (clipName.IndexOf("attack", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (clipName.IndexOf("bow", System.StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        return false;
    }
}
