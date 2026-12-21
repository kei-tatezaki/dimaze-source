using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 階段部屋プレハブ内に手置きする降下／上り後のプレイヤー出現点。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonStairSpawnMarker : MonoBehaviour
    {
        [Tooltip("未設定ならこの Transform の位置を使う。")]
        [SerializeField] Transform spawnPoint;

        public Vector3 WorldSpawnPosition => spawnPoint != null ? spawnPoint.position : transform.position;

        public static bool TryGetWorldSpawnPosition(DungeonModule module, float yOffset, out Vector3 worldPosition)
        {
            worldPosition = default;
            if (module == null)
                return false;

            DungeonStairSpawnMarker marker = module.GetComponentInChildren<DungeonStairSpawnMarker>(true);
            if (marker == null)
                return false;

            worldPosition = marker.WorldSpawnPosition + Vector3.up * yOffset;
            return true;
        }

        void OnDrawGizmos()
        {
            Vector3 p = WorldSpawnPosition;
            Gizmos.color = new Color(0.2f, 0.95f, 0.45f, 0.95f);
            Gizmos.DrawWireSphere(p, 0.35f);
            Gizmos.DrawLine(p, p + Vector3.up * 1.4f);
        }
    }
}
