using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// 強制戦闘部屋の入口を塞ぐ壁。戦闘中のみ有効化する。
    /// NavMeshAgent は Collider だけでは止まらないため、封印時は NavMeshObstacle で経路も遮断する。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonCombatRoomBarrier : MonoBehaviour
    {
        [SerializeField] Collider blockingCollider;
        [SerializeField] Renderer[] hideRenderers;
        NavMeshObstacle _navObstacle;

        void Awake()
        {
            if (blockingCollider == null)
                blockingCollider = GetComponent<Collider>();

            if (hideRenderers == null || hideRenderers.Length == 0)
            {
                Renderer renderer = GetComponent<Renderer>();
                if (renderer != null)
                    hideRenderers = new[] { renderer };
            }

            EnsureNavObstacle();
            SetSealed(false);
        }

        void EnsureNavObstacle()
        {
            if (_navObstacle == null)
                _navObstacle = GetComponent<NavMeshObstacle>();

            if (_navObstacle == null)
                _navObstacle = gameObject.AddComponent<NavMeshObstacle>();

            _navObstacle.shape = NavMeshObstacleShape.Box;
            _navObstacle.center = Vector3.zero;
            _navObstacle.size = Vector3.one;
            _navObstacle.carving = false;
            _navObstacle.carveOnlyStationary = false;
            _navObstacle.enabled = false;
            SyncNavObstacleSize();
        }

        void SyncNavObstacleSize()
        {
            if (_navObstacle == null)
                return;

            if (blockingCollider is BoxCollider box)
            {
                _navObstacle.center = box.center;
                _navObstacle.size = box.size;
                return;
            }

            _navObstacle.center = Vector3.zero;
            _navObstacle.size = transform.localScale;
        }

        public void SetSealed(bool isSealed)
        {
            if (blockingCollider != null)
                blockingCollider.enabled = isSealed;

            if (_navObstacle != null)
            {
                SyncNavObstacleSize();
                _navObstacle.carveOnlyStationary = false;
                _navObstacle.enabled = isSealed;
                _navObstacle.carving = isSealed;
            }

            if (hideRenderers == null)
                return;

            for (int i = 0; i < hideRenderers.Length; i++)
            {
                Renderer r = hideRenderers[i];
                if (r != null)
                    r.enabled = isSealed;
            }

            gameObject.SetActive(true);
        }

        public static DungeonCombatRoomBarrier CreateAtSocket(
            Transform parent,
            DungeonSocket socket,
            Vector3 wallSize,
            float wallThickness,
            Material material)
        {
            // 折れ曲がりトンネルの出入口（開口 8m・高さ 5m・2026-11-09）は開口いっぱいに
            if (socket != null && socket.Doorway != null)
                wallSize = new Vector3(Mathf.Max(wallSize.x, 8.6f), Mathf.Max(wallSize.y, 5.4f), wallSize.z);
            return CreateAtPose(parent, socket != null ? socket.transform : null, wallSize, wallThickness, material);
        }

        public static DungeonCombatRoomBarrier CreateAtPose(
            Transform parent,
            Transform pose,
            Vector3 wallSize,
            float wallThickness,
            Material material)
        {
            if (pose == null)
                return null;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "CombatRoomBarrier";
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(
                pose.position + Vector3.up * (wallSize.y * 0.5f),
                Quaternion.LookRotation(pose.forward, Vector3.up));
            go.transform.localScale = new Vector3(wallSize.x, wallSize.y, wallThickness);

            if (material != null)
            {
                Renderer renderer = go.GetComponent<Renderer>();
                if (renderer != null)
                    renderer.sharedMaterial = material;
            }

            var barrier = go.AddComponent<DungeonCombatRoomBarrier>();
            barrier.SetSealed(false);
            return barrier;
        }
    }
}
