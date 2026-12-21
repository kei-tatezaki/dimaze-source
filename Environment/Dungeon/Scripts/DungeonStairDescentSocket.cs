using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ゲートモジュール上の「上の層へ伸ばす」開口。SealOpenings から除外される。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonStairDescentSocket : MonoBehaviour
    {
        [SerializeField] DungeonModule ownerStair;

        public DungeonModule OwnerStair => ownerStair;

        public void Bind(DungeonModule stair)
        {
            ownerStair = stair;
        }
    }
}
