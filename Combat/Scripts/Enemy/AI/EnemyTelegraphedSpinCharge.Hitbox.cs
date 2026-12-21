using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>突進（EnemyTelegraphedSpinCharge）の「当たり判定」部分: 突進中だけ攻撃の判定を大きくする・判定を出す時間。フィールドと Unity のイベントは EnemyTelegraphedSpinCharge.cs。</summary>
public partial class EnemyTelegraphedSpinCharge
{
    /// <summary>
    /// ワールド単位で計算した寸法を、この Transform のローカル単位へ落とすための除数。
    /// 親に非 1 スケールが乗っている敵（スライムキノコはルート 1.9 倍）で必須。
    /// </summary>
    static void GetHitboxLocalScaleFactors(Transform hitT, out float scaleXZ, out float scaleY)
    {
        Vector3 s = hitT != null ? hitT.lossyScale : Vector3.one;
        scaleXZ = Mathf.Max(0.0001f, Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z)));
        scaleY = Mathf.Max(0.0001f, Mathf.Abs(s.y));
    }

    void ApplyDashHitboxOverride(bool enable)
    {
        if (!shrinkHitboxDuringDash)
            return;
        if (meleeHitbox == null)
        {
            meleeHitbox = GetComponentInChildren<MeleeDamageHitbox>(true);
            // 戻す側（OnDisable 経由もある）で新しく判定を作って付けると、非表示処理中の付け替えで Unity がエラーを出す。
            if (meleeHitbox == null && !enable)
                return;
            EnsureDashMeleeHitbox();
        }
        if (meleeHitbox == null)
            return;

        Transform hitT = meleeHitbox.transform;
        CapsuleCollider capsule = hitT.GetComponent<CapsuleCollider>();

        // 剣に付いた判定は BoxCollider のことがある（Banja の "Melee hitbox" は手のボーン下の箱）。
        // ここでカプセルしか見ないと、その敵だけ突進中の判定が素の斬撃サイズのまま残り、
        // 予兆レーン（DashHitWidth から描く）と実際の当たりが食い違う ―― つまり嘘の予告になる。
        BoxCollider box = capsule != null ? null : hitT.GetComponent<BoxCollider>();
        if (capsule == null && box == null)
            return;

        if (enable)
        {
            if (_dashHitboxOverrideActive)
                return;

            _savedHitboxLocalPos = hitT.localPosition;
            if (capsule != null)
            {
                _savedCapsuleRadius = capsule.radius;
                _savedCapsuleHeight = capsule.height;
                _savedCapsuleCenter = capsule.center;
                _savedCapsuleDirection = capsule.direction;
            }
            else
            {
                _savedBoxSize = box.size;
                _savedBoxCenter = box.center;
            }

            ResolveDashHitboxShape(out float radius, out float height, out float localY, out float forwardZ);

            // ResolveDashHitboxShape はワールド単位で返す（solid.radius に lossyScale を掛けている）。
            // CapsuleCollider.radius / height と localPosition はローカル単位なので、
            // そのまま入れると親スケールぶん膨らむ。
            // 例: スライムキノコはルートが 1.9 倍 → 半径 1.47 のつもりが実効 2.79 になり、
            //     予兆レーン（ワールド値で描画）より判定だけが 1.9 倍大きくなる。
            GetHitboxLocalScaleFactors(hitT, out float scaleXZ, out float scaleY);

            if (capsule != null)
            {
                hitT.localPosition = new Vector3(0f, localY / scaleY, forwardZ / scaleXZ);
            }
            // 箱（＝剣に付いた判定）は位置を動かさない。
            // 親が手のボーンで縮尺が軸ごとにバラバラなので、localPosition に
            // 世界単位の値を入れると意図と桁違いの場所へ飛ぶ。
            // 槍構えでは手が体の前に来ているので、その場で膨らませれば体の前を覆える。

            if (capsule != null)
            {
                // Y 軸カプセルで体の外周まで届かせる（横向き縮小だと SolidBody に弾かれて当たらない）
                capsule.direction = 1;
                capsule.radius = radius / scaleXZ;
                capsule.height = Mathf.Max(height / scaleY, capsule.radius * 2f + 0.01f);
                capsule.center = Vector3.zero;
            }
            else
            {
                // 箱でカプセルの外接直方体を作る。幅＝直径にしておかないと
                // DashHitWidth() が描くレーンより判定が細くなり、避けたのに当たる／
                // 当たる見た目なのにすり抜ける、が起きる。
                //
                // <b>軸ごとに割ること。</b>剣に付いた判定は手のボーン配下にあり、
                // 縮尺が軸ごとにまるで違う（例: 0.09 / 0.66 / 0.17）。
                // まとめた係数で割ると、高さ 1.26m のつもりが 6.14m の柱になって
                // 上下どこにいても当たる判定になる。
                Vector3 ls = hitT.lossyScale;
                Vector3 desired = new Vector3(radius * 2f, Mathf.Max(height, radius * 2f), radius * 2f);
                box.center = Vector3.zero;
                box.size = new Vector3(
                    desired.x / Mathf.Max(1e-4f, Mathf.Abs(ls.x)),
                    desired.y / Mathf.Max(1e-4f, Mathf.Abs(ls.y)),
                    desired.z / Mathf.Max(1e-4f, Mathf.Abs(ls.z)));
            }
            _dashHitboxOverrideActive = true;
            if (logChargeDiagnostics)
            {
                Vector3 world = capsule != null
                    ? new Vector3(capsule.radius * 2f, capsule.height, capsule.radius * 2f)
                    : box.size;
                world = Vector3.Scale(world, hitT.lossyScale);
                LogCharge("突進judgement適用 kind=" + (capsule != null ? "capsule" : "box")
                    + " world=" + world.ToString("F2")
                    + " (要求 radius=" + radius.ToString("F2") + " height=" + height.ToString("F2") + ")");
            }
            return;
        }

        if (!_dashHitboxOverrideActive)
            return;

        hitT.localPosition = _savedHitboxLocalPos;
        if (capsule != null)
        {
            capsule.radius = _savedCapsuleRadius;
            capsule.height = _savedCapsuleHeight;
            capsule.center = _savedCapsuleCenter;
            capsule.direction = _savedCapsuleDirection;
        }
        else
        {
            box.size = _savedBoxSize;
            box.center = _savedBoxCenter;
        }
        _dashHitboxOverrideActive = false;
    }

    /// <summary>突進のヒット窓を開く。突進だけ固定ダメージにする（共有ヒットボックスの通常攻撃には持ち越さない）。</summary>
    void BeginDashHitWindow()
    {
        if (meleeHitbox == null)
            return;
        if (dashFixedDamage > 0f)
            meleeHitbox.SetFixedEnemyDamage(dashFixedDamage);
        meleeHitbox.BeginMeleeHitWindow();
    }

    void EndDashHitWindow()
    {
        if (meleeHitbox == null)
            return;
        meleeHitbox.EndMeleeHitWindow();
        if (dashFixedDamage > 0f)
            meleeHitbox.SetFixedEnemyDamage(0f);
    }

    void EnsureDashMeleeHitbox()
    {
        if (meleeHitbox != null)
            return;

        ResolveDashHitboxShape(out float radius, out float height, out float localY, out float forwardZ);

        var hitGo = new GameObject("SpinChargeMeleeHitbox");
        hitGo.transform.SetParent(transform, false);
        hitGo.transform.localRotation = Quaternion.identity;
        hitGo.transform.localScale = Vector3.one;

        // ResolveDashHitboxShape はワールド単位。ローカルへ落としてから入れる。
        GetHitboxLocalScaleFactors(hitGo.transform, out float scaleXZ, out float scaleY);
        hitGo.transform.localPosition = new Vector3(0f, localY / scaleY, forwardZ / scaleXZ);

        var capsule = hitGo.AddComponent<CapsuleCollider>();
        capsule.isTrigger = true;
        capsule.direction = 1;
        capsule.radius = radius / scaleXZ;
        capsule.height = Mathf.Max(height / scaleY, capsule.radius * 2f + 0.01f);
        capsule.center = Vector3.zero;

        meleeHitbox = hitGo.AddComponent<MeleeDamageHitbox>();
        meleeHitbox.ConfigureDealerRoot(transform);
        float agentRadius = agent != null ? agent.radius : 0.4f;
        meleeHitbox.ConfigurePlayerBodyContactMaxSeparation(Mathf.Max(0.12f, agentRadius * 0.08f));
    }

    void ResolveDashHitboxShape(out float radius, out float height, out float localY, out float forwardZ)
    {
        float agentRadius = agent != null ? agent.radius : 0.4f;
        float agentHeight = agent != null ? agent.height : 1.8f;
        float bodyRadius = agentRadius;
        float bodyHeight = agentHeight;
        float bodyCenterY = agentHeight * 0.5f;

        EnemySolidBody solidBody = GetComponentInChildren<EnemySolidBody>(true);
        CapsuleCollider solid = solidBody != null ? solidBody.BodyCollider : null;
        if (solid != null)
        {
            Transform st = solid.transform;
            float scaleXZ = Mathf.Max(Mathf.Abs(st.lossyScale.x), Mathf.Abs(st.lossyScale.z));
            float scaleY = Mathf.Abs(st.lossyScale.y);
            bodyRadius = Mathf.Max(bodyRadius, solid.radius * scaleXZ);
            bodyHeight = Mathf.Max(bodyHeight, solid.height * scaleY);
            bodyCenterY = st.localPosition.y + solid.center.y * (scaleY > 1e-4f ? scaleY : 1f);
        }

        // SolidBody 外周＋プレイヤー半径ぶん届かせる。内側だけだと CC が押し出されてヒットしない。
        radius = Mathf.Max(dashHitboxRadius, bodyRadius + 0.35f);
        height = Mathf.Max(dashHitboxHeight, bodyHeight * 0.72f);
        localY = Mathf.Max(dashHitboxLocalY, bodyCenterY);
        forwardZ = dashHitboxForwardLocalZ;
    }

    // 予兆レーンの幅を、突進中の当たり判定（カプセル直径）にぴったり合わせる。
    float DashHitWidth()
    {
        ResolveDashHitboxShape(out float radius, out _, out _, out _);
        return Mathf.Max(0.08f, radius * 2f);
    }


    void SetHitboxAnimatorSyncEnabled(bool enabled)
    {
        if (hitboxAnimatorSync != null)
            hitboxAnimatorSync.enabled = enabled;
    }
}
