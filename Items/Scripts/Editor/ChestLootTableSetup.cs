using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 2026-10-12: 刀を全段に追加（自分の指示）。
/// 宝箱のレア度ごとの中身を流し込む。数値の出どころをここ 1 箇所にまとめてある。
/// メニュー: DIMAZE > Items > Setup Chest Loot Tables
///
/// ■ 設計（2026-09-19 自分と決めたこと）
/// 仕組みは今までどおり<b>重み抽選だけ</b>。確定枠は作らない。
/// 「1 個目を重みで引く → <c>continueDropChance</c> に当たるかぎり引き足す」のまま。
///
///   ・<b>鉄はハズレでいい</b>。木の実・鉱石が主で、武器が出るのは 2 割弱。
///     「鉄か」と思うからこそ銀と金が当たりになる。見た目で分かるので、
///     寄り道するかどうかはプレイヤーが選べる
///   ・緑は素材と消耗品が主、武器は 3 割強
///   ・銀・紫・金は武器が主役。<see cref="ChestRarityRules.GetWeaponRarityFloor"/> により
///     出る武器のレア度は宝箱のレア度以上になるので、表には同じ武器を並べておけばよい
///   ・レア度が上がると <c>continueDropChance</c> も上がるので「量」も増える
///
/// ■ 壺との住み分け
/// 壺 = コイン。数を壊す手触り。宝箱 = 装備。層に数個で、見つけた瞬間が報酬。
/// だから宝箱の表にはコインを入れていない（コインは壺の役目）。
///
/// ■ 表の意味が変わった（2026-09-23 自分と決めたこと）
/// 以前は「<b>宝箱の</b>レア度ごとに、何が出るか」の表だった。
/// 今は「<b>引いたレア度</b>ごとに、そこに何が登録されているか」の表。
///
/// 開けたときの流れ:
///   1. レア度を 1 つ引く（下限＝宝箱のレア度、深い層ほど上位が出やすい）
///   2. <b>その段に登録された品</b>から 1 つ引く
///   3. 引いたレア度をそのまま武器に載せる
///
/// これで「金の宝箱 → レジェンダリーの枠 → レジェンダリーの武器」が一本の線でつながる。
/// 以前のように、アイテムを引いてから別途レア度を引き直すことはしない。
///
/// ■ 段ごとの中身
/// 上の段ほど消耗品を減らし、武器だけにしていく。
/// レア度は武器にしか乗らないので、上位の段に消耗品を入れると
/// 「レジェンダリー枠を引いたのにポーション」という空振りになる。
///   鉄・緑 : 消耗品＋基本武器（鉄の剣・ナックル）
///   銀     : 武器が主。杖が入る
///   紫・金 : 武器のみ＋復活の結晶
///
/// ■ 復活の結晶
/// 自分の希望で確率を上げてある（旧: 鉄 0.5 → 金 6）。
/// 消耗品だがレア度が乗らないので、上位の段でも『当たり』として置いておける。
///
/// ■ 外してあるもの
/// 盾(ironShield)・バトルアックス・弓(PT_Bow)・エアースラッシュの書(Air_Slash_Book) は
/// 今は使っていないので全段から外した（自分・2026-09-23）。
/// 石ころ(Pebble)・魔石(MagicStone_Faint)・鉱石(BanjaOre)・帰還札(Return_scroll)・
/// キノコ剣(MushroomSword)・魂(Soul_MushroomGhost) は設計途中か未完成なので入れていない。
/// 仕上がったらこの表に行を足すだけでよい。
/// </summary>
public static class ChestLootTableSetup
{
    const string ChestPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/P_GrassTreasureChest.prefab";
    const string DropItemDir = "Assets/_Project/RogueAI/Items/Prefabs/DropItems";

    /// <summary>1 行 = プレハブ名・重み・個数。</summary>
    struct Row
    {
        public string Prefab;
        public float Weight;
        public int Count;

        public Row(string prefab, float weight, int count = 1)
        {
            Prefab = prefab;
            Weight = weight;
            Count = count;
        }
    }

