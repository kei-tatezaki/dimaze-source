using UnityEngine;

/// <summary>アイテムの種類。None のとき装備・スキル習得の対象外。</summary>
public enum ItemCategory
{
    None = 0,
    Weapon = 1,
    Head = 2,
    Chest = 3,
    Legs = 4,
    Boots = 5,
    SkillBook = 6,
    Vehicle = 7,
    MagicStone = 8,
    Scroll = 9,
    Consumable = 10,
    Shield = 11,
    Soul = 12,
}

public enum WeaponKind
{
    None = 0,
    Sword = 1,
    Axe = 2,
    Staff = 3,
    Bow = 4,
    /// <summary>ナックル。素手と同じ殴りモーションで、間合いが極端に短い代わりに重く速い。</summary>
    Knuckle = 5,
}

public enum ItemBoxContextAction
{
    Auto = 0,
    None = 1,
    Use = 2,
    Equip = 3,
    Summon = 4,
}

/// <summary>
/// アイテム定義（ScriptableObject）。Project で Create → Items → Item Data から作成。
/// </summary>
[CreateAssetMenu(fileName = "Item_", menuName = "Items/Item Data")]
public class ItemData : ScriptableObject
{
    public string itemId;
    public string displayName;
    public ItemCategory itemCategory = ItemCategory.None;

    // 回復量や持続時間は **ここに書かない**。効果側が自分で喋る（ItemUseEffect.DescribeForTooltip）。
    // 数値を二重に持つと、効果をいじったとき説明だけ古いまま残る。
    [Tooltip("味付けの一文。数値は書かない（効果行が自動で出る）。空でよい。")]
    [TextArea(1, 3)] public string description;

    [Tooltip("レア度ごとの名前（コモン・アンコモン・レア・エピック・レジェンダリーの順に5つ）。空ならふつうの名前。\n刀: 打刀 → 業物 → 名刀 → 大業物 → 妖刀")]
    public string[] rarityDisplayNames;


    public Sprite icon;
    public GameObject iconPrefab;
    public int maxStack = 1;
    [HideInInspector] public ItemBoxContextAction contextAction = ItemBoxContextAction.Auto;

    [Header("Meta")]
    public ItemRarity rarity = ItemRarity.Common;

    [HideInInspector] public float weaponPower;

