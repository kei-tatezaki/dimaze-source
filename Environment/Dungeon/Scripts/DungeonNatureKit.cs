using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ダンジョンに生やす自然（木・茂み・シダ・草・花）の素材と密度。
    /// モジュールのプレハブに付けた <see cref="DungeonNatureDresser"/> がこれを見て置く。
    /// </summary>
    [CreateAssetMenu(menuName = "RogueAI/Dungeon/Nature Kit", fileName = "DungeonNatureKit")]
    public sealed class DungeonNatureKit : ScriptableObject
    {
        [Header("どの層に生やすか（0 = 1層）")]
        public int[] depths = { 0 };

        [Header("素材")]
        [Tooltip("木。部屋の隅・壁際の塊の芯になる。音源（鳥・葉擦れ）")]
        public GameObject[] trees;
        [Tooltip("茂み。木が置けない場所の芯。音源（葉擦れ・たまに小鳥）")]
        public GameObject[] bushes;
        [Tooltip("シダ・花など、塊の足元を埋める中くらいの植物")]
        public GameObject[] undergrowth;
        [Tooltip("草。壁の根元や継ぎ目に散らす")]
        public GameObject[] grass;

        [Header("音")]
        public AudioClip rustleLoop;
        [Range(0f, 1f)] public float treeRustleVolume = 0.4f;
        [Range(0f, 1f)] public float bushRustleVolume = 0.28f;
        [Min(2f)] public float treeRustleDistance = 16f;
        [Min(2f)] public float bushRustleDistance = 10f;

        [Header("部屋")]
        [Tooltip("1 部屋に置く塊（木か茂み＋足元の植物）の数")]
        public Vector2Int clustersPerRoom = new Vector2Int(2, 3);
        [Range(0f, 1f), Tooltip("塊の芯が木になる確率（天井が低ければ茂みに落とす）")]
        public float treeChance = 0.6f;
        [Tooltip("塊 1 つの足元に散らす植物の数")]
        public Vector2Int undergrowthPerCluster = new Vector2Int(3, 6);
        [Min(0.5f)] public float clusterRadius = 2.6f;
        [Tooltip("壁の根元に散らす草の数")]
        public Vector2Int wallGrassPerRoom = new Vector2Int(6, 12);

        [Header("通路・開始部屋")]
        public Vector2Int grassPerCorridor = new Vector2Int(2, 4);
        [Tooltip("開始部屋にも 1 つ塊を置く（木は置かない。起床演出の画面を塞がないため）")]
        public bool dressStartRoom = true;

        [Header("避ける場所")]
        [Min(0f)] public float treeWallInset = 2.4f;
        [Min(0f)] public float bushWallInset = 1.5f;
        [Min(0f)] public float grassWallInset = 0.7f;
        [Min(0f)] public float doorClearRadius = 3.5f;
        [Min(0f)] public float centerClearRadius = 5f;
        [Tooltip("天井との隙間。木の高さ + これ が天井より高ければ木を置かない")]
        [Min(0f)] public float ceilingClearance = 0.6f;

        [Header("水たまり（部屋だけ）")]
        public GameObject puddlePrefab;
        public Vector2Int puddlesPerRoom = new Vector2Int(0, 2);
        [Header("風の入口（壁の裂け目）")]
        [Range(0f, 1f), Tooltip("塊を壁の裂け目の近くに寄せる確率（裂け目のある部屋だけ）")]
        public float nearCrackBias = 0.75f;
        [Min(1f)] public float nearCrackRadius = 4f;
        [Header("大きさ")]
        public Vector2 treeScale = new Vector2(0.85f, 1.1f);
        public Vector2 plantScale = new Vector2(0.8f, 1.25f);

        [Header("苔むした部屋（部屋まるごと自然）")]
        [Range(0f, 1f), Tooltip("普通の部屋が「苔むした部屋」になる確率。0 にすると苔むした部屋は出ない")]
        public float overgrownRoomChance = 0.35f;
        [Tooltip("ON: 苔むした部屋以外にも塊を点々と置く（旧方式）。点々だと置物っぽく見えるので普段は OFF")]
        public bool clustersInPlainRooms = false;
        [Tooltip("苔むした部屋の床タイルに差し替える素材（空なら差し替えない）")]
        public Material mossFloorMaterial;
        [Tooltip("苔むした部屋の壁・角・出入口の枠に差し替える素材（空なら差し替えない）")]
        public Material mossWallMaterial;
        [Min(0.6f), Tooltip("床一面の草の間隔（m）。小さいほど密で重い")]
        public float carpetSpacing = 1.1f;
        [Tooltip("苔むした部屋に生やす木の本数")]
        public Vector2Int overgrownTrees = new Vector2Int(3, 4);
        [Min(1.5f), Tooltip("壁ぎわの茂みの間隔（m）")]
        public float wallBushSpacing = 3f;
        [Min(0f), Tooltip("出入口から部屋の中心への踏み分け道の半幅。ここは草がほとんど生えない")]
        public float trailHalfWidth = 1.4f;

        [Header("軽さ（2026-10-17）")]
        [Tooltip("ON: 茂み・木 1 本ごとに葉擦れの音を鳴らす（音源が数十個になって重い）。踏んだときの足音はこれと関係なく残る")]
        public bool plantSounds = false;
        [Tooltip("ON: 木だけ影を落とす（数本なので軽い）。ほかの植物は影なし")]
        public bool treeShadows = true;
        [Range(0f, 0.2f), Tooltip("草がこれより小さく見えたら描かない（画面の高さに対する割合）")]
        public float grassCullScreenHeight = 0.05f;
        [Range(0f, 0.2f), Tooltip("花・シダがこれより小さく見えたら描かない")]
        public float plantCullScreenHeight = 0.035f;
        [Range(0f, 0.2f), Tooltip("茂みがこれより小さく見えたら描かない")]
        public float bushCullScreenHeight = 0.02f;

        [Header("野生の巣（骨・巣・燃え尽きた焚き火）")]
        [Tooltip("OFF にすると骨・巣・燃え尽きた焚き火を一切置かない")]
        public bool wildDenEnabled = true;
        [Tooltip("骨・頭骨・肋骨。壁ぎわに 1〜3 個ずつ固めて置く（Tools/Dungeon/野生の巣/小物を作り直す で自動で入る）")]
        public GameObject[] denBones;
        [Tooltip("枝を積んだ巣。部屋の角に置く")]
        public GameObject denNest;
        [Tooltip("燃え尽きた焚き火（残り火の弱い光つき）")]
        public GameObject denBurntFire;
        [Tooltip("1 部屋の骨の塊の数")]
        public Vector2Int boneSpotsPerRoom = new Vector2Int(1, 3);
        [Range(0f, 1f), Tooltip("部屋に巣が出る確率（巣か焚き火のどちらか 1 つまで）")]
        public float nestChance = 0.2f;
        [Range(0f, 1f), Tooltip("部屋に燃え尽きた焚き火が出る確率（苔むした部屋には出さない）")]
        public float burntFireChance = 0.2f;
    }
}
