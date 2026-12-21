using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    public enum FloorKind { ランダム = 0, 迷宮 = 1, 野外 = 2 }

    /// <summary>撮影ラン（<see cref="VideoShootRun"/>）の設定。アセットは Resources/VideoShoot/VideoShootRunConfig。</summary>
    [CreateAssetMenu(menuName = "DIMAZE/撮影/撮影ランの設定", fileName = "VideoShootRunConfig")]
    public sealed class VideoShootRunConfig : ScriptableObject
    {
        [Header("層")]
        [Tooltip("マジャークのボス部屋を置く層（1 始まり）。それより前の層は迷宮か野外がランダム")]
        [Min(2)] public int bossFloor = 5;

        [Tooltip("1 つの層が野外になる確率（迷宮・野外は最低 1 つずつ出る）")]
        [Range(0f, 1f)] public float fieldChance = 0.5f;

        [Tooltip("層ごとに型を決める（1 層目から順に）。ランダムの層だけ上の確率で決まる。足りない層はランダム")]
        public List<FloorKind> floorPlan = new List<FloorKind>();

        [Tooltip("層を上がるとき拠点を通さず、その場で次の層へ")]
        public bool skipHubOnAscend = true;

        [Header("迷宮の敵（部屋ごとにランダム）")]
        public List<GameObject> rotation = new List<GameObject>();

        [Tooltip("1 部屋の敵の数（最小・最大）")]
        public Vector2Int enemiesPerRoom = new Vector2Int(2, 3);

        [Header("最初の持ち物")]
        public bool grantDrainHole = true;

        [Tooltip("鞄に入れる物（同じ物を並べれば複数）。鉄剣は 1 層の起床で背中に入る（いつもと同じ）")]
        public List<string> startingItemIds = new List<string> { "revive_crystal", "revive_crystal", "revive_crystal" };
    }
}
