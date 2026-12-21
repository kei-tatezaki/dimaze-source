using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// Start（または入口）部屋。プレイヤー未検知の敵は侵入しない。
    /// </summary>
    public static class DungeonStartRoomSanctuary
    {
        static Bounds _bounds;
        static bool _hasBounds;

        public static bool HasBounds => _hasBounds;

        public static void Clear()
        {
            _hasBounds = false;
            _bounds = default;
        }

        public static void RegisterFromModules(IReadOnlyList<DungeonModule> modules, DungeonModule entryStair)
        {
            Clear();
            if (modules == null)
                return;

            DungeonModule start = null;
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule module = modules[i];
                if (module != null && module.kind == ModuleKind.Start)
                {
                    start = module;
                    break;
                }
            }

            DungeonModule sanctuary = start != null ? start : entryStair;
            if (sanctuary == null)
                return;

            _bounds = sanctuary.WorldBoundsForOverlap();
            // 入口付近のわずかなはみ出しも弾く。
            _bounds.Expand(new Vector3(0.75f, 0f, 0.75f));
            _hasBounds = true;
        }

        public static bool ContainsXZ(Vector3 worldPos)
        {
            if (!_hasBounds)
                return false;

            Vector3 min = _bounds.min;
            Vector3 max = _bounds.max;
            return worldPos.x >= min.x && worldPos.x <= max.x
                && worldPos.z >= min.z && worldPos.z <= max.z;
        }

        /// <summary>未検知の敵にとって、この地点は侵入禁止か。</summary>
        public static bool BlocksUnawareDestination(Vector3 worldPos, bool awareOfPlayer) =>
            !awareOfPlayer && ContainsXZ(worldPos);

        public static Vector3 BoundsCenter => _hasBounds ? _bounds.center : Vector3.zero;
    }
}
