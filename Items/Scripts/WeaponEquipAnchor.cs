using UnityEngine;

/// <summary>
/// 武器プレハブの持ち手位置。装備時にプレイヤーの WeaponPosition 原点へ合わせる。
/// 回転は Item Data の weaponPointLocalEuler が WeaponPosition へ適用される。ここは持ち手位置の合わせ用。
/// </summary>
[DisallowMultipleComponent]
public class WeaponEquipAnchor : MonoBehaviour
{
    public const string DefaultGripObjectName = "WeaponGrip";

    static readonly string[] GripNameCandidates =
    {
        DefaultGripObjectName,
        "GripPoint",
        "Grip",
        "Handle",
    };

    const float DropOnlyVisualScaleThreshold = 50f;

    [Tooltip("持ち手の Transform。未設定なら子オブジェクト WeaponGrip 等を自動検索。")]
    [SerializeField] Transform gripPoint;

    public Transform GripPoint => ResolveGripPoint();

    public bool HasGripPoint
    {
        get
        {
            Transform grip = ResolveGripPoint();
            return grip != null && grip != transform;
        }
    }

    /// <summary>
    /// 手元装備の目標ワールドスケール。ItemData.weaponHandAttachLocalScale（0=1,1,1）。
    /// ドロップ用 <see cref="ItemData.weaponVisualLocalScale"/> はここでは使わない。
    /// </summary>
    public static Vector3 ResolveHandAttachWorldScale(ItemData weapon)
    {
        if (weapon != null && weapon.weaponHandAttachLocalScale != Vector3.zero)
            return weapon.weaponHandAttachLocalScale;
        return Vector3.one;
    }

    /// <summary>
    /// 親 Transform の lossyScale を打ち消し、目標ワールドスケールになる localScale を返す。
    /// Inspector の Scale は localScale だけなので、親（WeaponPosition / ボーン）のスケールが乗ると見た目だけ巨大になる。
    /// </summary>
    public static Vector3 ComputeHandAttachLocalScale(Transform attachParent, Vector3 desiredWorldScale)
    {
        if (attachParent == null)
            return desiredWorldScale;

        Vector3 parentWorld = attachParent.lossyScale;
        return new Vector3(
            DivideForLocalScale(desiredWorldScale.x, parentWorld.x),
            DivideForLocalScale(desiredWorldScale.y, parentWorld.y),
            DivideForLocalScale(desiredWorldScale.z, parentWorld.z));
    }

    /// <summary>
    /// 親の非一様スケールでメッシュが潰れないよう、均一ワールドスケールで localScale を返す。
    /// </summary>
    public static Vector3 ComputeUniformHandAttachLocalScale(Transform attachParent, float desiredUniformWorldScale)
    {
        if (attachParent == null)
            return Vector3.one * desiredUniformWorldScale;

        Vector3 parentWorld = attachParent.lossyScale;
        float maxAxis = Mathf.Max(
            Mathf.Abs(parentWorld.x),
            Mathf.Max(Mathf.Abs(parentWorld.y), Mathf.Abs(parentWorld.z)));
        if (maxAxis < 1e-5f)
            maxAxis = 1f;

        return Vector3.one * (desiredUniformWorldScale / maxAxis);
    }

    static float DivideForLocalScale(float desiredWorld, float parentWorld) =>
        Mathf.Abs(parentWorld) > 1e-5f ? desiredWorld / parentWorld : desiredWorld;

    /// <summary>
    /// 手元装備プレハブを生成し、ルートのみ有効化してポーズを適用する。Player / NPC 共通。
    /// 子階層を一括 SetActive しない（ドロップ用 100 スケール VFX 子の誤表示を防ぐ）。
    /// </summary>
    /// <summary>ItemData.weaponBodyPrefab 等から Instantiate 可能なルートを解決する。</summary>
    public static GameObject ResolveEquipPrefabRoot(Object prefabSource)
    {
        if (ReferenceEquals(prefabSource, null))
            return null;

        try
        {
            if (prefabSource is GameObject gameObject)
                return gameObject;

            if (prefabSource is Component component)
                return component.gameObject;
        }
        catch (MissingReferenceException)
        {
            return null;
        }

        return null;
    }

