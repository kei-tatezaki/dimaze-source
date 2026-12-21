using DungeonGen;
using UnityEngine;

/// <summary>
/// 下位層へ戻るゲート（クリア階層の自由再訪フェーズ用）。現状は配線しない。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class StairUpInteractable : MonoBehaviour, IWorldInteractable
{
    [SerializeField] DungeonRunController runController;
    [SerializeField] DungeonModule stairModule;
    [SerializeField] int targetDepth;
    [SerializeField] string displayLabel = "interact.stairs.down";
    [Tooltip("オンならプレハブ内の Transform / BoxCollider をそのまま使う。")]
    [SerializeField] bool useHandPlacedVolume = true;

    BoxCollider volume;

    public int TargetDepth => targetDepth;

    public void Initialize(DungeonRunController controller, DungeonModule stair, int depth)
    {
        runController = controller;
        stairModule = stair;
        targetDepth = depth;
        if (!useHandPlacedVolume)
            SnapVolumeToStairModule();
        EnsureVolume();
    }

    void Awake()
    {
        EnsureVolume();
        Collider legacy = GetComponent<Collider>();
        if (legacy != null)
            legacy.isTrigger = true;
    }

    void EnsureVolume()
    {
        volume = GetComponent<BoxCollider>();
        if (volume == null)
            volume = gameObject.AddComponent<BoxCollider>();
        volume.isTrigger = true;

        if (stairModule == null)
            return;

        if (useHandPlacedVolume)
            return;

        Bounds b = stairModule.WorldBounds();
        volume.size = new Vector3(
            Mathf.Max(2.4f, b.size.x * 0.65f),
            Mathf.Max(2f, b.size.y * 0.9f),
            Mathf.Max(2.4f, b.size.z * 0.65f));
        volume.center = Vector3.zero;
    }

    void SnapVolumeToStairModule()
    {
        if (stairModule == null || useHandPlacedVolume)
            return;

        Bounds b = stairModule.WorldBounds();
        transform.position = new Vector3(b.center.x, b.min.y + 0.55f, b.center.z);
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable() => WorldInteractableRegistry.Unregister(this);

    public bool IsAvailable(Transform player)
    {
        // 再訪フェーズまで無効（上り進行のみ）。
        return false;
    }

    public string GetDisplayLabel() => GameStrings.ResolveLabel(displayLabel);

    public Sprite GetDisplayIcon() => null;

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(volume, player);

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;

        return runController != null && runController.TryAscendStair(stairModule, targetDepth);
    }
}
