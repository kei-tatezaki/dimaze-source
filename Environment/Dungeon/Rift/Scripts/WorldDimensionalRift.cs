using System;
using System.Collections;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 次元の裂け目。罠宝箱の代わりに強制戦闘部屋の起点として置く。
/// プレイヤーが近づくと脈動して「何か起こる」と予告し、E で触れると戦闘が始まる。
/// 宝箱（<see cref="WorldTreasureChest"/>）は純粋な報酬として別用途に残す。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public class WorldDimensionalRift : MonoBehaviour, IWorldInteractable, IForcedCombatRoomTrigger
{
    enum RiftState
    {
        /// <summary>未起動。</summary>
        Dormant,

        /// <summary>起動済み・戦闘中。</summary>
        Active,

        /// <summary>戦闘クリア後、収束中。</summary>
        Closing,

        /// <summary>閉じ切った。</summary>
        Sealed,
    }

    [Header("表示")]
    [SerializeField] string displayLabel = "interact.rift.touch";
    [SerializeField] Sprite displayIcon;

    [Header("接近判定")]
    [Tooltip("E を出す範囲。空なら同じ GameObject の BoxCollider。")]
    [SerializeField] BoxCollider interactVolume;
    [Tooltip("この距離まで近づくと脈動を始める（予告演出）。インタラクト範囲より広く取る。")]
    [SerializeField, Min(0.5f)] float awarenessRadius = 7f;

    [Header("演出")]
    [SerializeField] DimensionalRiftVisual visual;
    [Tooltip("起動フラッシュから戦闘開始通知までの溜め。0 なら即時。")]
    [SerializeField, Min(0f)] float awakenLeadTime = 0.45f;
    [Tooltip("クリア後、閉じ切ったとみなすまでの秒数。")]
    [SerializeField, Min(0f)] float sealDuration = 1.8f;

    [Header("音")]
    [SerializeField] AudioSource humSource;
    [SerializeField] AudioClip awakenClip;
    [SerializeField] AudioClip sealClip;
    [Tooltip("待機時のハム音量。接近すると下の値まで上がる。")]
    [SerializeField, Range(0f, 1f)] float humVolumeDormant = 0.12f;
    [SerializeField, Range(0f, 1f)] float humVolumeNear = 0.45f;
    [SerializeField, Range(0f, 1f)] float humVolumeActive = 0.7f;

    [Header("報酬（任意 / 既定は敵ドロップのみ）")]
    [Tooltip("空のままなら裂け目自体は何も落とさない。後から報酬を持たせたくなったらここに入れる。")]
    [SerializeField] LootBurstDropSpawner.DropEntry[] drops = Array.Empty<LootBurstDropSpawner.DropEntry>();
    [SerializeField, Range(0f, 1f)] float continueDropChance = 0.35f;
    [SerializeField] LootBurstDropSpawner.Settings dropSettings = LootBurstDropSpawner.Settings.Default;
    [Tooltip("クリア時にここへ Prefab を割り当てると、裂け目が閉じたあとに出現する（例: 本物の宝箱）。")]
    [SerializeField] GameObject clearRewardPrefab;
    [SerializeField] Vector3 clearRewardLocalOffset = Vector3.zero;

    [Header("イベント")]
    [Tooltip("起動した瞬間。カメラシェイクや BGM 切替をここから呼ぶ。")]
    public UnityEvent onRiftAwakened;
    [Tooltip("閉じ切った瞬間。")]
    public UnityEvent onRiftSealed;

    IWorldInteractGate _gate;
    RiftState _state = RiftState.Dormant;
    Transform _player;
    float _playerSearchTimer;
    bool _playerNear;

    void Reset()
    {
        interactVolume = GetComponent<BoxCollider>();
        if (interactVolume == null)
            interactVolume = gameObject.AddComponent<BoxCollider>();

        interactVolume.isTrigger = true;
        interactVolume.size = new Vector3(2.6f, 3.2f, 2.6f);
        interactVolume.center = new Vector3(0f, 1.6f, 0f);
    }

    void Awake()
    {
        if (interactVolume == null)
            interactVolume = GetComponent<BoxCollider>();
        if (visual == null)
            visual = GetComponentInChildren<DimensionalRiftVisual>(true);

        if (dropSettings.burstHorizontalMax <= 0f)
            dropSettings = LootBurstDropSpawner.Settings.Default;

        EnsureExcludedFromNavMeshBuild();
        ApplyMood(DimensionalRiftVisual.RiftMood.Dormant);
        ApplyHumVolume(humVolumeDormant);
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable() => WorldInteractableRegistry.Unregister(this);

    void Update()
    {
        if (_state != RiftState.Dormant)
            return;

        UpdateProximityMood();
    }

    void EnsureExcludedFromNavMeshBuild()
    {
        NavMeshModifier modifier = GetComponent<NavMeshModifier>();
        if (modifier == null)
            modifier = gameObject.AddComponent<NavMeshModifier>();

        modifier.ignoreFromBuild = true;
        modifier.applyToChildren = true;
    }

    // ---- 予告演出 -----------------------------------------------------

    void UpdateProximityMood()
    {
        Transform player = ResolvePlayer();
        bool near = player != null
            && (player.position - transform.position).sqrMagnitude <= awarenessRadius * awarenessRadius;

        if (near == _playerNear)
            return;

        _playerNear = near;
        ApplyMood(near ? DimensionalRiftVisual.RiftMood.Stirring : DimensionalRiftVisual.RiftMood.Dormant);
        ApplyHumVolume(near ? humVolumeNear : humVolumeDormant);
    }

    Transform ResolvePlayer()
    {
        if (_player != null)
            return _player;

        _playerSearchTimer -= Time.deltaTime;
        if (_playerSearchTimer > 0f)
            return null;

        _playerSearchTimer = 0.5f;
        GameObject found = GameObject.FindGameObjectWithTag("Player");
        if (found != null)
            _player = found.transform;

        return _player;
    }

    void ApplyMood(DimensionalRiftVisual.RiftMood mood)
    {
        if (visual != null)
            visual.SetMood(mood);
    }

    void ApplyHumVolume(float volume)
    {
        if (humSource == null)
            return;

        humSource.volume = volume;
        if (volume > 0.001f && !humSource.isPlaying)
            humSource.Play();
    }

    // ---- IWorldInteractable -------------------------------------------

    public bool IsAvailable(Transform player)
    {
        if (_state != RiftState.Dormant || !isActiveAndEnabled)
            return false;

        if (player != null)
            _player = player;

        return WorldInteractableVolume.IsInside(interactVolume, player);
    }

    public string GetDisplayLabel() => GameStrings.ResolveLabel(displayLabel);

    public Sprite GetDisplayIcon() => displayIcon;

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(interactVolume, player);

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;

        // ゲート（強制戦闘部屋）が未クリアなら、その拒否がそのまま戦闘開始トリガーになる。
        if (_gate != null && !_gate.CanInteract(player))
        {
            Awaken();
            _gate.OnInteractBlocked(player);
            return true;
        }

        // ゲート無し／既にクリア済み: 触れても静かに開いて閉じるだけ。
        Awaken();
        StartCoroutine(CoSealAfterDelay(awakenLeadTime + 0.6f));
        return true;
    }

    void Awaken()
    {
        if (_state != RiftState.Dormant)
            return;

        _state = RiftState.Active;
        ApplyMood(DimensionalRiftVisual.RiftMood.Awakening);
        ApplyHumVolume(humVolumeActive);

        if (awakenClip != null)
            GameSfx.PlayAtPoint(awakenClip, transform.position);

        onRiftAwakened?.Invoke();
    }

    // ---- IForcedCombatRoomTrigger --------------------------------------

    public void SetInteractGate(IWorldInteractGate gate) => _gate = gate;

    public void ClearInteractGate() => _gate = null;

    public bool IsTriggerConsumed => _state == RiftState.Closing || _state == RiftState.Sealed;

    public Transform TriggerTransform => transform;

    public void OnEncounterBegan()
    {
        // 起動フラッシュ後、戦闘中の荒れた状態へ。Visual 側が自動で Raging に落ちる。
        Awaken();
    }

    public void OnEncounterCleared()
    {
        if (_state == RiftState.Closing || _state == RiftState.Sealed)
            return;

        _state = RiftState.Closing;
        StartCoroutine(CoSeal());
    }

    IEnumerator CoSealAfterDelay(float delay)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        if (_state == RiftState.Active)
        {
            _state = RiftState.Closing;
            yield return CoSeal();
        }
    }

    IEnumerator CoSeal()
    {
        ApplyMood(DimensionalRiftVisual.RiftMood.Collapsing);
        ApplyHumVolume(0f);

        if (humSource != null)
            humSource.Stop();

        if (sealClip != null)
            GameSfx.PlayAtPoint(sealClip, transform.position);

        if (sealDuration > 0f)
            yield return new WaitForSeconds(sealDuration);

        SpawnClearRewards();

        _state = RiftState.Sealed;
        onRiftSealed?.Invoke();
    }

    void SpawnClearRewards()
    {
        if (drops != null && drops.Length > 0)
            LootBurstDropSpawner.SpawnChainedBurst(transform, drops, continueDropChance, dropSettings);

        if (clearRewardPrefab != null)
        {
            Vector3 pos = transform.TransformPoint(clearRewardLocalOffset);
            Instantiate(clearRewardPrefab, pos, transform.rotation, transform.parent);
        }
    }

    void OnDrawGizmosSelected()
    {
        BoxCollider box = interactVolume != null ? interactVolume : GetComponent<BoxCollider>();
        if (box != null)
        {
            Gizmos.color = new Color(0.35f, 0.75f, 1f, 0.35f);
            Gizmos.matrix = box.transform.localToWorldMatrix;
            Gizmos.DrawCube(box.center, box.size);
        }

        Gizmos.matrix = Matrix4x4.identity;
        Gizmos.color = new Color(0.35f, 0.75f, 1f, 0.55f);
        Gizmos.DrawWireSphere(transform.position, awarenessRadius);

        LootBurstDropSpawner.DrawGizmos(transform, dropSettings);
    }
}
