using System;
using UnityEngine;

namespace PotCrusherCore
{
    /// <summary>
    /// 壺を割ったときのアイテムドロップ。敵ドロップ・宝箱と同じ LootBurstDropSpawner に乗せる。
    /// ドロップ表はプレハブごとに持たせるので、普通壺とレア壺で別の表になる。
    /// 後からアイテムを足すときは、この表に行を増やすだけでよい。
    /// </summary>
    [DisallowMultipleComponent]
    public class PotLootDropper : MonoBehaviour
    {
        [Header("ドロップ表")]
        [Tooltip("itemId か dropPrefab のどちらかを入れる。itemId は Items/Prefabs/DropItems から解決される")]
        [SerializeField] LootBurstDropSpawner.DropEntry[] drops = Array.Empty<LootBurstDropSpawner.DropEntry>();

        [Tooltip("ON: 重み抽選で1つ選び、下の確率に当たるかぎり続けて出す（レア壺向け）。\n"
            + "OFF: 表の各行を spawnChance で個別に判定する（普通壺向け）")]
        [SerializeField] bool weightedChain;

        [Tooltip("weightedChain が ON のとき、もう1つ出す確率")]
        [SerializeField, Range(0f, 1f)] float chainContinueChance = 0.35f;

        [Tooltip("この壺がそもそもアイテムを落とす確率。コインとは別判定")]
        [SerializeField, Range(0f, 1f)] float dropChance = 1f;

        [Header("飛び出し方")]
        [SerializeField] Vector3 spawnLocalOffset = new Vector3(0f, 0.35f, 0f);
        [SerializeField, Min(0f)] float multiDropScatterRadius = 0.3f;
        [SerializeField, Min(0f)] float burstHorizontalMin = 1.2f;
        [SerializeField, Min(0f)] float burstHorizontalMax = 2.6f;
        [SerializeField, Min(0f)] float burstUpwardMin = 2.6f;
        [SerializeField, Min(0f)] float burstUpwardMax = 4.0f;

        bool spawned;

        /// <summary>PotBreakable が割れた瞬間に呼ぶ。二重呼び出しは無視する。</summary>
        public void SpawnDrops()
        {
            if (spawned)
                return;
            spawned = true;

            if (drops == null || drops.Length == 0)
                return;

            if (dropChance < 1f && UnityEngine.Random.value > dropChance)
                return;

            LootBurstDropSpawner.Settings settings = BuildSettings();

            if (weightedChain)
                LootBurstDropSpawner.SpawnChainedBurst(transform, drops, chainContinueChance, settings);
            else
                LootBurstDropSpawner.SpawnBurst(transform, drops, settings);
        }

        LootBurstDropSpawner.Settings BuildSettings()
        {
            LootBurstDropSpawner.Settings s = new LootBurstDropSpawner.Settings();
            s.spawnLocalOffset = spawnLocalOffset;
            s.multiDropScatterRadius = multiDropScatterRadius;
            s.burstHorizontalMin = burstHorizontalMin;
            s.burstHorizontalMax = burstHorizontalMax;
            s.burstUpwardMin = burstUpwardMin;
            s.burstUpwardMax = burstUpwardMax;
            return s;
        }

        void OnDrawGizmosSelected()
        {
            LootBurstDropSpawner.DrawGizmos(transform, BuildSettings());
        }
    }
}