    /// <summary>装備見た目プレハブを安全に生成する（GameObject フィールドの型不一致にも耐える）。</summary>
    public static GameObject InstantiateEquipVisual(Object prefabSource, Transform parent)
    {
        if (prefabSource == null || parent == null)
            return null;

        GameObject fromUtility = VfxPrefabUtility.Instantiate(prefabSource, parent);
        if (fromUtility != null)
            return fromUtility;

        GameObject prefabRoot = ResolveEquipPrefabRoot(prefabSource);
        if (prefabRoot == null)
        {
            Debug.LogError(
                $"[WeaponEquipAnchor] 装備プレハブを解決できません: {DescribePrefabSource(prefabSource)}",
                parent);
            return null;
        }

        if (prefabRoot.scene.IsValid())
            return null;

        try
        {
            Object instance = Object.Instantiate(prefabRoot, parent, false);
            return ResolveInstantiatedObject(instance);
        }
        catch (System.InvalidCastException ex)
        {
            Debug.LogError(
                $"[WeaponEquipAnchor] 装備プレハブ生成に失敗しました: {prefabRoot.name} / {ex.Message}",
                prefabRoot);
            return null;
        }
    }

    static GameObject ResolveInstantiatedObject(Object instance)
    {
        if (instance == null)
            return null;

        if (instance is GameObject gameObject)
            return gameObject;

        if (instance is Component component)
            return component.gameObject;

        return null;
    }

    static string DescribePrefabSource(Object prefabSource)
    {
        if (prefabSource == null)
            return "(null)";

        return $"{prefabSource.name} ({prefabSource.GetType().Name})";
    }

    /// <summary>
    /// WeaponPosition の原点に WeaponGrip を合わせて装備プレハブを生成する（敵向けシンプル経路）。
    /// </summary>
    public static GameObject SpawnAtWeaponPosition(
        Transform weaponPosition,
        GameObject prefab,
        float uniformHandWorldScale = 1f)
    {
        if (weaponPosition == null || prefab == null)
            return null;

        GameObject instance = InstantiateEquipVisual(prefab, weaponPosition);
        if (instance == null)
            return null;

        instance.name = prefab.name + "_Equipped";
        instance.SetActive(true);
        // スケールを先に確定させる。持ち手合わせはワールド座標で行うため、
        // 後からスケールを変えると持ち手が原点からずれる。
        instance.transform.localScale = ComputeUniformHandAttachLocalScale(
            weaponPosition,
            uniformHandWorldScale > 0f ? uniformHandWorldScale : 1f);
        AlignWeaponRootToGripAtOrigin(instance.transform);
        StripDropOnlyVisualChildrenForHandAttach(instance.transform);
        NormalizeHandTrailMarkerChildren(instance.transform);
        return instance;
    }

    /// <summary>WeaponGrip（持ち手）を親の原点に一致させる。</summary>
    public static void AlignWeaponRootToGripAtOrigin(Transform weaponRoot)
    {
        if (weaponRoot == null)
            return;

        if (!TryResolveGrip(weaponRoot, out Transform grip) || grip == weaponRoot)
        {
            weaponRoot.localPosition = Vector3.zero;
            weaponRoot.localRotation = Quaternion.identity;
            return;
        }

        // 持ち手の向きを親の向きに合わせる。
        Quaternion gripRotationInRootSpace = Quaternion.Inverse(weaponRoot.rotation) * grip.rotation;
        weaponRoot.localRotation = Quaternion.Inverse(gripRotationInRootSpace);

        // 位置はワールドで寄せる。localPosition は親スケール（手ボーンは 100 倍等）が
        // 乗った単位なので、持ち手オフセットをそのまま入れるとスケール倍だけ飛ぶ。
        Transform gripParent = weaponRoot.parent;
        Vector3 targetWorld = gripParent != null ? gripParent.position : weaponRoot.position;
        weaponRoot.position += targetWorld - grip.position;
    }

