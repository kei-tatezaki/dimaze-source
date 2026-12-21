using UnityEngine;

namespace DungeonGen
{
    // 10/16: DungeonMagicWallPlacer.cs から独立させた。ScriptableObject はクラス名とファイル名が一致していないと
    // アセットがスクリプトを見失い（m_Script が空になる）、設定が読めず魔法壁が 1 枚も置かれなくなっていた。
    /// <summary>
    /// ダンジョンに魔法壁を置く設定（Resources/Dungeon/DungeonMagicWallSettings）。
    /// 2026-10-14 自分「確率で通路に生成」「1 層の最初の通路に置く」「強制戦闘の封印にも。いつでも吸える」。
    /// </summary>
    [CreateAssetMenu(fileName = "DungeonMagicWallSettings", menuName = "DIMAZE/Dungeon/Magic Wall Settings")]
    public sealed class DungeonMagicWallSettings : ScriptableObject
    {
        [Tooltip("置く壁（MagicWall.prefab）。")]
        public MagicWall wallPrefab;

        [Header("通路にランダム")]
        [Tooltip("部屋と部屋のつなぎ目 1 か所ごとに、魔法壁を置く確率。")]
        [Range(0f, 1f)] public float corridorChance = 0.35f;
        [Tooltip("1 層にランダムで置く最大数（1 層の最初の通路の壁は数えない）。")]
        [Min(0)] public int maxRandomPerLayer = 1;
        [Tooltip("この深さ（0 = 1 層）からランダムに置く。")]
        [Min(0)] public int randomFromDepth = 0;

        [Header("1 層の最初の通路")]
        [Tooltip("ON: 1 層のスタート部屋から出る最初のつなぎ目に必ず置く。ドレインホールを拾った直後に、敵のいない所で『吸う』を試せる。剣で叩いても開く。")]
        public bool firstFloorStartExit = true;

        [Header("強制戦闘部屋の封印")]
        [Tooltip("ON: 強制戦闘部屋の入口を、石の封印ではなく魔法壁で塞ぐ。いつでも吸える・割れる（吸うか割れば、そこから逃げられる）。")]
        public bool forcedCombatSeals = true;

        [Header("大きさ")]
        [Tooltip("通路の幅を測れなかったときの幅（m）。")]
        [Min(1f)] public float fallbackWidth = 4f;
        [Tooltip("天井を測れなかったときの高さ（m）。")]
        [Min(1f)] public float fallbackHeight = 3.2f;
        [Min(1f)] public float maxWidth = 8f;
        [Min(1f)] public float maxHeight = 4.2f;

        static DungeonMagicWallSettings s_cached;
        static bool s_loaded;

        public static DungeonMagicWallSettings Instance
        {
            get
            {
                if (!s_loaded)
                {
                    s_loaded = true;
                    s_cached = Resources.Load<DungeonMagicWallSettings>("Dungeon/DungeonMagicWallSettings");
                }
                return s_cached;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_cached = null;
            s_loaded = false;
        }
    }
}
