using System;
using UnityEngine;

/// <summary>
/// 拠点の設備 1 つの定義（2026-11-09。本人「無限に設備を増やせるようにしたい。アプデで困らないように」）。
/// Resources/Sanctum/Stations/ に置けば一覧に自動で載る。コードを触らずに設備を足せる。
/// 置き場は決まった区画（SanctumPlot。本人「決まった区画に入る」）。plotId の区画に入る。
///
/// ■ アップデートで壊さない決まり
///   - stationId は一度決めたら変えない（セーブはこの文字で覚える）
///   - 段階は後ろに足してよい。前のセーブはそのまま読める
///   - 効果は statId（文字）で書く。ゲーム側は SanctumEffects.Get(statId) を聞くだけ
/// </summary>
[CreateAssetMenu(menuName = "DIMAZE/Sanctum/Station Definition")]
public sealed class SanctumStationDefinition : ScriptableObject
{
    [Serializable]
    public sealed class Effect
    {
        [Tooltip("効果の ID。例: hp_max / stamina_max / stamina_regen / backpack_slots / hotbar_slots / shop_lineup / shop_stock / start_weapon_choice / start_weapon_rarity / spell_stock / map_reveal / portal_checkpoint")]
        public string statId;
        [Tooltip("この段階で足す量（段階を上げるほど積み重なる）。ON/OFF の効果は 1")]
        public float amount = 1f;
    }

    /// <summary>直すのに要る素材（2026-11-17）。拠点や塔で拾う物。数は SanctumProgressStore が覚える。</summary>
    [Serializable]
    public sealed class MaterialCost
    {
        [Tooltip("素材の ID。名前は文言キー sanctum.mat.{id}")]
        public string id;
        [Min(1)] public int count = 1;
        [Tooltip("設備の上に浮かべる小さな模型（素材そのものの見た目）")]
        public GameObject iconPrefab;
    }

    [Serializable]
    public sealed class Stage
    {
        [Tooltip("この段階の見た目（区画に置かれる）。段階 0 = 壊れている姿")]
        public GameObject lookPrefab;
        [Tooltip("この段階へ直すのに要るお金（段階 0 は使わない）")]
        [Min(0)] public int goldCost;
        [Tooltip("この段階へ直すのに要る『聖域のかけら』")]
        [Min(0)] public int shardCost;
        [Tooltip("この段階へ直すのに要る素材（寝台の枠・マットなど）")]
        public MaterialCost[] materials = Array.Empty<MaterialCost>();
        [Tooltip("修繕の画面に出す一言（この段階で何ができるようになるか）")]
        [TextArea] public string description;
        [Tooltip("この段階で足される効果")]
        public Effect[] effects = Array.Empty<Effect>();
    }

    [Tooltip("セーブに書く ID。一度決めたら変えない")]
    public string stationId = "forge";
    public string displayName = "炉と金床";
    [Tooltip("入る区画の ID（部屋の SanctumPlot.plotId）")]
    public string plotId = "plot_forge";
    [Tooltip("修繕の画面での並び順")]
    public int sortOrder;
    [Tooltip("この設備を直せるようになる条件（別の設備の段階）。空なら最初から")]
    public string requiresStationId;
    [Min(0)] public int requiresLevel;
    [Tooltip("段階 0（壊れている）から順に")]
    public Stage[] stages = Array.Empty<Stage>();

    public int MaxLevel => Mathf.Max(0, stages.Length - 1);
}
