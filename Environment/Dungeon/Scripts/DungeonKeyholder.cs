using System;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 鍵を持った敵。倒すと鍵を落とし、それを拾うと階段部屋の扉が開く。
    ///
    /// 1 層につき 1 体だけ、<see cref="DungeonFloorKeyPlacer"/> が生成時に必ず配置する。
    /// 危険度ベースの遅延スポーン（部屋に入ると湧く）とは別枠で、
    /// <b>層の生成時点で確定して存在する</b>のがこのコンポーネントの役割。
    ///
    /// 見た目の担当は 2 つに分かれている:
    /// - 生きている間  … <see cref="DungeonKeyholderVisual"/>（頭上の鍵アイコン）
    /// - 倒したあと    … <see cref="DungeonKeyPickup"/>（落ちて体に吸われる鍵）
    /// どちらもこのクラスが面倒を見る。敵プレハブ側には何も要求しない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonKeyholder : MonoBehaviour
    {
        [Tooltip("空なら自分と子から自動検索。")]
        [SerializeField] Health health;

        bool _granted;
        int _keyedDepth = int.MinValue;
        DungeonKeyholderVisual _visual;

        /// <summary>生存中の鍵持ち。ミニマップのマーカー等はここを見る。</summary>
        public static DungeonKeyholder Active { get; private set; }

        public static event Action<DungeonKeyholder> Spawned;
        public static event Action<DungeonKeyholder> Defeated;

        public Vector3 MapPosition => transform.position;

        void Awake()
        {
            // 破棄時の保険で使う。OnDestroy の時点では層が切り替わっていることがあり、
            // FloorKeyState.CurrentDepth を読んでも自分の層とは限らない。
            _keyedDepth = FloorKeyState.CurrentDepth;

            if (health == null)
                health = this.GetComponentOrNull<Health>() ?? GetComponentInChildren<Health>(true);

            // 頭上アイコンはここで足す。敵プレハブは深度プールから引かれるので、
            // プレハブ側に仕込んでおくことができない（どの敵が鍵持ちになるか実行時まで決まらない）。
            _visual = GetComponent<DungeonKeyholderVisual>();
            if (_visual == null)
                _visual = gameObject.AddComponent<DungeonKeyholderVisual>();
        }

        void OnEnable()
        {
            if (health != null)
            {
                // 二重購読を避けるため必ず外してから足す（既存の追跡実装と同じ作法）。
                health.OnDeath.RemoveListener(HandleDeath);
                health.OnDeath.AddListener(HandleDeath);
            }
            else
            {
                Debug.LogWarning($"[Keyholder] Health が見つからないため鍵が落ちません: {name}", this);
            }

            Active = this;
            Spawned?.Invoke(this);
        }

        void OnDisable()
        {
            if (health != null)
                health.OnDeath.RemoveListener(HandleDeath);

            if (Active == this)
                Active = null;
        }

        /// <summary>
        /// 死亡イベントを通らずに消えた場合の最終防衛線。
        ///
        /// 鍵を実体化させるのは <see cref="HandleDeath"/> だけで、これは
        /// <c>Health.OnDeath</c> からしか呼ばれない。層の作り直しや床の抜けなどで
        /// この敵が「死なずに」破棄されると、鍵が世界に一切存在しなくなり
        /// その層の扉は永久に開かない。落ちた鍵側（<see cref="DungeonKeyPickup"/>）は
        /// 同じ保険を持っているのに、鍵が生まれる前のここだけ抜けていた。
        ///
        /// 鍵が余分に付くことより、開かない層のほうが遥かに悪い。
        /// 層をまたいだ誤爆は <see cref="FloorKeyState.GrantKeyForDepth"/> が深度で弾く。
        /// </summary>
        void OnDestroy()
        {
            if (_granted)
                return;

            _granted = true;
            FloorKeyState.GrantKeyForDepth(_keyedDepth);
        }

        void HandleDeath()
        {
            if (_granted)
                return;

            _granted = true;

            // 鍵はここでは付与しない。実体を落として、拾わせた瞬間に付与する。
            // 「倒した = 気付かないうちに開通していた」を無くすのがこの分離の目的。
            //
            // 湧き元は Dismiss より先に取る。Dismiss はアイコンを消すので、
            // 後から取ると位置が拾えずフォールバックに落ちて、鍵が別の場所から出る。
            Vector3 origin = ResolveDropOrigin();

            if (_visual != null)
                _visual.Dismiss();

            DungeonKeyPickup.Spawn(origin, DungeonKeyVisuals.Load());

            Defeated?.Invoke(this);

            if (Active == this)
                Active = null;
        }

        /// <summary>
        /// 鍵が湧く位置。生きている間アイコンが浮いていた所からそのまま落とす。
        /// 別の場所から湧かせると「頭上の鍵」と「落ちた鍵」が同じ物だと繋がらない。
        /// </summary>
        Vector3 ResolveDropOrigin()
        {
            if (_visual != null)
                return _visual.IconWorldPosition;

            Transform mount = DungeonKeyMountPoint.Resolve(gameObject);
            if (mount != null)
                return mount.position;

            if (DungeonKeyMarkerUtility.TryGetWorldBounds(gameObject, out Bounds b))
                return new Vector3(b.center.x, Mathf.Lerp(b.min.y, b.max.y, 0.55f), b.center.z);

            return transform.position + Vector3.up * 1.0f;
        }
    }
}
