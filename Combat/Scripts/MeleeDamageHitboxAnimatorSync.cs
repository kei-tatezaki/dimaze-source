using UnityEngine;

/// <summary>
/// Animator の攻撃モーション正規化時間に合わせて <see cref="MeleeDamageHitbox"/> の窓を開閉する。
/// </summary>
[DefaultExecutionOrder(-80)]
public class MeleeDamageHitboxAnimatorSync : MonoBehaviour
{
    [SerializeField] MeleeDamageHitbox meleeHitbox;
    [SerializeField] Animator animator;
    [SerializeField] int animatorLayer = 0;
    [SerializeField] string attackStateTag = "Attack";
    [SerializeField] string attackClipNameKeyword = "attack";
    [SerializeField] bool inferPlayerAttackSemanticsFromHitboxRole = true;
    [SerializeField] bool playerAttackLikeSemanticsOverride = false;
    [SerializeField, Range(0f, 1f)] float hitWindowStartNormalized01 = 0.15f;
    [SerializeField, Range(0f, 1f)] float hitWindowEndNormalized01 = 0.45f;
    [SerializeField] bool driveFromAnimator = true;
    bool lastDriveState;

    void Awake()
    {
        if (meleeHitbox == null)
            meleeHitbox = this.GetComponentOrNull<MeleeDamageHitbox>() ?? GetComponentInChildren<MeleeDamageHitbox>(true);
        if (animator == null)
            animator = this.GetComponentOrNull<Animator>() ?? GetComponentInParent<Animator>(true) ?? GetComponentInChildren<Animator>(true);
    }

    void OnDisable()
    {
        if (meleeHitbox != null)
            meleeHitbox.SetWindowActive(false);
        lastDriveState = false;
    }

    void FixedUpdate()
    {
        if (!driveFromAnimator || meleeHitbox == null)
            return;
        if (animator == null || !animator.isActiveAndEnabled)
        {
            SetDrivenWindow(false);
            return;
        }
        bool playerSemantics = ResolvePlayerAttackLikeSemantics();
        if (!EnemyAnimatorLocomotionEval.TryGetStableNormalizedForOverlap(
                animator, animatorLayer, attackStateTag, attackClipNameKeyword, playerSemantics, out float n01))
        {
            SetDrivenWindow(false);
            return;
        }
        SetDrivenWindow(NormalizedTimeInInclusiveWindow(n01, hitWindowStartNormalized01, hitWindowEndNormalized01));
    }

    bool ResolvePlayerAttackLikeSemantics()
    {
        if (!inferPlayerAttackSemanticsFromHitboxRole || meleeHitbox == null)
            return playerAttackLikeSemanticsOverride;
        return meleeHitbox.CurrentRole == MeleeDamageHitbox.Role.PlayerAttacksEnemy;
    }

    static bool NormalizedTimeInInclusiveWindow(float n01, float start, float end)
    {
        if (start <= end)
            return n01 >= start && n01 <= end;
        return n01 >= start || n01 <= end;
    }

    void SetDrivenWindow(bool open)
    {
        if (lastDriveState == open)
            return;
        lastDriveState = open;
        meleeHitbox.SetWindowActive(open);
    }

    public void ConfigureAttackClipKeyword(string keyword)
    {
        if (!string.IsNullOrWhiteSpace(keyword))
            attackClipNameKeyword = keyword;
    }
}
