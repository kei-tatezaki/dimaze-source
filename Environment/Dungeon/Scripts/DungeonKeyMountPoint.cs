using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// その敵が鍵持ちになったとき、鍵を出す位置。敵プレハブに空の GameObject で置く。
    ///
    /// なぜ実行時の計算をやめてプレハブ側に持たせるのか:
    /// 鍵持ちは深度プールからランダムに引かれるので、どの敵にも付き得る。
    /// 当初はレンダラー境界と HP バーの頂点から自動で高さを出していたが、
    /// 敵ごとに身長・拡大率・HP バーの取り付け高さがバラバラで、
    /// スライムキノコ（拡大 1.9 倍・HP バーが 3.75m）のような個体では
    /// 自動計算した位置が画面の外へ出てしまう。
    /// <b>どこに出せば見えるかは敵ごとの見た目の問題</b>なので、
    /// プレハブを見ながら手で置けるようにするのが正しい。
    ///
    /// 置き方の目安:
    /// - HP バーと重ならない高さ
    /// - 近づいたときに画面外へ出ない高さ（頭のすぐ上で十分）
    /// - 敵の当たり判定や武器の軌道と干渉しない位置
    ///
    /// 見つからない敵は <see cref="DungeonKeyholderVisual"/> が従来どおり自動計算で置く。
    /// 未設定でも進行不能にはならない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonKeyMountPoint : MonoBehaviour
    {
        [Tooltip("鍵アイコンの大きさの上書き。0 以下なら DungeonKeyVisuals の既定値を使う。")]
        [SerializeField, Min(0f)] float scaleOverride = 0f;

        public float ScaleOverride => scaleOverride;

        /// <summary>この敵の鍵の置き場所。無ければ null。</summary>
        public static Transform Resolve(GameObject enemy)
        {
            if (enemy == null)
                return null;

            DungeonKeyMountPoint point = enemy.GetComponentInChildren<DungeonKeyMountPoint>(true);
            return point != null ? point.transform : null;
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            // プレハブ編集中に位置が見えないと置けないので、常に何か描く。
            Gizmos.color = new Color(1f, 0.82f, 0.3f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, 0.18f);
            Gizmos.DrawLine(transform.position, transform.position - Vector3.up * 0.45f);
        }
#endif
    }
}
