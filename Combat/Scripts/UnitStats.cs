using UnityEngine;

/// <summary>
/// プレイヤー/敵の共通ステータス。
/// 既存スクリプトはこの値を優先参照し、未設定時は従来値へフォールバックする。
/// </summary>
public class UnitStats : MonoBehaviour, IUnitCombatStats
{
    [SerializeField] UnitStatsProfile profile;

    [Header("Runtime Bonus")]
    [SerializeField] float maxHpBonus = 0f;
    [SerializeField] float attackBonus = 0f;
    [Tooltip("割り振り（ステ振り）由来の攻撃加算。一時バフ・バーサークの attackBonus とは別に持つ ――\n"
        + "固定攻撃力モードで『成長だけ』を絞れるようにするため。")]
    [SerializeField] float allocatedAttackBonus = 0f;
    [SerializeField] float defenseBonus = 0f;
    [SerializeField] float moveSpeedBonus = 0f;
    [SerializeField] float maxStaminaBonus = 0f;
    [SerializeField] float staminaRegenBonus = 0f;

    [Header("装備ボーナス（割り振りとは別枠）")]
    [SerializeField] float equipmentAttackBonus = 0f;
    [SerializeField] float equipmentDefenseBonus = 0f;
    [SerializeField] float equipmentShieldDefenseBonus = 0f;
    [SerializeField] float equipmentPenetrationBonus = 0f;

    [Header("攻撃力の決め方（プレイヤー用）")]
    [Tooltip("ON: 攻撃力を<b>装備中の武器ごとの固定値</b>にする（ItemData.playerFixedAttack × レア度の小さな倍率。未設定の武器は 基礎攻撃力 + weaponPower）。武器が無いときは基礎攻撃力。\n\n"
        + "OFF（既定）: 従来どおり『基礎 + 加算 + 装備加算』。仲間・NPC はここを OFF のままにする。\n\n"
        + "ON のとき、割り振りの攻撃加算は growthAttackScale 倍しかダメージに効かない。"
        + "一時バフ・バーサークの加算は従来どおり効く（一時的な効果まで消すと、アイテムや状態の意味が無くなる）。")]
    [SerializeField] bool fixedWeaponAttack = false;

    [Tooltip("固定攻撃力モードで、割り振り由来の攻撃加算がダメージに効く割合。0 で完全に固定、1 で従来どおり。\n\n"
        + "<b>攻撃力の『値』そのもの（AttackWithoutEquipment）には掛からない。</b>"
        + "スキルの解放条件（minPower）がその値を見ているので、ここを絞っても解放条件は変わらない。")]
    [SerializeField, Range(0f, 1f)] float growthAttackScale = 0f;

    /// <summary>装備中の武器の固定攻撃力。負なら武器なし（基礎攻撃力を使う）。</summary>
    float _fixedWeaponAttackValue = -1f;

    public UnitStatsProfile Profile => profile;

    /// <summary>プロファイル素の値（割り振りボーナスなし）。UI プレビュー用。</summary>
    public float BaseAttackValue => GetBaseAttack();
    public float BaseMaxHpValue => GetBaseMaxHp();
    public float BaseMoveSpeedValue => GetBaseMoveSpeed();
    public float BaseMaxStaminaValue => GetBaseMaxStamina();

    /// <summary>割り振りなしの理論値（UI フォールバック用）。</summary>
    public static float GetProfileStat(UnitStatsProfile p, PlayerStatApplyTarget target)
    {
        if (p == null)
            return 0f;

        return target switch
        {
            PlayerStatApplyTarget.Attack => p.BaseAttack,
            PlayerStatApplyTarget.MoveSpeed => p.BaseMoveSpeed,
            PlayerStatApplyTarget.Defense => p.BaseDefense,
            PlayerStatApplyTarget.MaxHp => p.BaseMaxHp,
            PlayerStatApplyTarget.Stamina => p.BaseMaxStamina,
            _ => 0f,
        };
    }

