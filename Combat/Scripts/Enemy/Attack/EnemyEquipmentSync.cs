using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 敵の Inspector 装備枠（武器1つ）と見た目・攻撃ステータスを同期する。
/// <see cref="NpcEquipmentSync"/> / <see cref="PlayerEquipmentSync"/> と同じ ItemData を利用する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-54)]
public class EnemyEquipmentSync : MonoBehaviour
{
    [Header("Inspector 装備枠")]
    [Tooltip("装備する武器（1つのみ）。剣・弓など ItemData を指定。")]
    [FormerlySerializedAs("inspectorMeleeWeapon")]
    [SerializeField] ItemData inspectorEquippedWeapon;

    [Header("装備アタッチ")]
    [Tooltip("武器の親（手ボーンなど）。未設定なら子から WeaponPosition / Hand を検索。")]
    [FormerlySerializedAs("meleeWeaponAttachPoint")]
    [SerializeField] Transform weaponAttachPoint;
    [FormerlySerializedAs("meleeWeaponLocalPosition")]
    [SerializeField] Vector3 weaponLocalPosition = Vector3.zero;
    [FormerlySerializedAs("meleeWeaponLocalEuler")]
    [SerializeField] Vector3 weaponLocalEuler;
    [FormerlySerializedAs("meleeWeaponLocalScale")]
    [SerializeField] Vector3 weaponLocalScale = Vector3.one;
    [Tooltip("ItemData.weaponPointLocalEuler の後に掛ける補正（Inspector 手動装備用）。")]
    [SerializeField] Vector3 weaponPointEulerOffset;

    [Header("参照")]
    [SerializeField] EnemyCombatVitality combatVitality;
    [SerializeField] MeleeDamageHitbox meleeHitbox;
    [SerializeField] MeleeDamageHitboxAnimatorSync meleeHitboxAnimatorSync;
    [Tooltip("ON: 武器見た目はプレハブ直置きのみ。ランタイム生成・座標上書きをしない。")]
    [SerializeField] bool prefabAuthoredWeaponVisual = true;
    [Tooltip("ON: 装備武器に「武器の」レア度色の縁取りを出す。敵本体の縁取り（敵のレア度）とは別。")]
    [SerializeField] bool showWeaponRarityOutline = true;

    [Header("武器の強さを敵の攻撃力に足すか")]
    [Tooltip("武器の攻撃力（Power）を敵の攻撃力に足す割合。1＝プレイヤーが持ったときと同じだけ足す（従来）。\n\n"
        + "0 にすると、武器は見た目とドロップだけになり、敵の攻撃力は UnitStatsProfile の値そのままになる。"
        + " プレイヤー用の武器はプレイヤーの HP を前提に強さが決まっていないので、敵に持たせると痛さが桁違いになる"
        + "（バンジャの剣で攻撃 14 → 41〜47）。")]
    [SerializeField, Range(0f, 1f)] float weaponPowerToEnemyAttack = 1f;

    [Header("武器レア度")]
    [Tooltip("ON: スポーン時に層の深さへ応じてレア度を抽選する。OFF: 下の値で固定。")]
    [SerializeField] bool rollWeaponRarityOnSpawn = true;
    [Tooltip("抽選 OFF のときのレア度。抽選 ON なら結果がここへ書き込まれる。")]
    [SerializeField] ItemRarity weaponRarity = ItemRarity.Common;
    [Tooltip("個体値 0〜100。同じレア度でも数値に差が出る。抽選 ON なら結果がここへ書き込まれる。")]
    [SerializeField, Range(0, 100)] int weaponRoll = 50;
    [Tooltip("実際より深い層として抽選する下駄。精鋭敵に良い武器を持たせたいときに上げる。")]
    [SerializeField, Min(0)] int rarityDepthBonus;

    bool _weaponRarityRolled;

    /// <summary>
    /// 精鋭敵が保証する装備武器レア度の下限。抽選結果がこれを下回ったときだけ引き上げる。
    /// 「精鋭は良い武器を持っている」を、抽選を殺さずに表現するための仕組み。
    /// </summary>
    ItemRarity _weaponRarityFloor = ItemRarity.Common;

    GameObject _spawnedWeaponVisual;
    EnemyRarityOutline _weaponRarityOutline;
    bool _runtimeLoadoutApplied;
    Vector3? _runtimeHandAttachWorldScale;
    bool _runtimeUseUniformHandAttachScale;
    string _runtimeHandBoneName;

