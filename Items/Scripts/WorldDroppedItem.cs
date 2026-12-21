using System;
using UnityEngine;

/// <summary>
/// ドロップ用プレハブ。Sphere=拾う、Box+Rigidbody=床当たりと重力。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public class WorldDroppedItem : MonoBehaviour, IWorldInteractable
{
    public static event System.Action<string, int> ItemPickedUp;

    /// <summary>レア度込みの拾得通知。</summary>
    public static event System.Action<string, int, ItemRarity> ItemPickedUpDetailed;

    /// <summary>レア度＋個体値込みの拾得通知。取得演出はこちらを使う。</summary>
    public static event System.Action<string, int, ItemRarity, int> ItemPickedUpWithRoll;

    const string DroppedItemLayerName = "DroppedItem";
    const int DefaultLayer = 0;

    static bool dropLayerCollisionsConfigured;

    [SerializeField] string itemId;
    [SerializeField] ItemData itemData;

    [Header("拾得")]
    [SerializeField] bool autoPickup = true;

    // 2026-11-06 本人「全部のアイテム」を自動回収に。落ちて止まったアイテムは、プレイヤーがこの距離に入ると
    // 吸い寄せられて手元まで飛んでくる（コインの吸い寄せ CoinMagnet と同じ考え方）。持ち物に入らないときは寄ってこない。
    [Header("吸い寄せ")]
    [SerializeField] bool magnetToPlayer = true;
    [SerializeField, Min(0f)] float magnetRadius = 9f;
    [SerializeField, Min(0.5f)] float magnetStartSpeed = 5f;
    [SerializeField, Min(0f)] float magnetAcceleration = 30f;
    bool _magnetActive;
    float _magnetSpeed;

    [Header("コライダー")]
    [SerializeField, Min(0.2f)] float pickupRadius = 1.35f;
    [SerializeField] Vector3 pickupSphereCenter;
    [SerializeField] Vector3 physicsBoxSize = new Vector3(0.45f, 0.22f, 0.45f);
    [SerializeField] Vector3 physicsBoxCenter = new Vector3(0f, 0.12f, 0f);

    [Header("見た目")]
    [SerializeField] Transform visualRoot;
    [SerializeField] bool applyVisualScale;
    [SerializeField] Vector3 visualScale = Vector3.one;
    [SerializeField] bool rotateVisual = true;
    [SerializeField] float rotateSpeedDegrees = 48f;

    SphereCollider pickupCollider;
    BoxCollider physicsBoxCollider;
    Rigidbody rb;
    bool pickupEnabled = true;
    bool physicsStarted;
    float dropStartTime;
    float nextStuckCheckTime;
    int magicStonePickupLevel = -1;
    ItemRarity weaponRarity = ItemRarity.Common;
    int weaponRoll = WeaponRarityRules.NeutralRoll;
    // 武器のオプション（2026-10-12）。空なら拾ったときに抽選される。持ち物から落とした武器はそのまま引き継ぐ。
    string weaponAffixCode = string.Empty;
    WorldDropRarityBeacon rarityBeacon;

    Transform cachedPlayer;
    float nextPlayerLookupTime;

    const float FloorNormalMinY = 0.55f;
    const float MaxDropDuration = 2.5f;
    const float StuckCheckInterval = 0.12f;
    static readonly int GroundLayerMask = 1 << DefaultLayer;

    // --- 壁抜け防止 ---
    // ダンジョンの壁コライダーは厚さ 0.23m 程度しかなく、初速の乗ったドロップは
    // CCD でも稀に貫通する。毎 FixedUpdate で「前回の安全地点 → 現在地」を
    // スイープ判定し、壁を越えた瞬間に手前へ引き戻して着地させる。
    const float ContainmentProbeRadius = 0.10f;
    const float ContainmentSkin = 0.10f;
    const float ContainmentProbeLift = 0.14f;
    const float ContainmentFallTolerance = 1.5f;

    Vector3 lastSafePosition;
    bool hasSafePosition;

    /// <summary>ドロップが当たる（＝すり抜けてはいけない）レイヤー。</summary>
    public static int DropBlockerMask => GroundLayerMask;

    /// <summary>この値以上の法線 Y を床とみなす。壁判定はこれより小さいもの。</summary>
    public static float FloorNormalThreshold => FloorNormalMinY;

    public string ItemId => !string.IsNullOrEmpty(itemId) ? itemId : itemData != null ? itemData.itemId : "";
    public bool PickupEnabled => pickupEnabled;

    public void SetPickupEnabled(bool enabled) => pickupEnabled = enabled;

    // 自分で捨てた物を着地した瞬間に拾い直してしまうのを防ぐための猶予。
    // 捨てる位置(前方1.15m)が取得半径(1.35m)の内側なので、これが無いと必ず拾い戻す。
    float autoPickupBlockedUntil = -1f;

    public bool IsAutoPickupBlocked => Time.time < autoPickupBlockedUntil;

    /// <summary>この秒数のあいだ自動取得だけを止める。手動取得や他の処理には影響しない。</summary>
    public void BlockAutoPickupFor(float seconds)
    {
        if (seconds <= 0f)
            return;

        float until = Time.time + seconds;
        if (until > autoPickupBlockedUntil)
            autoPickupBlockedUntil = until;
    }

    /// <summary>魔石: 拾得時の Lv（-1 で既定 Lv.1）。</summary>
    public void ConfigureMagicStonePickupLevel(int level)
    {
        magicStonePickupLevel = MagicStoneRules.ClampLevel(level);

        // レア度付きの魔石（Banja鉱石）は Lv がそのままレア度。
        // 拾ったときの通知（ItemPickedUpDetailed）は weaponRarity を運ぶので、ここでも揃えておく。
        ResolveItemId();
        if (MagicStoneRules.UsesRarityTiers(itemData))
        {
            weaponRarity = MagicStoneRules.RarityFromLevel(magicStonePickupLevel);
            RefreshRarityBeacon();
        }
    }

    /// <summary>レア度付きの魔石: 拾得時のレア度（Lv に変換して持つ）。</summary>
    public void ConfigureMagicStoneRarity(ItemRarity rarity) =>
        ConfigureMagicStonePickupLevel(MagicStoneRules.LevelFromRarity(rarity));

    /// <summary>この落とし物が見せるレア度。武器・レア度付き魔石は個体の値、それ以外は ItemData の値。</summary>
    ItemRarity ResolveShownRarity()
    {
        ResolveItemId();
        if (WeaponRarityRules.SupportsRarity(itemData))
            return weaponRarity;
        if (MagicStoneRules.UsesRarityTiers(itemData))
            return MagicStoneRules.RarityFromLevel(magicStonePickupLevel > 0 ? magicStonePickupLevel : 1);
        return itemData != null ? itemData.rarity : ItemRarity.Common;
    }

    /// <summary>武器: 拾得時のレア度と個体値。武器以外では無視される。</summary>
    public void ConfigureWeaponRarity(ItemRarity rarity, int roll)
    {
        weaponRarity = WeaponRarityRules.Clamp(rarity);
        weaponRoll = WeaponRarityRules.ClampRoll(roll);
        RefreshRarityBeacon();
    }

    /// <summary>光の柱の色をレア度に合わせる。武器以外は ItemData のレア度を使う。</summary>
    void RefreshRarityBeacon()
    {
        if (rarityBeacon == null)
            rarityBeacon = this.GetComponentOrNull<WorldDropRarityBeacon>() ?? GetComponentInChildren<WorldDropRarityBeacon>(true);
        if (rarityBeacon == null)
            return;

        ItemRarity shown = ResolveShownRarity();

        rarityBeacon.ApplyRarity(shown);
    }

    public void ConfigureWeaponRarity(ItemRarity rarity) =>
        ConfigureWeaponRarity(rarity, WeaponRarityRules.NeutralRoll);

    public ItemRarity WeaponRarity => weaponRarity;

    public int WeaponRoll => weaponRoll;

    /// <summary>武器: オプションの文字列（WeaponAffixSet.Encode の形）。空なら拾ったときに抽選。</summary>
    public void ConfigureWeaponAffixes(string affixCode) => weaponAffixCode = affixCode ?? string.Empty;

    public string WeaponAffixCode => weaponAffixCode;

    /// <summary>
    /// この落とし物の ItemData。プレハブが直接 itemData を持っていればそれを返すので、
    /// ItemBox の itemDataList に未登録のアイテムでも解決できる。
    /// </summary>
    public ItemData ResolveItemDataRef()
    {
        ResolveItemId();
        return itemData;
    }

    /// <summary>この落とし物がレア度を持つ武器か。</summary>
    bool IsRarityWeapon()
    {
        ResolveItemId();
        return WeaponRarityRules.SupportsRarity(itemData);
    }

    /// <summary>重力＋初速でドロップ開始（敵ドロップ／シーン配置共通）。</summary>
    /// <param name="autoPickupBlockSeconds">
    /// 着地後もこの秒数だけ自動取得を止める。0 なら従来どおり着地した時点で拾える。
    /// インベントリから捨てたときだけ指定する想定（敵や宝箱のドロップは 0 のまま）。
    /// </param>
    public void LaunchDrop(Vector3 initialVelocity, float autoPickupBlockSeconds = 0f)
    {
        BlockAutoPickupFor(autoPickupBlockSeconds);

        if (physicsStarted)
            return;

        physicsStarted = true;
        dropStartTime = Time.time;
        nextStuckCheckTime = Time.time + StuckCheckInterval;
        SetPickupEnabled(false);
        EnsurePhysicsBoxCollider();
        DisableExtraneousColliders();
        physicsBoxCollider.enabled = true;

        rb.isKinematic = false;
        rb.useGravity = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.constraints = RigidbodyConstraints.FreezeRotation;
        rb.linearVelocity = initialVelocity;
        rb.WakeUp();

        lastSafePosition = transform.position;
        hasSafePosition = true;
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable() => WorldInteractableRegistry.Unregister(this);

    void Awake()
    {
        ConfigureDropLayerCollisions();
        ApplyDroppedItemLayerToHierarchy();

        rb = GetComponent<Rigidbody>();
        ResolveItemId();
        EnsurePickupSphereCollider();
        EnsurePhysicsBoxCollider();
        physicsBoxCollider.enabled = false;
        rb.isKinematic = true;
        rb.useGravity = true;
        BindExistingVisual();
        DisableExtraneousColliders();
    }

    void Start()
    {
        RefreshRarityBeacon();

        if (!physicsStarted)
            LaunchDrop(Vector3.zero);
    }

    void Update()
    {
        if (pickupEnabled && autoPickup)
        {
            TickMagnet();
            TryAutoPickupIfPlayerNear();
        }

        if (!pickupEnabled || !rotateVisual || visualRoot == null || rotateSpeedDegrees <= 0f)
            return;

        visualRoot.Rotate(Vector3.up, rotateSpeedDegrees * Time.deltaTime, Space.World);
    }

    void TickMagnet()
    {
        if (!magnetToPlayer || magnetRadius <= 0f || IsAutoPickupBlocked || !PlayerInputModeState.AllowsWorldInteraction)
        {
            StopMagnet();
            return;
        }
        Transform player = ResolvePlayerTransform();
        if (player == null)
            return;
        Vector3 target = player.position + Vector3.up * 0.8f;
        Vector3 to = target - transform.position;
        float dist = to.magnitude;
        if (!_magnetActive)
        {
            if (dist > magnetRadius || !HasInventoryRoomCached())
                return;
            _magnetActive = true;
            _magnetSpeed = magnetStartSpeed;
            if (rb != null) rb.isKinematic = true;
        }
        else if (!HasInventoryRoomCached())
        {
            StopMagnet();   // 途中で持ち物が埋まったら、その場で落ちる
            return;
        }
        _magnetSpeed += magnetAcceleration * Time.deltaTime;
        float step = Mathf.Min(dist, _magnetSpeed * Time.deltaTime);
        if (dist > 1e-4f)
            transform.position += to / dist * step;
    }

    /// <summary>吸い寄せをやめる。真下の床へ置き直す（前は止めた所で宙に浮いたままだった・2026-11-13 見回り）。</summary>
    void StopMagnet()
    {
        if (!_magnetActive) return;
        _magnetActive = false;
        TrySnapToFloorBelow(force: true);   // 落ち着いた落とし物は当たりを切った kinematic なので、物理で落とさず置き直す
    }

    void TryAutoPickupIfPlayerNear()
    {
        if (IsAutoPickupBlocked)
            return;

        if (!PlayerInputModeState.AllowsWorldInteraction)
            return;

        Transform player = ResolvePlayerTransform();
        if (player == null || !CanPickup(player))
            return;

        TryPickup();
    }

    Transform ResolvePlayerTransform()
    {
        if (cachedPlayer != null)
            return cachedPlayer;

        if (Time.time < nextPlayerLookupTime)
            return null;

        nextPlayerLookupTime = Time.time + 0.35f;
        GameObject playerGo = GameObject.FindGameObjectWithTag("Player");
        cachedPlayer = playerGo != null ? playerGo.transform : null;
        return cachedPlayer;
    }

    void FixedUpdate()
    {
        if (!physicsStarted || pickupEnabled || rb == null)
            return;

        // 壁を越えていたらここで引き戻して着地済みになる。
        if (!GuardAgainstWallPenetration())
            return;

        if (Time.time - dropStartTime > MaxDropDuration)
        {
            TrySnapToFloorBelow(force: true);
            FinishDropSettling();
            return;
        }

        if (Time.time < nextStuckCheckTime)
            return;

        nextStuckCheckTime = Time.time + StuckCheckInterval;

        if (!ShouldTreatAsStuck())
            return;

        if (TrySnapToFloorBelow(force: true) && rb.linearVelocity.sqrMagnitude < 0.5f)
            FinishDropSettling();
    }

    /// <summary>
    /// 「前回の安全地点 → 現在地」を毎 FixedUpdate でスイープし、壁を越えていたら
    /// 手前へ引き戻して着地させる。false を返したらこのフレームの処理は打ち切り。
    /// </summary>
    bool GuardAgainstWallPenetration()
    {
        Vector3 current = transform.position;

        if (!hasSafePosition)
        {
            lastSafePosition = current;
            hasSafePosition = true;
            return true;
        }

        Vector3 lift = Vector3.up * (physicsBoxCenter.y + ContainmentProbeLift);
        Vector3 from = lastSafePosition + lift;
        Vector3 delta = (current + lift) - from;
        float distance = delta.magnitude;

        if (distance > 0.0001f)
        {
            Vector3 direction = delta / distance;
            if (Physics.SphereCast(
                    from,
                    ContainmentProbeRadius,
                    direction,
                    out RaycastHit hit,
                    distance,
                    GroundLayerMask,
                    QueryTriggerInteraction.Ignore)
                && hit.normal.y < FloorNormalMinY)
            {
                Vector3 stop = hit.point + hit.normal * (ContainmentProbeRadius + ContainmentSkin);
                stop.y = lastSafePosition.y;
                SnapBackAndSettle(stop);
                return false;
            }
        }

        if (HasFloorBelow(current))
        {
            lastSafePosition = current;
            return true;
        }

        // 床が無い＝部屋の外・奈落。落下し始めたら安全地点へ戻す。
        if (current.y < lastSafePosition.y - ContainmentFallTolerance)
        {
            SnapBackAndSettle(lastSafePosition);
            return false;
        }

        return true;
    }

    bool HasFloorBelow(Vector3 position)
    {
        Vector3 origin = position + Vector3.up * 0.5f;
        return Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 6f, GroundLayerMask, QueryTriggerInteraction.Ignore)
            && hit.normal.y >= FloorNormalMinY;
    }

    void SnapBackAndSettle(Vector3 position)
    {
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }

        transform.position = position;
        lastSafePosition = position;
        FinishDropSettling();
    }

    void OnCollisionEnter(Collision collision)
    {
        if (!physicsStarted || pickupEnabled)
            return;

        if (collision == null || collision.collider == null)
            return;

        if (!IsGroundLayer(collision.collider.gameObject.layer))
            return;

        if (TryGetFloorContactNormal(collision, out Vector3 normal) && normal.y >= FloorNormalMinY)
        {
            if (rb.linearVelocity.y > 0.25f)
                return;

            TrySnapToFloorBelow(force: true);
            if (rb.linearVelocity.sqrMagnitude < 0.25f)
                FinishDropSettling();
            return;
        }

        ApplyWallSlide(collision);
        if (TrySnapToFloorBelow(force: true) && ShouldTreatAsStuck())
            FinishDropSettling();
    }

    void OnCollisionStay(Collision collision)
    {
        if (!physicsStarted || pickupEnabled)
            return;

        if (collision == null || collision.collider == null || !IsGroundLayer(collision.collider.gameObject.layer))
            return;

        if (TryGetFloorContactNormal(collision, out Vector3 normal) && normal.y >= FloorNormalMinY)
        {
            if (rb != null && rb.linearVelocity.sqrMagnitude < 0.08f && rb.linearVelocity.y <= 0.1f)
            {
                TrySnapToFloorBelow(force: true);
                FinishDropSettling();
            }

            return;
        }

        ApplyWallSlide(collision);
    }

    static bool TryGetFloorContactNormal(Collision collision, out Vector3 normal)
    {
        normal = Vector3.up;
        if (collision == null || collision.contactCount == 0)
            return false;

        float bestY = float.MinValue;
        for (int i = 0; i < collision.contactCount; i++)
        {
            Vector3 contactNormal = collision.GetContact(i).normal;
            if (contactNormal.y > bestY)
            {
                bestY = contactNormal.y;
                normal = contactNormal;
            }
        }

        return bestY >= FloorNormalMinY;
    }

    bool ShouldTreatAsStuck()
    {
        if (rb == null)
            return true;

        Vector3 velocity = rb.linearVelocity;
        if (velocity.y < -0.45f)
            return false;

        return velocity.sqrMagnitude < 1.2f;
    }

    void ApplyWallSlide(Collision collision)
    {
        if (rb == null || collision == null || collision.contactCount == 0)
            return;

        Vector3 velocity = rb.linearVelocity;
        for (int i = 0; i < collision.contactCount; i++)
        {
            Vector3 normal = collision.GetContact(i).normal;
            if (normal.y >= FloorNormalMinY)
                continue;

            float intoWall = Vector3.Dot(velocity, normal);
            if (intoWall < 0f)
                velocity -= normal * intoWall;
        }

        velocity.y = Mathf.Min(velocity.y, -1.5f);
        rb.WakeUp();
        rb.linearVelocity = velocity;
    }

    bool TrySnapToFloorBelow(bool force = false)
    {
        float halfHeight = physicsBoxCenter.y + physicsBoxSize.y * 0.5f + 0.02f;
        // まず少し上から（2m 上からだと低い天井の上面に当たり、天井の上へ置かれることがあった・2026-11-13 見回り）。
        // 当たらなければ（床にめり込んでいる）2m 上から
        if (!Physics.Raycast(transform.position + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 4.5f, GroundLayerMask, QueryTriggerInteraction.Ignore)
            && !Physics.Raycast(transform.position + Vector3.up * 2f, Vector3.down, out hit, 6f, GroundLayerMask, QueryTriggerInteraction.Ignore))
            return false;

        if (hit.normal.y < FloorNormalMinY)
            return false;

        float groundY = hit.point.y + halfHeight;
        if (!force && rb != null && transform.position.y - groundY > 0.25f && rb.linearVelocity.y < -0.35f)
            return false;

        if (Mathf.Abs(transform.position.y - groundY) < 0.03f)
            return true;

        Vector3 pos = transform.position;
        pos.y = groundY;
        transform.position = pos;

        if (rb != null)
        {
            Vector3 vel = rb.linearVelocity;
            vel.y = Mathf.Min(vel.y, 0f);
            rb.linearVelocity = vel;
        }

        return true;
    }

    void FinishDropSettling()
    {
        TrySnapToFloorBelow(force: true);

        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }

        if (physicsBoxCollider != null)
            physicsBoxCollider.enabled = false;

        SetPickupEnabled(true);
    }

    public void Configure(ItemData data, float radius = 1.35f)
    {
        itemData = data;
        itemId = data != null ? data.itemId : "";
        pickupRadius = radius;
        ResolveItemId();
        EnsurePickupSphereCollider();
        EnsurePhysicsBoxCollider();
        BindExistingVisual();
    }

    static bool IsGroundLayer(int layer) => layer == DefaultLayer;

    void ResolveItemId()
    {
        if (itemData != null)
        {
            if (string.IsNullOrEmpty(itemId))
                itemId = itemData.itemId;
            return;
        }

        if (!string.IsNullOrEmpty(itemId) && ItemBox.instance != null)
            itemData = ItemBox.instance.GetItemData(itemId);
    }

    void EnsurePickupSphereCollider()
    {
        pickupCollider = FindPickupSphereCollider();
        if (pickupCollider == null)
        {
            pickupCollider = gameObject.AddComponent<SphereCollider>();
            pickupCollider.isTrigger = true;
        }

        pickupCollider.isTrigger = true;
        pickupCollider.radius = pickupRadius;
        pickupCollider.center = pickupSphereCenter;
    }

    void EnsurePhysicsBoxCollider()
    {
        physicsBoxCollider = FindPhysicsBoxCollider();
        if (physicsBoxCollider == null)
        {
            physicsBoxCollider = gameObject.AddComponent<BoxCollider>();
            physicsBoxCollider.isTrigger = false;
        }

        physicsBoxCollider.isTrigger = false;
        physicsBoxCollider.size = physicsBoxSize;
        physicsBoxCollider.center = physicsBoxCenter;
        physicsBoxCollider.includeLayers = 1 << DefaultLayer;
        physicsBoxCollider.excludeLayers = 0;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void InitializeDropLayerCollisions() => ConfigureDropLayerCollisions();

    static void ConfigureDropLayerCollisions()
    {
        if (dropLayerCollisionsConfigured)
            return;

        dropLayerCollisionsConfigured = true;

        int dropLayer = LayerMask.NameToLayer(DroppedItemLayerName);
        if (dropLayer < 0)
        {
            Debug.LogWarning("[WorldDroppedItem] レイヤー DroppedItem が未設定です。TagManager に追加してください。");
            return;
        }

        for (int i = 0; i < 32; i++)
        {
            bool shouldCollide = i != dropLayer && IsGroundLayer(i);
            Physics.IgnoreLayerCollision(dropLayer, i, !shouldCollide);
        }
    }

    void ApplyDroppedItemLayerToHierarchy()
    {
        int dropLayer = LayerMask.NameToLayer(DroppedItemLayerName);
        if (dropLayer < 0)
            return;

        foreach (Transform child in GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = dropLayer;
    }

    void DisableExtraneousColliders()
    {
        foreach (Collider collider in GetComponentsInChildren<Collider>(true))
        {
            if (collider == null || collider == pickupCollider || collider == physicsBoxCollider)
                continue;

            collider.enabled = false;
        }
    }

    SphereCollider FindPickupSphereCollider()
    {
        foreach (SphereCollider sphere in GetComponents<SphereCollider>())
        {
            if (sphere != null && sphere.isTrigger)
                return sphere;
        }

        return null;
    }

    BoxCollider FindPhysicsBoxCollider()
    {
        foreach (BoxCollider box in GetComponents<BoxCollider>())
        {
            if (box != null && !box.isTrigger)
                return box;
        }

        return null;
    }

    void BindExistingVisual()
    {
        if (visualRoot == null || visualRoot == transform)
            ResolveVisualRoot();

        ApplyVisualScale();
        DisableExtraneousColliders();
        DisableVisualAnimators();
    }

    /// <summary>
    /// 武器プレハブ（弓など）に付属する Animator がドロップ表示中に勝手にアニメを再生しないよう止める。
    /// ドロップの見た目は静止＋<see cref="rotateVisual"/> の回転のみに統一する。
    /// </summary>
    void DisableVisualAnimators()
    {
        foreach (Animator animator in GetComponentsInChildren<Animator>(true))
        {
            if (animator != null)
                animator.enabled = false;
        }
    }

    void ResolveVisualRoot()
    {
        if (visualRoot != null && visualRoot != transform)
            return;

        for (int i = 0; i < transform.childCount; i++)
        {
            Transform child = transform.GetChild(i);
            if (child != null && child.GetComponentInChildren<Renderer>(true) != null)
            {
                visualRoot = child;
                return;
            }
        }

        if (transform.childCount > 0)
            visualRoot = transform.GetChild(0);
    }

    void ApplyVisualScale()
    {
        if (visualRoot == null)
            return;

        Vector3 scale = ResolveVisualScale();
        if (scale == Vector3.zero)
            return;

        visualRoot.localScale = scale;
    }

    Vector3 ResolveVisualScale()
    {
        ResolveItemId();
        if (itemData != null && itemData.IsWeapon && itemData.weaponVisualLocalScale != Vector3.zero)
            return itemData.weaponVisualLocalScale;

        if (applyVisualScale)
            return visualScale;

        return visualRoot != null ? visualRoot.localScale : Vector3.one;
    }

    public bool TryPickup()
    {
        if (!pickupEnabled)
            return false;

        ItemBox box = ItemBox.ResolveInstance();
        if (box == null)
        {
            Debug.LogWarning("[WorldDroppedItem] ItemBox がシーンにありません。", this);
            return false;
        }

        ResolveItemId();
        if (itemData != null)
            box.EnsureItemDataRegistered(itemData);

        // 手が空でバックパックが満杯なら、バックパックを通さずに手へ持たせる（2026-10-19）
        bool roomInPack = IsRarityWeapon()
            ? box.CanAddWeaponToInventory(ItemId, weaponRarity)
            : box.CanAddDroppedItemToInventory(ItemId, magicStonePickupLevel);
        if (!roomInPack && box.CanEquipWeaponDirectIfHandEmpty(ItemId))
        {
            if (!box.TryEquipWeaponDirectIfHandEmpty(ItemId, weaponRarity, weaponRoll, weaponAffixCode))
                return false;
        }
        else if (IsRarityWeapon())
        {
            if (!box.CanAddWeaponToInventory(ItemId, weaponRarity))
                return false;

            if (!box.TryAddWeaponToInventory(ItemId, weaponRarity, weaponRoll, weaponAffixCode))
                return false;
        }
        else
        {
            if (!box.CanAddDroppedItemToInventory(ItemId, magicStonePickupLevel))
                return false;

            if (!box.TryAddDroppedItemToInventory(ItemId, magicStonePickupLevel))
                return false;
        }

        ItemPickedUp?.Invoke(ItemId, 1);
        ItemPickedUpDetailed?.Invoke(ItemId, 1, weaponRarity);
        ItemPickedUpWithRoll?.Invoke(ItemId, 1, weaponRarity, weaponRoll);
        Destroy(gameObject);
        return true;
    }

    public bool IsAvailable(Transform player)
    {
        // 手が届かない・そもそも取得対象でないものはリストに出さない。
        if (!CanReach(player))
            return false;

        // 自動取得の対象は普段リストに出す必要がないが、
        // 所持枠が無くて自動取得が空振りしている間だけは
        // 「拾えない理由」を伝えるために行を出す。
        if (autoPickup && HasInventoryRoomCached())
            return false;

        return true;
    }

    /// <summary>取得半径内にいて、取得対象として成立しているか（所持枠は見ない）。</summary>
    bool CanReach(Transform player)
    {
        ResolveItemId();
        if (!pickupEnabled || player == null || string.IsNullOrEmpty(ItemId))
            return false;

        float reach = Mathf.Max(pickupRadius, 0.2f);
        return GetDistanceSqr(player) <= reach * reach;
    }

    // IsAvailable / GetDisplayLabel は毎フレーム・複数行ぶん呼ばれるため、
    // 所持枠の判定結果を短時間だけキャッシュする。
    const float InventoryRoomCacheSeconds = 0.12f;
    float inventoryRoomCacheTime = -99f;
    bool inventoryRoomCached;

    /// <summary>表示用の所持枠判定。短い TTL でキャッシュする。</summary>
    bool HasInventoryRoomCached()
    {
        if (Time.unscaledTime - inventoryRoomCacheTime < InventoryRoomCacheSeconds)
            return inventoryRoomCached;

        inventoryRoomCacheTime = Time.unscaledTime;
        inventoryRoomCached = HasInventoryRoom();
        return inventoryRoomCached;
    }

    /// <summary>このアイテムを受け入れられる所持枠があるか（スタック等は既存判定に委ねる）。</summary>
    public bool HasInventoryRoom()
    {
        ResolveItemId();
        if (string.IsNullOrEmpty(ItemId))
            return false;

        // ResolveInstance() は FindObjectsByType を走らせるので、解決済みならそちらを使う。
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        if (box == null)
            return false;

        if (itemData != null)
            box.EnsureItemDataRegistered(itemData);

        bool room = IsRarityWeapon()
            ? box.CanAddWeaponToInventory(ItemId, weaponRarity)
            : box.CanAddDroppedItemToInventory(ItemId, magicStonePickupLevel);
        // 武器を持っていなければ、バックパックが満杯でも手へ直接持たせられる（2026-10-19）
        return room || box.CanEquipWeaponDirectIfHandEmpty(ItemId);
    }

    bool CanPickup(Transform player) => CanReach(player) && HasInventoryRoom();

    public string GetDisplayLabel()
    {
        ResolveItemId();

        string baseName;
        if (itemData != null)
        {
            baseName = WeaponRarityRules.SupportsRarity(itemData) || MagicStoneRules.UsesRarityTiers(itemData)
                ? WeaponRarityRules.FormatDisplayName(itemData, ResolveShownRarity())
                : itemData.ResolveDisplayName();
        }
        else
        {
            baseName = string.IsNullOrEmpty(ItemId) ? GameStrings.Get("interact.item.generic") : ItemId;
        }

        // 所持枠が無いときは、行は出したうえで理由が分かるように付記する。
        return HasInventoryRoomCached()
            ? baseName
            : baseName + ItemPickupBlockedFeedback.GetBlockedLabelSuffix();
    }

    public Sprite GetDisplayIcon()
    {
        ResolveItemId();
        if (itemData != null)
            return itemData.ResolveRuntimeIconSprite(ItemId);

        ItemBox box = ItemBox.ResolveInstance();
        return box != null ? box.GetItemIconSprite(ItemId) : null;
    }

    public float GetDistanceSqr(Transform player)
    {
        if (player == null)
            return float.PositiveInfinity;

        return (transform.position - player.position).sqrMagnitude;
    }

    public bool TryExecute(Transform player)
    {
        if (!CanReach(player))
            return false;

        if (!HasInventoryRoom())
        {
            // 拾えないことを黙って握り潰さず、必ずプレイヤーに返す。
            ItemPickupBlockedFeedback.NotifyInventoryFull();
            return true;
        }

        return TryPickup();
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.35f);
        Gizmos.DrawWireSphere(transform.TransformPoint(pickupSphereCenter), pickupRadius);

        Gizmos.color = new Color(0.3f, 0.65f, 1f, 0.55f);
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(physicsBoxCenter, physicsBoxSize);
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (itemData != null)
            itemId = itemData.itemId;

        pickupRadius = Mathf.Max(0.2f, pickupRadius);
        physicsBoxSize.x = Mathf.Max(0.05f, physicsBoxSize.x);
        physicsBoxSize.y = Mathf.Max(0.05f, physicsBoxSize.y);
        physicsBoxSize.z = Mathf.Max(0.05f, physicsBoxSize.z);
    }
#endif
}
