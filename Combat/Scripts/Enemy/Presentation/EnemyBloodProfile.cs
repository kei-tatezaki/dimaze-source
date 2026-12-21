using UnityEngine;

/// <summary>
/// 敵プレハブに付けて、死亡・ヒット時の血 VFX のサイズと色を個別に調整する。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyBloodProfile : MonoBehaviour
{
    [Header("血を出すか")]
    [Tooltip("オフ: 血しぶき・床の血・武器に付く血を出さない（幽霊・魔法の存在・かかしなど）。2026-10-11")]
    [SerializeField] bool bleeds = true;

    [Header("死亡")]
    [Tooltip("BloodSplatterSettings の Death Burst Scale への倍率。")]
    [SerializeField, Min(0.05f)] float deathBurstScaleMultiplier = 1f;
    [Tooltip("死亡時デカール（足元・粒子着弾）のサイズ倍率。")]
    [SerializeField, Min(0.05f)] float deathDecalScaleMultiplier = 1f;

    [Header("ヒット")]
    [Tooltip("BloodSplatterSettings の Hit Burst Scale への倍率。")]
    [SerializeField, Min(0.05f)] float hitBurstScaleMultiplier = 1f;
    [Tooltip("ヒット時デカール（粒子着弾）のサイズ倍率。")]
    [SerializeField, Min(0.05f)] float hitDecalScaleMultiplier = 1f;

    [Header("色")]
    [SerializeField] bool overrideBloodColor;
    [SerializeField] Color bloodColor = BloodVfxProfile.DefaultBloodColor;

    public bool Bleeds => bleeds;

    /// <summary>この敵の血の色（上書きしていなければ既定の色）。</summary>
    public Color ResolvedBloodColor => overrideBloodColor ? bloodColor : BloodVfxProfile.DefaultBloodColor;

    public BloodVfxProfile BuildProfile() =>
        new BloodVfxProfile(
            deathBurstScaleMultiplier,
            hitBurstScaleMultiplier,
            deathDecalScaleMultiplier,
            hitDecalScaleMultiplier,
            overrideBloodColor,
            bloodColor,
            noBlood: !bleeds);

    /// <summary>
    /// 当たった相手の血を調べる（武器に付く血など）。プロファイルが無ければ「出る・既定の色」。
    /// </summary>
    public static bool TryResolveBlood(Transform victim, out Color color)
    {
        color = BloodVfxProfile.DefaultBloodColor;
        if (victim == null)
            return true;
        EnemyBloodProfile p = victim.GetComponentInParent<EnemyBloodProfile>(true);
        if (p == null)
            return true;
        color = p.ResolvedBloodColor;
        return p.bleeds;
    }
}
