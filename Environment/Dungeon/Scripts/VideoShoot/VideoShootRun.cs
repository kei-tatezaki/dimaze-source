using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 動画を撮るための「撮影ラン」（2026-10-31 本人の指示）。
    ///
    ///   - 最初からドレインホール・コモンの鉄剣・復活の結晶 ×3 を持って始まる
    ///   - 1〜4 層は迷宮か野外かを毎回ランダムに（どちらも最低 1 つは出る）。層の性格（亡き者・魔法仕掛け・静寂）は使わない
    ///   - 5 層がマジャークのボス部屋（体験版の「3 層でボス」は撮影ランの間だけ止める）
    ///   - 迷宮の敵はローテーション（バンジャ・ゴロツキ 3 種・ウィザード 2 種）から部屋ごとにランダム
    ///   - 層を上がるときは拠点を通さず、その場で次の層へ
    ///
    /// 入口はエディタのメニュー「DIMAZE/撮影/撮影ランで遊ぶ」だけ（<c>VideoShootLauncher</c>）。
    /// ビルドでは <see cref="Active"/> は常に false（ゲームの動きは何も変わらない）。
    /// 設定は <c>Resources/VideoShoot/VideoShootRunConfig</c>。
    /// </summary>
    public static class VideoShootRun
    {
        public const string SessionKey = "DIMAZE.VideoShoot.Active";

        /// <summary>撮影ラン中か。</summary>
        public static bool Active { get; private set; }

        public static VideoShootRunConfig Config { get; private set; }

        static readonly Dictionary<int, bool> s_fieldPlan = new Dictionary<int, bool>();
        static System.Random s_rng;

        // 体験版の「3 層でボス」の元の値。ドメインのリロードを切った再生でも、撮影ランの後に戻せるように最初の値を覚えておく
        static int? s_originalDemoInterval;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Active = false;
            Config = null;
            s_fieldPlan.Clear();
            s_rng = null;
            if (s_originalDemoInterval == null)
                s_originalDemoInterval = DungeonBossFloorRule.DemoInterval;
            DungeonBossFloorRule.DemoInterval = s_originalDemoInterval.Value;
#if UNITY_EDITOR
            Active = UnityEditor.SessionState.GetBool(SessionKey, false);
#endif
            if (!Active)
                return;

            Config = Resources.Load<VideoShootRunConfig>("VideoShoot/VideoShootRunConfig");
            if (Config == null)
            {
                Debug.LogError("[撮影ラン] Resources/VideoShoot/VideoShootRunConfig が見つからないので、撮影ランを止めます。");
                Active = false;
                return;
            }

            s_rng = new System.Random(System.Environment.TickCount);
            RollFieldPlan();
            ApplyBossRule();
            Debug.Log($"[撮影ラン] 開始。ボス層 {Config.bossFloor} 層 / 層の型 {PlanText()} / 敵 {Config.rotation.Count} 種のローテーション");
        }

        /// <summary>ボス層を撮影ランの層にする。体験版の「3 層でボス」はここで止める。</summary>
        public static void ApplyBossRule()
        {
            if (!Active || Config == null)
                return;
            DungeonBossFloorRule.DemoInterval = 0;
            DungeonBossFloorRule.Interval = Mathf.Max(1, Config.bossFloor);
        }

        /// <summary>DungeonRunController.Awake から: 体験版の固定編成・見張りの鍵持ちを外す。</summary>
        public static void ApplyToRunController()
        {
            if (!Active)
                return;
            ApplyBossRule();
            TgsFixedSpawnTable.Active = null;
            TgsDemoMode.UseFixedSpawnTable = false;
            TgsDemoMode.PreferWatcherKeyholder = false;
        }

        static void RollFieldPlan()
        {
            s_fieldPlan.Clear();
            int floors = Mathf.Max(0, Config.bossFloor - 1);
            if (floors == 0)
                return;

            bool anyField = false, anyMaze = false;
            var randomFloors = new List<int>();
            for (int d = 0; d < floors; d++)
            {
                FloorKind kind = Config.floorPlan != null && d < Config.floorPlan.Count ? Config.floorPlan[d] : FloorKind.ランダム;
                bool field = kind == FloorKind.ランダム ? s_rng.NextDouble() < Config.fieldChance : kind == FloorKind.野外;
                if (kind == FloorKind.ランダム)
                    randomFloors.Add(d);
                s_fieldPlan[d] = field;
                anyField |= field;
                anyMaze |= !field;
            }

            // 迷宮・野外のどちらも最低 1 つは出す（撮れ高のため）。決め打ちの層は動かさない
            if (floors >= 2 && (!anyField || !anyMaze) && randomFloors.Count > 0)
            {
                int flip = randomFloors[s_rng.Next(0, randomFloors.Count)];
                s_fieldPlan[flip] = !s_fieldPlan[flip];
            }
        }

        static string PlanText()
        {
            var parts = new List<string>();
            foreach (var kv in s_fieldPlan)
                parts.Add($"{kv.Key + 1}層={(kv.Value ? "野外" : "迷宮")}");
            return string.Join(" ", parts);
        }

        /// <summary>撮影ランで、この深さを野外にするか（ボス層は呼び出し側で先に弾く）。</summary>
        public static bool IsPlannedField(int depth) =>
            Active && s_fieldPlan.TryGetValue(depth, out bool field) && field;

        /// <summary>撮影ランでは層の性格（亡き者・魔法仕掛け・静寂）を使わない。</summary>
        public static bool SuppressFloorThemes => Active;

        /// <summary>撮影ランでは層を上がるとき拠点を通さない。</summary>
        public static bool SkipHubOnAscend => Active && Config != null && Config.skipHubOnAscend;

        /// <summary>部屋 1 つぶんの敵を、ローテーションからランダムに引く。</summary>
        public static List<GameObject> RollRoster(int depth, int battleRoomIndex)
        {
            var roster = new List<GameObject>();
            if (!Active || Config == null || Config.rotation.Count == 0)
                return roster;

            var pool = new List<GameObject>();
            foreach (var p in Config.rotation)
                if (p != null)
                    pool.Add(p);
            if (pool.Count == 0)
                return roster;

            int min = Mathf.Max(1, Config.enemiesPerRoom.x);
            int max = Mathf.Max(min, Config.enemiesPerRoom.y);
            int count = s_rng.Next(min, max + 1);
            for (int i = 0; i < count; i++)
                roster.Add(pool[s_rng.Next(0, pool.Count)]);

            Debug.Log($"[撮影ラン] {depth + 1}層 部屋{battleRoomIndex}: " + string.Join(", ", roster.ConvertAll(p => p.name)));
            return roster;
        }
    }
}
