using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボス部屋の入室検知トリガ。空の GameObject に付けて、扉の少し奥へ手置きする。
    /// Player タグの Collider が入った瞬間に <see cref="DungeonBossRoomDirector.NotifyPlayerEntered"/> を呼び、
    /// 以降は自分の Collider を無効化して二度と発火しない。
    /// </summary>
    /// <remarks>
    /// Director と分離しているのは、トリガ範囲だけを後から自由に動かせるようにするため。
    /// 判定は <see cref="BoxCollider"/> 固定。円形にしたい場合は Scale で潰すか、
    /// このコンポーネントを複数置いて同じ Director を参照させる。
    /// </remarks>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider))]
    public sealed class DungeonBossRoomTrigger : MonoBehaviour
    {
        [Header("参照")]
        [Tooltip("通知先。未設定なら親をたどって自動取得する。")]
        [SerializeField] DungeonBossRoomDirector director;

        [Tooltip("Director を介さず直接封鎖するバリア。動作確認用。Director が居る場合は結線不要。")]
        [SerializeField] DungeonBossRoomRingBarrier directBarrier;

        [Header("判定")]
        [Tooltip("反応するタグ。既定は Player。")]
        [SerializeField] string playerTag = "Player";

        [Tooltip("一度発火したら Collider を無効化する。通常は true のまま。")]
        [SerializeField] bool disableAfterFire = true;

        [Header("デバッグ")]
        [Tooltip("発火時に Console へ出力する。")]
        [SerializeField] bool logFire = true;

        BoxCollider volume;
        bool fired;

        /// <summary>すでに発火したか。</summary>
        public bool HasFired => fired;

        void Reset()
        {
            // 追加直後から扉の内側に置いてそのまま使えるサイズ。
            var box = GetComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(8f, 4f, 2f);
            box.center = new Vector3(0f, 2f, 0f);
        }

        void Awake()
        {
            volume = GetComponent<BoxCollider>();
            if (volume != null)
                volume.isTrigger = true;

            if (director == null)
                director = GetComponentInParent<DungeonBossRoomDirector>();

            if (director == null && directBarrier == null)
            {
                Debug.LogWarning(
                    $"[{nameof(DungeonBossRoomTrigger)}] 通知先がありません。"
                    + $" {nameof(DungeonBossRoomDirector)} を結線するか、動作確認用に直接バリアを結線してください。",
                    this);
            }
        }

        void OnTriggerEnter(Collider other)
        {
            if (fired || other == null)
                return;

            if (!other.CompareTag(playerTag))
                return;

            fired = true;

            if (logFire)
                Debug.Log($"[{nameof(DungeonBossRoomTrigger)}] プレイヤー入室を検知しました。", this);

            if (disableAfterFire && volume != null)
                volume.enabled = false;

            // Director が居ればそちらに任せる。居ない場合のみ直接バリアを封鎖する。
            if (director != null)
                director.NotifyPlayerEntered();
            else if (directBarrier != null)
                directBarrier.SetSealed(true);
        }

        /// <summary>デバッグ用。トリガを未発火状態へ戻す。</summary>
        [ContextMenu("トリガをリセット")]
        public void ResetTrigger()
        {
            fired = false;
            if (volume != null)
                volume.enabled = true;
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            var box = GetComponent<BoxCollider>();
            if (box == null)
                return;

            Matrix4x4 prev = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;

            Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.22f);
            Gizmos.DrawCube(box.center, box.size);
            Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.95f);
            Gizmos.DrawWireCube(box.center, box.size);

            Gizmos.matrix = prev;
        }
#endif
    }
}
