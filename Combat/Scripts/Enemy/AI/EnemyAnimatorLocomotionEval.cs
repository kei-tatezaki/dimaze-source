using UnityEngine;

/// <summary>
/// 敵 Animator のロコモーション／攻撃クリップ判定（旧 EnemyParryAnimatorEval から分離）。
/// </summary>
public static class EnemyAnimatorLocomotionEval
{
    static readonly string[] EnemyNonCombatMotionClipSubstringBlocklist =
    {
        "knock", "knockback", "getup", "get_up", "standup", "stand_up",
        "downloop", "downstart", "downend", "down_end", "down_", "recover",
        "hitstun", "hit_stun", "swordknock", "finisherknock", "launch", "airborne",
        "parabolic", "stunknock", "death", "defeat", "dying", "knockout", "ko_",
        "rise", "prone", "stagger", "invuln", "invincible",

        // 詠唱は「攻撃モーション」ではない。
        //
        // 判定を開くかどうかはクリップ名に "attack" が含まれるかだけで決まるので、
        // Banja の自己バフ詠唱 "Banja_spell_attackA" のように名前へ attack が入った
        // 呪文クリップがあると、<b>自己強化しているだけなのに近接判定が開いて範囲攻撃になる</b>。
        //
        // EnemyAnimatorAttackClipOverride.IsAttackLikeClip は既に spell / skill を
        // 攻撃から除外している。判定側だけ除外していないと、同じクリップが
        // 「差し替え対象ではないが判定は開く」というちぐはぐな扱いになる。ルールを揃える。
        "spell", "skill", "cast",
    };

    static bool ClipNameLowerMatchesEnemyNonCombatBlocklist(string lower)
    {
        if (string.IsNullOrEmpty(lower))
            return false;
        for (int i = 0; i < EnemyNonCombatMotionClipSubstringBlocklist.Length; i++)
        {
            if (lower.Contains(EnemyNonCombatMotionClipSubstringBlocklist[i]))
                return true;
        }
        return false;
    }

    static bool AllEnemyClipsLookLikeNonCombatRecovery(AnimatorClipInfo[] clipInfos)
    {
        if (clipInfos == null || clipInfos.Length == 0)
            return false;
        bool anyNamed = false;
        for (int i = 0; i < clipInfos.Length; i++)
        {
            AnimationClip clip = clipInfos[i].clip;
            if (clip == null || string.IsNullOrEmpty(clip.name))
                continue;
            anyNamed = true;
            if (!ClipNameLowerMatchesEnemyNonCombatBlocklist(clip.name.ToLowerInvariant()))
                return false;
        }
        return anyNamed;
    }

    public static bool IsEnemyLocomotionIdleWalkOrRun(
        Animator anim,
        int layer,
        string idleSubstring,
        string walkSubstring,
        string runSubstring)
    {
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        layer = Mathf.Clamp(layer, 0, Mathf.Max(0, anim.layerCount - 1));
        string idle = string.IsNullOrWhiteSpace(idleSubstring) ? "" : idleSubstring.Trim().ToLowerInvariant();
        string walk = string.IsNullOrWhiteSpace(walkSubstring) ? "" : walkSubstring.Trim().ToLowerInvariant();
        string run = string.IsNullOrWhiteSpace(runSubstring) ? "" : runSubstring.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(idle) && string.IsNullOrEmpty(walk) && string.IsNullOrEmpty(run))
            return true;

        AnimatorClipInfo[] clips = anim.GetCurrentAnimatorClipInfo(layer);
        if (clips == null || clips.Length == 0)
            return false;

