using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    // Vault（2026-11-04）: 宝物庫。行き止まりに 1 つ。敵は出ない、鍵・祭壇も置かない。
    public enum ModuleKind { Start, Room, Corridor, Boss, Junction, Stair, Vault }

    /// <summary>
    /// 1モジュール(最初の部屋/部屋/廊下/ボス部屋)。
    /// 子の DungeonSocket を出入口として収集し、重なり判定用の境界を提供する。
    /// </summary>
    [DisallowMultipleComponent]
    public class DungeonModule : MonoBehaviour
    {
        [Tooltip("生成器が自動設定。手置き確認用")]
        public ModuleKind kind = ModuleKind.Room;

        List<DungeonSocket> _sockets;

        public List<DungeonSocket> Sockets
        {
            get
            {
                if (_sockets == null)
                    _sockets = new List<DungeonSocket>(GetComponentsInChildren<DungeonSocket>(true));
                return _sockets;
            }
        }

        public void RefreshSockets() => _sockets = null;

        /// <summary>子Rendererを合成したワールド境界(AABB)。重なり判定に使う。</summary>
        public Bounds WorldBounds()
        {
            var renderers = GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
                return new Bounds(transform.position, Vector3.one * 0.1f);
            var b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        /// <summary>重なり判定用。床フットプリントがあればそれを使い、階段メッシュ等の誤検出を減らす。</summary>
        public Bounds WorldBoundsForOverlap()
        {
            var floors = new List<Bounds>();
            if (CollectFloorFootprints(floors) > 0)
            {
                Bounds combined = floors[0];
                for (int i = 1; i < floors.Count; i++)
                    combined.Encapsulate(floors[i]);
                combined.Expand(0.05f);
                return combined;
            }

            return WorldBounds();
        }

        /// <summary>ミニマップ用。床メッシュの境界を列挙（壁・天井は含めない）。</summary>
        public int CollectFloorFootprints(List<Bounds> outBounds)
        {
            outBounds?.Clear();
            if (outBounds == null)
                return 0;

            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            int count = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null || !IsFloorRenderer(renderer))
                    continue;

                outBounds.Add(renderer.bounds);
                count++;
            }

            return count;
        }

        /// <summary>ミニマップ用（覚えておいた床の範囲）。生成中の重なり判定には使わない（そちらは <see cref="CollectFloorFootprints"/>）。</summary>
        public int CollectFloorFootprintsCached(List<Bounds> outBounds)
        {
            outBounds?.Clear();
            if (outBounds == null)
                return 0;
            EnsureFloorCache();
            outBounds.AddRange(_mmFloors);
            return _mmFloors.Count;
        }

        /// <summary>ミニマップ用の全体の範囲（覚えておいた値）。</summary>
        public Bounds WorldBoundsCached()
        {
            EnsureFloorCache();
            return _mmFallback;
        }

        /// <summary>ミニマップ描画用。部屋内の床タイルを1つの AABB にまとめる。</summary>
        public Bounds GetMinimapFootprintBounds()
        {
            // ミニマップが毎フレーム部屋ごとに呼ぶので、覚えておいた床の範囲を使う（2026-10-17 軽量化）
            EnsureFloorCache();
            if (_mmFloors.Count > 0)
            {
                Bounds combined = _mmFloors[0];
                for (int i = 1; i < _mmFloors.Count; i++)
                    combined.Encapsulate(_mmFloors[i]);
                return combined;
            }

            return _mmFallback;
        }

        /// <summary>ミニマップ上で ? マーカーを付ける部屋種別か。</summary>
        public bool IsMinimapRoomKind() =>
            kind is ModuleKind.Room or ModuleKind.Boss or ModuleKind.Stair or ModuleKind.Start;

        /// <summary>ミニマップ描画・未探索 ? 用の中心座標。</summary>
        public Vector3 GetMinimapCenter() => GetMinimapFootprintBounds().center;

        // ---- ミニマップ用のキャッシュ（2026-10-17 軽量化）----
        // ミニマップは毎フレーム「敵の数 × 部屋の数」だけ ContainsWorldPositionXZ を呼ぶ。
        // 前は 1 回ごとに GetComponentsInChildren<Renderer> と gameObject.name（文字列の確保）をしていて、
        // DungeonRunHud.LateUpdate が 1 フレーム 11ms・670KB のゴミを出していた。
        // 生成が終わった部屋はほぼ動かないので、子の Renderer と床の範囲を覚えておき、
        // 部屋が動いた・一定時間たったときだけ取り直す。
        const float MinimapCacheSeconds = 2f;
        Renderer[] _mmRenderers;
        float _mmRenderersAt = -999f;
        readonly List<Bounds> _mmFloors = new List<Bounds>(8);
        Bounds _mmFallback;
        bool _mmFloorsValid;
        float _mmFloorsAt = -999f;
        Vector3 _mmPos;
        Quaternion _mmRot;

        Renderer[] CachedRenderers()
        {
            float now = Time.unscaledTime;
            if (_mmRenderers == null || now - _mmRenderersAt > MinimapCacheSeconds || now < _mmRenderersAt)
            {
                _mmRenderers = GetComponentsInChildren<Renderer>(true);
                _mmRenderersAt = now;
            }
            return _mmRenderers;
        }

        void EnsureFloorCache()
        {
            float now = Time.unscaledTime;
            if (_mmFloorsValid && transform.position == _mmPos && transform.rotation == _mmRot
                && now - _mmFloorsAt <= MinimapCacheSeconds && now >= _mmFloorsAt)
                return;
            _mmFloors.Clear();
            Renderer[] renderers = CachedRenderers();
            bool any = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                    continue;
                Bounds rb = r.bounds;
                if (!any) { _mmFallback = rb; any = true; }
                else _mmFallback.Encapsulate(rb);
                if (IsFloorRenderer(r))
                    _mmFloors.Add(rb);
            }
            if (!any)
                _mmFallback = new Bounds(transform.position, Vector3.one * 0.1f);
            _mmPos = transform.position;
            _mmRot = transform.rotation;
            _mmFloorsAt = now;
            _mmFloorsValid = true;
        }

        /// <summary>ミニマップ／探索対象か（非表示モジュールは除外）。</summary>
        public bool IsMinimapVisible()
        {
            Renderer[] renderers = CachedRenderers();
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null && renderers[i].enabled)
                    return true;
            }

            return false;
        }

        /// <summary>探索判定用。床が無いモジュールは <see cref="WorldBounds"/> にフォールバック。</summary>
        public bool ContainsWorldPositionXZ(Vector3 worldPosition)
        {
            EnsureFloorCache();
            for (int i = 0; i < _mmFloors.Count; i++)
            {
                if (ContainsXZ(_mmFloors[i], worldPosition))
                    return true;
            }

            return ContainsXZ(_mmFallback, worldPosition);
        }

        /// <summary>
        /// 床メッシュかどうかを名前で判定する。GameObject 名に "floor" を含むものを床とみなす。
        ///
        /// 命名規約に依存するのは脆いが、モジュール Prefab 全 26 種がこの規約を守っている前提で
        /// フットプリント算出・NavMesh の歩行可否（<see cref="DungeonGen.DungeonNavMeshBakeMask"/>）が
        /// この 1 箇所を参照する。新しいモジュールを足すときは床メッシュ名に floor を含めること。
        /// </summary>
        public static bool IsFloorRenderer(Renderer renderer)
        {
            if (renderer == null)
                return false;

            string name = renderer.gameObject.name;
            if (string.IsNullOrEmpty(name))
                return false;

            return name.IndexOf("floor", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool ContainsXZ(Bounds bounds, Vector3 worldPosition) =>
            worldPosition.x >= bounds.min.x
            && worldPosition.x <= bounds.max.x
            && worldPosition.z >= bounds.min.z
            && worldPosition.z <= bounds.max.z;

        void OnDrawGizmosSelected()
        {
            var b = WorldBounds();
            Gizmos.color = new Color(1f, 0.85f, 0.2f, 0.8f);
            Gizmos.DrawWireCube(b.center, b.size);
        }
    }
}
