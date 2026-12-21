using UnityEngine;

/// <summary>
/// 死亡時に Animator を死亡ステートへハードカットする。
///
/// トリガ（SetTrigger）経由だと次の条件で攻撃モーションが挟まる:
/// ・攻撃ステートへの遷移中は AnyState 遷移が評価されず、遷移が終わるまで Death に入れない
/// ・Death へ遷移しても未消化の Attack トリガが残っていると AnyState 経由で引き戻される
/// ・AnyState 遷移には遷移時間があり、攻撃ポーズからブレンドして見える
///
/// Play + Update(0) なら進行中の遷移ごと切って同じフレームで死亡ステートに入るので、
/// 攻撃モーションは 1 フレームも見えない。
/// </summary>
public static class EnemyDeathAnimatorForce
{
    /// <summary>死亡ステートへ即座に切り替える。</summary>
    public static void PlayDeathStateNow(Animator anim, int deathStateHash, int layer)
    {
        PlayDeathStateNow(anim, deathStateHash, layer, 0f);
    }

    /// <summary>
    /// 死亡ステートへ即座に切り替える。引き戻されたあと再指定するとき用に、
    /// クリップの進行度（normalizedTime）を指定できる。0 から再生し直すと死亡モーションが頭に戻ってしまう。
    /// </summary>
    public static void PlayDeathStateNow(Animator anim, int deathStateHash, int layer, float normalizedTime)
    {
        if (anim == null || !anim.isActiveAndEnabled || anim.runtimeAnimatorController == null)
            return;

        // 攻撃中に Animator.speed を落とすドライバがいる。
        // 死亡でそのコルーチンが止まると速度が戻らず、死亡モーションがスローで再生される。
        if (!Mathf.Approximately(anim.speed, 1f))
            anim.speed = 1f;

        anim.Play(deathStateHash, layer, normalizedTime);

        // 同フレームで確定させる。次の通常更新まで待つと攻撃ポーズが 1 フレーム出る。
        anim.Update(0f);
    }

    /// <summary>今どのクリップを再生しているか。死亡モーションが奪われたときの原因調査用。</summary>
    public static string DescribeCurrentClip(Animator anim, int layer)
    {
        if (anim == null || !anim.isActiveAndEnabled || anim.runtimeAnimatorController == null)
            return "(animator unavailable)";

        AnimatorClipInfo[] infos = anim.GetCurrentAnimatorClipInfo(layer);
        if (infos == null || infos.Length == 0 || infos[0].clip == null)
            return "(unknown clip)";

        return infos[0].clip.name;
    }

    /// <summary>死亡ステート（遷移先を含む）に居るか。</summary>
    public static bool IsInDeathState(Animator anim, int layer, int deathStateHash, string deathStateName)
    {
        if (anim == null || !anim.isActiveAndEnabled)
            return false;

        if (anim.IsInTransition(layer))
        {
            AnimatorStateInfo next = anim.GetNextAnimatorStateInfo(layer);
            return Matches(next, anim, layer, deathStateHash, deathStateName);
        }

        AnimatorStateInfo cur = anim.GetCurrentAnimatorStateInfo(layer);
        return Matches(cur, anim, layer, deathStateHash, deathStateName);
    }

    static bool Matches(AnimatorStateInfo info, Animator anim, int layer, int deathStateHash, string deathStateName)
    {
        if (info.shortNameHash == deathStateHash)
            return true;
        if (string.IsNullOrEmpty(deathStateName))
            return false;

        return info.IsName(deathStateName)
            || info.IsName(anim.GetLayerName(layer) + "." + deathStateName);
    }
}
