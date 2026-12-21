using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 強制戦闘部屋の全周閉じ込め。部屋 Bounds を基準に四方の壁＋高い天井の透明 Collider を作る。
    /// 中空の檻（1つの巨大 Box ではない）なので、部屋内の移動は阻害しない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonCombatRoomBoundaryBarrier : MonoBehaviour
    {
        /// <summary>足元をすり抜けないよう、壁を床面より下へ伸ばす量。</summary>
        const float SkirtBelowFloor = 1.5f;

        readonly List<Collider> _colliders = new(5);
        Bounds _cageBounds;
        float _wallThickness = 1f;
        float _wallHeight = 10f;
        float _ceilingThickness = 0.5f;
        bool _built;
        bool _sealed;

        public bool IsBuilt => _built;
        public bool IsSealed => _sealed;
        public Bounds CageBounds => _cageBounds;

        /// <summary>XZ は檻の内側寸法、Y の min は床面として扱う。</summary>
        public void Build(
            Bounds roomBounds,
            float wallThickness,
            float wallHeight,
            float ceilingThickness)
        {
            ClearBuiltColliders();

            _wallThickness = Mathf.Max(0.1f, wallThickness);
            _wallHeight = Mathf.Max(1f, wallHeight);
            _ceilingThickness = Mathf.Max(0.1f, ceilingThickness);
            _cageBounds = roomBounds;
            _built = true;
            _sealed = false;

            float halfThick = _wallThickness * 0.5f;
            float minX = roomBounds.min.x;
            float maxX = roomBounds.max.x;
            float minZ = roomBounds.min.z;
            float maxZ = roomBounds.max.z;
            float floorY = roomBounds.min.y;

            float innerX = maxX - minX;
            float innerZ = maxZ - minZ;
            float centerX = (minX + maxX) * 0.5f;
            float centerZ = (minZ + maxZ) * 0.5f;

            // 床下から天井までを1枚で覆い、隅は左右の壁を伸ばして重ねる。
            float wallSpanY = _wallHeight + SkirtBelowFloor;
            float wallCenterY = floorY - SkirtBelowFloor + wallSpanY * 0.5f;
            float spanX = innerX + _wallThickness * 2f;
            float spanZ = innerZ + _wallThickness * 2f;

            CreateBox(
                "BoundaryWall_North",
                new Vector3(centerX, wallCenterY, maxZ + halfThick),
                new Vector3(spanX, wallSpanY, _wallThickness));
            CreateBox(
                "BoundaryWall_South",
                new Vector3(centerX, wallCenterY, minZ - halfThick),
                new Vector3(spanX, wallSpanY, _wallThickness));
            CreateBox(
                "BoundaryWall_East",
                new Vector3(maxX + halfThick, wallCenterY, centerZ),
                new Vector3(_wallThickness, wallSpanY, spanZ));
            CreateBox(
                "BoundaryWall_West",
                new Vector3(minX - halfThick, wallCenterY, centerZ),
                new Vector3(_wallThickness, wallSpanY, spanZ));

            // 天井（ジャンプ・打ち上げノックバックでの飛び越え防止）
            CreateBox(
                "BoundaryCeiling",
                new Vector3(centerX, floorY + _wallHeight + _ceilingThickness * 0.5f, centerZ),
                new Vector3(spanX, _ceilingThickness, spanZ));

            SetSealed(false);
        }

        public void SetSealed(bool isSealed)
        {
            _sealed = isSealed;
            for (int i = 0; i < _colliders.Count; i++)
            {
                Collider col = _colliders[i];
                if (col != null)
                    col.enabled = isSealed;
            }
        }

        public void TearDown()
        {
            ClearBuiltColliders();
            _built = false;
            _sealed = false;
        }

        void OnDestroy() => ClearBuiltColliders();

        void ClearBuiltColliders()
        {
            for (int i = 0; i < _colliders.Count; i++)
            {
                Collider col = _colliders[i];
                if (col == null)
                    continue;

                if (Application.isPlaying)
                    Destroy(col.gameObject);
                else
                    DestroyImmediate(col.gameObject);
            }

            _colliders.Clear();
        }

        void CreateBox(string boxName, Vector3 worldCenter, Vector3 worldSize)
        {
            var go = new GameObject(boxName);
            go.layer = gameObject.layer;
            go.transform.SetParent(transform, true);
            go.transform.SetPositionAndRotation(worldCenter, Quaternion.identity);
            go.transform.localScale = Vector3.one;

            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = false;
            box.center = Vector3.zero;

            // BoxCollider.size はローカル寸法。親スケールを打ち消してワールド寸法を保つ。
            Vector3 lossy = go.transform.lossyScale;
            box.size = new Vector3(
                worldSize.x / Mathf.Max(1e-4f, Mathf.Abs(lossy.x)),
                worldSize.y / Mathf.Max(1e-4f, Mathf.Abs(lossy.y)),
                worldSize.z / Mathf.Max(1e-4f, Mathf.Abs(lossy.z)));
            box.enabled = false;
            _colliders.Add(box);
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            if (!_built)
                return;

            Gizmos.color = _sealed
                ? new Color(1f, 0.2f, 0.15f, 0.9f)
                : new Color(0.3f, 0.8f, 1f, 0.35f);

            Vector3 center = new Vector3(
                _cageBounds.center.x,
                _cageBounds.min.y + _wallHeight * 0.5f,
                _cageBounds.center.z);
            Vector3 size = new Vector3(
                _cageBounds.size.x + _wallThickness * 2f,
                _wallHeight,
                _cageBounds.size.z + _wallThickness * 2f);
            Gizmos.DrawWireCube(center, size);
        }
#endif
    }
}
