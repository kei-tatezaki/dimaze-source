using System.Collections;
using UnityEngine;

/// <summary>
/// ItemBox の武器装備とプレイヤーの見た目・攻撃力・当たり判定を同期する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-35)]
public class PlayerEquipmentSync : MonoBehaviour
{
    public static PlayerEquipmentSync Instance { get; private set; }

    [SerializeField] UnitStats unitStats;
    [SerializeField] SimpleSwordAttack swordAttack;
    [Tooltip("未装備時に表示する既定の武器（Player.prefab の AxeSource 等）。")]
    [SerializeField] GameObject defaultWeaponVisual;
    [Tooltip("装備武器の生成親（プレイヤー手の WeaponPosition）。回転は Item Data の weaponPointLocalEuler で上書きする。")]
    [SerializeField] Transform weaponAttachPoint;
    [SerializeField] Vector3 equippedWeaponLocalPosition = Vector3.zero;
    [SerializeField] Vector3 equippedWeaponLocalEuler;
    [Tooltip("WeaponPosition 以外へ装備するときの localScale")]
    [SerializeField] Vector3 equippedWeaponLocalScale = new Vector3(1.1847833f, 1.1847837f, 1.1847835f);

    GameObject spawnedWeaponVisual;

    [Header("殴る武器（ナックル）の左手")]
    [Tooltip("殴る武器を装備したとき、左手にも左右反転した同じ見た目を付ける。\n"
        + "左手枠に何か装備しているとき（盾など）は付けない。性能は右手ぶんだけ（見た目だけの複製）。")]
    [SerializeField] bool mirrorPunchWeaponToLeftHand = true;
    GameObject spawnedOffhandVisual;
    ItemData currentWeaponData;

    /// <summary>
    /// 前回反映した装備枠の raw 文字列（wr:itemId:rarity:roll 形式）。
    /// 素の itemId で覚えると、同じ武器のコモン→エピック持ち替えが「変化なし」と判定されて
    /// ステータスが再適用されない。レア度・個体値まで含む raw で比較すること。
    /// </summary>
    string lastSyncedWeaponSlotRaw = "\0";
    Quaternion defaultWeaponPointLocalRotation = Quaternion.identity;
    Coroutine weaponOutlineRefreshRoutine;

    void Awake()
    {
        Instance = this;
        if (unitStats == null)
            unitStats = GetComponent<UnitStats>();
        if (swordAttack == null)
            swordAttack = GetComponent<SimpleSwordAttack>();

        ResolveDefaultWeaponReferences();
        EnsureWeaponAttachPointOnHand();
        CaptureDefaultWeaponPointRotation();
        EnsureWeaponOutlineHost();
    }

    void OnEnable()
    {
        ItemBox.EquipmentChanged += OnItemBoxEquipmentChanged;
        SyncWeaponFromItemBox();
    }

