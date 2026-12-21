using UnityEngine;

/// <summary>
/// 吸収判定: プレイヤー危険 Box（<see cref="PlayerAbsorbZone"/>）と攻撃コライダーの交差。
/// </summary>
public static class PlayerAbsorbGeometry
{
    public static bool BoxIntersectsColliderBounds(Bounds zoneBounds, Collider collider)
    {
        if (collider == null)
            return false;

        return zoneBounds.Intersects(collider.bounds)
            || BoxIntersectsColliderClosestPoint(zoneBounds, collider);
    }

    public static bool BoxIntersectsColliderClosestPoint(Bounds zoneBounds, Collider collider)
    {
        if (collider == null)
            return false;

        Vector3 probe = zoneBounds.center;
        Vector3 closest = collider.ClosestPoint(probe);
        return zoneBounds.Contains(closest);
    }

    public static bool ColliderThreatOverlapsDangerZone(PlayerAbsorbZone zone, Collider threat)
    {
        if (zone == null || !zone.IsConfigured || threat == null || !threat.enabled)
            return false;

        if (!zone.TryGetDangerBoxBounds(out Bounds zoneBounds))
            return false;

        return BoxIntersectsColliderBounds(zoneBounds, threat);
    }

    public static bool EnemyProjectileThreatOverlapsDangerZone(
        PlayerAbsorbZone zone,
        EnemyRangedProjectile projectile)
    {
        if (zone == null || !zone.IsConfigured || projectile == null || !projectile.IsThreatActive)
            return false;

        return ColliderThreatOverlapsDangerZone(zone, projectile.ThreatCollider);
    }

    public static bool EnemyMeleeThreatOverlapsDangerZone(
        PlayerAbsorbZone zone,
        MeleeDamageHitbox hitbox)
    {
        if (zone == null || !zone.IsConfigured || hitbox == null)
            return false;
        if (hitbox.CurrentRole != MeleeDamageHitbox.Role.EnemyAttacksPlayer)
            return false;
        if (!hitbox.IsHitWindowActive)
            return false;

        Collider threat = hitbox.HitCollider;
        if (threat == null || !threat.enabled)
            return false;

        if (!zone.TryGetDangerBoxBounds(out Bounds zoneBounds))
            return false;

        return BoxIntersectsColliderBounds(zoneBounds, threat);
    }

    // ------------------------------------------------------------------
    // 判定（反実仮想ヒット）
    //   A: ウィンドウを開いた場所に置いてきた判定体へ攻撃が届いたか
    //   B: 現在の自分は攻撃と重なっていないか（動く判定体のときは省略）
    // ------------------------------------------------------------------

    /// <summary>吸収判定の対象になる敵近接ヒットボックスか。</summary>
    public static bool IsEligibleMeleeThreat(MeleeDamageHitbox hitbox, out Collider threat)
    {
        threat = null;
        if (hitbox == null)
            return false;
        if (hitbox.CurrentRole != MeleeDamageHitbox.Role.EnemyAttacksPlayer)
            return false;
        if (!hitbox.IsHitWindowActive)
            return false;

        threat = hitbox.HitCollider;
        return threat != null && threat.enabled;
    }

    /// <summary>吸収判定の対象になる敵飛び道具か。</summary>
    public static bool IsEligibleProjectileThreat(EnemyRangedProjectile projectile, out Collider threat)
    {
        threat = null;
        if (projectile == null || !projectile.IsThreatActive)
            return false;

        threat = projectile.ThreatCollider;
        return threat != null && threat.enabled;
    }

    /// <summary>
    /// 条件 A。判定 Box に攻撃判定が届いた＝「吸える位置に来た」。
    /// これが初めて真になったフレームが「当たるはずだった瞬間（接触時刻）」。
    ///
    /// 向きを持った判定 Box（ドレインホール）が出ているときは、
    /// AABB を粗い足切りに使ったうえで、向き付きの箱で決める。
    /// AABB だけで決めると、斜めを向いた薄い箱が最大 5 倍の体積に膨らんで
    /// 「渦に入っていないのに成立する」が起きる。
    /// </summary>
    public static bool ThreatReachedAbsorbBox(Collider threat)
    {
        if (threat == null || !PlayerAbsorbState.HasAbsorbBox)
            return false;

        // 粗い足切り。ここで外れるならどう転んでも当たっていない。
        if (!BoxIntersectsColliderBounds(PlayerAbsorbState.AbsorbBoxBounds, threat))
            return false;

        if (!PlayerAbsorbState.HasOrientedCastBox)
            return true;

        return OrientedBoxIntersectsCollider(
            PlayerAbsorbState.AbsorbBoxBounds.center,
            PlayerAbsorbState.OrientedCastBoxRotation,
            PlayerAbsorbState.OrientedCastBoxSize,
            threat);
    }