    public ItemData EquippedWeapon => inspectorEquippedWeapon;

    /// <summary>装備武器のレア度。初回参照時に抽選される。</summary>
    public ItemRarity EquippedWeaponRarity
    {
        get
        {
            EnsureWeaponRarityRolled(inspectorEquippedWeapon);
            return weaponRarity;
        }
    }

    /// <summary>装備武器の個体値。初回参照時に抽選される。</summary>
    public int EquippedWeaponRoll
    {
        get
        {
            EnsureWeaponRarityRolled(inspectorEquippedWeapon);
            return weaponRoll;
        }
    }

    /// <summary>レア度込みの実効ステータス。</summary>
    public WeaponStatSnapshot ResolveWeaponSnapshot() =>
        WeaponStatSnapshot.Resolve(inspectorEquippedWeapon, EquippedWeaponRarity, EquippedWeaponRoll);

    /// <summary>
    /// レア度を1度だけ抽選する。層が深いほど上位が出やすい。
    /// 抽選 OFF のときは Inspector の値をそのまま使う。
    /// </summary>
    void EnsureWeaponRarityRolled(ItemData weapon)
    {
        if (_weaponRarityRolled)
            return;

        _weaponRarityRolled = true;

        if (!rollWeaponRarityOnSpawn || !WeaponRarityRules.SupportsRarity(weapon))
        {
            // 抽選 OFF でも精鋭の下限保証は効かせる。
            weaponRarity = MaxRarity(weaponRarity, _weaponRarityFloor);
            return;
        }

        WeaponRarityRules.RollInstance(
            weapon,
            WeaponRarityRules.ResolveCurrentDepth(transform),
            out weaponRarity,
            out weaponRoll,
            rarityDepthBonus);

        // 精鋭敵は「一段下」を下限として保証する。抽選がそれを上回ったらそのまま活かす。
        weaponRarity = MaxRarity(weaponRarity, _weaponRarityFloor);
    }

    static ItemRarity MaxRarity(ItemRarity a, ItemRarity b) =>
        WeaponRarityRules.Clamp((ItemRarity)Mathf.Max((int)a, (int)b));

    /// <summary>
    /// ランタイムでレア度を「固定」する（デバッグ・演出用）。
    ///
    /// 注意: これを呼ぶと <see cref="rollWeaponRarityOnSpawn"/> の抽選が丸ごと無効になる。
    /// 精鋭敵の「良い武器を持っている」表現には <see cref="SetWeaponRarityFloor"/> を使うこと。
    /// </summary>
    public void OverrideWeaponRarity(ItemRarity rarity, int roll = -1)
    {
        weaponRarity = WeaponRarityRules.Clamp(rarity);
        weaponRoll = roll >= 0 ? WeaponRarityRules.ClampRoll(roll) : WeaponRarityRules.RollVariance();
        _weaponRarityRolled = true;
        ApplyWeaponStats(inspectorEquippedWeapon);
    }

    /// <summary>
    /// 装備武器レア度の下限を保証する（精鋭敵用）。抽選は殺さず、結果が下回ったときだけ引き上げる。
    /// <see cref="EnemyRarity"/>(-70) から <see cref="EnemyEquipmentSync"/>(-54) より先に呼ばれる。
    /// </summary>
    public void SetWeaponRarityFloor(ItemRarity floor)
    {
        _weaponRarityFloor = MaxRarity(_weaponRarityFloor, floor);

        // まだ抽選前ならここでは引かない。
        // EnemyRarity は Awake(-70) で呼ぶので、この時点ではまだ階層に配置されておらず
        // ResolveCurrentDepth が 0 を返しうる。抽選は Start の ApplyWeaponStats まで遅らせ、
        // そこで下限を適用する（深い層で不当に渋くならないようにするため）。
        if (!_weaponRarityRolled)
            return;

        weaponRarity = MaxRarity(weaponRarity, _weaponRarityFloor);
        ApplyWeaponStats(inspectorEquippedWeapon);
    }

    public Transform WeaponAttachPoint
    {
        get
        {
            ResolveAttachPoint();
            return weaponAttachPoint;
        }
    }

