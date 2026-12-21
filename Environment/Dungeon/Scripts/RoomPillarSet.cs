using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 部屋プレハブに焼き込んだ柱のまとめ役（子に柱と柱の松明を持つ）。
    /// 柱を外すときに表示へ戻す「元の壁の松明」を覚えておく。
    /// 置き方は Editor の RoomPillarBaker（Tools/Dungeon/部屋の柱）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RoomPillarSet : MonoBehaviour
    {
        /// <summary>柱のまとめ役の名前。GateRoom などが元から持つ「Pillars」とぶつけない。</summary>
        public const string RootName = "BakedPillars";

        [Tooltip("柱を入れたときに隠した元の壁の松明。柱を外すと表示に戻す。")]
        public List<GameObject> hiddenTorches = new List<GameObject>();
    }
}
