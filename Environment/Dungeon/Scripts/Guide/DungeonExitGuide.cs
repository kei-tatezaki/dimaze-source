using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DungeonGen
{
    /// <summary>
    /// 出口（上りゲート）へのナビ。床の矢印と、距離付きの画面マーカーの 2 つで出口を示す。
    ///
    /// ■ いつ出すか
    /// ・鍵が必要な層: 鍵を拾った瞬間から。拾うまでは何も出さない（鍵探しが先）。
    /// ・鍵が要らない層（鍵持ちを置けなかった層）: ゲート部屋の手前の部屋に入った（探索済みになった）とき。
    /// 一度出したら層が終わるまで出し続ける（「ずっとナビ」）。
    ///
    /// ■ 何を出すか
    /// ・床の矢印: ゲート部屋へ入る通路の床に、山形の矢印を並べ、光を扉へ向かって流す。
    ///   **床の塗りの帯は「危険の予兆」の記号**（敵・マグマ・石球）なので、
    ///   こちらは塗りの帯を使わず、山形・青緑・流れる光で別物にする。
    /// ・画面マーカー: ゲートと同じポータルのアイコン＋距離（「60m」）。
    ///   目標が画面外なら画面の端に貼り付き、方向の矢印を付ける。
    ///   扉を抜けてゲート部屋に入ったら目標を上りゲートへ切り替え、目の前まで来たら消す。
    ///
    /// ■ 組み込み
    /// DungeonRunController が層ごとに鍵を置いた直後に <see cref="SetupForLayer"/> を呼ぶ。
    /// 自分はゲート部屋の子として作られるので、層が片付くと一緒に消える。
    /// </summary>
    public sealed class DungeonExitGuide : MonoBehaviour
    {
        // ---------------------------------------------------------------- 見た目の定数
        static readonly Color GuideColor = new Color(0.40f, 0.86f, 0.74f);   // 青緑（UiTheme.Stamina 系）。危険のオレンジ・鍵の金と混ざらない
        const float ArrowSpacing = 1.5f;
        const int ArrowCount = 5;               // 扉から 1.5〜7.5m（手前の部屋の通路 6m ＋ 部屋の入口）
        const float ArrowWidth = 1.6f;
        const float ArrowDepth = 0.7f;
        const float ArrowThickness = 0.26f;
        const float ArrowLift = 0.04f;
        const float FlowSpeed = 1.2f;           // 光が流れる速さ（矢印 何個分／秒）

        const float MarkerHeightAboveTarget = 2.8f;
        const float HideNearGateDistance = 4.5f;
        const float EdgeMargin = 70f;           // 画面端からの余白（1080p 基準）
        const int CanvasSortingOrder = 30000;   // 脅威方向 HUD（31000）の下

        static DungeonExitGuide _current;

        readonly List<DungeonModule> _exitStairs = new List<DungeonModule>();
        readonly List<Doorway> _doorways = new List<Doorway>();
        readonly List<Transform> _gates = new List<Transform>();
        readonly HashSet<DungeonModule> _approachRooms = new HashSet<DungeonModule>();
        IReadOnlyList<DungeonModule> _modules;
        int _depth;
        bool _active;
        bool _reportedGateRoomEntered;
        float _activeSince;
        Transform _player;

        // 床の矢印
        readonly List<Renderer> _arrows = new List<Renderer>();
        readonly List<float> _arrowOrder = new List<float>();
        MaterialPropertyBlock _mpb;
        Material _arrowMat;
        Mesh _arrowMesh;

        // 画面マーカー
        Canvas _canvas;
        RectTransform _canvasRect;
        RectTransform _marker;
        CanvasGroup _markerGroup;
        RectTransform _edgeArrow;
        TextMeshProUGUI _distanceLabel;

        struct Doorway
        {
            public Vector3 floorPoint;   // 扉（通路の継ぎ目）の床の点
            public Vector3 outward;      // ゲート部屋から外（手前の部屋）へ向かう水平方向
        }

        // ================================================================ 組み込み口

        /// <summary>層ごとに 1 回呼ぶ。前の層のナビは捨てる。</summary>
        public static void SetupForLayer(int depth, IReadOnlyList<DungeonModule> modules, DungeonModule entryStair)
        {
            if (_current != null) Destroy(_current.gameObject);
            _current = null;
            if (modules == null || modules.Count == 0) return;

            var exits = new List<DungeonModule>();
            for (int i = 0; i < modules.Count; i++)
            {
                DungeonModule m = modules[i];
                if (m == null || m == entryStair) continue;
                if (m.GetComponentInChildren<FloorAscendGateInteractable>(true) != null) exits.Add(m);
            }

            if (exits.Count == 0) return;   // 出口の無い層（最下層など）

            var go = new GameObject("ExitGuide");
            go.transform.SetParent(exits[0].transform, false);
            var guide = go.AddComponent<DungeonExitGuide>();
            guide.Init(depth, modules, exits);
            _current = guide;
        }

        void Init(int depth, IReadOnlyList<DungeonModule> modules, List<DungeonModule> exits)
        {
            _depth = depth;
            _modules = modules;
            _exitStairs.AddRange(exits);

            foreach (DungeonModule exit in exits)
            {
                foreach (var gate in exit.GetComponentsInChildren<FloorAscendGateInteractable>(true))
                    _gates.Add(gate.transform);

                foreach (DungeonSocket s in exit.Sockets)
                {
                    if (s == null || s.ClosedByWall) continue;
                    Vector3 f = s.transform.forward;
                    if (Mathf.Abs(f.y) > 0.5f) continue;   // 上下の層へつながる開口は通路ではない
                    f.y = 0f;
                    f.Normalize();
                    _doorways.Add(new Doorway { floorPoint = s.DoorPosition, outward = f });

                    DungeonModule neighbour = FindNeighbour(s, exit);
                    if (neighbour != null) _approachRooms.Add(neighbour);
                }
            }
        }

        /// <summary>このソケットの向かいにつながっている部屋（ソケット同士が重なる相手）。</summary>
        DungeonModule FindNeighbour(DungeonSocket s, DungeonModule owner)
        {
            for (int i = 0; i < _modules.Count; i++)
            {
                DungeonModule m = _modules[i];
                if (m == null || m == owner) continue;
                foreach (DungeonSocket o in m.Sockets)
                {
                    if (o == null) continue;
                    Vector3 d = o.transform.position - s.transform.position;
                    d.y = 0f;
                    if (d.sqrMagnitude < 1.0f) return m;
                }
            }
            return null;
        }

        void OnEnable()
        {
            FloorKeyState.Changed += EvaluateActivation;
            DungeonRunExplorationService.State.RoomNewlyExplored += OnRoomExplored;
        }

        void OnDisable()
        {
            FloorKeyState.Changed -= EvaluateActivation;
            DungeonRunExplorationService.State.RoomNewlyExplored -= OnRoomExplored;
        }

        void Start() => EvaluateActivation();

        void OnDestroy()
        {
            if (_current == this) _current = null;
            if (_canvas != null) Destroy(_canvas.gameObject);
            if (_arrowMat != null) Destroy(_arrowMat);
            if (_arrowMesh != null) Destroy(_arrowMesh);
        }

        void OnRoomExplored(int depth, int moduleIndex) => EvaluateActivation();

        // ================================================================ 起動条件

        void EvaluateActivation()
        {
            if (_active || this == null) return;

            bool show;
            if (FloorKeyState.IsLayerLocked)
            {
                // 鍵が要る層: 鍵を拾った瞬間から。拾うまでは何も出さない（鍵探しが先）
                show = FloorKeyState.HasKey;
            }
            else
            {
                // 鍵が要らない層: ゲート部屋の手前の部屋（かゲート部屋そのもの）に入ったら
                show = false;
                foreach (DungeonModule m in _approachRooms)
                    if (m != null && DungeonRunExplorationService.State.IsExplored(m, _depth, _modules)) { show = true; break; }
                if (!show)
                    foreach (DungeonModule m in _exitStairs)
                        if (m != null && DungeonRunExplorationService.State.IsExplored(m, _depth, _modules)) { show = true; break; }
            }

            if (show) Activate();
        }

        void Activate()
        {
            _active = true;
            _activeSince = Time.time;
            BuildArrows();
            BuildMarker();
        }

        // ================================================================ 毎フレーム

        void LateUpdate()
        {
            if (!_active) return;
            if (_player == null)
            {
                var p = GameObject.FindWithTag("Player");
                if (p != null) _player = p.transform;
            }

            AnimateArrows();
            UpdateMarker();
        }

        /// <summary>
        /// 今ナビで指す点。ゲート部屋の外に居るあいだは一番近い扉、中に入ったら上りゲート。
        /// ゲートの目の前まで来たら false（もう案内は要らない）。
        /// </summary>
        /// <summary>
        /// 今ナビで指す点。扉の手前に居るあいだは一番近い扉、扉を越えたら上りゲート。
        /// ゲートの目の前まで来たら nearGate = true（もう案内は要らない）。
        /// </summary>
        bool TryGetTarget(out Vector3 target, out bool nearGate)
        {
            target = default;
            nearGate = false;
            if (_player == null) return false;
            Vector3 pp = _player.position;

            // 「ゲート部屋に入ったか」は、ゲート部屋を囲む箱ではなく扉の面を越えたかで決める。
            // 箱はゲート部屋のトンネル部分まで含むので、扉の手前の通路に居るだけで
            // 「中に入った」と判定され、目標が早めにゲートへ切り替わってしまう。
            bool insideExit = false;
            float nearestDoor = float.MaxValue;
            Vector3 nearestDoorPoint = default;
            foreach (Doorway d in _doorways)
            {
                float dist = FlatDistance(pp, d.floorPoint);
                if (dist < nearestDoor)
                {
                    nearestDoor = dist;
                    nearestDoorPoint = d.floorPoint;
                    Vector3 rel = pp - d.floorPoint;
                    rel.y = 0f;
                    insideExit = Vector3.Dot(rel, d.outward) < -0.5f && IsInsideAnyExit(pp);
                }
            }

            // 扉を越えた最初の 1 回だけ、目標へ「ゲート部屋に入った」を知らせる
            if (insideExit && !_reportedGateRoomEntered)
            {
                _reportedGateRoomEntered = true;
                QuestSignals.Raise(QuestSignalTypes.GateRoomEntered, _depth);
            }

            if (!insideExit && _doorways.Count > 0)
            {
                target = nearestDoorPoint;
                return true;
            }

            float best = float.MaxValue;
            bool found = false;
            foreach (Transform g in _gates)
            {
                if (g == null) continue;
                float d = FlatDistance(pp, g.position);
                if (d < best) { best = d; target = g.position; found = true; }
            }
            nearGate = found && best < HideNearGateDistance;
            return found;
        }

        bool IsInsideAnyExit(Vector3 p)
        {
            foreach (DungeonModule m in _exitStairs)
            {
                if (m == null) continue;
                Bounds b = m.WorldBounds();
                if (p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z) return true;
            }
            return false;
        }

        static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        // ================================================================ 床の矢印

        void BuildArrows()
        {
            if (_doorways.Count == 0) return;

            _arrowMesh = BuildChevronMesh();
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            _arrowMat = new Material(sh) { renderQueue = 3001 };
            _mpb = new MaterialPropertyBlock();

            var root = new GameObject("ExitGuideArrows").transform;
            root.SetParent(transform, false);

            foreach (Doorway d in _doorways)
            {
                for (int i = 1; i <= ArrowCount; i++)
                {
                    var go = new GameObject("ExitArrow");
                    go.transform.SetParent(root, false);
                    // 手前の部屋の側（outward）に並べ、扉の方（-outward）を向ける
                    go.transform.SetPositionAndRotation(
                        d.floorPoint + d.outward * (ArrowSpacing * i) + Vector3.up * ArrowLift,
                        Quaternion.LookRotation(-d.outward, Vector3.up));
                    go.AddComponent<MeshFilter>().sharedMesh = _arrowMesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = _arrowMat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    _arrows.Add(mr);
                    _arrowOrder.Add(i);   // 扉から遠い順に大きい。光は大きい方から小さい方（扉）へ流れる
                }
            }
        }

        void AnimateArrows()
        {
            if (_arrows.Count == 0) return;

            bool hide = TryGetTarget(out _, out bool nearGate) && nearGate;
            float appear = Mathf.Clamp01((Time.time - _activeSince) / 0.6f);   // 出現はふわっと
            float t = Time.time * FlowSpeed;

            for (int i = 0; i < _arrows.Count; i++)
            {
                Renderer r = _arrows[i];
                if (r == null) continue;
                r.enabled = !hide;
                if (hide) continue;

                // 光の波が遠い矢印から扉へ向かって流れる。常に薄く見えていて、波が来た矢印だけ明るい
                float phase = Mathf.Repeat(t + _arrowOrder[i] / ArrowCount, 1f);
                float wave = Mathf.Pow(1f - phase, 3f);
                float a = (0.22f + 0.78f * wave) * appear;
                Color c = GuideColor;
                c.a = a;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor("_Color", c);
                _mpb.SetColor("_BaseColor", c);
                r.SetPropertyBlock(_mpb);
            }
        }

        /// <summary>+Z を指す山形（「>」を床に寝かせた形）。</summary>
        static Mesh BuildChevronMesh()
        {
            float hw = ArrowWidth * 0.5f;
            float hd = ArrowDepth * 0.5f;
            float th = ArrowThickness;
            // 外側の輪郭と内側の輪郭（厚み th ぶん後ろへずらす）
            var v = new[]
            {
                new Vector3(-hw, 0f, -hd),          // 0 左端・外
                new Vector3(0f, 0f, hd),            // 1 先端・外
                new Vector3(hw, 0f, -hd),           // 2 右端・外
                new Vector3(-hw, 0f, -hd - th),     // 3 左端・内
                new Vector3(0f, 0f, hd - th),       // 4 先端・内
                new Vector3(hw, 0f, -hd - th),      // 5 右端・内
            };
            var tris = new[]
            {
                0, 1, 4,  0, 4, 3,   // 左の腕
                1, 2, 5,  1, 5, 4,   // 右の腕
            };
            var mesh = new Mesh { name = "ExitGuideChevron" };
            mesh.vertices = v;
            mesh.triangles = tris;
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white, Color.white, Color.white };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // ================================================================ 画面マーカー

        void BuildMarker()
        {
            var cgo = new GameObject("ExitGuideCanvas", typeof(Canvas), typeof(CanvasScaler));
            cgo.transform.SetParent(transform, false);
            _canvas = cgo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = CanvasSortingOrder;
            var scaler = cgo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _canvasRect = (RectTransform)cgo.transform;

            var markerGo = new GameObject("ExitMarker", typeof(RectTransform), typeof(CanvasGroup));
            _marker = (RectTransform)markerGo.transform;
            _marker.SetParent(_canvasRect, false);
            _marker.sizeDelta = new Vector2(64f, 64f);
            _markerGroup = markerGo.GetComponent<CanvasGroup>();
            _markerGroup.alpha = 0f;
            _markerGroup.blocksRaycasts = false;
            _markerGroup.interactable = false;

            // ひし形の枠（HUD の真鍮テーマ）
            Image frame = NewImage("Frame", _marker, new Vector2(64f, 64f));
            frame.sprite = UiTheme.DiamondFrame;
            frame.color = UiTheme.BrassLight;
            if (frame.sprite == null) frame.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);

            // 中のアイコンはマップのゲートと同じポータル（「マップのあのゲートへの道」と結びつける）
            Image icon = NewImage("Icon", _marker, new Vector2(34f, 34f));
            icon.sprite = DungeonMapGateIcons.ResolveFloorAscendGateIcon(null);
            icon.color = GuideColor;
            icon.preserveAspect = true;

            // 距離（HUD の数字用フォント）
            var labelGo = new GameObject("Distance", typeof(RectTransform));
            var lrt = (RectTransform)labelGo.transform;
            lrt.SetParent(_marker, false);
            lrt.anchoredPosition = new Vector2(0f, -46f);
            lrt.sizeDelta = new Vector2(140f, 30f);
            _distanceLabel = labelGo.AddComponent<TextMeshProUGUI>();
            UiTheme.StyleNumeric(_distanceLabel, UiTheme.TextStrong);
            _distanceLabel.fontSize = 22f;
            _distanceLabel.alignment = TextAlignmentOptions.Center;
            _distanceLabel.raycastTarget = false;
            _distanceLabel.outlineWidth = 0.2f;
            _distanceLabel.outlineColor = new Color32(14, 11, 9, 220);

            // 画面外のときだけ出す方向の矢印（ひし形の外側に置いて、目標の方へ回す）
            var edgeGo = new GameObject("EdgeArrowPivot", typeof(RectTransform));
            _edgeArrow = (RectTransform)edgeGo.transform;
            _edgeArrow.SetParent(_marker, false);
            _edgeArrow.sizeDelta = Vector2.zero;
            Image tip = NewImage("Tip", _edgeArrow, new Vector2(18f, 18f));
            tip.sprite = UiTheme.Diamond;
            tip.color = GuideColor;
            ((RectTransform)tip.transform).anchoredPosition = new Vector2(0f, 44f);
            tip.transform.localScale = new Vector3(0.7f, 1.2f, 1f);
            _edgeArrow.gameObject.SetActive(false);
        }

        static Image NewImage(string name, Transform parent, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.raycastTarget = false;
            return img;
        }

        void UpdateMarker()
        {
            if (_marker == null) return;

            Camera cam = Camera.main;
            bool ok = TryGetTarget(out Vector3 target, out bool nearGate);
            bool visible = ok && !nearGate && cam != null && !GameplayHudVisibility.IsHidden;

            // 出現はふわっと大きく（ゲートの出現演出と同じ「生えてくる」動き）
            float appear = Mathf.Clamp01((Time.time - _activeSince) / 0.35f);
            float targetAlpha = visible ? 1f : 0f;
            _markerGroup.alpha = Mathf.MoveTowards(_markerGroup.alpha, targetAlpha, Time.unscaledDeltaTime * 4f);
            float pop = appear < 1f ? Mathf.LerpUnclamped(0.4f, 1f, EaseOutBack(appear)) : 1f;
            _marker.localScale = Vector3.one * pop;
            if (!visible) return;

            Vector3 world = target + Vector3.up * MarkerHeightAboveTarget;
            Vector3 sp = cam.WorldToScreenPoint(world);
            bool behind = sp.z < 0f;
            if (behind) { sp.x = Screen.width - sp.x; sp.y = Screen.height - sp.y; }

            // スクリーン座標 → Canvas の座標（1080p 基準）
            Vector2 size = _canvasRect.rect.size;
            Vector2 local = new Vector2(sp.x / Screen.width * size.x - size.x * 0.5f,
                                        sp.y / Screen.height * size.y - size.y * 0.5f);
            Vector2 half = size * 0.5f - new Vector2(EdgeMargin, EdgeMargin);

            bool offscreen = behind || Mathf.Abs(local.x) > half.x || Mathf.Abs(local.y) > half.y;
            if (offscreen)
            {
                // 画面の中心から目標の方向へ伸ばし、余白の枠に当たった所に貼り付ける
                Vector2 dir = local.sqrMagnitude > 1e-4f ? local.normalized : Vector2.down;
                float k = Mathf.Min(half.x / Mathf.Max(1e-4f, Mathf.Abs(dir.x)), half.y / Mathf.Max(1e-4f, Mathf.Abs(dir.y)));
                local = dir * k;
                _edgeArrow.gameObject.SetActive(true);
                _edgeArrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
            }
            else
            {
                _edgeArrow.gameObject.SetActive(false);
            }

            _marker.anchoredPosition = local;

            float meters = _player != null ? FlatDistance(_player.position, target) : 0f;
            _distanceLabel.text = Mathf.RoundToInt(meters) + "m";
        }

        static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
        }
    }
}