    public float MaxHpWithoutEquipment => Mathf.Max(1f, GetBaseMaxHp() + maxHpBonus);
    public float AttackWithoutEquipment => GetBaseAttack() + attackBonus + allocatedAttackBonus;
    public float DefenseWithoutEquipment => GetBaseDefense() + defenseBonus;
    public float MoveSpeedWithoutEquipment => Mathf.Max(0f, GetBaseMoveSpeed() + moveSpeedBonus);
    public float MaxStaminaWithoutEquipment => Mathf.Max(1f, GetBaseMaxStamina() + maxStaminaBonus);
    public float StaminaRegenWithoutEquipment => Mathf.Max(0f, staminaRegenBonus);

    /// <summary>
    /// 装備による攻撃の上乗せ。固定攻撃力モードでは『実際の攻撃力 − 装備なしの値』（UI の「基礎 + 装備」の合計が実際の攻撃力と合うように）。
    /// 武器が基礎より低ければマイナスになる。
    /// </summary>
    public float EquipmentAttackBonus => fixedWeaponAttack ? Attack - AttackWithoutEquipment : equipmentAttackBonus;
    public float EquipmentDefenseBonus => equipmentDefenseBonus + equipmentShieldDefenseBonus;
    public float EquipmentPenetrationBonus => equipmentPenetrationBonus;

    public float MaxHp => MaxHpWithoutEquipment;
    /// <summary>
    /// 実際のダメージの元になる攻撃力。
    ///
    /// 固定攻撃力モード: <b>武器ごとの固定値</b> ＋ 一時バフ ＋ 割り振り × growthAttackScale。
    /// 武器が無いときは武器の代わりに基礎攻撃力を使う。
    /// </summary>
    public float Attack
    {
        get
        {
            if (!fixedWeaponAttack)
                return AttackWithoutEquipment + equipmentAttackBonus;

            float weapon = _fixedWeaponAttackValue >= 0f ? _fixedWeaponAttackValue : GetBaseAttack();
            return weapon + attackBonus + allocatedAttackBonus * growthAttackScale;
        }
    }

    /// <summary>固定攻撃力モードか。装備側（PlayerEquipmentSync）が、武器の固定値を渡すかどうかを決めるのに読む。</summary>
    public bool FixedWeaponAttackMode => fixedWeaponAttack;
    public float Defense => DefenseWithoutEquipment + equipmentDefenseBonus + equipmentShieldDefenseBonus;
    public float MoveSpeed => MoveSpeedWithoutEquipment;

    /// <summary>貫通力。現状は装備武器のみが供給源（素の貫通・スキル貫通は未実装）。</summary>
    public float Penetration => Mathf.Max(0f, equipmentPenetrationBonus);

    public float MaxStamina => MaxStaminaWithoutEquipment;
    public float StaminaRegenBonus => StaminaRegenWithoutEquipment;

    float GetBaseMaxHp() => profile != null ? profile.BaseMaxHp : 100f;
    float GetBaseAttack() => profile != null ? profile.BaseAttack : 10f;
    float GetBaseDefense() => profile != null ? profile.BaseDefense : 0f;
    float GetBaseMoveSpeed() => profile != null ? profile.BaseMoveSpeed : 4f;
    float GetBaseMaxStamina() => profile != null ? profile.BaseMaxStamina : 100f;

    public float GetDamageAfterDefense(float incomingDamage) =>
        GetDamageAfterDefense(incomingDamage, 0f);

    public float GetDamageAfterDefense(float incomingDamage, float penetration)
    {
        // 貫通は防御を「削る」だけ。マイナス防御にはしない（＝ダメージ増幅はしない）。
        float effectiveDefense = Mathf.Max(0f, Defense - Mathf.Max(0f, penetration));
        float afterDefense = Mathf.Max(0f, incomingDamage - effectiveDefense);

        PlayerTemporaryDamageReductionController reduction =
            GetComponent<PlayerTemporaryDamageReductionController>();
        if (reduction != null)
            afterDefense *= reduction.GetIncomingDamageMultiplier();

        // バーサーク中は多く食らう。軽減の<b>後</b>に掛けるので、
        // 軽減バフとバーサークを両掛けしても打ち消し合うだけで済む（どちらかが無効化されない）。
        afterDefense *= BerserkState.ResolveIncomingDamageMultiplier(this);

        return afterDefense;
    }

