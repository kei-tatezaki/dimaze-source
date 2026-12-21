using UnityEngine;

/// <summary><see cref="PlayerSkillCastAnimation"/> を Animator に反映する。</summary>
public static class PlayerSkillAnimator
{
    /// <summary>
    /// clip が設定されていれば <see cref="SkillPlayablePlayer"/> でスキルごとのモーションを再生。
    /// clip 未設定時のみ Animator の Skill トリガー／ステートへフォールバック（ステートの Motion は空推奨）。
    /// </summary>
    public static bool PlayCast(Animator animator, PlayerSkillCastAnimation animation,
        SkillPlayablePlayer playablePlayer = null)
    {
        if (animation?.clip != null)
        {
            playablePlayer ??= ResolvePlayablePlayer(animator);
            if (playablePlayer != null && playablePlayer.Play(animation))
                return true;
        }

        return PlayCastLegacy(animator, animation);
    }

    static bool PlayCastLegacy(Animator animator, PlayerSkillCastAnimation animation)
    {
        if (animator == null || !animator.isActiveAndEnabled || animator.layerCount <= 0)
            return false;

        if (string.IsNullOrEmpty(animation.triggerName) && string.IsNullOrEmpty(animation.ResolvedStateName))
            return false;

        int layer = Mathf.Clamp(animation.animatorLayer, 0, animator.layerCount - 1);
        string stateName = animation.ResolvedStateName;
        int stateHash = string.IsNullOrEmpty(stateName) ? 0 : Animator.StringToHash(stateName);
        bool canCrossFade = animation.preferDirectCrossFade
                            && !string.IsNullOrEmpty(stateName)
                            && animator.HasState(layer, stateHash);

        if (canCrossFade)
        {
            animator.CrossFadeInFixedTime(stateHash, Mathf.Max(0f, animation.crossFadeSeconds), layer);
            return true;
        }

        if (string.IsNullOrEmpty(animation.triggerName))
            return false;

        if (!HasTrigger(animator, animation.triggerName))
            return false;

        int triggerHash = Animator.StringToHash(animation.triggerName);
        animator.ResetTrigger(triggerHash);
        animator.SetTrigger(triggerHash);
        return true;
    }

    /// <summary>後方互換。旧コードからそのまま呼べる。</summary>
    public static bool PlayCast(Animator animator, PlayerSkillCastAnimation animation)
        => PlayCast(animator, animation, null);

    static SkillPlayablePlayer ResolvePlayablePlayer(Animator animator)
    {
        if (animator == null)
            return null;

        return animator.GetComponentOrNull<SkillPlayablePlayer>()
            ?? animator.GetComponentInParent<SkillPlayablePlayer>()
            ?? animator.GetComponentInChildren<SkillPlayablePlayer>(true);
    }

    static bool HasTrigger(Animator animator, string triggerName)
    {
        if (animator.runtimeAnimatorController == null || string.IsNullOrEmpty(triggerName))
            return false;

        int hash = Animator.StringToHash(triggerName);
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.type == AnimatorControllerParameterType.Trigger && p.nameHash == hash)
                return true;
        }

        return false;
    }
}