    /// <summary>
    /// <b>プレイヤーがこの武器を持ったときの固定攻撃力。</b>負なら未設定で、従来互換の「基礎攻撃力 + weaponPower」を使う。
    ///
    /// プレイヤーの攻撃力は武器ごとに固定で、割り振りやレア度の大きな倍率では伸びない
    /// （UnitStats の固定攻撃力モード）。weaponPower は敵・仲間の装備も読む加算値なので、
    /// プレイヤー用の値は別に持つ ―― 共有すると、プレイヤーの武器を調整するたびに敵の火力が動く。
    /// </summary>
    [HideInInspector] public float playerFixedAttack = -1f;
    [HideInInspector] public float weaponAttackMultiplier = 1f;
    [HideInInspector] public float weaponDefenseBonus;
    [Tooltip("貫通力。相手の防御力をこの値だけ無視する（実効防御 = max(0, 防御 - 貫通)）。0 なら従来どおり。")]
    [Min(0f)]
    [HideInInspector] public float weaponPenetration;
    [HideInInspector] public WeaponKind weaponKind = WeaponKind.None;
    [Tooltip("近接攻撃ボックスの前方奥行き（m）。0 ならプレイヤー既定値。")]
    [HideInInspector] public float attackRange;
    [Tooltip("近接攻撃ボックスの横幅（m）。0 ならプレイヤー既定値。")]
    [HideInInspector] public float attackWidth;
    [Tooltip("近接ヒット1回あたりに敵ダウンゲージへ加算する値。0 なら加算しない。")]
    [HideInInspector] public float downPoint;
    [HideInInspector] public GameObject weaponBodyPrefab;
    [Tooltip("地上ドロップ表示用スケール（WorldDroppedItem）。手元装備には使わない。")]
    public Vector3 weaponVisualLocalScale;
    [Tooltip("手元装備の目標ワールドスケール（WeaponEquipAnchor が親 lossyScale で割り込む）。0 なら (1,1,1)。")]
    public Vector3 weaponHandAttachLocalScale;
    [Tooltip("装備時にプレイヤー WeaponPosition の localRotation へ設定する回転（度）。")]
    public Vector3 weaponPointLocalEuler;
    [Tooltip("装備時の攻撃アニメ再生速度。1=通常。0 以下は 1 扱い。")]
    [HideInInspector] public float weaponAttackAnimSpeed = 1f;
    [HideInInspector] public AnimationClip attackClip1;
    [HideInInspector] public AnimationClip attackClip2;
    [HideInInspector] public AnimationClip attackClip3;
    [Tooltip("剣筋の設定（SlashArcProfile）。入れると 1〜3 段目に剣筋が出る。空なら出ない（2026-10-11）。")]
    [HideInInspector] public SlashArcProfile slashArcProfile;
    [Tooltip("武器に付く血の設定（WeaponBloodProfile）。入れると斬った敵の血が刃に付き、血振りで飛ぶ／時間で薄れる。空なら付かない（2026-10-11）。")]
    [HideInInspector] public WeaponBloodProfile bloodProfile;
    [Tooltip("攻撃のタイミング（WeaponComboTiming）。入れると 1〜3 段目の当たり判定・次の攻撃の受付・刃が走り出す時間・踏み込みをこの値にする。空ならプレイヤーの既定値（2026-10-11）。")]
    [HideInInspector] public WeaponComboTiming comboTiming;
    [Tooltip("空でなければ、この武器の攻撃はこのコントローラーを土台に使う（刀: 納刀まで切られないよう抜けの時間を長くしたもの）。")]
    [HideInInspector] public RuntimeAnimatorController attackBaseController;
    [Tooltip("この武器を振ったときの音。複数入れるとランダムで選ばれる。空ならプレイヤー既定の剣の音。")]
    [HideInInspector] public AudioClip[] swingSfxClips;
    [Tooltip("素振り音の音量。0 以下なら既定値を使う。")]
    [HideInInspector] public float swingSfxVolume = 0.75f;
    [Tooltip("この武器で敵に当てたときの音（1・2撃目）。空ならプレイヤー既定の当たり音（全武器共通）。")]
    [HideInInspector] public AudioClip[] hitSfxClips;
    [Tooltip("この武器の 3 撃目（締め）の当たり音。空なら hitSfxClips を少し大きく鳴らす。")]
    [HideInInspector] public AudioClip[] hitSfxFinisherClips;
    [Tooltip("当たり音の音量。")]
    [HideInInspector] public float hitSfxVolume = 1f;
    [HideInInspector] public AnimationClip locomotionIdleClip;
    [HideInInspector] public AnimationClip locomotionWalkClip;
    [HideInInspector] public AnimationClip locomotionRunClip;

    // ── 属性鉱石（2026-10-11。設計: Docs/Design/属性鉱石_設計.md） ──
    // どちらも既定のままで壊れない値にしてある。新しい武器を足して設定し忘れても、
    // 「鉱石は武器種の既定で削れる」「属性バフ中でも何も起きない」だけで済む。

    [Tooltip("属性鉱石（耐久 6）を 1 回でどれだけ削るか。-1 なら武器種の既定（剣・斧 2 / ナックル 1 / 杖・弓 0）。")]
    [HideInInspector] public int oreDamage = -1;

    [Tooltip("この武器が反応する属性。プレイヤーにその属性バフが付いていると、通常攻撃に属性が乗る（雷=会心 / 炎=燃焼 / 毒=毒 / 氷=冷え）。None なら何も起きない。")]
    [HideInInspector] public ElementMask elementAffinity = ElementMask.None;

