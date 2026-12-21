using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    public enum DungeonLayerKind
    {
        ModularDungeon = 0,
        /// <summary>野原・外周型（Phase 2 以降で実装）。</summary>
        Field = 1,
    }

    /// <summary>
    /// 1 層分のマップ種類（テーマ + 生成ルール + プレハブ池 + 敵プール）。
    /// </summary>
    [CreateAssetMenu(fileName = "DungeonLayerProfile", menuName = "Dungeon/Layer Profile")]
    public class DungeonLayerProfile : ScriptableObject
    {
        [Header("識別")]
        public string profileId = "stone_dungeon";
        public string displayName = "Stone Dungeon";
        public DungeonLayerKind layerKind = DungeonLayerKind.ModularDungeon;

        [Header("生成モード")]
        public DungeonGenerationMode generationMode = DungeonGenerationMode.Organic;

        [Header("GridMesh")]
        [Min(3)] public int gridMeshWidth = 6;
        [Min(3)] public int gridMeshHeight = 6;
        [Range(0f, 1f)] public float gridExtraConnectionChance = 0.35f;
        [Min(0f)] public float gridCellSize = 0f;

        [Header("プレハブ")]
        public GameObject startRoomPrefab;
        public GameObject bossRoomPrefab;
        public GameObject stairRoomPrefab;
        public GameObject stairEntryRoomPrefab;
        public List<GameObject> roomPrefabs = new List<GameObject>();
        public List<GameObject> corridorPrefabs = new List<GameObject>();
        public List<GameObject> junctionPrefabs = new List<GameObject>();
        [Tooltip("行き止まり(未使用の開口)を塞ぐ封鎖壁プレハブ(DungeonDeadEndSeal付き)。" +
                 "未設定ならプリミティブCubeで塞ぐ（素材は隣の壁から借りる）")]
        public GameObject sealWallPrefab;
        [Tooltip("封鎖壁のマテリアル。このレイヤーの通路壁と同じ物を指定すると、" +
                 "『扉のような平板』ではなく『壁の続き』に見える。" +
                 "未設定なら行き止まりを持つモジュールの壁から自動で拝借する")]
        public Material sealWallMaterial;
        [Tooltip("封鎖壁のテクスチャ1タイルのワールドサイズ(m)。0 なら自動実測 → プレハブ既定値。" +
                 "壁の柄が周囲と揃わないレイヤーだけ手で指定する")]
        [Min(0f)] public float sealWallTileSize = 0f;

        [Header("生成数")]
        [Min(0)] public int roomCount = 6;
        [Min(0)] public int corridorCount = 5;
        [Min(0)] public int junctionCount = 3;
        [Min(0)] public int stairCount = 2;

        [Header("成長のしかた")]
        [Tooltip("ON: 直前に置いたモジュールから伸ばす（深さ優先）＝一本道になる。\n" +
                 "1→2→3 のように順番に通らせたい層で使う。\n\n" +
                 "OFF（既定）: 開いている所から順に伸ばす（幅優先）。\n" +
                 "開始部屋のソケットが先に消費されるので、部屋数が少ないと\n" +
                 "『開始部屋から枝が何本も出る星型』になりやすい。")]
        public bool linearGrowth;

        [Header("接続")]
        [Range(0f, 1f)] public float corridorChance = 0.7f;
        [Range(0f, 1f)] public float junctionChance = 0.55f;
        public bool generateLoops = true;
        [Range(0f, 1f)] public float loopChance = 0.5f;
        [Tooltip("閉路(ループ)を作るために、既定の生成数を超えて追加で置けるモジュール数の上限。\n" +
                 "別々に伸びた枝の先が同じ空き区画に面しているとき、そこへ部屋を1つ落として\n" +
                 "2本の道を合流させる。0 なら部屋数から自動 (roomCount/3、最低1)。\n" +
                 "ループを一切作りたくない層は generateLoops を OFF にする。")]
        [Min(0)] public int loopFillMax = 0;

        [Header("宝物庫（2026-11-04）")]
        [Tooltip("宝物庫の部屋（出入口 1 つ・DungeonTreasureVault 付き）。空なら作らない。")]
        public GameObject vaultRoomPrefab;
        [Tooltip("1 層に作る宝物庫の数。行き止まりに付ける（置けなければ減る）。")]
        [Min(0)] public int vaultCount = 1;
        [Tooltip("ON: 普通の部屋・廊下にも確率で宝箱を置く（前の動き）。OFF: 宝箱は宝物庫だけ。")]
        public bool autoChestsInRooms = false;

        [Header("部屋役割（将来: 宝・モンスター部屋割当）")]
        [Range(0f, 1f)] public float treasureRoomChance = 0.25f;
        [Range(0f, 1f)] public float monsterRoomChance = 0.4f;

        [Header("敵スポーン")]
        [Tooltip("深度で解禁が決まる敵プール。設定するとこれが最優先。\n" +
                 "テーマ（この Profile）をランダムに選んでも敵の出現順が壊れないよう、\n" +
                 "『何が出るか』だけを別資産に切り出すためのもの。全 Profile に同じ物を挿してよい。")]
        public DungeonDepthEnemyPool depthEnemyPool;
        [Tooltip("部屋の型の抽選。設定すると、firstDepth 以降の層では敵を 1 体ずつ引かず、\n" +
                 "『部屋の型』を引いて、その型の中身で部屋を埋める。深度プールより優先。\n" +
                 "固定編成表（体験版の層1）がある層では使わない。")]
        public DungeonRoomTemplatePool roomTemplatePool;
        [Tooltip("この層で抽選する敵プレハブセット。未設定なら enemyPrefab / enemyPrefabs を使う。")]
        public EnemyBanjaVariantSet enemyVariantSet;
        [Tooltip("単体フォールバック（Variant Set 未設定時、または抽選失敗時）。")]
        public GameObject enemyPrefab;
        [Tooltip("Variant Set 未設定時にランダム抽選する敵プレハブ一覧。")]
        public List<GameObject> enemyPrefabs = new List<GameObject>();

        [Header("危険度スポーン")]
        [Tooltip("ON: プレイヤーの接近で逐次スポーン。OFF: 層の生成と同時に全部置く（推奨）。\n" +
                 "ON だと部屋に入る前に中を読めないので、『入口から状況を読んで賭ける』が成立しない。")]
        public bool useDangerBasedSpawn = true;
        [Tooltip("危険度スポーン用カタログ。未設定なら従来スポーンへフォールバック。")]
        public DungeonDangerSpawnCatalog dangerSpawnCatalog;

        [Header("部屋列（順番だけ固定する）")]
        [Tooltip("N 番目に建てる部屋を固定する。空ならすべて roomPrefabs からランダム。\n" +
                 "レイアウト（どこに繋がるか・どの向きか）は固定されないので、\n" +
                 "『順番は決まっているが、生成されるところはランダム』になる。\n" +
                 "※ roomPrefabs は空にしないこと。配置失敗時のフォールバックに使う。")]
        public List<GameObject> roomSequence = new List<GameObject>();

        [Tooltip("N 番目の部屋に置く敵数。空なら enemiesPerRoom を使う。\n" +
                 "例: 1,2,3 と入れると 1 部屋目 1 体・2 部屋目 2 体・3 部屋目 3 体。")]
        public List<int> enemiesPerRoomSequence = new List<int>();

        [Header("固定配置（useDangerBasedSpawn = OFF のとき）")]
        [Tooltip("1 部屋あたりの敵数。層ごとに固定する。\n" +
                 "0 なら従来どおり 3〜5 のランダム。固定にすると層の総数が設計時に確定する。\n" +
                 "enemiesPerRoomSequence が設定されている部屋では、そちらが優先される。")]
        [Min(0)] public int enemiesPerRoom;
        [Tooltip("廊下・接合部 1 つあたりの敵数。0 なら確率任せ（従来動作）。")]
        [Min(0)] public int enemiesPerCorridor;

        [Header("出現層")]
        [Tooltip("抽選候補になる最小 depth（0=1層目）。")]
        [Min(0)] public int minAppearanceDepth;
        [Tooltip("抽選候補になる最大 depth。-1 で上限なし。")]
        public int maxAppearanceDepth = -1;

        [Header("脅威度（Profile 上書き）")]
        [Tooltip("ON: 下の脅威度を Catalog より優先。敵プールは dangerSpawnCatalog を使う。")]
        public bool useProfileThreatTable;
        [Min(0)] public int threatDepth0 = 3;
        [Min(0)] public int threatDepth1 = 5;
        [Tooltip("depth=2（3層目）。0 なら threatDepth2Plus を使う。")]
        [Min(0)] public int threatDepth2;
        [Tooltip("depth=3（4層目）。0 なら threatDepth2Plus を使う。")]
        [Min(0)] public int threatDepth3;
        [Tooltip("depth>=4（5層目以降）の部屋危険度予算上限。")]
        [Min(0)] public int threatDepth2Plus = 8;

        public bool IsEligibleAtDepth(int depth) =>
            depth >= minAppearanceDepth
            && (maxAppearanceDepth < 0 || depth <= maxAppearanceDepth);

        public int ResolveFloorDangerLevel(int depth)
        {
            if (useProfileThreatTable)
                return ResolveThreatDepth(depth);

            if (dangerSpawnCatalog != null)
                return dangerSpawnCatalog.GetFloorDangerLevel(depth);

            return 3;
        }

        int ResolveThreatDepth(int depth)
        {
            if (depth <= 0)
                return threatDepth0;
            if (depth == 1)
                return threatDepth1;
            if (depth == 2)
                return threatDepth2 > 0 ? threatDepth2 : threatDepth2Plus;
            if (depth == 3)
                return threatDepth3 > 0 ? threatDepth3 : threatDepth2Plus;
            return threatDepth2Plus;
        }

        /// <summary>
        /// 深度を考慮した抽選。<see cref="depthEnemyPool"/> があればそれを最優先で使う。
        /// 無ければ従来どおり Variant Set → enemyPrefabs → enemyPrefab の順。
        /// </summary>
        public GameObject RollEnemyPrefab(int depth)
        {
            if (depthEnemyPool != null)
            {
                GameObject fromPool = depthEnemyPool.Roll(depth);
                if (fromPool != null)
                    return fromPool;
            }

            return RollEnemyPrefab();
        }

        /// <summary>この深度の層で必ず 1 体ずつ出す敵（深度プールの guaranteeEach）。</summary>
        public void CollectGuaranteedEnemyPrefabs(int depth, List<GameObject> into)
        {
            if (depthEnemyPool != null)
                depthEnemyPool.CollectGuaranteed(depth, into);
        }

        public bool HasEnemySpawn =>
            (useDangerBasedSpawn && dangerSpawnCatalog != null)
            || depthEnemyPool != null
            || enemyVariantSet != null
            || enemyPrefab != null
            || (enemyPrefabs != null && enemyPrefabs.Count > 0);

        public GameObject RollEnemyPrefab()
        {
            if (enemyVariantSet != null)
            {
                GameObject rolled = enemyVariantSet.RollPrefab();
                if (rolled != null)
                    return rolled;
            }

            if (enemyPrefabs != null && enemyPrefabs.Count > 0)
            {
                for (int attempt = 0; attempt < enemyPrefabs.Count; attempt++)
                {
                    GameObject candidate = enemyPrefabs[Random.Range(0, enemyPrefabs.Count)];
                    if (candidate != null)
                        return candidate;
                }
            }

            return enemyPrefab;
        }
    }
}
