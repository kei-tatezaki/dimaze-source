using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 強制戦闘部屋中に敵がノックバック等で部屋外へ出ないよう、XZ をクランプする。
    /// </summary>
    public static class DungeonCombatRoomContainment
    {
        struct Entry
        {
            public int RoomId;
            public Bounds Bounds;
            public float Margin;
        }

        static readonly List<Entry> Active = new();

        public static void Register(MonoBehaviour room, Bounds bounds, float margin = 0.85f)
        {
            if (room == null)
                return;

            Unregister(room);
            Active.Add(new Entry
            {
                RoomId = room.GetInstanceID(),
                Bounds = bounds,
                Margin = Mathf.Max(0.1f, margin),
            });
        }

        public static void Unregister(MonoBehaviour room)
        {
            if (room == null)
                return;

            int id = room.GetInstanceID();
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                if (Active[i].RoomId == id)
                    Active.RemoveAt(i);
            }
        }

        public static bool HasActiveRoom => Active.Count > 0;

        public static Vector3 ClampPosition(Vector3 worldPos, float entityRadius = 0f)
        {
            if (Active.Count == 0)
                return worldPos;

            Vector3 result = worldPos;
            for (int i = 0; i < Active.Count; i++)
                result = ClampInside(Active[i].Bounds, Active[i].Margin + entityRadius, result);

            return result;
        }

        public static bool IsInsideAnyRoomXZ(Vector3 worldPos, float entityRadius = 0f)
        {
            for (int i = 0; i < Active.Count; i++)
            {
                if (ContainsXZ(Active[i].Bounds, Active[i].Margin + entityRadius, worldPos))
                    return true;
            }

            return false;
        }

        static Vector3 ClampInside(Bounds bounds, float margin, Vector3 worldPos)
        {
            float minX = bounds.min.x + margin;
            float maxX = bounds.max.x - margin;
            float minZ = bounds.min.z + margin;
            float maxZ = bounds.max.z - margin;

            if (minX > maxX || minZ > maxZ)
                return worldPos;

            return new Vector3(
                Mathf.Clamp(worldPos.x, minX, maxX),
                worldPos.y,
                Mathf.Clamp(worldPos.z, minZ, maxZ));
        }

        static bool ContainsXZ(Bounds bounds, float margin, Vector3 worldPos) =>
            worldPos.x >= bounds.min.x + margin
            && worldPos.x <= bounds.max.x - margin
            && worldPos.z >= bounds.min.z + margin
            && worldPos.z <= bounds.max.z - margin;
    }
}
