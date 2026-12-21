using System;
using UnityEngine;

/// <summary>
/// 合成のレシピ 1 つ（2026-11-09。本人「敵の素材と武器を組み合わせたり、装備を作ったりできるようにしたい」）。
/// Resources/Crafting/Recipes/ に置けば一覧に自動で載る。設備と同じく、コードを触らずに増やせる。
///
/// ■ 決まったこと（本人・11/09 23:00）
///   - 合成は拠点で、層の合間にやる。死ねば素材も作った物も消える（ランの中の物）
///   - 武器 × 敵の素材 → 別の武器に変わる（Evolve）
///   - 素材から武器・防具を作る（Forge）
///   - 作れるかどうかは拠点の設備の段階で開く（requiresStationId / requiresLevel）
///
/// ■ アップデートで壊さない決まり: recipeId は一度決めたら変えない。素材や結果は itemId（文字）で書く。
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/Crafting/Recipe")]
public sealed class CraftRecipeDefinition : ScriptableObject
{
    public enum Kind
    {
        /// <summary>元の武器（防具）を別の物に変える。レア度・個体値・オプションは引き継げる。</summary>
        Evolve = 0,
        /// <summary>素材だけで新しく作る。</summary>
        Forge = 1,
    }

    [Serializable]
    public sealed class Ingredient
    {
        public string itemId;
        [Min(1)] public int count = 1;
    }

    [Tooltip("一度決めたら変えない")]
    public string recipeId = "evolve_iron_sword_frost";
    public string displayName = "氷の剣";
    public Kind kind = Kind.Evolve;
    public int sortOrder;

    [Tooltip("Evolve のとき: 変える元の itemId（持ち物か装備中から探す）")]
    public string baseItemId;
    [Tooltip("要る素材（敵の素材など）")]
    public Ingredient[] materials = Array.Empty<Ingredient>();
    [Min(0)] public int goldCost;

    [Tooltip("できあがる物の itemId")]
    public string resultItemId;
    [Tooltip("Evolve のとき: 元のレア度と個体値を引き継ぐ")]
    public bool keepRarity = true;
    [Tooltip("Evolve のとき: 元のオプションを引き継ぐ")]
    public bool keepAffixes = true;

    [Tooltip("このレシピが開く設備（空なら最初から）")]
    public string requiresStationId = "forge";
    [Min(0)] public int requiresLevel = 1;

    [TextArea] public string description;
}