        const float locomotionDominanceEpsilon = 1e-3f;
        const float minLocomotionBlendToAllow = 0.12f;
        float locomotionWeight = 0f;
        float blocklistedWeight = 0f;
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i].clip;
            if (clip == null || string.IsNullOrEmpty(clip.name))
                continue;
            string nl = clip.name.ToLowerInvariant();
            float w = clips[i].weight;
            if (w <= 1e-6f)
                continue;
            if (ClipNameLowerMatchesEnemyNonCombatBlocklist(nl))
            {
                blocklistedWeight += w;
                continue;
            }

            if ((!string.IsNullOrEmpty(idle) && nl.Contains(idle))
                || (!string.IsNullOrEmpty(walk) && nl.Contains(walk))
                || (!string.IsNullOrEmpty(run) && nl.Contains(run)))
                locomotionWeight += w;
        }

        if (locomotionWeight > minLocomotionBlendToAllow
            && locomotionWeight + locomotionDominanceEpsilon >= blocklistedWeight)
            return true;

        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i].clip;
            if (clip == null || string.IsNullOrEmpty(clip.name))
                continue;
            if (ClipNameLowerMatchesEnemyNonCombatBlocklist(clip.name.ToLowerInvariant()))
                return false;
        }

        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i].clip;
            if (clip == null || string.IsNullOrEmpty(clip.name))
                continue;
            string nl = clip.name.ToLowerInvariant();
            if (!string.IsNullOrEmpty(idle) && nl.Contains(idle))
                return true;
            if (!string.IsNullOrEmpty(walk) && nl.Contains(walk))
                return true;
            if (!string.IsNullOrEmpty(run) && nl.Contains(run))
                return true;
        }

        return false;
    }

    public static bool IsAttackLikeStateEnemy(
        Animator anim,
        int layer,
        string attackStateTag,
        string attackClipNameKeyword)
    {
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        layer = Mathf.Clamp(layer, 0, Mathf.Max(0, anim.layerCount - 1));
        AnimatorStateInfo state = anim.GetCurrentAnimatorStateInfo(layer);
        AnimatorClipInfo[] clips = anim.GetCurrentAnimatorClipInfo(layer);
        return IsAttackLikeSnapshot(state, clips, attackStateTag, attackClipNameKeyword, playerSide: false);
    }

    /// <summary>攻撃ステートの終盤（次の一振り前にプレイヤーへ向き直す窓）。</summary>
    public static bool IsEnemyAttackInRecoveryFollowWindow(
        Animator anim,
        int layer,
        string attackStateTag,
        string attackClipNameKeyword,
        float recoveryStartNormalized01 = 0.68f)
    {
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        layer = Mathf.Clamp(layer, 0, Mathf.Max(0, anim.layerCount - 1));
        if (!IsAttackLikeStateEnemy(anim, layer, attackStateTag, attackClipNameKeyword))
            return false;

        AnimatorStateInfo st = anim.GetCurrentAnimatorStateInfo(layer);
        float phase = st.normalizedTime - Mathf.Floor(st.normalizedTime);
        return phase >= Mathf.Clamp01(recoveryStartNormalized01);
    }

    public static bool IsEnemyAttackLikeCurrentOrIncoming(
        Animator anim,
        int layer,
        string attackStateTag,
        string attackClipNameKeyword)
    {
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        layer = Mathf.Clamp(layer, 0, Mathf.Max(0, anim.layerCount - 1));
        if (IsAttackLikeStateEnemy(anim, layer, attackStateTag, attackClipNameKeyword))
            return true;

        if (!anim.IsInTransition(layer))
            return false;

        AnimatorStateInfo next = anim.GetNextAnimatorStateInfo(layer);
        if (next.length < 1e-5f)
            return false;

        AnimatorClipInfo[] nextClips = anim.GetNextAnimatorClipInfo(layer);
        return IsAttackLikeSnapshot(next, nextClips, attackStateTag, attackClipNameKeyword, playerSide: false);
    }

    public static bool IsEnemyLayerPlayingAnyNonCombatRecoveryClip(Animator anim, int layer)
    {
        if (anim == null || !anim.isActiveAndEnabled)
            return false;
        layer = Mathf.Clamp(layer, 0, Mathf.Max(0, anim.layerCount - 1));
        AnimatorClipInfo[] clips = anim.GetCurrentAnimatorClipInfo(layer);
        if (clips == null)
            return false;
        for (int i = 0; i < clips.Length; i++)
        {
            AnimationClip clip = clips[i].clip;
            if (clip == null || string.IsNullOrEmpty(clip.name))
                continue;
            if (ClipNameLowerMatchesEnemyNonCombatBlocklist(clip.name.ToLowerInvariant()))
                return true;
        }

        return false;
    }

    public static bool TryGetStableNormalizedForOverlap(
        Animator anim,
        int layer,
        string attackStateTag,
        string attackClipNameKeyword,
        bool playerAttackLikeSemantics,
        out float normalized01)
    {
        normalized01 = 0f;
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        layer = Mathf.Clamp(layer, 0, Mathf.Max(0, anim.layerCount - 1));

        if (anim.IsInTransition(layer))
        {
            AnimatorStateInfo next = anim.GetNextAnimatorStateInfo(layer);
            if (next.length < 1e-5f)
                return false;

            AnimatorClipInfo[] nextClips = anim.GetNextAnimatorClipInfo(layer);
            if (!IsAttackLikeSnapshot(next, nextClips, attackStateTag, attackClipNameKeyword, playerAttackLikeSemantics))
                return false;

            float n = next.normalizedTime;
            normalized01 = n - Mathf.Floor(n);
            return true;
        }

        AnimatorStateInfo current = anim.GetCurrentAnimatorStateInfo(layer);
        AnimatorClipInfo[] curClips = anim.GetCurrentAnimatorClipInfo(layer);
        if (!IsAttackLikeSnapshot(current, curClips, attackStateTag, attackClipNameKeyword, playerAttackLikeSemantics))
            return false;

        float nc = current.normalizedTime;
        normalized01 = nc - Mathf.Floor(nc);
        return true;
    }

    static bool IsAttackLikeSnapshot(
        AnimatorStateInfo state,
        AnimatorClipInfo[] clipInfos,
        string attackStateTag,
        string attackClipNameKeyword,
        bool playerSide)
    {
        if (playerSide && string.IsNullOrEmpty(attackStateTag) && string.IsNullOrEmpty(attackClipNameKeyword))
            return true;

        if (!string.IsNullOrEmpty(attackStateTag) && state.IsTag(attackStateTag))
        {
            if (!playerSide && AllEnemyClipsLookLikeNonCombatRecovery(clipInfos))
                return false;
            return true;
        }

        if (string.IsNullOrEmpty(attackClipNameKeyword))
            return false;

        string keyword = attackClipNameKeyword.ToLowerInvariant();
        if (clipInfos == null)
            return false;

        for (int i = 0; i < clipInfos.Length; i++)
        {
            AnimationClip clip = clipInfos[i].clip;
            if (clip == null || string.IsNullOrEmpty(clip.name))
                continue;
            string nl = clip.name.ToLowerInvariant();
            if (!nl.Contains(keyword))
                continue;
            if (!playerSide && ClipNameLowerMatchesEnemyNonCombatBlocklist(nl))
                continue;
            return true;
        }

        return false;
    }
}
