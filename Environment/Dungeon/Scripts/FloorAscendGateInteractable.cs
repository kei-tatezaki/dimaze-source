using DungeonGen;
using UnityEngine;

/// <summary>
/// 層クリア後に E でショップへ進むゲート（次層はショップで選択）。
/// 見た目は大きめのゲートボリューム。階段メッシュ上に置いてもよい。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class FloorAscendGateInteractable : MonoBehaviour, IWorldInteractable
{
    [SerializeField] DungeonRunController runController;
    [SerializeField] DungeonModule gateModule;
    [SerializeField] int sourceDepth;
    [SerializeField] string displayLabel = "進む";
    [Tooltip("オンならプレハブ内の Transform / BoxCollider をそのまま使う。")]
    [SerializeField] bool useHandPlacedVolume = true;
    [SerializeField] Vector3 largeGateSize = new Vector3(4.2f, 3.2f, 4.2f);

    BoxCollider volume;

    public void Initialize(DungeonRunController controller, DungeonModule module, int depth)
    {
        runController = controller;
        gateModule = module;
        sourceDepth = depth;
        if (!useHandPlacedVolume)
            SnapVolumeToModule();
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

        if (useHandPlacedVolume)
        {
            // 手置きでも小さすぎる場合はゲートらしい大きさへ寄せる。
            Vector3 size = volume.size;
            size.x = Mathf.Max(size.x, largeGateSize.x);
            size.y = Mathf.Max(size.y, largeGateSize.y);
            size.z = Mathf.Max(size.z, largeGateSize.z);
            volume.size = size;
            return;
        }

        if (gateModule == null)
        {
            volume.size = largeGateSize;
            volume.center = new Vector3(0f, largeGateSize.y * 0.5f, 0f);
            return;
        }

        Bounds b = gateModule.WorldBounds();
        volume.size = new Vector3(
            Mathf.Max(largeGateSize.x, b.size.x * 0.55f),
            Mathf.Max(largeGateSize.y, b.size.y * 0.85f),
            Mathf.Max(largeGateSize.z, b.size.z * 0.55f));
        volume.center = new Vector3(0f, volume.size.y * 0.45f, 0f);
    }

    void SnapVolumeToModule()
    {
        if (gateModule == null || useHandPlacedVolume)
            return;

        Bounds b = gateModule.WorldBounds();
        transform.position = new Vector3(b.center.x, b.min.y + 0.55f, b.center.z);
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable() => WorldInteractableRegistry.Unregister(this);

    public bool IsAvailable(Transform player)
    {
        if (!isActiveAndEnabled || runController == null || gateModule == null)
            return false;
        return WorldInteractableVolume.IsInside(volume, player);
    }

    public string GetDisplayLabel()
    {
        return string.IsNullOrWhiteSpace(displayLabel)
            ? GameStrings.Get("interact.floor_ascend_gate")
            : GameStrings.ResolveLabel(displayLabel);
    }

    public Sprite GetDisplayIcon() => null;

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(volume, player);

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;

        if (!DungeonFloorClearService.CanOpenAscendGate(out string blockReason))
        {
            if (!string.IsNullOrEmpty(blockReason))
                GameLoopObjectiveController.FlashBlockReason(blockReason);
            return false;
        }

        return runController.TryAscendFloor(gateModule, sourceDepth);
    }
}
