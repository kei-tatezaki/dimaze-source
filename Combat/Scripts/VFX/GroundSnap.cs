using UnityEngine;

/// <summary>
/// 出た瞬間に、真下の床へ自分を合わせる（敵やプレイヤーの体は飛ばす）。火柱など、床から立ち上がるエフェクト用（2026-10-03）。
/// Awake で合わせるので、同じ物に付いたパーティクルの最初の放出より先に効く。
/// </summary>
[DisallowMultipleComponent]
public sealed class GroundSnap : MonoBehaviour
{
    [SerializeField, Min(0.5f)] float maxDrop = 8f;

    /// <summary>true なら床へ合わせない（壁に貼る炎など。動き出す前に立てる）。</summary>
    [System.NonSerialized] public bool Skip;

    void Awake()
    {
        if (Skip)
            return;
        Vector3 p = transform.position;
        RaycastHit[] hits = Physics.RaycastAll(p + Vector3.up * 0.6f, Vector3.down, maxDrop, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue; bool any = false; Vector3 found = p;
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || c is CharacterController || c.GetComponentInParent<Health>() != null)
                continue;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic)
                continue;
            if (hits[i].distance < best) { best = hits[i].distance; found = hits[i].point; any = true; }
        }
        if (any)
            transform.position = found;
        transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
    }
}
