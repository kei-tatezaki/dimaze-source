using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 見張り（<see cref="BeholderWatcherAI"/>）が待つ場所。部屋 Prefab の中の、出入口の内側に置く。
    ///
    /// 見張りはスポーン後、自分の部屋の待機点のうち「出口側」（階段部屋に一番近いソケットのもの）を選んでそこへ移る。
    /// 部屋のどのソケットが出口になるかは生成まで決まらないので、出入口ごとに 1 つずつ置いておく。
    ///
    /// 高さは見張りの浮遊（baseOffset）が決めるので、この点は床の上に置く。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonWatcherPerch : MonoBehaviour
    {
        [Tooltip("この待機点が見張る出入口のソケット。出口の判定に使う。")]
        [SerializeField] Transform socket;

        public Transform Socket => socket;

        public Vector3 SocketPosition => socket != null ? socket.position : transform.position;

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.35f, 0.3f, 0.9f);
            Vector3 p = transform.position;
            Gizmos.DrawWireSphere(p, 0.4f);
            Gizmos.DrawLine(p, p + Vector3.up * 3.5f);
            Gizmos.DrawWireSphere(p + Vector3.up * 4.9f, 1.2f);
            if (socket != null)
                Gizmos.DrawLine(p, socket.position);
        }
#endif
    }
}