    public static GameObject SpawnHandEquippedVisual(
        GameObject prefab,
        Transform parent,
        ItemData weapon,
        bool useWeaponPositionAttachPoint,
        Vector3 legacyLocalPosition,
        Vector3 legacyLocalEuler,
        Vector3 legacyLocalScale,
        Vector3? handAttachWorldScaleOverride = null,
        bool useUniformHandAttachScale = false)
    {
        if (prefab == null || parent == null)
            return null;

        if (useWeaponPositionAttachPoint && weapon != null)
        {
            float uniformScale = 1f;
            if (handAttachWorldScaleOverride.HasValue && handAttachWorldScaleOverride.Value.x > 0f)
                uniformScale = handAttachWorldScaleOverride.Value.x;
            else if (weapon.weaponHandAttachLocalScale != Vector3.zero)
                uniformScale = weapon.weaponHandAttachLocalScale.x;

            return SpawnAtWeaponPosition(parent, prefab, uniformScale);
        }

        GameObject instance = InstantiateEquipVisual(prefab, parent);
        if (instance == null)
            return null;

        instance.name = prefab.name + "_Equipped";
        instance.SetActive(true);
        ApplyEquippedHandTransform(
            instance.transform,
            weapon,
            useWeaponPositionAttachPoint,
            legacyLocalPosition,
            legacyLocalEuler,
            legacyLocalScale,
            handAttachWorldScaleOverride,
            useUniformHandAttachScale);
        return instance;
    }

    /// <summary>シーン上の既定武器メッシュとして使えるオブジェクトか（prefab 参照・動的装備は除外）。</summary>
    public static bool IsAssignableDefaultWeaponVisual(GameObject candidate)
    {
        if (candidate == null)
            return false;

        if (!candidate.scene.IsValid())
            return false;

        if (candidate.name.EndsWith("_Equipped", System.StringComparison.Ordinal))
            return false;

        return true;
    }

    /// <summary>既定武器の表示切替。動的装備インスタンスを誤って消さない。</summary>
    public static void SetDefaultWeaponVisualActive(GameObject defaultVisual, bool active, GameObject spawnedEquipped)
    {
        if (!IsAssignableDefaultWeaponVisual(defaultVisual))
            return;

        if (spawnedEquipped != null && defaultVisual == spawnedEquipped)
            return;

        defaultVisual.SetActive(active);
    }

    /// <summary>
    /// 手元装備の位置・回転・スケールを適用する。Player / 仲間 NPC 共通。
    /// </summary>
    public static void ApplyEquippedHandTransform(
        Transform weaponRoot,
        ItemData weapon,
        bool useWeaponPositionAttachPoint,
        Vector3 legacyLocalPosition,
        Vector3 legacyLocalEuler,
        Vector3 legacyLocalScale,
        Vector3? handAttachWorldScaleOverride = null,
        bool useUniformHandAttachScale = false)
    {
        if (weaponRoot == null)
            return;

        // スケール → 持ち手合わせの順。逆順だと親（手ボーン）のスケール倍だけ位置がずれる。
        Vector3 desiredWorldScale = ResolveDesiredHandAttachWorldScale(
            weapon,
            useWeaponPositionAttachPoint,
            legacyLocalScale,
            handAttachWorldScaleOverride);
        weaponRoot.localScale = useUniformHandAttachScale
            ? ComputeUniformHandAttachLocalScale(weaponRoot.parent, desiredWorldScale.x)
            : ComputeHandAttachLocalScale(weaponRoot.parent, desiredWorldScale);

        if (TryResolveGrip(weaponRoot, out Transform grip) && grip != weaponRoot)
        {
            AlignWeaponRootToGripAtOrigin(weaponRoot);
        }
        else if (useWeaponPositionAttachPoint)
        {
            weaponRoot.localRotation = Quaternion.identity;
            weaponRoot.localPosition = Vector3.zero;
        }
        else
        {
            weaponRoot.localRotation = Quaternion.Euler(legacyLocalEuler);
            weaponRoot.localPosition = legacyLocalPosition;
        }

        StripDropOnlyVisualChildrenForHandAttach(weaponRoot);
        NormalizeHandTrailMarkerChildren(weaponRoot);
    }

    static Vector3 ResolveDesiredHandAttachWorldScale(
        ItemData weapon,
        bool useWeaponPositionAttachPoint,
        Vector3 legacyLocalScale,
        Vector3? handAttachWorldScaleOverride)
    {
        if (handAttachWorldScaleOverride.HasValue && handAttachWorldScaleOverride.Value != Vector3.zero)
            return handAttachWorldScaleOverride.Value;

        return useWeaponPositionAttachPoint
            ? ResolveHandAttachWorldScale(weapon)
            : legacyLocalScale;
    }