    [Header("弾薬（弓）")]
    [Tooltip("1射ごとに消費する itemId。空なら弾薬不要")]
    public string ammoItemId;
    [Min(1)] public int ammoPerShot = 1;

    [HideInInspector] public GameObject armorBodyPrefab;
    [HideInInspector] public GameObject shieldBodyPrefab;

    [Tooltip("スキルブック専用。使用時に習得する Player Skill Definition")]
    public PlayerSkillDefinition skillDefinition;

    [Header("Staff（杖）")]
    [Tooltip("杖専用。装備した者が使えるようになる呪文モジュールのプレハブ（WizardAttackBase 派生を持つもの）。")]
    public GameObject staffSpellPrefab;
    [Tooltip("杖専用。この杖の呪文をドレインホールの吸収で奪ったときに習得できるスキル。空なら奪えない。")]
    public PlayerSkillDefinition staffStealSkill;

    [Tooltip("杖専用。プレイヤーが装備したとき一緒に生成される呪文モジュール（PlayerStaffSpell 派生）。" +
             "攻撃ボタンで出る通常攻撃になる。敵用の staffSpellPrefab とは別物。")]
    public GameObject staffPlayerSpellPrefab;

    /// <summary>呪文を宿した杖か（敵が使う呪文モジュールを持っているか）。</summary>
    public bool IsSpellStaff =>
        IsWeapon && weaponKind == WeaponKind.Staff && staffSpellPrefab != null;

    /// <summary>プレイヤーが攻撃ボタンで撃てる呪文を持った杖か。</summary>
    public bool HasPlayerStaffSpell =>
        IsWeapon && weaponKind == WeaponKind.Staff && staffPlayerSpellPrefab != null;

    [Header("Soul")]
    [Tooltip("ソウル専用。装備した部位に見た目とスキルを付与する")]
    public SoulData soulData;

    [HideInInspector] public int bodySlotType;

    [Header("Economy")]
    [Tooltip("0 なら売却不可")]
    [Min(0)] public int baseSellPrice;
    [Tooltip("0 なら購入不可")]
    [Min(0)] public int baseBuyPrice;

    [Tooltip("インベントリから捨てる／ワールドに出す DropItem プレハブ")]
    public GameObject worldDropPrefab;

    [Header("Scroll")]
    [Tooltip("空なら拠点シーン（ShopScene）")]
    public string returnShopSceneName = "";
    [Tooltip("PlayerSpawnPoint.spawnId。空ならシーン既定")]
    public string returnArrivalSpawnId = "";

    [Header("Use Pipeline")]
    [Tooltip("Instant=従来 / ChanneledPlayer=帰還・バフ / DetachedWorld=攻撃スクロール")]
    public ItemUseCastKind useCastKind = ItemUseCastKind.Instant;
    [Tooltip("使用時のゲームプレイ効果（帰還・回復など）")]
    public ItemUseEffect[] useEffects = System.Array.Empty<ItemUseEffect>();
    [Tooltip("使用時演出。VFX は ItemData ではなくここに置く")]
    public ItemUsePresentationDefinition usePresentation;

    [Header("Use SFX（使用音）")]
    // 音は「どの効果か」ではなく「どのアイテムか」に紐づく。
    // 同じ回復効果でも、ポーションはガラス瓶、キノコは咀嚼音であってほしい。
    // だから ItemUseEffect ではなくここに置く。
    [Tooltip("使用が成立した瞬間に鳴る音。複数入れるとランダムで 1 つ選ばれる（飲む音・食べる音）。")]
    public AudioClip[] useSfxClips = System.Array.Empty<AudioClip>();
    // 既存の .asset には新しいフィールドが 0 / false で入る（C# の初期値は効かない）。
    // なので「0 なら既定値」「false が望ましい既定」になるよう向きを揃えてある。
    [Tooltip("使用音の音量。0 なら既定値（0.9）。")]
    [Range(0f, 2f)] public float useSfxVolume;
    [Tooltip("使用音のピッチのばらつき。0.06 なら ±6%。連続で飲んでも同じ音に聞こえないようにする。")]
    [Range(0f, 0.3f)] public float useSfxPitchJitter;
    [Tooltip("ON: プレイヤーの位置で 3D 再生する（離れると小さくなる）。"
        + "OFF: 距離減衰なし ―― 自分が飲む音はふつうこちら。")]
    public bool useSfxSpatial;