    void Awake()
    {
        if (combatVitality == null)
            combatVitality = this.GetComponentOrNull<EnemyCombatVitality>() ?? GetComponentInChildren<EnemyCombatVitality>(true);
        if (meleeHitbox == null)
            meleeHitbox = GetComponentInChildren<MeleeDamageHitbox>(true);
        if (meleeHitboxAnimatorSync == null)
            meleeHitboxAnimatorSync = GetComponentInChildren<MeleeDamageHitboxAnimatorSync>(true);

        ResolveAttachPoint();
    }

    void Start()
    {
        if (prefabAuthoredWeaponVisual)
        {
            if (inspectorEquippedWeapon != null)
            {
                ApplyWeaponStats(inspectorEquippedWeapon);
                ApplyHitboxBinding(inspectorEquippedWeapon);
            }

            RefreshWeaponRarityOutline();
            EnemyWeaponLootUtility.ApplyEquippedWeaponDrop(gameObject);
            return;
        }

        if (!_runtimeLoadoutApplied && inspectorEquippedWeapon != null)
            ApplyEquippedWeapon(inspectorEquippedWeapon);

        RefreshWeaponRarityOutline();
        EnemyWeaponLootUtility.ApplyEquippedWeaponDrop(gameObject);
    }

    /// <summary>Prefab Variant 用。ItemData・ステータス・ヒットボックスのみ同期（見た目は触らない）。</summary>
    public void SyncEquippedWeaponData(ItemData weapon)
    {
        if (inspectorEquippedWeapon != weapon)
            _weaponRarityRolled = false;
        inspectorEquippedWeapon = weapon;
        ResolveAttachPointForWeapon(weapon);
        ApplyWeaponStats(weapon);
        ApplyHitboxBinding(weapon);
    }

    /// <summary>
    /// 装備武器に「武器の」レア度色の縁取りを付ける。
    /// 敵本体の <see cref="EnemyRarityOutline"/> が示すのは「敵の」レア度なので、両者は別物。
    /// 良い杖を持った個体を見た目で判別できるようにするためのもの。
    /// </summary>
    public void RefreshWeaponRarityOutline()
    {
        if (!showWeaponRarityOutline)
            return;

        GameObject weaponRoot = ResolveWeaponVisualRoot();
        if (weaponRoot == null)
            return;

        _weaponRarityOutline = EnemyRarityOutline.EnsureOnWeapon(
            weaponRoot,
            EquippedWeaponRarity,
            GetComponent<EnemyRarityOutline>());
    }

    /// <summary>縁取りを付ける武器メッシュのルート。ランタイム生成・プレハブ直置きの両方に対応。</summary>
    GameObject ResolveWeaponVisualRoot()
    {
        if (_spawnedWeaponVisual != null)
            return _spawnedWeaponVisual;

        if (!prefabAuthoredWeaponVisual)
            return null;

        Transform[] transforms = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < transforms.Length; i++)
        {
            Transform attachPoint = transforms[i];
            if (attachPoint == null || !UsesWeaponPositionAttachPoint(attachPoint))
                continue;

            for (int c = 0; c < attachPoint.childCount; c++)
            {
                Transform child = attachPoint.GetChild(c);
                if (child != null && IsPrefabEmbeddedWeaponVisual(child.gameObject))
                    return child.gameObject;
            }
        }

