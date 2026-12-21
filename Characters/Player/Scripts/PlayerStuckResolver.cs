using UnityEngine;

/// <summary>
/// CharacterController がジオメトリに食い込んで動けなくなった状態から自動で押し出す。
///
/// ■ なぜ要るのか
/// <see cref="CharacterController"/> には押し出し（デペネトレーション）が無い。
/// スイープ移動なので普通は埋まらないが、
///   ・角度の付いた 2 枚のコライダが作る入隅
///   ・重なって置かれた見えない壁（StoneBallRoom の Guards/ など）
/// に高速で突っ込むと、フレーム内で両方から押し返されて内部に取り残される。
/// 一度そうなると Move() のスイープが開始点で既に重なっているため、
/// 通常移動（低速）ではどの方向へもほぼ進めない＝はまる。
/// 回避（12.5 m/s）だけ一撃の変位が大きいので偶発的に抜けられる、という
/// 「回避すると抜け出せる」挙動になる。
///
/// ■ 何をするか
/// 毎フレーム、自分のカプセルと重なっているコライダを列挙し、
/// <see cref="Physics.ComputePenetration"/> で最短の押し出しベクトルを合成して脱出させる。
///
/// ■ 接地でガタつかないための閾値
/// CharacterController は skinWidth の分だけ常に床へわずかに食い込んで静止する。
/// そこまで拾うと毎フレーム上へ押されてプレイヤーが浮いて震える。
/// <see cref="minPenetration"/> 以上の「明らかに深い」食い込みだけを対象にする。
///
/// ■ 使い方
/// Player プレハブ（CharacterController と同じ GameObject）に付けるだけ。
/// </summary>
[RequireComponent(typeof(CharacterController))]
[DisallowMultipleComponent]
public sealed class PlayerStuckResolver : MonoBehaviour
{
    [SerializeField] CharacterController characterController;

    [Tooltip("押し出し対象にするレイヤー。トリガーは常に無視する。")]
    [SerializeField] LayerMask blockingLayers = ~0;

    [Tooltip("この深さ未満の食い込みは無視する（メートル）。\n"
        + "接地時の skinWidth 分のめり込みを拾って震えるのを防ぐ。"
        + " CharacterController の skinWidth より十分大きく取る。")]
    [SerializeField, Min(0.001f)] float minPenetration = 0.06f;

    [Tooltip("1 フレームで押し出す最大距離（メートル）。"
        + " 大きすぎると壁抜けの原因になる。")]
    [SerializeField, Min(0.01f)] float maxPushPerFrame = 0.35f;

    [Tooltip("押し出したあとに残す余白（メートル）。")]
    [SerializeField, Min(0f)] float separationMargin = 0.01f;

    [SerializeField] bool logResolves;

    static readonly Collider[] s_Overlaps = new Collider[16];

    void Reset()
    {
        characterController = GetComponent<CharacterController>();
    }

    void Awake()
    {
        if (characterController == null)
            characterController = GetComponent<CharacterController>();
    }

    // 移動処理（回避・通常移動）がすべて終わったあとに呼ぶ。
    void LateUpdate()
    {
        TryResolve();
    }

    /// <returns>押し出しを行ったら true。</returns>
    public bool TryResolve()
    {
        if (characterController == null
            || !characterController.enabled
            || !characterController.gameObject.activeInHierarchy)
            return false;

        float radius = characterController.radius;
        if (radius <= 0f)
            return false;

        // ワールド空間のカプセル端点。
        Vector3 center = transform.TransformPoint(characterController.center);
        Vector3 up = transform.up;
        float halfSegment = Mathf.Max(0f, characterController.height * 0.5f - radius);
        Vector3 top = center + up * halfSegment;
        Vector3 bottom = center - up * halfSegment;

        int count = Physics.OverlapCapsuleNonAlloc(
            bottom, top, radius, s_Overlaps, blockingLayers, QueryTriggerInteraction.Ignore);

        Vector3 push = Vector3.zero;
        Collider deepest = null;
        float deepestDistance = 0f;

        for (int i = 0; i < count; i++)
        {
            Collider other = s_Overlaps[i];
            if (other == null || other == characterController)
                continue;

            // 自分の子（武器の判定など）は無視。
            if (other.transform.IsChildOf(transform))
                continue;

            // 凹メッシュコライダは ComputePenetration が扱えず、常に false を返す。
            // 呼んでも害は無いので分岐は入れない。
            bool overlapped = Physics.ComputePenetration(
                characterController, transform.position, transform.rotation,
                other, other.transform.position, other.transform.rotation,
                out Vector3 direction, out float distance);

            if (!overlapped || distance < minPenetration)
                continue;

            push += direction * (distance + separationMargin);

            if (distance > deepestDistance)
            {
                deepestDistance = distance;
                deepest = other;
            }
        }

        if (push.sqrMagnitude < 1e-8f)
            return false;

        if (push.magnitude > maxPushPerFrame)
            push = push.normalized * maxPushPerFrame;

        // Move() は開始点で既に重なっていると当てにならないので、
        // CharacterController を一旦切って座標を直接書き、内部状態を同期させる。
        characterController.enabled = false;
        transform.position += push;
        characterController.enabled = true;

        if (logResolves)
        {
            Debug.Log(
                $"[PlayerStuckResolver] '{(deepest != null ? deepest.name : "?")}' から "
                + $"{push.magnitude:F3}m 押し出しました（最大食い込み {deepestDistance:F3}m）。",
                this);
        }

        return true;
    }
}
