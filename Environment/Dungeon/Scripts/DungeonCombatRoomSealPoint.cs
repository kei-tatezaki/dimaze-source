using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 強制戦闘部屋の入口位置（手置き）。未設定なら <see cref="DungeonSocket"/> から自動生成する。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonCombatRoomSealPoint : MonoBehaviour
    {
        [Tooltip("手置きバリア。空なら親ルームが自動生成する。")]
        [SerializeField] DungeonCombatRoomBarrier barrier;

        public DungeonCombatRoomBarrier Barrier => barrier;

        public void BindBarrier(DungeonCombatRoomBarrier created)
        {
            barrier = created;
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.25f, 0.2f, 0.85f);
            Gizmos.DrawWireCube(transform.position + Vector3.up, new Vector3(2.8f, 2.6f, 0.35f));
        }
#endif
    }
}
