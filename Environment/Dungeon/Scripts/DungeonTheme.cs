using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ダンジョンの種類（2026-11-09 本人「REPO みたいにダンジョンの種類を増やして、目で楽しませたい」）。
    /// 設計: design/ダンジョンの種類と手作りの部屋_設計.md（① 古い塔の内部 ② 亡者の霊廟。1 層＝①・2 層＝②）。
    /// 層ができたあと <see cref="DungeonThemeDresser"/> が、部屋の材質を替えて小物を置く。
    /// Resources/Dungeon/Themes に置くと読み込まれる。
    /// </summary>
    [CreateAssetMenu(menuName = "DIMAZE/Dungeon Theme", fileName = "Theme_")]
    public sealed class DungeonTheme : ScriptableObject
    {
        public enum Placement { AgainstWall, NearWall, Free }

        [System.Serializable]
        public class PropRule
        {
            public string label;
            public GameObject prefab;
            [Min(0)] public int perRoomMin = 0;
            [Min(0)] public int perRoomMax = 1;
            [Tooltip("大きさ: 高さ（m）。0 なら横の長いほうを sizeLongest にする")]
            public float height = 0f;
            public float sizeLongest = 2f;
            public Placement placement = Placement.NearWall;
            [Tooltip("床からの高さ（壁掛け用）")]
            public float lift = 0f;
            public bool keepCollider = true;
            [Tooltip("小さな明かりを付ける（蝋燭など）")]
            public bool addLight;
            public Color lightColor = new Color(1f, 0.72f, 0.4f);
            public float lightIntensity = 3f;
            public float lightRange = 7f;
        }

        public string displayName = "";
        [Tooltip("この種類にする深さ（0 = 1 層）")]
        public List<int> depths = new List<int>();

        [Header("この種類の層だけに出る部屋（見せ場の部屋）")]
        public List<GameObject> extraRoomPrefabs = new List<GameObject>();
        [Tooltip("候補に何回足すか（出やすさ）")]
        [Min(1)] public int extraRoomWeight = 2;

        [Header("環境音")]
        [Tooltip("この種類の層に入ったときの環境音。-1 = 変えない / 0 = 自然（風・鳥） / 1 = 暗い洞窟（低いうなり・水滴）")]
        [Range(-1, 1)] public int ambienceMode = -1;

        [Header("フォグと環境光（種類ごと。2026-11-09 本人「君が調整して欲しい」）")]
        [Tooltip("ON のとき、この種類の層ではフォグの色・距離と環境光をここの値にする")]
        public bool overrideLighting = false;
        public Color fogColor = new Color(0.03f, 0.035f, 0.05f);
        public float fogStart = 7f;
        public float fogEnd = 38f;
        public Color ambientSky = new Color(0.08f, 0.08f, 0.1f);
        public Color ambientEquator = new Color(0.06f, 0.06f, 0.08f);
        public Color ambientGround = new Color(0.03f, 0.03f, 0.04f);

        [Header("材質（空なら今のまま）")]
        public Material wallMaterial;
        public Material floorMaterial;
        public Material ceilingMaterial;

        [Header("今の飾り")]
        [Tooltip("草原の自然の飾り（苔・草・木）を使わない")]
        public bool disableNatureDresser;

        [Tooltip("この名前で始まる飾りを隠す（ほかの種類の飾り。例: 大広間の塔の旗）")]
        public List<string> hideNamesStartingWith = new List<string>();

        [Header("出入口の枠（空なら今のまま）")]
        public GameObject doorFramePrefab;

        [Header("部屋の明かり")]
        [Tooltip("部屋の天井の真ん中に弱い明かりを 1 つ（部屋の真ん中から壁が見えるように）")]
        public bool roomFillLight;
        public Color fillColor = new Color(0.55f, 0.62f, 0.8f);
        [Tooltip("部屋の半分の幅 12m あたりの強さ（URP の点光源は距離の 2 乗で弱まるので、部屋の大きさで掛け直す）")]
        public float fillIntensity = 40f;

        [Header("小物")]
        public List<PropRule> props = new List<PropRule>();
        [Tooltip("出入口からこれだけ離す（m）")]
        public float doorClear = 6.5f;

        static DungeonTheme[] s_all;

        public static DungeonTheme ForDepth(int depth)
        {
            if (s_all == null) s_all = Resources.LoadAll<DungeonTheme>("Dungeon/Themes");
            foreach (var t in s_all)
                if (t != null && t.depths.Contains(depth)) return t;
            return FallbackForDepth(depth);
        }

        /// <summary>
        /// どの見た目にも書かれていない層（4 層目より深い所）は、今ある見た目を順番に使い回す（2026-11-14 本人「6 層の部屋が前のものじゃない？」）。
        /// 書かれていない層は部屋のプレハブそのままの昔の見た目（草の床・土壁）になっていた。ボス層・野外の層には付けない。
        /// false で前の通り（見た目なし）。
        /// </summary>
        public static bool FallbackEnabled = true;

        static DungeonTheme FallbackForDepth(int depth)
        {
            if (!FallbackEnabled || depth < 0 || DungeonBossFloorRule.IsBossDepth(depth) || FieldLayerRule.IsFieldDepth(depth)) return null;
            var list = new List<DungeonTheme>();
            int maxListed = -1;
            foreach (var t in s_all)
            {
                if (t == null || t.depths == null || t.depths.Count == 0) continue;
                list.Add(t);
                foreach (int d in t.depths) maxListed = Mathf.Max(maxListed, d);
            }
            if (list.Count == 0 || depth <= maxListed) return null;   // 書かれた範囲の中の空き（今は無い）は触らない
            list.Sort((x, y) => Min(x.depths).CompareTo(Min(y.depths)));
            return list[depth % list.Count];
        }

        static int Min(List<int> l) { int m = int.MaxValue; foreach (int v in l) m = Mathf.Min(m, v); return m; }
    }
}