    public const float DefaultUseSfxVolume = 0.9f;

    /// <summary>0 のときは既定値を使う。旧アセットが無音になるのを防ぐ。</summary>
    public float ResolveUseSfxVolume() =>
        useSfxVolume > 0f ? useSfxVolume : DefaultUseSfxVolume;

    /// <summary>使用音が 1 つでも刺さっているか。</summary>
    public bool HasUseSfx
    {
        get
        {
            if (useSfxClips == null)
                return false;

            for (int i = 0; i < useSfxClips.Length; i++)
            {
                if (useSfxClips[i] != null)
                    return true;
            }

            return false;
        }
    }
    [Header("Revive（復活アイテム）")]
    [Tooltip("ON: 所持しているとプレイヤー死亡時に自動で 1 つ消費し、その場で復活する")]
    public bool reviveOnDeath;
    [Tooltip("復活時の HP（最大 HP に対する割合）")]
    [Range(0.05f, 1f)] public float reviveHealthRatio = 0.5f;
    [Tooltip("復活直後の無敵時間（秒）。連続死を防ぐ")]
    [Min(0f)] public float reviveInvincibleSeconds = 2f;
    [Tooltip("復活時に出す演出プレハブ（省略可）")]
    public GameObject reviveVfxPrefab;
    [Tooltip("復活時に鳴らす SE（省略可）")]
    public AudioClip reviveSfx;
    [Tooltip("復活時のバナー文言。空なら「復活！」")]
    public string reviveBannerMessage = "";


    [Header("Vehicle")]
    [Tooltip("インベントリで占有するスロット数（バイク=2）")]
    [Min(1)] public int inventorySlotSize = 2;
    [Tooltip("召喚時にワールドへ出すプレハブ")]
    public GameObject vehicleWorldPrefab;
    [Tooltip("耐久0で生成するスクラップの itemId")]
    public string scrapItemId = "vehicle_scrap";
    [Min(1f)] public float baseMaxDurability = 120f;
    [Min(1f)] public float baseMaxFuel = 100f;
    [Min(0f)] public float driveFuelPerSecond = 0.35f;
    [Min(0f)] public float boostFuelPerSecond = 1.2f;
    [Min(0f)] public float fuelItemRestoreAmount = 40f;
    [Tooltip("燃料アイテムとして使用したときの回復量")]
    [Min(0f)] public float consumableFuelRestore;

    public const int BodySlotVehicle = 7;
    public const int BodySlotMagicStone = 8;
    public const int BodySlotScroll = 9;

    public bool IsWeapon => itemCategory == ItemCategory.Weapon;

    /// <summary>殴る武器（ナックル）。攻撃モーション・打撃音・拳 VFX は素手と同じものを使う。</summary>
    public bool IsPunchWeapon => IsWeapon && weaponKind == WeaponKind.Knuckle;

    public bool IsVehicle => itemCategory == ItemCategory.Vehicle;

    public bool IsMagicStone => itemCategory == ItemCategory.MagicStone;

    public bool IsScroll => itemCategory == ItemCategory.Scroll;

    public bool IsConsumable => itemCategory == ItemCategory.Consumable;

    public bool IsShield => itemCategory == ItemCategory.Shield;
    /// <summary>死亡時に自動で消費される復活アイテムか。</summary>
    public bool IsReviveItem => reviveOnDeath;


    public bool IsSoul => itemCategory == ItemCategory.Soul;

    public bool IsLeftHandEquippable => IsWeapon || IsShield;