    public void AddAttackBonus(float delta) => attackBonus += delta;

    /// <summary>割り振り（ステ振り）由来の攻撃加算。一時バフ（AddAttackBonus）と分けて持つ。</summary>
    public void AddAllocatedAttackBonus(float delta) => allocatedAttackBonus += delta;
    public void AddMaxHpBonus(float delta) => maxHpBonus += delta;
    public void AddDefenseBonus(float delta) => defenseBonus += delta;
    public void AddMoveSpeedBonus(float delta) => moveSpeedBonus += delta;
    public void AddMaxStaminaBonus(float delta) => maxStaminaBonus += delta;
    public void AddStaminaRegenBonus(float delta) => staminaRegenBonus += delta;

    /// <summary>割り振り UI から再計算するとき用。ボーナスのみゼロに戻す。</summary>
    public void ResetRuntimeBonuses()
    {
        maxHpBonus = 0f;
        attackBonus = 0f;
        allocatedAttackBonus = 0f;
        defenseBonus = 0f;
        moveSpeedBonus = 0f;
        maxStaminaBonus = 0f;
        staminaRegenBonus = 0f;
    }

    public void SetEquipmentBonuses(float attack, float defense)
    {
        equipmentAttackBonus = attack;
        equipmentDefenseBonus = defense;
    }

    /// <summary>
    /// 装備中の武器の固定攻撃力を渡す（固定攻撃力モードのときだけ使われる）。武器を外したら負の値を渡すこと。
    /// </summary>
    public void SetFixedWeaponAttack(float attack) => _fixedWeaponAttackValue = attack;

    /// <summary>装備武器の貫通力。武器を外したら 0 を渡すこと。</summary>
    public void SetEquipmentPenetrationBonus(float penetration) =>
        equipmentPenetrationBonus = Mathf.Max(0f, penetration);

    public void SetShieldEquipmentDefenseBonus(float defense) =>
        equipmentShieldDefenseBonus = Mathf.Max(0f, defense);

    public float GetStatWithoutEquipment(PlayerStatApplyTarget target) =>
        target switch
        {
            PlayerStatApplyTarget.Attack => AttackWithoutEquipment,
            PlayerStatApplyTarget.MoveSpeed => MoveSpeedWithoutEquipment,
            PlayerStatApplyTarget.Defense => DefenseWithoutEquipment,
            PlayerStatApplyTarget.MaxHp => MaxHpWithoutEquipment,
            PlayerStatApplyTarget.Stamina => MaxStaminaWithoutEquipment,
            _ => 0f,
        };

    /// <summary>装備ボーナスも割り振り(runtime bonus)も含まない、プロファイル基礎×レベル倍率だけの値。
    /// 装備表示の「(+n)」を割り振り分に影響されない装備単体の上昇量にするために使う。</summary>
    public float GetBaseStatWithoutAllocations(PlayerStatApplyTarget target) =>
        target switch
        {
            PlayerStatApplyTarget.Attack => GetBaseAttack(),
            PlayerStatApplyTarget.MoveSpeed => GetBaseMoveSpeed(),
            PlayerStatApplyTarget.Defense => GetBaseDefense(),
            PlayerStatApplyTarget.MaxHp => GetBaseMaxHp(),
            PlayerStatApplyTarget.Stamina => GetBaseMaxStamina(),
            _ => 0f,
        };

    public float GetEquipmentBonus(PlayerStatApplyTarget target) =>
        target switch
        {
            PlayerStatApplyTarget.Attack => EquipmentAttackBonus,
            PlayerStatApplyTarget.Defense => EquipmentDefenseBonus,
            _ => 0f,
        };
}
