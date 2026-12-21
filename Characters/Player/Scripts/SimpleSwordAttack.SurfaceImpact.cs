using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 剣・素手の攻撃が敵ではなく壁や地形に当たったときの、材質別ヒットエフェクト。
/// 本体（SimpleSwordAttack.cs）の NotifySwordHit から呼ばれる。
/// </summary>
public partial class SimpleSwordAttack
{
    [Header("環境ヒット（壁・地形）")]
    [Tooltip("敵以外（壁・柱・地面など）に当てたときに、材質に応じたエフェクトと SE を出す。")]
    [SerializeField] bool enableSurfaceImpactEffects = true;

    [Tooltip("エフェクトの発生位置を推定する基準。未設定なら剣のヒットボックス、それも無ければ自分の前方。")]
    [SerializeField] Transform surfaceImpactOrigin;

    [Tooltip("基準が取れないときに使う、足元からの高さ（m）。")]
    [SerializeField] float surfaceImpactFallbackHeight = 1.0f;

    [Tooltip("基準が取れないときに使う、前方への距離（m）。")]
    [SerializeField] float surfaceImpactFallbackForward = 0.9f;

    [Tooltip("武器から接触点までがこの距離を超えたら出さない（m）。範囲判定モードで遠くの壁に反応するのを防ぐ。")]
    [SerializeField, Min(0.1f)] float surfaceImpactMaxDistance = 1.3f;

    [Tooltip("ON のとき、上を向いた面（＝足元の床）には出さない。横振りで毎回土煙が出るのを防ぐ。落下攻撃の着地は別処理なので影響しない。")]
    [SerializeField] bool surfaceImpactIgnoreFloors = true;

    [Tooltip("床とみなす法線の上向き具合。1 に近いほど真上を向いた面だけを床扱いにする。")]
    [SerializeField, Range(0.1f, 1f)] float surfaceImpactFloorNormalThreshold = 0.7f;

    /// <summary>1 回のスイング中、同じコライダーには 1 度だけ出す。</summary>
    readonly HashSet<int> surfaceImpactIdsThisSwing = new HashSet<int>();

    /// <summary>壁ヒットエフェクトの ON/OFF を外から切り替える。</summary>
    public void SetSurfaceImpactEffectsEnabled(bool enabled) => enableSurfaceImpactEffects = enabled;

    void TrySpawnSurfaceImpact(Collider other)
    {
        if (!enableSurfaceImpactEffects || other == null)
            return;

        Transform attackerRoot = transform.root;
        if (other.transform.root == attackerRoot)
            return;

        if (!SurfaceImpactSystem.IsImpactableSurface(other, attackerRoot))
            return;

        Vector3 sourceCenter = ResolveSurfaceImpactSourceCenter();
        SurfaceImpactSystem.ResolveContact(other, sourceCenter, out Vector3 point, out Vector3 normal);

        // 範囲判定モードだと当たり箱が広いので、武器から遠い面は無視する。
        if ((point - sourceCenter).sqrMagnitude > surfaceImpactMaxDistance * surfaceImpactMaxDistance)
            return;

        // 足元の床は横振りのたびに拾ってしまうので既定では除外。
        if (surfaceImpactIgnoreFloors
            && normal.y >= surfaceImpactFloorNormalThreshold
            && point.y <= transform.position.y + 0.25f)
            return;

        if (!surfaceImpactIdsThisSwing.Add(other.GetInstanceID()))
            return;

        SurfaceImpactSystem.PlayAt(other, point, normal, ResolveSurfaceImpactStrength());
    }

    SurfaceImpactStrength ResolveSurfaceImpactStrength()
    {
        int stage = ActiveComboStageIndex;
        if (stage >= 2)
            return SurfaceImpactStrength.Heavy;
        if (stage <= 0 && !_meleeWeaponEquipped)
            return SurfaceImpactStrength.Light;
        return SurfaceImpactStrength.Normal;
    }

    Vector3 ResolveSurfaceImpactSourceCenter()
    {
        if (surfaceImpactOrigin != null)
            return surfaceImpactOrigin.position;

        if (swordHitbox != null && swordHitbox.enabled)
            return swordHitbox.bounds.center;

        return transform.position
               + Vector3.up * surfaceImpactFallbackHeight
               + transform.forward * surfaceImpactFallbackForward;
    }
}
