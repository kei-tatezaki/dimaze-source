using UnityEngine;

/// <summary>
/// プレイヤーに手配置した Free Slash「Slash VFX」を Z 発動時に再生する。
/// Player の子に Slash VFX プレハブを置き、このコンポーネントを付ける。
/// </summary>
[DisallowMultipleComponent]
public class PlayerSlashCastVfx : MonoBehaviour
{
    [SerializeField] Transform slashVisualRoot;

    void Awake()
    {
        if (slashVisualRoot == null)
            slashVisualRoot = transform;
    }

    public void PlayAt(Transform anchor, Vector3 localOffset, Vector3 fireDirection)
    {
        if (anchor == null || slashVisualRoot == null)
            return;

        Vector3 dir = fireDirection;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            dir = anchor.forward;
        else
            dir.Normalize();

        Quaternion aimRotation = Quaternion.LookRotation(dir, Vector3.up);
        Vector3 pos = anchor.position + aimRotation * localOffset;
        slashVisualRoot.SetPositionAndRotation(pos, aimRotation);
        slashVisualRoot.gameObject.SetActive(true);
        FreeSlashVfxUtility.PlayAllParticleSystems(slashVisualRoot.gameObject);
    }

    public void PlayAt(Transform anchor, Vector3 localOffset)
    {
        PlayAt(anchor, localOffset, anchor != null ? anchor.forward : Vector3.forward);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (slashVisualRoot == null)
            slashVisualRoot = transform;
    }
#endif
}
