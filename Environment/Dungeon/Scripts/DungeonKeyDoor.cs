using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 階段部屋の出入口を塞ぐ鍵付きの扉。鍵を持って近づくと、鍵が独りでに飛んで
    /// 鍵穴へ刺さり、閂が外れて両開きに開く。
    ///
    /// 作り直した理由:
    /// 以前は開口にぴったり嵌る単色の板を 1 枚出していた。封鎖壁と同じ作りなので
    /// <b>プレイヤーには壁と区別が付かず</b>、そこが扉であることも、
    /// 自分が持っている鍵で開くことも伝わらなかった。
    /// 今は枠・両開きの割れ目・鍵穴・閂という「開く物」の記号を全部持たせ、
    /// 鍵を持って近づいたら自動で開錠まで見せる。操作は要らない。
    ///
    /// ローカル空間の想定は封鎖壁と同じ:
    /// 原点 = 開口の床中央 / +Y = 上 / +Z = 塞ぐ向き（プレイヤーから見て奥）。
    /// つまりプレイヤーは -Z 側に居るので、錠前は -Z 側へ張り出す。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonKeyDoor : MonoBehaviour
    {
        // ------------------------------------------------------------ 作図値
        // DungeonKeyDoor.fbx を作った寸法。Fit() はこの値からの倍率でスケールする。
        // _blender/build_KeyAndDoor.py の定数と 1 対 1 で対応するので、片方だけ変えないこと。
        const float AuthoredWidth = 4.0f;
        const float AuthoredHeight = 3.0f;
        const float AuthoredDepth = 0.35f;
        const float AuthoredHingeX = 1.95f;   // 蝶番の |x|
        const float AuthoredHingeZ = 0.175f;  // 蝶番の z（扉体の厚み中央）
        const float AuthoredLockY = 1.45f;    // 錠前ディスクの中心高さ
        const float AuthoredLockFaceZ = -0.13f;

        enum Phase { Locked, Ready, Insert, Turn, Retract, Swing, Open }

        [Header("開き方")]
        [Tooltip("扉板が開く角度(deg)。90 より少し大きくすると開ききった感じが出る。")]
        [SerializeField, Range(60f, 130f)] float openAngle = 102f;
        [SerializeField, Min(0.05f)] float insertSeconds = 0.55f;
        [SerializeField, Min(0.05f)] float turnSeconds = 0.45f;
        [SerializeField, Min(0.05f)] float retractSeconds = 0.35f;
        [SerializeField, Min(0.05f)] float swingSeconds = 0.95f;

        [Header("向き")]
        [Tooltip("錠前の向きは階段室の位置から自動で決める。"
            + "それでも裏返って見える現場があればこれを ON にして反転させる。")]
        [SerializeField] bool invertFacing;

        [Header("フォールバック（プレハブが無いとき）")]
        [SerializeField] Color fallbackLockedColor = new(0.62f, 0.47f, 0.18f, 1f);

        DungeonKeyVisuals _visuals;
        BoxCollider _blocker;
        UnityEngine.AI.NavMeshObstacle _navCarve;

        Transform _body;
        Transform _frameScale;
        Transform _hingeL, _scaleL;
        Transform _hingeR, _scaleR;
        Transform _lockPivot, _lockScale;
        Transform _barSlide, _barScale;
        Transform _flyingKey;

        readonly List<Material> _glowMaterials = new();
        readonly List<Material> _ownedMaterials = new();

        Phase _phase = Phase.Locked;
        float _t;
        float _pulse;
        float _fitW = AuthoredWidth, _fitH = AuthoredHeight, _fitT = AuthoredDepth;
        float _scaleX = 1f, _scaleY = 1f, _scaleZ = 1f, _scaleU = 1f;
        Vector3 _keyStartLocal;
        Transform _player;
        bool _built;
        bool _flipped;

        // フォールバック（板 1 枚）用
        Transform _fallbackSlab;
        float _fallbackSlide;

        // ------------------------------------------------------------ 生成
        void Awake()
        {
            _visuals = DungeonKeyVisuals.Load();
            EnsureBuilt();
        }

        void OnEnable()
        {
            FloorKeyState.Changed += HandleKeyStateChanged;
            HandleKeyStateChanged();
        }

        void OnDisable()
        {
            FloorKeyState.Changed -= HandleKeyStateChanged;
        }

        void OnDestroy()
        {
            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                if (_ownedMaterials[i] != null)
                    Destroy(_ownedMaterials[i]);
            }
            _ownedMaterials.Clear();
        }

        void EnsureBuilt()
        {
            if (_built)
                return;
            _built = true;

            // Fit() が Awake より先に来る経路（エディタ検証など）でも自力で解決できるようにする。
            if (_visuals == null)
                _visuals = DungeonKeyVisuals.Load();

            _blocker = GetComponent<BoxCollider>();
            if (_blocker == null)
                _blocker = gameObject.AddComponent<BoxCollider>();
            _blocker.isTrigger = false;
            // 鍵が掛かっている間は敵の道も塞ぐ（今までは道が扉を素通りしていて、敵が扉に押し付けられていた 11-15）
            _navCarve = DoorNavCarve.Attach(gameObject, _blocker);

            GameObject prefab = _visuals != null ? _visuals.keyDoorPrefab : null;
            if (prefab == null)
            {
                BuildFallbackSlab();
                ApplyFit();
                return;
            }

            GameObject model = Instantiate(prefab, transform);
            model.name = "KeyDoorModel";
            model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            model.transform.localScale = Vector3.one;

            Transform frame = FindPart(model.transform, "Frame");
            Transform panelL = FindPart(model.transform, "PanelL");
            Transform panelR = FindPart(model.transform, "PanelR");
            Transform lockPart = FindPart(model.transform, "Lock");
            Transform bar = FindPart(model.transform, "Bar");

            if (frame == null || panelL == null || panelR == null)
            {
                Debug.LogWarning(
                    "[KeyDoor] プレハブに KeyDoor_Frame / PanelL / PanelR が無いので簡易板に切り替えます。", this);
                Destroy(model);
                BuildFallbackSlab();
                ApplyFit();
                return;
            }

            // 扉本体は 1 枚のノードにまとめて吊る。
            // 錠前がどちら側を向くかはここを 180 度回すだけで決まるようにしておく。
            _body = MakeNode("Body", transform);

            // FBX のオブジェクト原点に依存させない。全パーツが「扉ローカル原点」基準で
            // 出ている前提で、こちらでピボットを作って付け替える。
            // こうしておけばインポータ設定を触られてもヒンジ位置が狂わない。
            _frameScale = MakeNode("FrameScale", _body);
            Reparent(frame, _frameScale, Vector3.zero);

            _hingeL = MakeNode("HingeL", _body);
            _scaleL = MakeNode("ScaleL", _hingeL);
            Reparent(panelL, _scaleL, new Vector3(AuthoredHingeX, 0f, -AuthoredHingeZ));

            _hingeR = MakeNode("HingeR", _body);
            _scaleR = MakeNode("ScaleR", _hingeR);
            Reparent(panelR, _scaleR, new Vector3(-AuthoredHingeX, 0f, -AuthoredHingeZ));

            if (lockPart != null)
            {
                _lockPivot = MakeNode("LockPivot", _body);
                _lockScale = MakeNode("LockScale", _lockPivot);
                Reparent(lockPart, _lockScale, new Vector3(0f, -AuthoredLockY, 0f));
            }

            if (bar != null)
            {
                _barSlide = MakeNode("BarSlide", _body);
                _barScale = MakeNode("BarScale", _barSlide);
                Reparent(bar, _barScale, Vector3.zero);
            }

            _flipped = ResolveShouldFlip();

            Destroy(model);

            CollectGlowMaterials();
            ApplyFit();
        }

        /// <summary>
        /// 錠前側（作図上の -Z）を裏返す必要があるかを、扉自身に判断させる。
        ///
        /// ソケットの向きの規約を信じて固定値で決めていたが、実際に生成された層では
        /// 裏返る扉が出た。ソケットは階段モジュールの開口ごとに向きが違い得るので、
        /// <b>規約に頼らず位置関係から決める</b>のが確実。
        ///
        /// 判定はひとつ: 階段モジュールの中心が扉のどちら側にあるか。
        /// プレイヤーは必ず階段室の外（通路側）から来るので、
        /// 階段室がある側の逆に錠前を出せば必ずプレイヤーを向く。
        /// </summary>
        bool ResolveShouldFlip()
        {
            // 非アクティブの部屋（野外の層のゲート部屋は鍵を取るまで地中で非アクティブ）に立てても見つけられるよう、非アクティブも探す
            DungeonModule host = GetComponentInParent<DungeonModule>(true);
            if (host == null)
                return false; // 判断材料が無いなら作図どおり

            Vector3 toStair = host.WorldBounds().center - transform.position;
            float side = Vector3.Dot(toStair, transform.forward);

            // side > 0 なら階段室は +Z 側 = 作図どおり（表 -Z が通路を向く）。裏返し不要。
            return side < 0f;
        }

        static Transform MakeNode(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            go.transform.localScale = Vector3.one;
            return go.transform;
        }

        static void Reparent(Transform part, Transform parent, Vector3 localPosition)
        {
            part.SetParent(parent, false);
            part.SetLocalPositionAndRotation(localPosition, Quaternion.identity);
            part.localScale = Vector3.one;
        }

        static Transform FindPart(Transform root, string keyword)
        {
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != root && all[i].name.Contains(keyword))
                    return all[i];
            }
            return null;
        }

        /// <summary>発光パーツのマテリアルを実体化して掴んでおく。扉ごとに色を変えるため共有は不可。</summary>
        void CollectGlowMaterials()
        {
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null)
                    continue;

                Material[] shared = r.sharedMaterials;
                bool hasGlow = false;
                for (int m = 0; m < shared.Length; m++)
                {
                    if (shared[m] != null && shared[m].name.Contains("Glow"))
                    {
                        hasGlow = true;
                        break;
                    }
                }

                if (!hasGlow)
                    continue;

                Material[] instances = r.materials; // ここで複製が起きる
                for (int m = 0; m < instances.Length; m++)
                {
                    if (instances[m] == null)
                        continue;
                    _ownedMaterials.Add(instances[m]);
                    if (instances[m].name.Contains("Glow"))
                    {
                        instances[m].EnableKeyword("_EMISSION");
                        instances[m].globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                        _glowMaterials.Add(instances[m]);
                    }
                }
            }
        }

        // ------------------------------------------------------------ 寸法合わせ
        /// <summary>開口サイズに合わせる。封鎖壁の Fit と同じ規約で placer から呼ばれる。</summary>
        public void Fit(float width, float height, float thickness)
        {
            EnsureBuilt();

            _fitW = Mathf.Max(0.5f, width);
            _fitH = Mathf.Max(0.5f, height);
            _fitT = Mathf.Max(0.05f, thickness);

            ApplyFit();
        }

        void ApplyFit()
        {
            _scaleX = _fitW / AuthoredWidth;
            _scaleY = _fitH / AuthoredHeight;
            _scaleZ = _fitT / AuthoredDepth;
            // 錠前だけは等倍で拡縮する。非等倍で潰すと鍵穴が楕円になって、鍵が刺さる物に見えない。
            _scaleU = Mathf.Min(_scaleX, _scaleY);

            if (_blocker != null)
            {
                _blocker.center = new Vector3(0f, _fitH * 0.5f, _fitT * 0.5f);
                _blocker.size = new Vector3(_fitW, _fitH, _fitT);
                DoorNavCarve.Refit(_navCarve, _blocker);
            }

            if (_fallbackSlab != null)
            {
                _fallbackSlab.localScale = new Vector3(_fitW, _fitH, _fitT);
                _fallbackSlab.localPosition = new Vector3(0f, _fitH * 0.5f, _fitT * 0.5f);
                return;
            }

            if (_body != null)
            {
                // 裏返すときは Y 回りに 180 度回し、その分 +Z へ押し戻す。
                // こうしないと扉体が z ∈ [-t, 0] に移動して開口から半分はみ出す。
                bool flip = _flipped ^ invertFacing;
                _body.localRotation = flip ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
                _body.localPosition = flip ? new Vector3(0f, 0f, _fitT) : Vector3.zero;
            }

            Vector3 boxScale = new(_scaleX, _scaleY, _scaleZ);

            if (_frameScale != null)
                _frameScale.localScale = boxScale;

            if (_hingeL != null)
            {
                _hingeL.localPosition = new Vector3(-AuthoredHingeX * _scaleX, 0f, AuthoredHingeZ * _scaleZ);
                _scaleL.localScale = boxScale;
            }

            if (_hingeR != null)
            {
                _hingeR.localPosition = new Vector3(AuthoredHingeX * _scaleX, 0f, AuthoredHingeZ * _scaleZ);
                _scaleR.localScale = boxScale;
            }

            if (_lockPivot != null)
            {
                // 錠前だけ Z を拡縮しないので、厚い開口では枠のほうが手前に出て
                // 鍵穴が引っ込んで見える。枠の張り出し分だけ前へ押し出して面を揃える。
                float frameFrontShift = -0.12f * (_scaleZ - 1f);
                _lockPivot.localPosition = new Vector3(0f, AuthoredLockY * _scaleY, frameFrontShift);
                _lockScale.localScale = Vector3.one * _scaleU;
            }

            if (_barScale != null)
                _barScale.localScale = boxScale;
        }

        void BuildFallbackSlab()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "DoorSlab (Fallback)";
            go.transform.SetParent(transform, false);
            _fallbackSlab = go.transform;

            var col = go.GetComponent<Collider>();
            if (col != null)
                Destroy(col);

            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                var mat = new Material(mr.sharedMaterial) { name = "KeyDoor (Runtime)" };
                mat.color = fallbackLockedColor;
                mr.sharedMaterial = mat;
                _ownedMaterials.Add(mat);
            }
        }

        // ------------------------------------------------------------ 進行
        void HandleKeyStateChanged()
        {
            if (_phase == Phase.Locked && FloorKeyState.HasKey)
                _phase = Phase.Ready;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            _pulse += dt;

            switch (_phase)
            {
                case Phase.Locked:
                    TickGlow(_visuals != null ? _visuals.lockedGlow : new Color(1f, 0.62f, 0.16f), 1.0f, 0.35f);
                    break;

                case Phase.Ready:
                    TickGlow(_visuals != null ? _visuals.readyGlow : new Color(0.35f, 0.92f, 1f), 2.6f, 0.9f);
                    if (IsPlayerInRange())
                        BeginInsert();
                    break;

                case Phase.Insert:
                    TickInsert(dt);
                    break;

                case Phase.Turn:
                    TickTurn(dt);
                    break;

                case Phase.Retract:
                    TickRetract(dt);
                    break;

                case Phase.Swing:
                    TickSwing(dt);
                    break;

                case Phase.Open:
                    TickGlow(_visuals != null ? _visuals.readyGlow : new Color(0.35f, 0.92f, 1f), 0.7f, 0.4f);
                    break;
            }

            if (_fallbackSlab != null)
                TickFallbackSlab(dt);
        }

        /// <summary>発光色と明滅。施錠中は琥珀でゆっくり、開けられる状態はシアンで速く。</summary>
        void TickGlow(Color color, float speed, float amplitude)
        {
            if (_glowMaterials.Count == 0)
                return;

            // 倍率を上げすぎると RGB が飽和して、琥珀もシアンも同じ白い線になる。
            // 色で施錠／解錠を伝えるのが目的なので、色相が残る範囲に留める。
            float k = 1f + Mathf.Sin(_pulse * speed) * amplitude * 0.5f;
            Color emission = color * Mathf.Max(0.05f, k) * 1.5f;

            for (int i = 0; i < _glowMaterials.Count; i++)
            {
                Material m = _glowMaterials[i];
                if (m == null)
                    continue;
                m.SetColor("_EmissionColor", emission);
                if (m.HasProperty("_BaseColor"))
                    m.SetColor("_BaseColor", color);
            }
        }

        bool IsPlayerInRange()
        {
            if (!DungeonKeyMarkerUtility.TryGetPlayerChest(ref _player, out Vector3 chest))
                return false;

            float range = _visuals != null ? _visuals.doorUnlockRange : 4.2f;

            // 扉の中心との距離で見る。どちら側から来ても開くようにするため、向きは問わない。
            Vector3 center = transform.TransformPoint(new Vector3(0f, _fitH * 0.5f, _fitT * 0.5f));
            return (chest - center).sqrMagnitude <= range * range;
        }

        /// <summary>挿入フェーズのうち、HUD の鍵が飛んでくるのに使う割合。</summary>
        const float HudHandoff = 0.55f;

        void BeginInsert()
        {
            _phase = Phase.Insert;
            _t = 0f;

            if (_lockScale == null)
            {
                // 錠前が無い構成（フォールバック等）は演出を飛ばす。
                BeginSwing();
                return;
            }

            // 手持ちの鍵をそのまま鍵穴へ運ばせる。
            // HUD の枠から鍵が抜けて飛んでいくのが見えると、
            // 「今まで持っていたあれで開いた」という因果が説明なしに伝わる。
            // 3D の鍵はそれが届いてから出すので、鍵は画面上に 1 本しか存在しない。
            Vector3 keyhole = _lockScale.TransformPoint(new Vector3(0f, 0f, AuthoredLockFaceZ));
            DungeonKeySlotUI.LaunchToWorld(keyhole, insertSeconds * HudHandoff);

            if (_visuals != null)
                _visuals.Play(_visuals.doorReady, transform.position);

            // 受け取り位置。鍵穴の少し手前に現れて、そこから押し込む。
            // LockScale のローカル座標は「作図座標から錠前中心を引いた」空間なので、
            // 鍵穴の中心は (0, 0, AuthoredLockFaceZ) に来る。
            _keyStartLocal = new Vector3(0f, 0f, AuthoredLockFaceZ - 1.1f);
        }

        void TickInsert(float dt)
        {
            _t = Mathf.Min(1f, _t + dt / insertSeconds);

            // HUD の鍵が届いたところで 3D の鍵に持ち替える。
            if (_t >= HudHandoff && _flyingKey == null && _lockScale != null)
            {
                _flyingKey = DungeonKeyMarkerUtility.CreateKeyModel(_visuals, _lockScale, "InsertingKey");
                _flyingKey.localRotation = Quaternion.identity;
                _flyingKey.localPosition = _keyStartLocal;

                if (_visuals != null)
                    _visuals.Play(_visuals.keyInsert, _lockPivot.position);
            }

            if (_flyingKey != null)
            {
                float k = Mathf.InverseLerp(HudHandoff, 1f, _t);
                float e = Mathf.SmoothStep(0f, 1f, k);
                Vector3 target = new(0f, 0f, AuthoredLockFaceZ - 0.30f);
                _flyingKey.localPosition = Vector3.Lerp(_keyStartLocal, target, e);
                _flyingKey.localRotation = Quaternion.Euler(0f, 0f, (1f - e) * 360f);
            }

            TickGlow(_visuals != null ? _visuals.readyGlow : Color.cyan, 6f, 1.0f);

            if (_t >= 1f)
            {
                _phase = Phase.Turn;
                _t = 0f;
                if (_visuals != null)
                    _visuals.Play(_visuals.lockTurn, transform.position);
            }
        }

        void TickTurn(float dt)
        {
            _t = Mathf.Min(1f, _t + dt / turnSeconds);
            float e = Mathf.SmoothStep(0f, 1f, _t);

            // 錠前ごと回す。鍵は LockScale の子なので一緒に回り、軸上にあるので自転して見える。
            if (_lockPivot != null)
                _lockPivot.localRotation = Quaternion.Euler(0f, 0f, -90f * e);

            Color flash = _visuals != null ? _visuals.unlockFlashGlow : Color.white;
            Color ready = _visuals != null ? _visuals.readyGlow : Color.cyan;
            TickGlowRaw(Color.Lerp(ready, flash, e) * (2.2f + e * 6f));

            if (_t >= 1f)
            {
                _phase = Phase.Retract;
                _t = 0f;
                if (_visuals != null)
                    _visuals.Play(_visuals.barSlide, transform.position);
            }
        }

        void TickRetract(float dt)
        {
            _t = Mathf.Min(1f, _t + dt / retractSeconds);
            float e = Mathf.SmoothStep(0f, 1f, _t);

            // 閂は横へ抜ける。錠前と鍵は縮んで消える。
            // 錠前は扉板の子ではないので、残したまま開くと開口に浮いたままになる。
            if (_barSlide != null)
                _barSlide.localPosition = new Vector3(2.9f * _scaleX * e, 0f, -0.25f * e);

            if (_lockScale != null)
                _lockScale.localScale = Vector3.one * _scaleU * (1f - e);

            Color flash = _visuals != null ? _visuals.unlockFlashGlow : Color.white;
            TickGlowRaw(flash * Mathf.Lerp(8f, 2.5f, e));

            if (_t >= 1f)
            {
                if (_barSlide != null)
                    _barSlide.gameObject.SetActive(false);
                if (_lockPivot != null)
                    _lockPivot.gameObject.SetActive(false);
                _flyingKey = null;

                BeginSwing();
            }
        }

        void BeginSwing()
        {
            _phase = Phase.Swing;
            _t = 0f;

            // 通行判定は開き始めた瞬間に外す。演出の途中で引っ掛かって
            // 「開いているのに通れない」になるほうが事故として重い。
            if (_blocker != null)
                _blocker.enabled = false;
            DoorNavCarve.SetClosed(_navCarve, false);

            if (_visuals != null)
                _visuals.Play(_visuals.doorOpen, transform.position);
        }

        void TickSwing(float dt)
        {
            _t = Mathf.Min(1f, _t + dt / swingSeconds);
            float e = Mathf.SmoothStep(0f, 1f, _t);
            // 扉板は必ず階段室の側へ開かせる。
            // 裏返した扉で本体ごと 180 度回っているぶんを、回転の符号で打ち消す。
            // 通路側へ開かせると、板が 1.95m あるので通路の壁に突き刺さる。
            float dir = (_flipped ^ invertFacing) ? -1f : 1f;
            float a = openAngle * e * dir;

            // 左板は +X 側へ伸びているので -Y 回り、右板はその逆。
            if (_hingeL != null)
                _hingeL.localRotation = Quaternion.Euler(0f, -a, 0f);
            if (_hingeR != null)
                _hingeR.localRotation = Quaternion.Euler(0f, a, 0f);

            TickGlow(_visuals != null ? _visuals.readyGlow : Color.cyan, 3f, 0.5f);

            if (_t >= 1f)
                _phase = Phase.Open;
        }

        void TickGlowRaw(Color emission)
        {
            for (int i = 0; i < _glowMaterials.Count; i++)
            {
                Material m = _glowMaterials[i];
                if (m == null)
                    continue;
                m.SetColor("_EmissionColor", emission);
            }
        }

        /// <summary>プレハブが無いときの旧動作。鍵を持ったら板が天井へ滑り上がるだけ。</summary>
        void TickFallbackSlab(float dt)
        {
            bool shouldOpen = _phase == Phase.Swing || _phase == Phase.Open
                              || (_phase == Phase.Ready && IsPlayerInRange());

            if (!shouldOpen || _fallbackSlide >= 1f)
                return;

            if (_blocker != null && _blocker.enabled)
                _blocker.enabled = false;
            DoorNavCarve.SetClosed(_navCarve, false);

            _fallbackSlide = Mathf.Min(1f, _fallbackSlide + dt / 0.7f);
            float lift = (_fitH + 0.4f) * Mathf.SmoothStep(0f, 1f, _fallbackSlide);
            _fallbackSlab.localPosition = new Vector3(0f, _fitH * 0.5f + lift, _fitT * 0.5f);

            if (_fallbackSlide >= 1f)
            {
                _fallbackSlab.gameObject.SetActive(false);
                _phase = Phase.Open;
            }
        }
    }
}