    /// <summary>
    /// ドロップ用に 100 スケール化された Trail マーカー（SwordTrailRoot/Tip 等）を手元用に戻す。
    /// </summary>
    static void NormalizeHandTrailMarkerChildren(Transform weaponRoot)
    {
        if (weaponRoot == null)
            return;

        Transform[] all = weaponRoot.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            Transform child = all[i];
            if (child == null || child == weaponRoot)
                continue;

            if (!IsTrailMarkerName(child.name))
                continue;

            if (MaxComponent(child.localScale) >= DropOnlyVisualScaleThreshold)
                child.localScale = Vector3.one;
        }
    }

    static bool IsTrailMarkerName(string objectName)
    {
        if (string.IsNullOrEmpty(objectName))
            return false;

        return objectName.IndexOf("SwordTrail", System.StringComparison.OrdinalIgnoreCase) >= 0
               || objectName.IndexOf("TrailRoot", System.StringComparison.OrdinalIgnoreCase) >= 0
               || objectName.IndexOf("TrailTip", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// 手元装備時にドロップ専用 VFX 子（100 スケール等）を除去する。
    /// SetActive(false) だけでは Inspector 上スケールが残り、再有効化で巨大表示になるため Destroy する。
    /// </summary>
    public static void StripDropOnlyVisualChildrenForHandAttach(Transform weaponRoot)
    {
        if (weaponRoot == null)
            return;

        Transform[] all = weaponRoot.GetComponentsInChildren<Transform>(true);
        for (int i = all.Length - 1; i >= 0; i--)
        {
            Transform child = all[i];
            if (child == null || child == weaponRoot)
                continue;

            if (!IsDropOnlyVisualChild(child))
                continue;

            if (Application.isPlaying)
                Object.Destroy(child.gameObject);
            else
                child.gameObject.SetActive(false);
        }
    }

    static bool IsDropOnlyVisualChild(Transform child)
    {
        if (MaxComponent(child.localScale) < DropOnlyVisualScaleThreshold)
            return false;

        return true;
    }

    static float MaxComponent(Vector3 v) => Mathf.Max(v.x, Mathf.Max(v.y, v.z));

    public static bool TryResolveGrip(Transform weaponRoot, out Transform grip)
    {
        grip = null;
        if (weaponRoot == null)
            return false;

        WeaponEquipAnchor anchor = weaponRoot.GetComponent<WeaponEquipAnchor>();
        if (anchor != null)
            grip = anchor.GripPoint;
        else
            grip = FindGripInHierarchy(weaponRoot);

        return grip != null && grip != weaponRoot;
    }

    void OnValidate()
    {
        if (gripPoint == null)
            gripPoint = FindGripInHierarchy(transform);
    }

    Transform ResolveGripPoint()
    {
        if (gripPoint != null)
            return gripPoint;

        gripPoint = FindGripInHierarchy(transform);
        return gripPoint;
    }

    static Transform FindGripInHierarchy(Transform root)
    {
        if (root == null)
            return null;

        for (int i = 0; i < GripNameCandidates.Length; i++)
        {
            Transform found = FindChildRecursive(root, GripNameCandidates[i]);
            if (found != null)
                return found;
        }

        return null;
    }

    static Transform FindChildRecursive(Transform root, string exactName)
    {
        if (root.name == exactName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChildRecursive(root.GetChild(i), exactName);
            if (found != null)
                return found;
        }

        return null;
    }

    /// <summary>装備生成後、当たり判定以外の固体コライダーを無効化する（NavMesh / キャラ同士の押し合い防止）。</summary>
    public static void DisableSolidCollidersExceptHitbox(GameObject weaponRoot, Collider activeHitbox)
    {
        if (weaponRoot == null)
            return;

        Collider[] colliders = weaponRoot.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider c = colliders[i];
            if (c == null || c == activeHitbox)
                continue;

            if (!c.isTrigger)
                c.enabled = false;
        }
    }
}
