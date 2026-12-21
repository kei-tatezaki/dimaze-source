using UnityEngine;

/// <summary>
/// 魔力の杭を投げる（2026-11-09）。ホットバーで杭を選ぶと手に持ち、使う（C / パッドの右）で照準の先へ投げる。
/// 投げたら 1 本減る（使い切り）。どこにでも刺さり、敵に当たれば豆鉄砲。
/// </summary>
[CreateAssetMenu(fileName = "Effect_ThrowMagicStake", menuName = "Items/Use Effects/Throw Magic Stake")]
public sealed class ThrowMagicStakeItemUseEffect : ItemUseEffect
{
    public override bool CanExecute(in ItemUseContext context, out string failReason)
    {
        failReason = null;
        if (MagicStakeGrapple.IsPulling)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }
        return context.User != null;
    }

    public override bool Execute(in ItemUseContext context, out string failReason)
    {
        failReason = null;
        Transform user = context.User;
        MagicStakeSettings set = MagicStakeSettings.Get();
        Vector3 aim = ResolveAimPoint(user, set.aimMaxDistance);
        Vector3 from = PlayerHeldStakeVisual.ThrowOrigin(user, aim - user.position);
        // 壁際で投げたとき、出だしの点が壁の中に入らないように（体の中心から出だしまでを確かめる）
        Vector3 chest = user.position + Vector3.up * 1.2f;
        Vector3 seg = from - chest;
        if (Physics.Raycast(chest, seg.normalized, out RaycastHit block, seg.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && !block.collider.transform.root.CompareTag("Player"))
            from = block.point - seg.normalized * 0.12f;
        Vector3 dir = aim - from;
        float dist = dir.magnitude;
        dir = dist > 1e-3f ? dir / dist : user.forward;
        // 重力で落ちるぶんだけ少し上へ（照準の点に刺さるように）
        // 遠すぎる狙いは重力のぶんを足しきれず手前に落ちる（届く距離に限りを付ける・2026-11-10）
        float flight = Mathf.Min(dist, Mathf.Max(1f, set.throwAccurateDistance)) / Mathf.Max(1f, set.throwSpeed);
        Vector3 vel = dir * set.throwSpeed + Vector3.up * (0.5f * set.throwGravity * flight);
        MagicStake.Throw(from, vel, user);
        if (set.throwClip != null)
            CombatOneShotAudio.PlayAtPoint(set.throwClip, from, 0.85f, 0.95f, 1.08f, emitWorldSound: false);
        PlayerHeldStakeVisual.NotifyThrown(user, dir);
        return true;
    }

    public override string DescribeForTooltip() => GameStrings.Get("item.magic_stake.tooltip");

    static Vector3 ResolveAimPoint(Transform user, float maxDist)
    {
        if (TryResolveAimHit(user, maxDist, out RaycastHit hit))
            return hit.point;
        Camera cam = Camera.main;
        if (cam == null)
            return user.position + Vector3.up * 1.3f + user.forward * 20f;
        return cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)).GetPoint(maxDist);
    }

    /// <summary>照準（画面中央）の先で杭が当たる面。手前（カメラとプレイヤーの間）とプレイヤー自身は無視する。</summary>
    public static bool TryResolveAimHit(Transform user, float maxDist, out RaycastHit best)
    {
        best = default(RaycastHit);
        Camera cam = Camera.main;
        if (cam == null || user == null)
            return false;
        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        var hits = Physics.RaycastAll(ray, maxDist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue;
        float skip = Vector3.Distance(cam.transform.position, user.position) * 0.9f;
        bool found = false;
        foreach (var h in hits)
        {
            if (h.collider.transform.root.CompareTag("Player"))
                continue;
            // カメラとプレイヤーの間にある物は狙いに使わない
            if (h.distance < skip)
                continue;
            if (h.distance < bestDist) { bestDist = h.distance; best = h; found = true; }
        }
        return found;
    }
}