        return null;
    }

    /// <summary>プレハブ直置きの武器メッシュを非表示（弓兵の球攻撃など）。</summary>
    public void HidePrefabAuthoredWeaponVisuals() => HideAllPrefabEmbeddedWeapons();

    /// <summary>プレハブ直置き武器のコライダー無効化と弓 Animator 停止。</summary>
    public void PreparePrefabAuthoredWeapons()
    {
        if (!prefabAuthoredWeaponVisual)
            return;

        Transform[] transforms = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < transforms.Length; i++)
        {
            Transform attachPoint = transforms[i];
            if (attachPoint == null || !UsesWeaponPositionAttachPoint(attachPoint))
                continue;

            for (int c = 0; c < attachPoint.childCount; c++)
            {
                Transform child = attachPoint.GetChild(c);
                if (child == null || !IsPrefabEmbeddedWeaponVisual(child.gameObject))
                    continue;

                WeaponEquipAnchor.DisableSolidCollidersExceptHitbox(child.gameObject, null);
                FreezeEmbeddedWeaponAnimators(child.gameObject);
            }
        }
    }

    void ResolveAttachPoint()
    {
        ResolveAttachPointForWeapon(inspectorEquippedWeapon);
    }

    void ResolveAttachPointForWeapon(ItemData weapon)
    {
        string handBoneName = ResolveHandBoneName(weapon);
        if (!string.IsNullOrEmpty(handBoneName))
        {
            Transform weaponPosition = FindWeaponPositionOnHand(handBoneName);
            if (weaponPosition != null)
            {
                weaponAttachPoint = weaponPosition;
                return;
            }
        }

        Transform fallback = FindChildByExactName(transform, "WeaponPosition");
        if (fallback != null)
            weaponAttachPoint = fallback;
        else if (weaponAttachPoint == null)
            weaponAttachPoint = FindWeaponAttachPoint(transform);
    }

    string ResolveHandBoneName(ItemData weapon)
    {
        if (_runtimeLoadoutApplied && !string.IsNullOrEmpty(_runtimeHandBoneName))
            return _runtimeHandBoneName;

        if (weapon != null && weapon.weaponKind == WeaponKind.Bow)
            return "hand.L";

        if (weapon != null && weapon.IsWeapon)
            return "hand.R";

        return null;
    }

    Transform FindWeaponPositionOnHand(string handBoneName)
    {
        Transform hand = FindChildByExactName(transform, handBoneName);
        if (hand == null)
            return null;

        for (int i = 0; i < hand.childCount; i++)
        {
            Transform child = hand.GetChild(i);
            if (child != null && child.name == "WeaponPosition")
                return child;
        }

        return null;
    }

    static Transform FindChildByExactName(Transform root, string exactName)
    {
        if (root == null || string.IsNullOrEmpty(exactName))
            return null;

        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].name == exactName)
                return all[i];
        }

        return null;
    }

    static Transform FindWeaponAttachPoint(Transform root)
    {
        if (root == null)
            return null;

        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            string n = all[i].name;
            if (n.IndexOf("WeaponPosition", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return all[i];
        }

        for (int i = 0; i < all.Length; i++)
        {
            string n = all[i].name;
            if (n.IndexOf("RightHand", System.StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Hand_R", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return PreferWeaponPositionChild(all[i]) ?? all[i];
            }
        }

        return null;
    }

    static Transform PreferWeaponPositionChild(Transform attachPoint)
    {
        if (attachPoint == null)
            return null;

        if (UsesWeaponPositionAttachPoint(attachPoint))
            return attachPoint;

        Transform[] children = attachPoint.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            if (children[i] != null
                && children[i] != attachPoint
                && UsesWeaponPositionAttachPoint(children[i]))
            {
                return children[i];
            }
        }

        return attachPoint;
    }

    public void ApplyRuntimeLoadout(ItemData weapon, EnemyWeaponAttachSettings attachSettings)
    {
        _runtimeLoadoutApplied = true;
        _runtimeHandBoneName = attachSettings.handBoneName;
        _runtimeHandAttachWorldScale = attachSettings.ResolveHandScaleOverride();
        _runtimeUseUniformHandAttachScale = attachSettings.useUniformHandAttachScale;
        if (inspectorEquippedWeapon != weapon)
            _weaponRarityRolled = false;
        inspectorEquippedWeapon = weapon;
        ResolveAttachPointForWeapon(weapon);
        ApplyEquippedWeapon(weapon);
    }

    public void ApplyInspectorLoadout()
    {
        ResolveAttachPoint();
        ApplyEquippedWeapon(inspectorEquippedWeapon);
    }

    void ApplyEquippedWeapon(ItemData weapon)
    {
        ApplyWeaponStats(weapon);
        ApplyWeaponVisual(weapon);
        ApplyHitboxBinding(weapon);
    }

    void ApplyWeaponStats(ItemData weapon)
    {
        // Awake の実行順に依存させない（スポーン直後の呼び出しでも確実に反映させる）。
        if (combatVitality == null)
            combatVitality = this.GetComponentOrNull<EnemyCombatVitality>() ?? GetComponentInChildren<EnemyCombatVitality>(true);

        if (combatVitality == null)
            return;

        if (weapon == null || !weapon.IsWeapon)
        {
            combatVitality.SetEquipmentBonuses(0f, 0f, 1f);
            combatVitality.SetEquipmentPenetrationBonus(0f);
            return;
        }

        EnsureWeaponRarityRolled(weapon);
        WeaponStatSnapshot snapshot = WeaponStatSnapshot.Resolve(weapon, weaponRarity, weaponRoll);

        float k = Mathf.Clamp01(weaponPowerToEnemyAttack);
        combatVitality.SetEquipmentBonuses(
            snapshot.Power * k,
            snapshot.Defense,
            Mathf.Lerp(1f, snapshot.AttackMultiplier, k));
        combatVitality.SetEquipmentPenetrationBonus(snapshot.Penetration);
    }

    void ApplyHitboxBinding(ItemData weapon)
    {
        if (meleeHitbox == null)
            return;

        // 弓と杖は「殴らない武器」。近接ヒットボックスごと殺す。
        // 杖の攻撃手段は staffSpellPrefab の呪文（StaffSpellEquipper）だけにする。
        bool nonMeleeWeapon = weapon != null
            && (weapon.weaponKind == WeaponKind.Bow || weapon.weaponKind == WeaponKind.Staff);
        if (nonMeleeWeapon)
        {
            meleeHitbox.SetWindowActive(false);
            meleeHitbox.enabled = false;
            if (meleeHitboxAnimatorSync != null)
                meleeHitboxAnimatorSync.enabled = false;
            if (meleeHitbox.gameObject != gameObject)
                meleeHitbox.gameObject.SetActive(false);
            return;
        }

        if (meleeHitbox.gameObject != gameObject)
            meleeHitbox.gameObject.SetActive(true);

        meleeHitbox.enabled = true;
        meleeHitbox.ConfigureDealerRoot(transform);
        meleeHitbox.SetAttackPowerMultiplier(1f);

        if (meleeHitboxAnimatorSync != null)
        {
            meleeHitboxAnimatorSync.enabled = true;
            meleeHitboxAnimatorSync.ConfigureAttackClipKeyword("attack");
        }
    }

    void ApplyWeaponVisual(ItemData weapon)
    {
        if (prefabAuthoredWeaponVisual)
            return;

        ClearSpawnedVisual();
        HideAllPrefabEmbeddedWeapons();

        if (weapon == null || !weapon.IsWeapon)
        {
            HideLegacyWeaponVisualsExcept(null);
            return;
        }

        ResolveAttachPointForWeapon(weapon);

        GameObject equipPrefab = weapon.ResolveEquipBodyPrefabRoot();
        if (equipPrefab == null)
        {
            Debug.LogError(
                $"[EnemyEquipmentSync] 装備プレハブを解決できません: {weapon.itemId} ({name})",
                gameObject);
            HideLegacyWeaponVisualsExcept(null);
            return;
        }

        Transform weaponPosition = weaponAttachPoint;
        if (weaponPosition == null || !UsesWeaponPositionAttachPoint(weaponPosition))
        {
            Debug.LogError(
                $"[EnemyEquipmentSync] WeaponPosition が見つかりません: {weapon.itemId} hand={ResolveHandBoneName(weapon)} ({name})",
                gameObject);
            HideLegacyWeaponVisualsExcept(null);
            return;
        }

        if (TryActivateEmbeddedWeaponVisual(weaponPosition, weapon, out GameObject embeddedVisual))
        {
            WeaponEquipAnchor.DisableSolidCollidersExceptHitbox(embeddedVisual, null);
            FreezeEmbeddedWeaponAnimators(embeddedVisual);
            EnsureWeaponRenderersVisible(embeddedVisual);
            HideLegacyWeaponVisualsExcept(embeddedVisual);
            return;
        }

        // プレハブ直置きが無い武器だけランタイム生成する。
        float uniformScale = ResolveUniformHandWorldScale(weapon);
        _spawnedWeaponVisual = WeaponEquipAnchor.SpawnAtWeaponPosition(
            weaponPosition,
            equipPrefab,
            uniformScale);

        if (_spawnedWeaponVisual != null)
        {
            WeaponEquipAnchor.DisableSolidCollidersExceptHitbox(_spawnedWeaponVisual, null);
            FreezeEmbeddedWeaponAnimators(_spawnedWeaponVisual);
            EnsureWeaponRenderersVisible(_spawnedWeaponVisual);
        }

        HideLegacyWeaponVisualsExcept(_spawnedWeaponVisual);
    }

    static bool TryActivateEmbeddedWeaponVisual(Transform weaponPosition, ItemData weapon, out GameObject visual)
    {
        visual = null;
        if (weaponPosition == null || weapon == null)
            return false;

        for (int i = 0; i < weaponPosition.childCount; i++)
        {
            Transform child = weaponPosition.GetChild(i);
            if (child == null || !MatchesEmbeddedWeapon(child.gameObject, weapon))
                continue;

            visual = child.gameObject;
            visual.SetActive(true);
            return true;
        }

        return false;
    }

    static bool MatchesEmbeddedWeapon(GameObject candidate, ItemData weapon)
    {
        if (candidate == null || weapon == null)
            return false;

        string objectName = candidate.name;
        if (objectName.EndsWith("_Equipped", System.StringComparison.Ordinal))
            return false;

        if (candidate.GetComponentInChildren<Renderer>(true) == null)
            return false;

        switch (weapon.weaponKind)
        {
            case WeaponKind.Bow:
                return objectName.IndexOf("Bow", System.StringComparison.OrdinalIgnoreCase) >= 0;
            case WeaponKind.Sword:
            case WeaponKind.Axe:
                return objectName.IndexOf("Sword", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || objectName.IndexOf("Axe", System.StringComparison.OrdinalIgnoreCase) >= 0;
            default:
                return true;
        }
    }

    float ResolveUniformHandWorldScale(ItemData weapon)
    {
        if (_runtimeHandAttachWorldScale.HasValue && _runtimeHandAttachWorldScale.Value.x > 0f)
            return _runtimeHandAttachWorldScale.Value.x;

        Vector3 fromItem = WeaponEquipAnchor.ResolveHandAttachWorldScale(weapon);
        return fromItem.x > 0f ? fromItem.x : 1f;
    }

    void HideAllPrefabEmbeddedWeapons()
    {
        Transform[] weaponPositions = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < weaponPositions.Length; i++)
        {
            Transform attachPoint = weaponPositions[i];
            if (attachPoint == null || !UsesWeaponPositionAttachPoint(attachPoint))
                continue;

            for (int c = 0; c < attachPoint.childCount; c++)
            {
                Transform child = attachPoint.GetChild(c);
                if (child == null || !IsPrefabEmbeddedWeaponVisual(child.gameObject))
                    continue;

                child.gameObject.SetActive(false);
            }
        }
    }

    static bool IsPrefabEmbeddedWeaponVisual(GameObject candidate)
    {
        if (candidate == null)
            return false;

        if (candidate.name.EndsWith("_Equipped", System.StringComparison.Ordinal))
            return false;

        return candidate.GetComponentInChildren<Renderer>(true) != null;
    }

    void HideLegacyWeaponVisualsExcept(GameObject keep)
    {
        if (weaponAttachPoint == null)
            return;

        for (int i = 0; i < weaponAttachPoint.childCount; i++)
        {
            Transform child = weaponAttachPoint.GetChild(i);
            if (child == null || (keep != null && child.gameObject == keep))
                continue;

            if (child.GetComponentInChildren<Renderer>(true) == null)
                continue;

            string name = child.name;
            if (name.EndsWith("_Equipped", System.StringComparison.Ordinal))
                continue;

            child.gameObject.SetActive(false);
        }
    }

    static bool UsesWeaponPositionAttachPoint(Transform attachPoint) =>
        attachPoint != null
        && attachPoint.name.IndexOf("WeaponPosition", System.StringComparison.OrdinalIgnoreCase) >= 0;

    static void FreezeEmbeddedWeaponAnimators(GameObject weaponRoot)
    {
        if (weaponRoot == null)
            return;

        Animator[] animators = weaponRoot.GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < animators.Length; i++)
        {
            if (animators[i] == null)
                continue;

            animators[i].enabled = false;
        }
    }

    static void EnsureWeaponRenderersVisible(GameObject weaponRoot)
    {
        if (weaponRoot == null)
            return;

        Renderer[] renderers = weaponRoot.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null)
                renderers[i].enabled = true;
        }

        SkinnedMeshRenderer[] skinned = weaponRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        for (int i = 0; i < skinned.Length; i++)
        {
            if (skinned[i] != null)
                skinned[i].updateWhenOffscreen = true;
        }
    }

    void ClearSpawnedVisual()
    {
        if (_spawnedWeaponVisual == null)
            return;

        if (Application.isPlaying)
            Destroy(_spawnedWeaponVisual);
        else
            DestroyImmediate(_spawnedWeaponVisual);

        _spawnedWeaponVisual = null;
    }

    void OnDestroy() => ClearSpawnedVisual();
}
