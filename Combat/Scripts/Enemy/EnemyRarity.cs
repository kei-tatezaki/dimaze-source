using UnityEngine;

/// <summary>
/// 敵の個体レア度。スポーン時に1回だけ抽選し、その場で以下を適用する。
///
///   1. ステータス倍率（Uncommon 2倍 〜 Legendary 5倍）
///   2. 武器を装備できる敵なら、自分より一段下のレア度を「下限」として保証する
///      （固定ではない。武器側の抽選が上回ればそちらを活かす）
///   3. 武器を持てない敵なら、代わりにドロップ数を同じ倍率で増やす
///
/// 実行順は EnemyEquipmentSync(-54) / StaffSpellEquipper(-60) より前に置く。
/// 武器のレア度を先に確定させてから、装備側にステータスを組ませるため。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-70)]
public sealed class EnemyRarity : MonoBehaviour
{
    [Header("抽選")]
    [Tooltip("ON: スポーン時に層の深さへ応じて抽選する。OFF: 下の値で固定（テスト用）。")]
    [SerializeField] bool rollOnSpawn = true;
    [Tooltip("抽選 OFF のときのレア度。抽選 ON なら結果がここへ書き込まれる。")]
    [SerializeField] ItemRarity rarity = ItemRarity.Common;

    [Header("参照（空なら自動取得）")]
    [SerializeField] EnemyCombatVitality vitality;
    [SerializeField] EnemyEquipmentSync equipment;
    [SerializeField] EnemyLootDropper lootDropper;
    [Tooltip("レア度をアウトライン色で示す。空なら自動取得し、無ければ実行時に追加する。")]
    [SerializeField] EnemyRarityOutline rarityOutline;

    bool _applied;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>警告を出したプレハブ名。同じ敵が湧くたびにログが溢れないようにする。</summary>
    static readonly System.Collections.Generic.HashSet<string> s_warnedMissingOutline = new();
#endif

    public ItemRarity Rarity => rarity;
    public bool IsSpecial => rarity != ItemRarity.Common;
    public float StatMultiplier => EnemyRarityRules.GetStatMultiplier(rarity);

    /// <summary>この個体が武器を装備できるか（＝報酬が武器側になるか）。</summary>
    public bool CanEquipWeapon =>
        equipment != null && equipment.EquippedWeapon != null;

    void Awake()
    {
        EnsureReferences();

        if (rollOnSpawn)
        {
            rarity = EnemyRarityRules.RollForSpawn(WeaponRarityRules.ResolveCurrentDepth(transform));
            // 層の修飾（ディムグリフ「淘汰」「鉱脈」）で下限が上がる
            rarity = LayerRunState.Raise(rarity, LayerRunState.EnemyMinRarity);
        }

        Apply();
    }

    void EnsureReferences()
    {
        if (vitality == null)
            vitality = this.GetComponentOrNull<EnemyCombatVitality>() ?? GetComponentInChildren<EnemyCombatVitality>(true);
        if (equipment == null)
            equipment = this.GetComponentOrNull<EnemyEquipmentSync>() ?? GetComponentInChildren<EnemyEquipmentSync>(true);
        if (lootDropper == null)
            lootDropper = this.GetComponentOrNull<EnemyLootDropper>() ?? GetComponentInChildren<EnemyLootDropper>(true);
        if (rarityOutline == null)
            rarityOutline = GetComponent<EnemyRarityOutline>();
    }

    /// <summary>外からレア度を指定する（デバッグ・演出用）。</summary>
    public void OverrideRarity(ItemRarity value)
    {
        rarity = WeaponRarityRules.Clamp(value);
        _applied = false;
        EnsureReferences();
        Apply();
    }

    void Apply()
    {
        if (_applied)
            return;
        _applied = true;

        ApplyOutline();

        if (rarity == ItemRarity.Common)
            return;

        // 2026-10-02: 敵の体力・攻撃・防御はレア度で上げない（自分）。
        // レア度は能力（行動）を足すものへ作り替える予定。報酬側（下）は残す。
        if (EnemyRarityRules.ScaleStatsByRarity)
            ApplyStatMultiplier();
        ApplyWeaponOrLootReward();
    }

    /// <summary>
    /// レア度をアウトライン色で示す。Common も含めて全レア度に付ける。
    /// </summary>
    void ApplyOutline()
    {
        // DIMAZE/Character のリム色もレア度（ボスなら赤）で塗り分ける
        Dimaze.Look.EnemyCharacterLook.ApplyRarity(gameObject, rarity);

        // ランタイムで AddComponent すると設定アセットを持てないので、
        // プレハブに最初から付けておく前提にする。
        if (rarityOutline == null)
        {
            WarnMissingOutlineOnce();
            return;
        }

        rarityOutline.ApplyRarity(rarity);
    }

    /// <summary>
    /// EnemyRarityOutline の付け忘れは「ステータスだけ上がって見た目が普通の敵」を生む。
    /// プレイヤーからは判別不能な事故なので、プレハブ名ごとに1回だけ警告を出す。
    /// </summary>
    void WarnMissingOutlineOnce()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!s_warnedMissingOutline.Add(name))
            return;

        Debug.LogWarning(
            $"[EnemyRarity] '{name}' に EnemyRarityOutline がありません。" +
            "レア度によるステータス補正だけ乗って、縁取りで見分けられない個体になります。" +
            "プレハブへコンポーネントを追加してください。",
            this);
#endif
    }

    /// <summary>
    /// 倍率を加算ボーナスへ変換して積む。
    /// EnemyCombatVitality は乗算の口を持たないが、この時点の値が素の値なので
    /// 「素の値 ×(倍率-1)」を足せば結果として倍率になる。
    /// </summary>
    void ApplyStatMultiplier()
    {
        if (vitality == null)
            return;

        float mult = StatMultiplier;
        if (mult <= 1f)
            return;

        float delta = mult - 1f;
        vitality.AddMaxHpBonus(vitality.MaxHp * delta);
        vitality.AddAttackBonus(vitality.Attack * delta);
        vitality.AddDefenseBonus(vitality.Defense * delta);
    }

    void ApplyWeaponOrLootReward()
    {
        // 武器を持てる敵 → 一段下のレア度を「下限」として保証する。
        // 固定ではなく下限にすることで、武器側の抽選（rollWeaponRarityOnSpawn）が生き続ける。
        // コモン敵からもまれに上位武器が出るし、精鋭を倒せば最低限は良い物が確定する。
        if (CanEquipWeapon)
        {
            equipment.SetWeaponRarityFloor(EnemyRarityRules.GetEquippedWeaponRarity(rarity));
            return;
        }

        // 武器を持てない敵 → 代わりにドロップ数が増える。
        if (lootDropper != null)
            lootDropper.MultiplyDropCounts(EnemyRarityRules.GetLootMultiplier(rarity));
    }
}
