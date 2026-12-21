using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋に置く飾りの一覧（2026-11-15 夜・本人「スタート部屋のクオリティアップ」「ボス部屋のクオリティアップ」）。
    /// 置き場所はその部屋（DungeonModule）のローカル座標。スタート部屋は中心が原点・北 +Z が出口の門。
    /// 置くのは <see cref="StartRoomDressing"/>。
    /// Resources/Dungeon/StartRoomDressing（スタート部屋）と Resources/Dungeon/BossRoomDressing（ボス部屋）。
    /// </summary>
    [CreateAssetMenu(menuName = "DIMAZE/Room Dressing Set", fileName = "StartRoomDressing")]
    public sealed class StartRoomDressingSet : ScriptableObject
    {
        public enum Mode { Floor, Hang, LayDown }

        [System.Serializable]
        public sealed class Item
        {
            public string label;
            public GameObject prefab;
            public Mode mode = Mode.Floor;
            [Tooltip("Floor/LayDown: 置く床の位置（y は床からの持ち上げ）。Hang: 天井が見つからない時の上端の高さ。")]
            public Vector3 localPos;
            public float yaw;
            [Tooltip("高さで大きさを決める（0 なら sizeLongest）。LayDown では長さ。Hang では長さ。")]
            public float height;
            [Tooltip("横の一番長い辺で大きさを決める。LayDown・Hang では太さ。")]
            public float sizeLongest = 1f;
            [Tooltip("当たりを残す（通れない物）。旗・鎖・ろうそくは残さない。")]
            public bool keepCollider;
            [Tooltip("上に火（松明の炎）と揺れる明かりを付ける（火鉢）。")]
            public bool flame;
            public Color lightColor = new Color(1f, 0.62f, 0.32f, 1f);
            public float lightIntensity = 2.2f;
            public float lightRange = 6f;
        }

        public Item[] items = new Item[0];
        [Tooltip("床を探す時、部屋の原点からこの高さまでの面を床と見なす（ボス部屋は外周の段が高い）。")]
        public float maxFloorAbove = 0.6f;

        [Header("火")]
        [Tooltip("火の元（壁の松明と同じ炎のプレハブ。子に Flame があればそれだけを使う）。")]
        public GameObject flameSource;
        public float flameScale = 1.4f;

        [Header("ほこり")]
        [Tooltip("部屋に漂うほこり（日の差す所で光る）。")]
        public bool dustMotes = true;
        public Material dustMaterial;
        public Vector3 dustCenter = new Vector3(0f, 2.6f, 0f);
        public Vector3 dustSize = new Vector3(14.5f, 4.6f, 14.5f);
        public float dustRate = 16f;

        [Header("天井の穴から差す光（ボス部屋）")]
        public bool lightShaft;
        public Vector3 shaftTop = new Vector3(0f, 13f, 0f);
        public float shaftTopRadius = 3f;
        public float shaftBottomRadius = 5f;
        public float shaftLength = 14f;
        public Color shaftColor = new Color(0.62f, 0.72f, 1f, 0.10f);

        [Header("床の紋（ボス部屋の真ん中）")]
        public bool floorSigil;
        public Vector3 sigilCenter = Vector3.zero;
        public float sigilRadius = 6f;
        public Color sigilColor = new Color(0.55f, 0.65f, 1f, 0.35f);
    }
}
