using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Persistent ブートストラップ上の唯一の EventSystem。Additive 読み込み中もブートストラップシーンは残るため DDOL は使わない。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(EventSystem))]
public sealed class PersistentBootstrapEventSystem : MonoBehaviour
{
    static PersistentBootstrapEventSystem s_instance;

    void Awake()
    {
        if (s_instance != null && s_instance != this)
        {
            Destroy(gameObject);
            return;
        }

        s_instance = this;
        gameObject.hideFlags = HideFlags.None;
    }

    void OnDestroy()
    {
        if (s_instance == this)
            s_instance = null;
    }
}