    public bool RequiresAmmo =>
        IsWeapon && weaponKind == WeaponKind.Bow && !string.IsNullOrEmpty(ammoItemId);

    /// <summary>帰還スクロール。Scroll 種別のうち、魔法のスクロール（<see cref="IsSpellScroll"/>）でないもの。</summary>
    public bool IsReturnScroll => IsScroll && !IsSpellScroll;

    /// <summary>魔法のスクロール（使うと空中に紙が出て魔法を撃つ。2026-10-06）。</summary>
    public bool IsSpellScroll
    {
        get
        {
            if (!IsScroll || useEffects == null)
                return false;
            for (int i = 0; i < useEffects.Length; i++)
            {
                if (useEffects[i] is CastSpellScrollItemUseEffect)
                    return true;
            }
            return false;
        }
    }

    public bool IsVehicleFuelItem => consumableFuelRestore > 0f;

    public bool IsDroppableFromInventory => worldDropPrefab != null && !IsVehicle;

    public bool IsArmor =>
        itemCategory == ItemCategory.Head
        || itemCategory == ItemCategory.Chest
        || itemCategory == ItemCategory.Legs
        || itemCategory == ItemCategory.Boots;

    public bool IsSkillBook =>
        itemCategory == ItemCategory.SkillBook && skillDefinition != null;

    /// <summary>
    /// 情報欄に出す味付けの一文。翻訳キー（item.{id}.desc）があればそちらを優先する。
    /// 無ければ空文字。
    /// </summary>
    public string ResolveDescription()
    {
        if (!string.IsNullOrEmpty(itemId)
            && GameStrings.TryGet(GameStrings.ItemDescriptionKey(itemId), out string localized))
        {
            return localized;
        }

        return string.IsNullOrEmpty(description) ? string.Empty : description;
    }

    /// <summary>UI 用。icon 未設定のスキルブックは skillDefinition.icon を使う。</summary>
    public Sprite ResolveIconSprite()
    {
        if (IsUsableIconSprite(icon))
            return icon;

        if (IsSkillBook && skillDefinition != null && IsUsableIconSprite(skillDefinition.icon))
            return skillDefinition.icon;

        return null;
    }

    /// <summary>UI 用。プロジェクト内 Sprite（icon）を優先する。</summary>
    public Sprite ResolveRuntimeIconSprite(string cacheKey)
    {
        Sprite sprite = ResolveIconSprite();
        if (sprite != null)
            return sprite;

        if (iconPrefab != null)
            return TryResolvePrefabUiSprite(iconPrefab);

        return null;
    }

    static bool IsUsableIconSprite(Sprite sprite) =>
        sprite != null && sprite.texture != null;

    public float ResolveWeaponAttackAnimSpeed() =>
        weaponAttackAnimSpeed > 0f ? weaponAttackAnimSpeed : 1f;

    static Sprite TryResolvePrefabUiSprite(GameObject prefab)
    {
        if (prefab == null)
            return null;

        var image = prefab.GetComponentInChildren<UnityEngine.UI.Image>(true);
        if (image != null && image.sprite != null)
            return image.sprite;

        var spriteRenderer = prefab.GetComponentInChildren<SpriteRenderer>(true);
        return spriteRenderer != null ? spriteRenderer.sprite : null;
    }

    /// <summary>レア度ごとの名前があればそれを、無ければふつうの名前を返す。</summary>
    public string ResolveDisplayName(ItemRarity rarity)
    {
        int i = (int)rarity;
        if (rarityDisplayNames != null && i >= 0 && i < rarityDisplayNames.Length
            && !string.IsNullOrEmpty(rarityDisplayNames[i]))
        {
            if (!string.IsNullOrEmpty(itemId)
                && GameStrings.TryGet(GameStrings.ItemNameKey(itemId) + ".r" + i, out string localized))
                return localized;
            return rarityDisplayNames[i];
        }
        return ResolveDisplayName();
    }

