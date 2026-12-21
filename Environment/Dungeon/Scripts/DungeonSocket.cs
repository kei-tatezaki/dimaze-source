using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// モジュールの接続点(出入口)。
    /// forward(+Z/青軸)を「外向き=接続方向」とする規約。床に対して水平に置くこと。
    /// 接続時は相手ソケットと forward 同士が向かい合う(反対向き)ように配置される。
    /// </summary>
    public class DungeonSocket : MonoBehaviour
    {
        public float gizmoSize = 1.0f;

        /// <summary>
        /// 使われずに壁で埋められた出入口か（<see cref="ModularDungeonGenerator"/> の封鎖処理が立てる）。
        /// ソケット自体は参照切れを避けるため残して壁の中へ移すので、
        /// 「出入口として扱う」側（施錠扉の設置など）はこれを見て飛ばすこと。
        /// 実行時の状態なので保存しない。
        /// </summary>
        public bool ClosedByWall { get; set; }

        DungeonDoorway _doorway;
        bool _doorwaySearched;

        /// <summary>このソケットの出入口（折れ曲がりトンネルの部屋・2026-11-09）。無ければ null。</summary>
        public DungeonDoorway Doorway
        {
            get
            {
                if (!_doorwaySearched || (_doorway == null && Application.isEditor && !Application.isPlaying)) { _doorwaySearched = true; _doorway = DungeonDoorway.FindFor(this); }
                return _doorway;
            }
        }

        /// <summary>
        /// 部屋から見た出入口の位置（壁の線・開口の真ん中・床の高さ）。
        /// 折れ曲がりトンネルではソケット（トンネルの先）が出入口の正面にないので、
        /// 「出入口の前を空ける」「出入口から部屋の真ん中へ」などはこちらを使う。トンネルの無い部屋ではソケットの位置。
        /// </summary>
        public Vector3 DoorPosition => Doorway != null ? Doorway.transform.position : transform.position;

        void OnDrawGizmos()
        {
            DrawArrow(new Color(0.2f, 0.9f, 1f, 1f));
        }

        void DrawArrow(Color c)
        {
            Gizmos.color = c;
            Vector3 p = transform.position;
            Vector3 f = transform.forward * gizmoSize;
            Vector3 r = transform.right * gizmoSize * 0.25f;
            Gizmos.DrawSphere(p, gizmoSize * 0.12f);
            Gizmos.DrawLine(p, p + f);
            Gizmos.DrawLine(p + f, p + f * 0.7f + r);
            Gizmos.DrawLine(p + f, p + f * 0.7f - r);
        }
    }
}