    void OnDisable()
    {
        ItemBox.EquipmentChanged -= OnItemBoxEquipmentChanged;
        if (weaponOutlineRefreshRoutine != null)
        {
            StopCoroutine(weaponOutlineRefreshRoutine);
            weaponOutlineRefreshRoutine = null;
        }
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    void Start()
    {
        StartCoroutine(DeferredEnsureWeaponAttachPoint());
    }

    IEnumerator DeferredEnsureWeaponAttachPoint()
    {
        yield return null;
        EnsureWeaponAttachPointOnHand();
        CaptureDefaultWeaponPointRotation();
        lastSyncedWeaponSlotRaw = "\0";
        SyncWeaponFromItemBox();
    }

    void OnItemBoxEquipmentChanged()
    {
        SyncWeaponFromItemBox();
        // 左手枠だけ変わったときは右手の raw が変わらないので、左手の複製はここで見直す
        RefreshOffhandPunchWeapon();
    }

    public static void RefreshAfterStatsRebuild()
    {
        if (Instance == null)
            return;

        Instance.lastSyncedWeaponSlotRaw = "\0";
        Instance.SyncWeaponFromItemBox();
    }

    public void SyncWeaponFromItemBox()
    {
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        string weaponId = box != null ? box.GetEquippedWeaponItemId() : "";
        ItemData data = box != null ? box.GetItemData(weaponId) : null;

        if (!string.IsNullOrEmpty(weaponId) && data == null)
        {
            Debug.LogWarning("[PlayerEquipmentSync] ItemBox に未登録の武器 Id: " + weaponId, this);
            return;
        }

        // レア度・個体値まで含む raw で比較する。itemId だけで比較すると
        // 同じ武器のレア度違いに持ち替えても「変化なし」になり、攻撃力が更新されない。
        string slotRaw = box != null ? box.GetEquippedSlotRaw(0) : "";
        if (slotRaw == lastSyncedWeaponSlotRaw)
            return;

        lastSyncedWeaponSlotRaw = slotRaw ?? "";

        ApplyWeapon(data);
    }

    void ApplyWeapon(ItemData weapon)
    {
        currentWeaponData = weapon;
        ApplyWeaponStats(weapon);
        ApplyWeaponAttackClips(weapon);
        ApplyWeaponVisual(weapon);

        // 素手でも攻撃できるように、武器の有無に関わらず攻撃コンポーネントは常に有効化する。
        // （範囲判定は剣コライダー不要、ダメージは UnitStats.Attack ベースなので素手でも成立する）
        SetSwordAttackEnabled(true);
    }

    void SetSwordAttackEnabled(bool shouldEnable)
    {
        if (swordAttack != null && swordAttack.enabled != shouldEnable)
            swordAttack.enabled = shouldEnable;
    }

    void ApplyWeaponStats(ItemData weapon)
    {
        if (unitStats == null)
            return;

        if (weapon == null || !weapon.IsWeapon)
        {
            unitStats.SetEquipmentBonuses(0f, 0f);
            unitStats.SetFixedWeaponAttack(-1f);
            unitStats.SetEquipmentPenetrationBonus(0f);
            PlayerWeaponAffixState.Set(WeaponAffixSet.Empty);
            if (swordAttack != null)
                swordAttack.SetEquipmentAttackPowerMultiplier(1f);
            return;
        }

        // ItemData の値をそのまま使うと必ず Common 相当になる。
        // 装備枠 raw に埋まっているレア度を解決してから反映する。
        ItemBox box = ItemBox.ResolveInstance();
        ItemRarity rarity = box != null ? box.GetEquippedWeaponRarity() : ItemRarity.Common;
        int roll = box != null ? box.GetEquippedWeaponRoll() : WeaponRarityRules.NeutralRoll;
        WeaponStatSnapshot snapshot = WeaponStatSnapshot.Resolve(weapon, rarity, roll);

        unitStats.SetEquipmentBonuses(
            snapshot.Power,
            snapshot.Defense);
        unitStats.SetEquipmentPenetrationBonus(snapshot.Penetration);

        // プレイヤーの武器は<b>固定攻撃力</b>（UnitStats が固定攻撃力モードのとき）。
        // 割り振りや、レア度の大きな倍率（最大 5 倍）では伸びない。
        // 伸びるのはレア度の小さな倍率（WeaponRarityRules.GetAttackMultiplierV2: 1.00〜1.35）だけ。
        // 武器のオプション（2026-10-12）。剣のヒット・会心・鉱石はここで入れた組を見る。
        WeaponAffixSet affixes = box != null ? box.GetEquippedWeaponAffixes() : WeaponAffixSet.Empty;
        PlayerWeaponAffixState.Set(affixes);

        if (unitStats.FixedWeaponAttackMode)
        {
            // 2026-10-12: レア度では攻撃力を上げない（強さの差はオプションで出す）。
            // 伸びるのはオプションの「攻撃力 +%」だけ。
            float rarityGain = affixes.AttackMultiplier;
            float weaponAttack = weapon.playerFixedAttack >= 0f
                ? weapon.playerFixedAttack
                : unitStats.BaseAttackValue + weapon.weaponPower;   // 未設定は従来互換（基礎攻撃力 + 武器威力）
            unitStats.SetFixedWeaponAttack(weaponAttack * rarityGain);
        }

        if (swordAttack != null)
            swordAttack.SetEquipmentAttackPowerMultiplier(Mathf.Max(0f, snapshot.AttackMultiplier));
    }

    void ApplyWeaponAttackClips(ItemData weapon)
    {
        if (swordAttack == null)
            return;

        swordAttack.ApplyWeaponAttackClips(weapon);
    }

    void ApplyWeaponVisual(ItemData weapon)
    {
        ClearSpawnedWeapon();
        ApplyWeaponAttachPointRotation(weapon);

        bool useDefault = weapon == null || !weapon.IsWeapon || weapon.EquipBodyPrefab == null;
        if (useDefault)
        {
            WeaponEquipAnchor.SetDefaultWeaponVisualActive(defaultWeaponVisual, true, null);
            if (WeaponEquipAnchor.IsAssignableDefaultWeaponVisual(defaultWeaponVisual))
                BindHitboxFromWeaponRoot(defaultWeaponVisual, null);
            else if (swordAttack != null)
                swordAttack.ClearWeaponHitbox();

            ScheduleWeaponOutlineRefresh();
            return;
        }

        WeaponEquipAnchor.SetDefaultWeaponVisualActive(defaultWeaponVisual, false, null);

        Transform parent = weaponAttachPoint != null ? weaponAttachPoint : transform;
        spawnedWeaponVisual = WeaponEquipAnchor.SpawnHandEquippedVisual(
            weapon.EquipBodyPrefab,
            parent,
            weapon,
            UsesWeaponPositionAttachPoint(),
            equippedWeaponLocalPosition,
            equippedWeaponLocalEuler,
            equippedWeaponLocalScale);

        if (spawnedWeaponVisual != null)
            BindHitboxFromWeaponRoot(spawnedWeaponVisual, weapon);

        RefreshOffhandPunchWeapon();
        ScheduleWeaponOutlineRefresh();
    }

    void EnsureWeaponOutlineHost() => ScheduleWeaponOutlineRefresh();

    void ScheduleWeaponOutlineRefresh()
    {
        RefreshWeaponOutlineImmediate();
        if (weaponOutlineRefreshRoutine != null)
            StopCoroutine(weaponOutlineRefreshRoutine);
        weaponOutlineRefreshRoutine = StartCoroutine(RefreshWeaponOutlineNextFrame());
    }

    IEnumerator RefreshWeaponOutlineNextFrame()
    {
        yield return null;
        weaponOutlineRefreshRoutine = null;
        RefreshWeaponOutlineImmediate();
    }

    void RefreshWeaponOutlineImmediate()
    {
        RemoveStaleOutlineHostFromAttachPoint();

        GameObject weaponRoot = ResolveActiveWeaponVisual();
        if (weaponRoot != null)
        {
            ItemRarity rarity = ResolveEquippedWeaponRarity();
            WeaponCharacterOutline.EnsureOnWeapon(weaponRoot, rarity);

            // 竜爪ナックルの爪は、縁取りと同じレア度の色で光らせる
            ClawGauntletFx claw = weaponRoot.GetComponentInChildren<ClawGauntletFx>(true);
            if (claw != null)
                claw.SetRarity(rarity);

            // 刀はレア度で見た目（刃・柄・刃文の光）が変わる。レジェンダリーは妖刀
            KatanaFx katana = weaponRoot.GetComponentInChildren<KatanaFx>(true);
            if (katana != null)
                katana.SetRarity(rarity);

            if (spawnedOffhandVisual != null)
            {
                WeaponCharacterOutline.EnsureOnWeapon(spawnedOffhandVisual, rarity);
                ClawGauntletFx offClaw = spawnedOffhandVisual.GetComponentInChildren<ClawGauntletFx>(true);
                if (offClaw != null)
                    offClaw.SetRarity(rarity);
            }
        }
    }

    /// <summary>装備中の武器のレア度。縁取りの色に使う。装備なしや ItemBox 未解決なら Common。</summary>
    ItemRarity ResolveEquippedWeaponRarity()
    {
        ItemBox box = ItemBox.ResolveInstance();
        return box != null ? box.GetEquippedWeaponRarity() : ItemRarity.Common;
    }

    void RemoveStaleOutlineHostFromAttachPoint()
    {
        if (weaponAttachPoint == null)
            return;

        WeaponCharacterOutline staleHost = weaponAttachPoint.GetComponent<WeaponCharacterOutline>();
        if (staleHost != null)
            Destroy(staleHost);
    }

    /// <summary>手に出ている武器の見た目（装備武器か既定の武器）。無ければ null。持ち替えの演出用。</summary>
    public GameObject ActiveWeaponVisual => ResolveActiveWeaponVisual();

    GameObject ResolveActiveWeaponVisual()
    {
        if (spawnedWeaponVisual != null)
            return spawnedWeaponVisual;

        if (defaultWeaponVisual != null && defaultWeaponVisual.activeInHierarchy)
            return defaultWeaponVisual;

        return null;
    }

    void ApplyWeaponAttachPointRotation(ItemData weapon)
    {
        if (weaponAttachPoint == null || !UsesWeaponPositionAttachPoint())
            return;

        if (weapon != null && weapon.IsWeapon)
            weaponAttachPoint.localRotation = Quaternion.Euler(weapon.weaponPointLocalEuler);
        else
            weaponAttachPoint.localRotation = defaultWeaponPointLocalRotation;
    }

    void BindHitboxFromWeaponRoot(GameObject weaponRoot, ItemData weapon)
    {
        if (swordAttack == null || weaponRoot == null)
            return;

        Collider hitbox = FindWeaponHitboxCollider(weaponRoot);
        if (hitbox == null)
            hitbox = TryAddMeshHitbox(weaponRoot);

        if (hitbox != null)
        {
            swordAttack.ConfigureWeaponHitbox(hitbox);
            WeaponEquipAnchor.DisableSolidCollidersExceptHitbox(weaponRoot, hitbox);
        }
        else if (swordAttack != null)
            swordAttack.ClearWeaponHitbox();

        BindWeaponPresentation(weaponRoot);
    }

    void BindHitboxFromWeaponRoot(GameObject weaponRoot)
    {
        BindHitboxFromWeaponRoot(weaponRoot, null);
    }

    void BindWeaponPresentation(GameObject weaponRoot)
    {
        DisableLegacySwordMeshTrailObjects(weaponRoot);
        if (swordAttack != null)
            swordAttack.ConfigureWeaponGhostSources(weaponRoot);
    }

    static void DisableLegacySwordMeshTrailObjects(GameObject weaponRoot)
    {
        if (weaponRoot == null)
            return;

        foreach (SwordMeshTrail meshTrail in weaponRoot.GetComponentsInChildren<SwordMeshTrail>(true))
        {
            if (meshTrail == null)
                continue;

            meshTrail.StopAndClear();
            meshTrail.enabled = false;
            meshTrail.gameObject.SetActive(false);
        }

        foreach (TrailRenderer trail in weaponRoot.GetComponentsInChildren<TrailRenderer>(true))
        {
            if (trail == null)
                continue;

            trail.emitting = false;
            trail.enabled = false;
        }
    }

    bool UsesWeaponPositionAttachPoint() =>
        weaponAttachPoint != null
        && weaponAttachPoint.name.IndexOf("WeaponPosition", System.StringComparison.OrdinalIgnoreCase) >= 0;

    void CaptureDefaultWeaponPointRotation()
    {
        if (weaponAttachPoint != null)
            defaultWeaponPointLocalRotation = weaponAttachPoint.localRotation;
    }

    static Collider FindWeaponHitboxCollider(GameObject root)
    {
        Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
        foreach (Collider c in colliders)
        {
            if (c == null || !c.isTrigger)
                continue;

            string n = c.name;
            if (n.IndexOf("Axe", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Sword", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Weapon", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Hammer", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return c;
        }

        foreach (Collider c in colliders)
        {
            if (c != null && c.isTrigger)
                return c;
        }

        return null;
    }

    static Collider TryAddMeshHitbox(GameObject root)
    {
        MeshFilter meshFilter = root.GetComponentInChildren<MeshFilter>(true);
        if (meshFilter == null)
            return null;

        MeshCollider meshCollider = meshFilter.gameObject.GetComponent<MeshCollider>();
        if (meshCollider == null)
            meshCollider = meshFilter.gameObject.AddComponent<MeshCollider>();

        meshCollider.convex = true;
        meshCollider.isTrigger = true;
        return meshCollider;
    }

    void ClearSpawnedWeapon()
    {
        ClearOffhandVisual();
        if (spawnedWeaponVisual == null)
            return;

        Destroy(spawnedWeaponVisual);
        spawnedWeaponVisual = null;
    }

    // ------------------------------------------------------------------ 左手の複製（殴る武器）

    void RefreshOffhandPunchWeapon()
    {
        bool want = mirrorPunchWeaponToLeftHand
            && currentWeaponData != null
            && currentWeaponData.IsPunchWeapon
            && spawnedWeaponVisual != null
            && IsLeftHandSlotEmpty();

        if (!want)
        {
            ClearOffhandVisual();
            return;
        }

        if (spawnedOffhandVisual != null)
            return;

        Transform handR = FindChildByExactName(transform, "hand.R");
        Transform handL = FindChildByExactName(transform, "hand.L");
        if (handR == null || handL == null)
            return;

        // 右手に付いた見た目の、右手の骨から見た置き方
        Matrix4x4 rightLocal = handR.worldToLocalMatrix * spawnedWeaponVisual.transform.localToWorldMatrix;
        if (!TryMirrorAcrossBindPose(handR, handL, rightLocal, out Matrix4x4 leftLocal))
            return;

        GameObject instance = WeaponEquipAnchor.InstantiateEquipVisual(currentWeaponData.EquipBodyPrefab, handL);
        if (instance == null)
            return;

        instance.name = currentWeaponData.EquipBodyPrefab.name + "_Offhand";
        instance.SetActive(true);
        ApplyLocalMatrix(instance.transform, leftLocal);
        WeaponEquipAnchor.StripDropOnlyVisualChildrenForHandAttach(instance.transform);
        WeaponEquipAnchor.DisableSolidCollidersExceptHitbox(instance, null);
        foreach (Collider c in instance.GetComponentsInChildren<Collider>(true))
            c.enabled = false;

        ClawGauntletFx fx = instance.GetComponentInChildren<ClawGauntletFx>(true);
        if (fx != null)
            fx.IsOffhand = true;

        spawnedOffhandVisual = instance;
    }

    void ClearOffhandVisual()
    {
        if (spawnedOffhandVisual == null)
            return;

        Destroy(spawnedOffhandVisual);
        spawnedOffhandVisual = null;
    }

    static bool IsLeftHandSlotEmpty()
    {
        ItemBox box = ItemBox.ResolveInstance();
        return box == null || string.IsNullOrEmpty(box.GetEquippedLeftHandItemId());
    }

    /// <summary>
    /// 右手の骨から見た置き方を、休止姿勢（バインドポーズ）で左右反転して左手の骨から見た置き方にする。
    /// 休止姿勢は左右対称なので、いまのアニメの姿勢に関係なく正しい鏡写しになる。
    /// 結果は負のスケールを含む（左手用に形も反転する）。
    /// </summary>
    bool TryMirrorAcrossBindPose(Transform handR, Transform handL, Matrix4x4 rightLocal, out Matrix4x4 leftLocal)
    {
        leftLocal = Matrix4x4.identity;
        foreach (SkinnedMeshRenderer smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr == null || smr.sharedMesh == null)
                continue;
            Transform[] bones = smr.bones;
            int iR = System.Array.IndexOf(bones, handR);
            int iL = System.Array.IndexOf(bones, handL);
            Matrix4x4[] binds = smr.sharedMesh.bindposes;
            if (iR < 0 || iL < 0 || iR >= binds.Length || iL >= binds.Length)
                continue;

            Matrix4x4 restR = binds[iR].inverse; // 骨 → メッシュ空間（休止姿勢）
            Matrix4x4 bindL = binds[iL];
            Vector3 d = (Vector3)binds[iL].inverse.GetColumn(3) - (Vector3)restR.GetColumn(3);

            // 両手を結ぶ向きがいちばん大きい軸を左右の軸とみなして反転する
            Vector3 flip = Vector3.one;
            float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
            if (ax >= ay && ax >= az) flip.x = -1f;
            else if (ay >= az) flip.y = -1f;
            else flip.z = -1f;

            // 両手の真ん中を通る面で反転する（メッシュ空間の原点が体の中心とは限らない）
            Vector3 mid = ((Vector3)binds[iL].inverse.GetColumn(3) + (Vector3)restR.GetColumn(3)) * 0.5f;
            Matrix4x4 mirror = Matrix4x4.Translate(mid) * Matrix4x4.Scale(flip) * Matrix4x4.Translate(-mid);
            leftLocal = bindL * mirror * restR * rightLocal;
            return true;
        }

        return false;
    }

    static void ApplyLocalMatrix(Transform t, Matrix4x4 m)
    {
        Vector3 c0 = m.GetColumn(0), c1 = m.GetColumn(1), c2 = m.GetColumn(2);
        float sx = c0.magnitude, sy = c1.magnitude, sz = c2.magnitude;
        float det = Vector3.Dot(Vector3.Cross(c0, c1), c2);
        if (det < 0f)
        {
            // 鏡写し: X を負にして、残りの向きを回転で表す
            t.localRotation = Quaternion.LookRotation(c2 / sz, c1 / sy);
            t.localScale = new Vector3(-sx, sy, sz);
        }
        else
        {
            t.localRotation = Quaternion.LookRotation(c2 / sz, c1 / sy);
            t.localScale = new Vector3(sx, sy, sz);
        }
        t.localPosition = m.GetColumn(3);
    }

    void EnsureWeaponAttachPointOnHand()
    {
        Transform fixedPoint = PlayerHandAttachUtility.EnsureWeaponPositionOnRightHand(transform);
        if (fixedPoint != null)
            weaponAttachPoint = fixedPoint;
    }

    void ResolveDefaultWeaponReferences()
    {
        if (defaultWeaponVisual != null && !WeaponEquipAnchor.IsAssignableDefaultWeaponVisual(defaultWeaponVisual))
            defaultWeaponVisual = null;

        if (weaponAttachPoint == null)
        {
            Transform weaponPosition = PlayerHandAttachUtility.FindChildByExactName(transform, PlayerHandAttachUtility.WeaponPositionName);
            if (weaponPosition != null)
                weaponAttachPoint = weaponPosition;
        }

        if (defaultWeaponVisual == null && weaponAttachPoint != null)
        {
            for (int i = 0; i < weaponAttachPoint.childCount; i++)
            {
                Transform child = weaponAttachPoint.GetChild(i);
                if (child == null)
                    continue;

                if (!WeaponEquipAnchor.IsAssignableDefaultWeaponVisual(child.gameObject))
                    continue;

                if (child.GetComponentInChildren<MeshRenderer>(true) != null
                    || child.GetComponentInChildren<SkinnedMeshRenderer>(true) != null
                    || child.name.IndexOf("Axe", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || child.name.IndexOf("Sword", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || child.name.IndexOf("Weapon", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    defaultWeaponVisual = child.gameObject;
                    break;
                }
            }
        }

        if (defaultWeaponVisual == null)
        {
            Transform legacy = FindChildByNameContains(transform, "AxeSource");
            if (legacy != null)
                defaultWeaponVisual = legacy.gameObject;
        }

        if (weaponAttachPoint == null && defaultWeaponVisual != null)
            weaponAttachPoint = defaultWeaponVisual.transform.parent;
    }

    static Transform FindChildByExactName(Transform root, string exactName)
    {
        if (root == null || string.IsNullOrEmpty(exactName))
            return null;

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == exactName)
                return child;
        }

        return null;
    }

    static Transform FindChildByNameContains(Transform root, string fragment)
    {
        if (root == null || string.IsNullOrEmpty(fragment))
            return null;

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return child;
        }

        return null;
    }
}