    public string ResolveDisplayName()
    {
        if (!string.IsNullOrEmpty(itemId) && GameStrings.TryGet(GameStrings.ItemNameKey(itemId), out string localized))
            return localized;

        if (!string.IsNullOrEmpty(displayName))
            return displayName;

        if (IsSkillBook && skillDefinition != null)
            return skillDefinition.ResolveDisplayName();

        return itemId;
    }

    /// <summary>装備 UI 用。攻撃倍率込みの Power ボーナス（素攻撃力 × 倍率 + weaponPower × 倍率 − 素攻撃力）。</summary>
    public float ResolveEquipmentAttackBonus(float attackWithoutEquipment)
    {
        if (!IsWeapon)
            return 0f;

        float mult = weaponAttackMultiplier > 0f ? weaponAttackMultiplier : 1f;
        return (attackWithoutEquipment + weaponPower) * mult - attackWithoutEquipment;
    }

    /// <summary>装備 UI 用。武器のステータスボーナス（Attack は倍率込み）。</summary>
    public float ResolveEquipmentBonus(PlayerStatApplyTarget target, float statWithoutEquipment) =>
        !IsWeapon && !IsShield
            ? 0f
            : target switch
            {
                PlayerStatApplyTarget.Attack => IsWeapon ? ResolveEquipmentAttackBonus(statWithoutEquipment) : 0f,
                    PlayerStatApplyTarget.Defense => weaponDefenseBonus,
                _ => 0f,
            };

    public ItemBoxContextAction ResolvedContextAction =>
        contextAction != ItemBoxContextAction.Auto
            ? contextAction
            : IsScroll
                ? ItemBoxContextAction.Use
            : IsSkillBook
                ? ItemBoxContextAction.Use
                : IsVehicleFuelItem
                    ? ItemBoxContextAction.Use
                : IsVehicle
                    ? ItemBoxContextAction.Summon
                : (IsWeapon || IsArmor || IsShield)
                    ? ItemBoxContextAction.Equip
                    : ItemBoxContextAction.None;

    public GameObject EquipBodyPrefab =>
        IsWeapon ? weaponBodyPrefab : IsShield ? shieldBodyPrefab : IsArmor ? armorBodyPrefab : null;

    /// <summary>装備プレハブのルート GameObject（型不一致参照の解決込み）。</summary>
    public GameObject ResolveEquipBodyPrefabRoot() =>
        WeaponEquipAnchor.ResolveEquipPrefabRoot(EquipBodyPrefab);

    public GameObject bodyPrefab
    {
        get => EquipBodyPrefab;
        set
        {
            if (itemCategory == ItemCategory.Weapon)
                weaponBodyPrefab = value;
            else if (itemCategory == ItemCategory.Shield)
                shieldBodyPrefab = value;
            else
                armorBodyPrefab = value;
        }
    }

    void OnValidate()
    {
        SyncCategoryAndLegacySlot();

        if (string.IsNullOrEmpty(displayName))
            displayName = name;
    }

    public void SyncCategoryAndLegacySlot()
    {
        if (itemCategory == ItemCategory.None && bodySlotType > 0)
            itemCategory = LegacySlotToCategory(bodySlotType);

        bodySlotType = CategoryToLegacySlot(itemCategory);
    }

    public static int CategoryToLegacySlot(ItemCategory category) => (int)category;

    public static ItemCategory LegacySlotToCategory(int legacySlot) =>
        legacySlot switch
        {
            1 => ItemCategory.Weapon,
            2 => ItemCategory.Head,
            3 => ItemCategory.Chest,
            4 => ItemCategory.Legs,
            5 => ItemCategory.Boots,
            6 => ItemCategory.SkillBook,
            7 => ItemCategory.Vehicle,
            8 => ItemCategory.MagicStone,
            9 => ItemCategory.Scroll,
            10 => ItemCategory.Consumable,
            11 => ItemCategory.Shield,
            12 => ItemCategory.Soul,
            _ => ItemCategory.None,
        };
}