    static Dictionary<ItemRarity, Row[]> Tables => new()
    {
        // ── コモン枠: 消耗品が主。武器は基本の 2 種 ──
        // 2026-11-09 本人「報酬がデカすぎる」→ 1 箱 1 個にして、鉄・緑・銀の枠は消耗品を主に。装備は上の枠と宝物庫で
        [ItemRarity.Common] = new[]
        {
            new Row("DropItem_ShellNut", 30f, 2),
            new Row("DropItem_HealPotion", 28f),
            new Row("DropItem_SpeedPotion", 18f),
            new Row("DropItem_ManaPotion", 18f),
            new Row("DropItem_ReviveCrystal", 2f),
        },

        // ── アンコモン枠: 武器が半分 ──
        [ItemRarity.Uncommon] = new[]
        {
            new Row("DropItem_HealPotion", 26f),
            new Row("DropItem_ManaPotion", 18f),
            new Row("DropItem_SpeedPotion", 14f),
            new Row("DropItem_ShellNut", 14f, 2),
            new Row("DropItem_Knuckle", 6f),
            new Row("DropItem_ironSword", 6f),
            new Row("DropItem_Katana", 4f),
            new Row("DropItem_ReviveCrystal", 6f),
        },

        // ── レア枠: 武器が主。杖が入る ──
        [ItemRarity.Rare] = new[]
        {
            new Row("DropItem_HealPotion", 20f),
            new Row("DropItem_ManaPotion", 14f),
            new Row("DropItem_ReviveCrystal", 14f),
            new Row("DropItem_Knuckle", 10f),
            new Row("DropItem_ironSword", 8f),
            new Row("DropItem_Katana", 10f),
            new Row("DropItem_BanjaBlade", 4f),
        },

        // ── エピック枠: 武器と結晶だけ ──
        [ItemRarity.Epic] = new[]
        {
            new Row("DropItem_BanjaBlade", 26f),
            new Row("DropItem_Katana", 22f),
            // 杖はいったん外す（2026-10-16 魔力制） new Row("DropItem_IceStaff", 24f),
            // 杖はいったん外す（2026-10-16 魔力制） new Row("DropItem_WizardStaff", 24f),
            new Row("DropItem_Knuckle", 12f),
            new Row("DropItem_ReviveCrystal", 14f),
        },

        // ── レジェンダリー枠: 上位武器のみ＋結晶 ──
        [ItemRarity.Legendary] = new[]
        {
            new Row("DropItem_BanjaBlade", 36f),
            new Row("DropItem_Katana", 28f),
            // 杖はいったん外す（2026-10-16 魔力制） new Row("DropItem_IceStaff", 24f),
            // 杖はいったん外す（2026-10-16 魔力制） new Row("DropItem_WizardStaff", 22f),
            new Row("DropItem_ReviveCrystal", 18f),
        },
    };

    [MenuItem("DIMAZE/Items/Setup Chest Loot Tables")]
    public static void Apply()
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(ChestPrefabPath);
        try
        {
            var chest = contents.GetComponent<WorldTreasureChest>();
            if (chest == null)
            {
                Debug.LogError($"[ChestLootTableSetup] WorldTreasureChest が無い: {ChestPrefabPath}");
                return;
            }

            var so = new SerializedObject(chest);
            SerializedProperty tables = so.FindProperty("rarityDrops");

            var order = new[]
            {
                ItemRarity.Common, ItemRarity.Uncommon, ItemRarity.Rare,
                ItemRarity.Epic, ItemRarity.Legendary,
            };

            Dictionary<ItemRarity, Row[]> source = Tables;
            tables.arraySize = order.Length;

            var report = new System.Text.StringBuilder();

            for (int i = 0; i < order.Length; i++)
            {
                ItemRarity rarity = order[i];
                Row[] rows = source[rarity];

                SerializedProperty table = tables.GetArrayElementAtIndex(i);
                table.FindPropertyRelative("rarity").enumValueIndex = (int)rarity;
                table.FindPropertyRelative("continueDropChance").floatValue =
                    ChestRarityRules.GetContinueDropChance(rarity);

                SerializedProperty drops = table.FindPropertyRelative("drops");
                drops.arraySize = rows.Length;

                float total = 0f;
                float weapon = 0f;
                int missing = 0;

                for (int r = 0; r < rows.Length; r++)
                {
                    Row row = rows[r];
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{DropItemDir}/{row.Prefab}.prefab");
                    if (prefab == null)
                    {
                        missing++;
                        Debug.LogWarning($"[ChestLootTableSetup] ドロップ用プレハブが無い: {row.Prefab}");
                    }

                    SerializedProperty e = drops.GetArrayElementAtIndex(r);
                    e.FindPropertyRelative("dropPrefab").objectReferenceValue = prefab;
                    e.FindPropertyRelative("itemId").stringValue = string.Empty;
                    e.FindPropertyRelative("count").intValue = Mathf.Max(1, row.Count);
                    // 連鎖抽選では spawnChance が「重み」として読まれる
                    e.FindPropertyRelative("spawnChance").floatValue = row.Weight;
                    e.FindPropertyRelative("useFixedRarity").boolValue = false;
                    e.FindPropertyRelative("rarityRoll").intValue = -1;

                    total += row.Weight;
                    if (IsGear(row.Prefab)) weapon += row.Weight;
                }

                report.AppendLine(
                    $"{rarity,-10} 行{rows.Length,2}  装備率 {weapon / Mathf.Max(0.001f, total):P0}" +
                    $"  連鎖 {ChestRarityRules.GetContinueDropChance(rarity):P0}" +
                    $"  期待{1f / (1f - ChestRarityRules.GetContinueDropChance(rarity)):F1}個" +
                    (missing > 0 ? $"  ※欠品{missing}" : ""));
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(contents, ChestPrefabPath);
            AssetDatabase.SaveAssets();

            Debug.Log("[ChestLootTableSetup] 流し込んだ\n" + report);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    static bool IsGear(string prefabName) =>
        prefabName.Contains("Sword") || prefabName.Contains("Blade") || prefabName.Contains("Axe") ||
        prefabName.Contains("Staff") || prefabName.Contains("Bow") || prefabName.Contains("Shield") ||
        prefabName.Contains("Knuckle");
}