    /// <summary>
    /// 向きを持った箱と、コライダーの当たり判定。
    ///
    /// 脅威側は今までどおり <see cref="Collider.bounds"/>（ワールド軸沿い）で代表させる。
    /// 変えたのは<b>こちら側の箱だけ</b>で、脅威の扱いは AABB 版と同じなので、
    /// 「向きを直したせいで急に当たらなくなった」が起きない。
    /// </summary>
    public static bool OrientedBoxIntersectsCollider(
        Vector3 center, Quaternion rotation, Vector3 size, Collider collider)
    {
        if (collider == null)
            return false;

        if (OrientedBoxIntersectsBounds(center, rotation, size, collider.bounds))
            return true;

        // 薄い／細長いコライダーの取りこぼし対策。AABB 版の ClosestPoint と同じ役割。
        Vector3 closest = collider.ClosestPoint(center);
        return OrientedBoxContainsPoint(center, rotation, size, closest);
    }

    /// <summary>向きを持った箱が、その点を含むか。</summary>
    public static bool OrientedBoxContainsPoint(
        Vector3 center, Quaternion rotation, Vector3 size, Vector3 point)
    {
        Vector3 local = Quaternion.Inverse(rotation) * (point - center);
        Vector3 half = size * 0.5f;
        return Mathf.Abs(local.x) <= half.x
            && Mathf.Abs(local.y) <= half.y
            && Mathf.Abs(local.z) <= half.z;
    }

    /// <summary>
    /// 向きを持った箱 と ワールド軸沿いの箱 の交差（分離軸定理）。
    ///
    /// 15 本の軸（各箱の 3 面法線 ＋ 辺どうしの外積 9 本）のどれか 1 本でも
    /// 投影が離れていれば交差していない。1 本も見つからなければ交差している。
    /// </summary>
    public static bool OrientedBoxIntersectsBounds(
        Vector3 center, Quaternion rotation, Vector3 size, Bounds other)
    {
        Vector3 ae = size * 0.5f;          // こちらの半径
        Vector3 be = other.extents;        // 相手の半径（ワールド軸）
        if (ae.x <= 0f || ae.y <= 0f || ae.z <= 0f)
            return false;

        // こちらの軸
        Vector3 a0 = rotation * Vector3.right;
        Vector3 a1 = rotation * Vector3.up;
        Vector3 a2 = rotation * Vector3.forward;

        Vector3 d = other.center - center;

        // R[i][j] = こちらの軸 i と 相手の軸 j（＝ワールド軸）の内積
        float[,] R = new float[3, 3];
        float[,] AbsR = new float[3, 3];

        R[0, 0] = a0.x; R[0, 1] = a0.y; R[0, 2] = a0.z;
        R[1, 0] = a1.x; R[1, 1] = a1.y; R[1, 2] = a1.z;
        R[2, 0] = a2.x; R[2, 1] = a2.y; R[2, 2] = a2.z;

        // 平行な辺どうしの外積がゼロベクトルになるのを避けるための下駄。
        const float Epsilon = 1e-6f;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                AbsR[i, j] = Mathf.Abs(R[i, j]) + Epsilon;

        // d をこちらの軸で見た成分
        float[] t = { Vector3.Dot(d, a0), Vector3.Dot(d, a1), Vector3.Dot(d, a2) };
        float[] aeArr = { ae.x, ae.y, ae.z };
        float[] beArr = { be.x, be.y, be.z };

        // 軸: こちらの3面法線
        for (int i = 0; i < 3; i++)
        {
            float ra = aeArr[i];
            float rb = beArr[0] * AbsR[i, 0] + beArr[1] * AbsR[i, 1] + beArr[2] * AbsR[i, 2];
            if (Mathf.Abs(t[i]) > ra + rb)
                return false;
        }

        // 軸: 相手の3面法線（＝ワールド軸）
        float[] dWorld = { d.x, d.y, d.z };
        for (int j = 0; j < 3; j++)
        {
            float ra = aeArr[0] * AbsR[0, j] + aeArr[1] * AbsR[1, j] + aeArr[2] * AbsR[2, j];
            float rb = beArr[j];
            if (Mathf.Abs(dWorld[j]) > ra + rb)
                return false;
        }

        // 軸: 辺どうしの外積 9 本
        for (int i = 0; i < 3; i++)
        {
            int i1 = (i + 1) % 3;
            int i2 = (i + 2) % 3;

            for (int j = 0; j < 3; j++)
            {
                int j1 = (j + 1) % 3;
                int j2 = (j + 2) % 3;

                float ra = aeArr[i1] * AbsR[i2, j] + aeArr[i2] * AbsR[i1, j];
                float rb = beArr[j1] * AbsR[i, j2] + beArr[j2] * AbsR[i, j1];
                float dist = Mathf.Abs(t[i2] * R[i1, j] - t[i1] * R[i2, j]);
                if (dist > ra + rb)
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 条件 B。現在の危険 Box と重なっていなければ真＝「実際に避けている」。
    /// 攻撃へ向かって動いた場合はここで偽になり、吸収は成立せず普通に被弾する。
    /// </summary>
    public static bool PlayerHasEvadedThreat(PlayerAbsorbZone zone, Collider threat)
    {
        if (zone == null || !zone.IsConfigured || threat == null)
            return false;

        if (!zone.TryGetDangerBoxBounds(out Bounds currentBounds))
            return false;

        return !BoxIntersectsColliderBounds(currentBounds, threat);
    }
}
