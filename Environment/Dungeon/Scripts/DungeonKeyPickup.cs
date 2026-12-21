using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 鍵持ちが落とした鍵。跳ね上がって着地し、少し置いてからプレイヤーへ吸い込まれる。
    ///
    /// 「倒した瞬間に不可視のフラグが立つ」のをやめた理由:
    /// 以前は <see cref="DungeonKeyholder"/> が死亡時に直接 <see cref="FloorKeyState.GrantKey"/> を
    /// 呼んでいた。処理としては正しいが、画面上には何も出ないので
    /// <b>プレイヤーは鍵を取ったことも、そもそも鍵の存在も認識できない</b>。
    /// 実体を落として体に吸わせることで、鍵という物があることと、
    /// それを今自分が手に入れたことが 1 動作で伝わる。
    ///
    /// 進行不能を作らないための約束:
    /// - 吸引はプレイヤーを自動追尾する。拾い漏れという事故を作らない。
    /// - <see cref="DungeonKeyVisuals.absorbFailSafeSeconds"/> を過ぎたら強制付与。
    /// - この GameObject が何らかの理由で破棄されても <see cref="OnDestroy"/> で付与する。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonKeyPickup : MonoBehaviour
    {
        enum Phase { Arc, Rest, Absorb }

        DungeonKeyVisuals _visuals;
        Transform _model;
        Transform _player;

        Phase _phase = Phase.Arc;
        Vector3 _from;
        Vector3 _to;
        float _t;
        float _age;
        float _restTimer;
        bool _granted;
        int _depth;

        /// <summary>撃破位置に鍵を落とす。</summary>
        public static DungeonKeyPickup Spawn(Vector3 origin, DungeonKeyVisuals visuals)
        {
            var go = new GameObject("DungeonKeyPickup");
            go.transform.position = origin + Vector3.up * 0.9f;

            var pickup = go.AddComponent<DungeonKeyPickup>();
            pickup.Init(visuals);
            return pickup;
        }

        void Init(DungeonKeyVisuals visuals)
        {
            _visuals = visuals != null ? visuals : DungeonKeyVisuals.Load();
            _depth = FloorKeyState.CurrentDepth;

            _model = DungeonKeyMarkerUtility.CreateKeyModel(_visuals, transform, "KeyModel");
            _model.localRotation = DungeonKeyMarkerUtility.HangingRotation;

            _from = transform.position;
            _to = ResolveLandingPoint(_from);

            if (_visuals != null)
                _visuals.Play(_visuals.drop, _from);
        }

        /// <summary>
        /// 少しだけ手前へ跳ねさせる。真上に上げて真下に戻すと、死体の中に埋まって見えない。
        /// 落下先は必ず地面へ落とす（敵が段差の上で死ぬと空中に浮いたままになる）。
        /// </summary>
        Vector3 ResolveLandingPoint(Vector3 from)
        {
            Vector2 r = Random.insideUnitCircle.normalized * 0.85f;
            Vector3 target = from + new Vector3(r.x, 0f, r.y);

            if (Physics.Raycast(target + Vector3.up * 2.5f, Vector3.down, out RaycastHit hit, 8f,
                    ~0, QueryTriggerInteraction.Ignore))
            {
                return hit.point + Vector3.up * 0.55f;
            }

            return new Vector3(target.x, from.y - 0.35f, target.z);
        }

        void Update()
        {
            _age += Time.deltaTime;

            // 何が起きても最後は必ず鍵が手に入る。ここが層の詰み防止の最終防衛線。
            float failSafe = _visuals != null ? _visuals.absorbFailSafeSeconds : 14f;
            if (_age > failSafe)
            {
                Consume();
                return;
            }

            switch (_phase)
            {
                case Phase.Arc:
                    TickArc();
                    break;
                case Phase.Rest:
                    TickRest();
                    break;
                case Phase.Absorb:
                    TickAbsorb();
                    break;
            }

            SpinModel();
        }

        void TickArc()
        {
            float duration = _visuals != null ? Mathf.Max(0.1f, _visuals.dropArcSeconds) : 0.7f;
            float apex = _visuals != null ? _visuals.dropArcHeight : 1.5f;

            _t = Mathf.Min(1f, _t + Time.deltaTime / duration);

            Vector3 p = Vector3.Lerp(_from, _to, _t);
            p.y += Mathf.Sin(_t * Mathf.PI) * apex;
            transform.position = p;

            if (_t >= 1f)
            {
                _phase = Phase.Rest;
                _restTimer = 0f;

                if (_visuals != null)
                    _visuals.Play(_visuals.land, _to);
            }
        }

        void TickRest()
        {
            _restTimer += Time.deltaTime;

            // 着地点でふわりと浮かせておく。止まっている時間がないと
            // 「敵から光が出てプレイヤーに入った」だけになり、鍵だと読めない。
            transform.position = _to + Vector3.up * (Mathf.Sin(_restTimer * 3.2f) * 0.07f);

            float delay = _visuals != null ? _visuals.absorbDelay : 0.9f;
            if (_restTimer >= delay)
                _phase = Phase.Absorb;
        }

        void TickAbsorb()
        {
            if (!DungeonKeyMarkerUtility.TryGetPlayerChest(ref _player, out Vector3 chest))
                return;

            float speed = _visuals != null ? Mathf.Max(1f, _visuals.absorbSpeed) : 9f;
            transform.position = Vector3.Lerp(transform.position, chest, Time.deltaTime * speed);

            float d = Vector3.Distance(transform.position, chest);
            if (_model != null)
            {
                // 体に入る直前で縮ませる。コインと同じ「吸収された」手触り。
                float k = Mathf.Clamp01(d / 1.2f);
                _model.localScale = Vector3.one * Mathf.Lerp(0.25f, 1f, k);
            }

            if (d <= 0.35f)
                Consume();
        }

        void SpinModel()
        {
            if (_model == null)
                return;
            _model.localRotation = DungeonKeyMarkerUtility.HangingRotation
                * Quaternion.Euler(0f, 0f, _age * 190f);
        }

        void Consume()
        {
            if (_granted)
                return;

            _granted = true;
            FloorKeyState.GrantKeyForDepth(_depth);

            if (_visuals != null)
                _visuals.Play(_visuals.absorb, transform.position);

            Destroy(gameObject);
        }

        void OnDestroy()
        {
            // 取り逃しで層が開かなくなるほうが、余分に鍵が付くより遥かに悪いので、
            // 破棄されただけでも付与しておく。層をまたいだ誤爆は深度で弾く。
            if (_granted)
                return;

            _granted = true;
            FloorKeyState.GrantKeyForDepth(_depth);
        }
    }
}
