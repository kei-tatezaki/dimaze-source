using UnityEngine;

/// <summary>粒の出どころを骨に追従させる（親子付けせずに）。</summary>
public sealed class ElementFollow : MonoBehaviour
{
    public Transform target;
    public Vector3 offset;
    public bool faceForward;

    public void Snap()
    {
        if (target == null)
            return;
        transform.position = target.position + offset;
        transform.rotation = faceForward
            ? Quaternion.LookRotation(target.root.forward, Vector3.up)
            : Quaternion.identity;
    }

    void LateUpdate() => Snap();
}
