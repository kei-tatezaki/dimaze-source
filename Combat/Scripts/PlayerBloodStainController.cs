using UnityEngine;

/// <summary>
/// 敵への攻撃で跳ね返った返り血がプレイヤーに付くときのアンカーとフェード設定。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerBloodStainController : MonoBehaviour
{
    public static PlayerBloodStainController Instance { get; private set; }

    [SerializeField, Min(0.5f)] float fadeDurationSeconds = 5f;
    [SerializeField, Min(1)] int maxActiveStains = 10;
    [SerializeField, Min(0.05f)] float stainScale = 0.48f;
    [SerializeField, Min(0.1f)] float maxStainSize = 0.85f;
    [SerializeField] Transform stainAnchor;

    public float FadeDurationSeconds => fadeDurationSeconds;
    public int MaxActiveStains => maxActiveStains;
    public float StainScale => stainScale;
    public float MaxStainSize => maxStainSize;
    public Transform StainAnchor => stainAnchor != null ? stainAnchor : transform;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        if (stainAnchor == null)
            stainAnchor = transform;

        BloodDecalSurfaceSetup.TagPlayerReceivers(gameObject);
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public static bool TryGet(out PlayerBloodStainController controller)
    {
        controller = Instance;
        if (controller != null)
            return true;

        controller = FindFirstObjectByType<PlayerBloodStainController>(FindObjectsInactive.Exclude);
        return controller != null;
    }
}
