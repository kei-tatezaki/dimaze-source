using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 宝物庫の石の扉（2026-11-04）。見た目は Tripo の石扉（柱と枠つき、中央上の札に数字）。
    /// 外側の面に残りの松明の数をローマ数字（Ⅱ〜Ⅴ）で彫り、宝箱のレア度の色で光らせる。
    /// 松明が点くたびに、その松明から光が飛んできて数字が 1 つ減る。
    ///
    /// <para>
    /// 0 になると、扉は表面の割れ目どおりに割れる（20:40 ユーザー「沈むんじゃなくて、この割れ目どおりに割れるのはどう？紫色に光ってさ」）。
    /// 模型を割れ目の線（<see cref="PieceId"/>）で 24 個の破片に分けておき、
    /// まず破片がわずかに離れて、すき間から奥の紫の光が漏れる → 弾けて床へ崩れ落ち、小さくなって消える。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VaultDoor : MonoBehaviour
    {
        const float SinkSeconds = 1.6f;
        /// <summary>割れ目が光って開いていく時間。</summary>
        public const float CrackSeconds = 1.0f;
        /// <summary>弾けてから消えるまで。</summary>
        public const float FallSeconds = 2.2f;
        const float Gravity = 14f;

        static readonly Color CrackColor = new Color(0.62f, 0.25f, 1f, 1f);
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        sealed class Piece
        {
            public Transform t;
            public Vector3 home;
            public Vector3 dir;     // 扉の中心から外へ（面の中）
            public Vector3 jitter;
            public float radius;
            public Vector3 v, w;
            public float pushZ;
        }

        int _remaining;
        Color _color;
        Vector2 _size;
        TextMeshPro _numeral;
        Light _glow;
        BoxCollider _collider;
        Transform _slab;
        AudioClip[] _openClips;
        float _flash;
        bool _opening;

        List<Piece> _pieces;
        Material _pieceMat;
        Material _glowMat;
        Renderer[] _glowPlanes;
        Light _crackFront, _crackBack;

        int _inFlight;

        public int Remaining => _remaining;
        public Vector2 Size => _size;
        public bool Breakable => _pieces != null && _pieces.Count > 0;
        /// <summary>割れて弾けたか（当たり判定が消えた）。</summary>
        public bool HasBurst { get; private set; }
        /// <summary>割れる（沈む）流れが始まったか。</summary>
        public bool IsOpening => _opening;
        public Vector3 NumeralPosition => _numeral != null ? _numeral.transform.position : transform.position;

        /// <summary>
        /// 扉の時計。最後の松明の演出（<see cref="VaultOpenCinematic"/>）の間は世界の時間が止まっているので、実時間で進める。
        /// </summary>
        static float Dt() => VaultOpenCinematic.IsPlaying ? Mathf.Min(Time.unscaledDeltaTime, 1f / 30f) : Time.deltaTime;

        /// <param name="model">扉の見た目（Tripo の石扉: 枠と柱つき、中央上に無地の札）。空なら石の板で代用する。</param>
        /// <param name="plaque01">札の中心の高さ（扉の高さに対する割合。下が 0）。数字はここに刻む。</param>
        /// <param name="breakMaterial">破片の材質（模型と同じ見た目で、発光を有効にしたもの）。空なら模型の材質を写す。</param>
        /// <param name="crackGlowMaterial">割れ目の奥で光る板の材質（紫の発光）。</param>
        /// <param name="totalTorches">この扉の松明の総数（作り直す時に、もう点いた分を玉で見せるため）。0 以下なら <paramref name="torches"/> と同じ。</param>
        public static VaultDoor Create(Transform parent, Vector3 center, Quaternion faceOutward, Vector2 size, float thickness,
            Material stone, int torches, Color rarityColor, AudioClip[] openClips, GameObject model = null, float plaque01 = 0.575f,
            Material breakMaterial = null, Material crackGlowMaterial = null, int totalTorches = -1)
        {
            var go = new GameObject("VaultDoor");
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(center, faceOutward);

            var door = go.AddComponent<VaultDoor>();
            door._remaining = Mathf.Max(0, torches);
            door._total = Mathf.Max(door._remaining, totalTorches);
            door._color = rarityColor;
            door._size = size;
            door._openClips = openClips;

            float frontZ = thickness * 0.5f;
            float numeralY = size.y * 0.12f;
            Vector2 numeralBox = new Vector2(size.x, size.y * 0.6f);
            bool built = false;
            if (model != null)
            {
                built = door.BuildFromModel(model, size, breakMaterial, crackGlowMaterial, ref thickness);
                if (built)
                {
                    // 札は扉の面より少し奥まっている。数字は札の面の手前に浮かせる。
                    frontZ = thickness * 0.2f;
                    numeralY = size.y * (plaque01 - 0.5f);
                    numeralBox = new Vector2(size.x * 0.19f, size.y * 0.13f);
                }
            }
            if (built && door._pieces != null)
                door.BuildSockets(size, crackGlowMaterial);
            if (!built)
            {
                var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                slab.name = "Slab";
                slab.transform.SetParent(go.transform, false);
                slab.transform.localScale = new Vector3(size.x, size.y, thickness);
                DestroySafe(slab.GetComponent<Collider>());
                if (stone != null)
                    slab.GetComponent<MeshRenderer>().sharedMaterial = stone;
                door._slab = slab.transform;
            }

            door._collider = go.AddComponent<BoxCollider>();
            door._collider.size = new Vector3(size.x, size.y, thickness);

            // 外側の面（+Z）に数字
            var textGo = new GameObject("Numeral");
            textGo.transform.SetParent(go.transform, false);
            textGo.transform.localPosition = new Vector3(0f, numeralY, frontZ + 0.02f);
            textGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // TMP は -Z を向いて読めるので裏返す
            var tmp = textGo.AddComponent<TextMeshPro>();
            if (UiTheme.FontNumeric != null)
                tmp.font = UiTheme.FontNumeric;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.rectTransform.sizeDelta = numeralBox;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.5f;
            tmp.fontSizeMax = built ? 6f : 9f;
            door._numeral = tmp;

            var glowGo = new GameObject("Glow");
            glowGo.transform.SetParent(go.transform, false);
            glowGo.transform.localPosition = new Vector3(0f, numeralY, frontZ + 0.8f);
            door._glow = glowGo.AddComponent<Light>();
            door._glow.type = LightType.Point;
            door._glow.range = 4.5f;
            door._glow.intensity = 1.4f;
            door._glow.color = rarityColor;
            door._glow.shadows = LightShadows.None;

            door.Refresh();
            return door;
        }

        // ─── 穴（松明の数を一目で見せる）──────────────────────────
        //
        // 2026-11-18 本人「封印部屋の扉が一目であと何個かが全くわからない。関係ない穴は埋めて、すでに解放してる穴は光る玉とか入れてわかりやすく」
        // 扉の模型には、札の下に穴が 5 つ並んでいる。今までは飾りで、松明が 2 本の扉でも 5 つ開いていた。
        //   ・松明の数だけ穴を使う（真ん中に寄せて、左右対称に）。使わない穴は石の栓で埋める
        //   ・点いた松明の数だけ、左から光る玉が入る。空の穴の数 ＝ 残りの松明の数
        // 位置は模型の座標（幅 0.979・高さ 0.94。穴の中心は高さ 0.384、輪の手前の面は z 0.102、穴の底は z 0.03）を測ったもの。

        const int SocketCount = 5;
        const float ModelWidth = 0.979f, ModelHeight = 0.94f;
        /// <summary>穴の中心の横の位置（模型の座標）。外から見て左（+X）から右へ。</summary>
        static readonly float[] SocketX = { 0.181f, 0.0885f, 0f, -0.0885f, -0.181f };
        const float SocketY = 0.384f, SocketFrontZ = 0.102f, SocketBottomZ = 0.03f;
        // 輪の外の半径は 約 0.026、穴の内の半径は 約 0.0135（Play で撮って測った）。栓は穴を埋め、玉は輪に載る大きさ。
        const float SocketPlugRadius = 0.0155f, SocketOrbRadius = 0.0165f;

        int _total;
        Transform _socketRoot;
        readonly GameObject[] _socketPlugs = new GameObject[SocketCount];
        readonly Transform[] _socketOrbs = new Transform[SocketCount];
        readonly Vector3[] _socketOrbScale = new Vector3[SocketCount];
        readonly float[] _socketPop = new float[SocketCount];
        Material _socketPlugMat, _socketOrbMat;

        /// <summary>この扉の松明の総数（点いた分も含む）。</summary>
        public int Total => _total;

        /// <summary>松明が n 本の時に使う穴（5 つのうちどれか。外から見て左から）。真ん中に寄せて左右対称にする。</summary>
        static int[] SocketsFor(int n)
        {
            switch (Mathf.Clamp(n, 0, SocketCount))
            {
                case 0: return new int[0];
                case 1: return new[] { 2 };
                case 2: return new[] { 1, 3 };
                case 3: return new[] { 1, 2, 3 };
                case 4: return new[] { 0, 1, 3, 4 };
                default: return new[] { 0, 1, 2, 3, 4 };
            }
        }

        void BuildSockets(Vector2 size, Material glowSource)
        {
            float sx = size.x / ModelWidth, sy = size.y / ModelHeight;
            _socketRoot = new GameObject("Sockets").transform;
            _socketRoot.SetParent(transform, false);

            // 栓: 扉と同じ石の色（模型の絵は貼らない ―― 栓の形に合う絵の場所が無い）
            _socketPlugMat = new Material(_pieceMat) { name = "VaultDoor socket plug" };
            if (_socketPlugMat.HasProperty("_BaseMap")) _socketPlugMat.SetTexture("_BaseMap", null);
            if (_socketPlugMat.HasProperty("_BumpMap")) _socketPlugMat.SetTexture("_BumpMap", null);
            if (_socketPlugMat.HasProperty(BaseColorId)) _socketPlugMat.SetColor(BaseColorId, new Color(0.47f, 0.50f, 0.57f, 1f));
            if (_socketPlugMat.HasProperty(EmissionId)) _socketPlugMat.SetColor(EmissionId, Color.black);

            // 玉: 宝箱のレア度の色で光る（数字と同じ色）
            Color orb = Color.Lerp(_color, Color.white, 0.25f) * 1.7f; orb.a = 1f;
            if (glowSource != null)
            {
                _socketOrbMat = new Material(glowSource) { name = "VaultDoor socket orb" };
                if (_socketOrbMat.HasProperty(BaseColorId)) _socketOrbMat.SetColor(BaseColorId, orb);
                if (_socketOrbMat.HasProperty(ColorId)) _socketOrbMat.SetColor(ColorId, orb);
            }
            else
            {
                _socketOrbMat = new Material(_pieceMat) { name = "VaultDoor socket orb" };
                if (_socketOrbMat.HasProperty("_BaseMap")) _socketOrbMat.SetTexture("_BaseMap", null);
                if (_socketOrbMat.HasProperty(BaseColorId)) _socketOrbMat.SetColor(BaseColorId, _color);
                _socketOrbMat.EnableKeyword("_EMISSION");
                if (_socketOrbMat.HasProperty(EmissionId)) _socketOrbMat.SetColor(EmissionId, orb);
            }

            Mesh cylinder = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            Mesh sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            // 組み込みの形の大きさは決め打ちにせず、測って合わせる
            float cylDiameter = Mathf.Max(0.01f, cylinder.bounds.size.x), cylHeight = Mathf.Max(0.01f, cylinder.bounds.size.y);
            float sphDiameter = Mathf.Max(0.01f, sphere.bounds.size.x);
            for (int i = 0; i < SocketCount; i++)
            {
                float x = SocketX[i] * sx, y = SocketY * sy - size.y * 0.5f;

                var plug = new GameObject("Plug" + i);
                plug.transform.SetParent(_socketRoot, false);
                float depth = (SocketFrontZ - 0.004f - SocketBottomZ) * sx;
                plug.transform.localPosition = new Vector3(x, y, SocketBottomZ * sx + depth * 0.5f);
                plug.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);   // 円柱の軸を扉の厚みの向きへ
                plug.transform.localScale = new Vector3(SocketPlugRadius * 2f * sx / cylDiameter, depth / cylHeight, SocketPlugRadius * 2f * sy / cylDiameter);
                plug.AddComponent<MeshFilter>().sharedMesh = cylinder;
                var pr = plug.AddComponent<MeshRenderer>();
                pr.sharedMaterial = _socketPlugMat;
                pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _socketPlugs[i] = plug;

                var orbGo = new GameObject("Orb" + i);
                orbGo.transform.SetParent(_socketRoot, false);
                orbGo.transform.localPosition = new Vector3(x, y, (SocketFrontZ - 0.006f) * sx);
                _socketOrbScale[i] = new Vector3(SocketOrbRadius * 2f * sx, SocketOrbRadius * 2f * sy, SocketOrbRadius * 2f * sx) / sphDiameter;
                orbGo.transform.localScale = _socketOrbScale[i];
                orbGo.AddComponent<MeshFilter>().sharedMesh = sphere;
                var orbRenderer = orbGo.AddComponent<MeshRenderer>();
                orbRenderer.sharedMaterial = _socketOrbMat;
                orbRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                orbRenderer.receiveShadows = false;
                // 玉のまわりの石を、玉の色で少し照らす（玉は親の大きさを継がないよう、光は別の子に）
                var lightGo = new GameObject("Light");
                lightGo.transform.SetParent(orbGo.transform, false);
                lightGo.transform.localPosition = new Vector3(0f, 0f, 1.2f);
                var orbLight = lightGo.AddComponent<Light>();
                orbLight.type = LightType.Point;
                orbLight.color = Color.Lerp(_color, Color.white, 0.25f);
                orbLight.range = 0.16f * sx;
                orbLight.intensity = 1.6f;
                orbLight.shadows = LightShadows.None;
                orbGo.SetActive(false);
                _socketOrbs[i] = orbGo.transform;
            }
        }

        /// <summary>穴の見た目を、総数と残りに合わせる。新しく入った玉は少し弾む。</summary>
        void RefreshSockets()
        {
            if (_socketRoot == null)
                return;
            int[] used = SocketsFor(_total);
            int lit = Mathf.Clamp(_total - _remaining, 0, used.Length);
            for (int i = 0; i < SocketCount; i++)
            {
                int order = System.Array.IndexOf(used, i);
                if (_socketPlugs[i] != null)
                    _socketPlugs[i].SetActive(order < 0);
                bool on = order >= 0 && order < lit;
                if (_socketOrbs[i] != null && _socketOrbs[i].gameObject.activeSelf != on)
                {
                    _socketOrbs[i].gameObject.SetActive(on);
                    if (on) _socketPop[i] = 1f;
                }
            }
        }

        void TickSockets()
        {
            if (_socketRoot == null)
                return;
            for (int i = 0; i < SocketCount; i++)
            {
                if (_socketOrbs[i] == null || !_socketOrbs[i].gameObject.activeSelf)
                    continue;
                _socketPop[i] = Mathf.MoveTowards(_socketPop[i], 0f, Dt() * 2.5f);
                float pulse = 1f + 0.06f * Mathf.Sin(Time.unscaledTime * 2.2f + i * 1.3f);
                _socketOrbs[i].localScale = _socketOrbScale[i] * (pulse + _socketPop[i] * 0.9f);
            }
        }

        // ─── 模型を割れ目で分ける ─────────────────────────────

        bool BuildFromModel(GameObject model, Vector2 size, Material breakMaterial, Material crackGlowMaterial, ref float thickness)
        {
            var filters = model.GetComponentsInChildren<MeshFilter>(true);
            MeshFilter mf = filters.Length == 1 ? filters[0] : null;
            Mesh src = mf != null ? mf.sharedMesh : null;
            var mr = mf != null ? mf.GetComponent<MeshRenderer>() : null;
            if (src == null || !src.isReadable || mr == null || mf.transform != model.transform)
                return BuildWholeModel(model, size, ref thickness);

            Bounds b = src.bounds;
            float sx = size.x / Mathf.Max(0.01f, b.size.x);
            float sy = size.y / Mathf.Max(0.01f, b.size.y);
            var scale = new Vector3(sx, sy, sx);
            var offset = new Vector3(-b.center.x * sx, -size.y * 0.5f - b.min.y * sy, -b.center.z * sx);
            thickness = b.size.z * sx;

            Material baseMat = breakMaterial != null ? breakMaterial : mr.sharedMaterial;
            _pieceMat = new Material(baseMat) { name = baseMat.name + " (door)" };
            _pieceMat.EnableKeyword("_EMISSION");
            _pieceMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            if (_pieceMat.HasProperty(EmissionId))
                _pieceMat.SetColor(EmissionId, Color.black);

            var root = new GameObject("DoorModel").transform;
            root.SetParent(transform, false);
            _slab = root;
            _pieces = Split(src, root, scale, offset, _pieceMat);

            // 割れ目の奥で光る板（扉の厚みの真ん中に 2 枚、表と裏向き）。破片が離れたすき間からだけ見える。
            if (crackGlowMaterial != null)
            {
                _glowMat = new Material(crackGlowMaterial);
                _glowPlanes = new Renderer[2];
                for (int i = 0; i < 2; i++)
                {
                    var q = new GameObject(i == 0 ? "CrackGlowFront" : "CrackGlowBack");
                    q.transform.SetParent(root, false);
                    q.transform.localPosition = Vector3.zero;
                    q.transform.localRotation = Quaternion.Euler(0f, i == 0 ? 180f : 0f, 0f);
                    q.transform.localScale = new Vector3(size.x * 0.97f, size.y * 0.97f, 1f);
                    q.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
                    var r = q.AddComponent<MeshRenderer>();
                    r.sharedMaterial = _glowMat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    r.enabled = false;
                    _glowPlanes[i] = r;
                }
            }
            _crackFront = MakeCrackLight("CrackLightFront", new Vector3(0f, 0f, thickness * 0.5f + 1.2f));
            _crackBack = MakeCrackLight("CrackLightBack", new Vector3(0f, 0f, -thickness * 0.5f - 1.2f));
            return true;
        }

        Light MakeCrackLight(string name, Vector3 local)
        {
            var g = new GameObject(name);
            g.transform.SetParent(transform, false);
            g.transform.localPosition = local;
            var l = g.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = CrackColor;
            l.range = 7f;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            l.enabled = false;
            return l;
        }

        /// <summary>分けられない模型（読み取り不可・複数メッシュ）: そのまま置いて、0 で沈める。</summary>
        bool BuildWholeModel(GameObject model, Vector2 size, ref float thickness)
        {
            var slab = Instantiate(model);
            slab.name = "DoorModel";
            foreach (var c in slab.GetComponentsInChildren<Collider>(true))
                DestroySafe(c);
            slab.transform.SetParent(transform, false);
            slab.transform.localPosition = Vector3.zero;
            slab.transform.localRotation = Quaternion.identity;
            slab.transform.localScale = Vector3.one;
            Bounds b = LocalBounds(slab.transform, transform);
            float sx = size.x / Mathf.Max(0.01f, b.size.x);
            float sy = size.y / Mathf.Max(0.01f, b.size.y);
            slab.transform.localScale = new Vector3(sx, sy, sx);
            slab.transform.localPosition = new Vector3(-b.center.x * sx, -size.y * 0.5f - b.min.y * sy, -b.center.z * sx);
            thickness = b.size.z * sx;
            _slab = slab.transform;
            return true;
        }

        const int PieceCount = 24;

        /// <summary>
        /// 模型の 1 点（模型の座標。幅 ±0.49・高さ 0〜0.94）が、どの破片に入るか。
        /// 線は正面の写真（Claude outputs/vault/door_front_ortho.png、1024px 四方）の割れ目をなぞったもの。
        /// 枠の梁と柱はひびの所で、石板は真ん中の縦の継ぎ目と円の縁で分ける。表と裏は同じ形なので x・y だけで決める。
        /// </summary>
        public static int PieceId(float x, float y)
        {
            float px = (0.5f - x) * 1024f;   // 写真の横（左が +x）
            float py = (0.97f - y) * 1024f;  // 写真の縦（上が 0）
            float jx = J(py), jy = J(px);

            if (py < 165f + jy * 0.6f)   // 上の梁
            {
                if (px < 180f) return 0;
                if (px < 250f - (py - 100f) * 0.15f + jx * 0.5f) return 1;
                if (px < 520f + (py - 100f) * 0.3f + jx * 0.5f) return 2;
                if (px < 735f - (py - 100f) * 0.4f + jx * 0.5f) return 3;
                if (px < 845f) return 4;
                return 5;
            }
            if (py > 862f + jy * 0.6f)   // 下の梁
            {
                if (px < 180f) return 6;
                if (px < 275f - (py - 930f) * 0.37f + jx * 0.5f) return 7;
                if (px < 512f + jx * 0.5f) return 8;
                if (px < 600f + (py - 930f) * 1.0f + jx * 0.5f) return 9;
                if (px < 845f) return 10;
                return 11;
            }
            if (px < 172f + jx * 0.4f)   // 左の柱
            {
                if (py < 450f + (px - 100f) * 0.17f + jy * 0.5f) return 12;
                if (py < 650f + jy * 0.5f) return 13;
                return 14;
            }
            if (px > 850f + jx * 0.4f)   // 右の柱
            {
                if (py < 400f - (px - 930f) * 0.2f + jy * 0.5f) return 15;
                if (py < 640f + jy * 0.5f) return 16;
                return 17;
            }
            // 石板: 縦の継ぎ目で左右、内側の円と外側。外側はさらに上下。
            float dx = px - 512f, dy = py - 525f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float a = Mathf.Atan2(dy, dx);
            bool left = px < 512f + J(py * 1.7f) * 0.6f;
            if (r < 215f + 10f * Mathf.Sin(a * 5f) + 6f * Mathf.Sin(a * 11f + 0.5f))
                return left ? 18 : 19;
            bool top = py < 525f + dx * (left ? -0.25f : 0.25f) + J(px * 1.3f) * 0.6f;
            return 20 + (left ? 0 : 2) + (top ? 0 : 1);
        }

        /// <summary>割れ目の線を少しぎざぎざにする。</summary>
        static float J(float a) => 8f * Mathf.Sin(a * 0.05f) + 5f * Mathf.Sin(a * 0.13f + 1f) + 3f * Mathf.Sin(a * 0.31f + 2f);

        static List<Piece> Split(Mesh src, Transform root, Vector3 scale, Vector3 offset, Material mat)
        {
            Vector3[] verts = src.vertices;
            Vector3[] normals = src.normals;
            Vector4[] tangents = src.tangents;
            Vector2[] uv = src.uv;
            bool hasN = normals != null && normals.Length == verts.Length;
            bool hasT = tangents != null && tangents.Length == verts.Length;
            bool hasUv = uv != null && uv.Length == verts.Length;

            var tris = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++)
                tris.AddRange(src.GetTriangles(s));

            var perPiece = new List<int>[PieceCount];
            for (int i = 0; i < PieceCount; i++)
                perPiece[i] = new List<int>();
            for (int t = 0; t + 2 < tris.Count; t += 3)
            {
                Vector3 c = (verts[tris[t]] + verts[tris[t + 1]] + verts[tris[t + 2]]) / 3f;
                perPiece[Mathf.Clamp(PieceId(c.x, c.y), 0, PieceCount - 1)].Add(t);
            }

            var inv = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
            var map = new int[verts.Length];
            var pieces = new List<Piece>(PieceCount);
            for (int p = 0; p < PieceCount; p++)
            {
                var list = perPiece[p];
                if (list.Count == 0)
                    continue;
                for (int i = 0; i < map.Length; i++)
                    map[i] = -1;
                var pv = new List<Vector3>();
                var pn = new List<Vector3>();
                var pt = new List<Vector4>();
                var pu = new List<Vector2>();
                var pi = new List<int>(list.Count * 3);
                Vector3 sum = Vector3.zero;
                foreach (int t in list)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        int vi = tris[t + k];
                        if (map[vi] < 0)
                        {
                            map[vi] = pv.Count;
                            Vector3 w = Vector3.Scale(verts[vi], scale) + offset;
                            pv.Add(w);
                            sum += w;
                            if (hasN) pn.Add(Vector3.Scale(normals[vi], inv).normalized);
                            if (hasT)
                            {
                                Vector4 tg = tangents[vi];
                                Vector3 t3 = Vector3.Scale(new Vector3(tg.x, tg.y, tg.z), scale).normalized;
                                pt.Add(new Vector4(t3.x, t3.y, t3.z, tg.w));
                            }
                            if (hasUv) pu.Add(uv[vi]);
                        }
                        pi.Add(map[vi]);
                    }
                }
                Vector3 center = sum / pv.Count;
                for (int i = 0; i < pv.Count; i++)
                    pv[i] -= center;

                var mesh = new Mesh { name = "VaultDoorPiece_" + p };
                if (pv.Count > 65000)
                    mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(pv);
                if (hasN) mesh.SetNormals(pn);
                if (hasT) mesh.SetTangents(pt);
                if (hasUv) mesh.SetUVs(0, pu);
                mesh.SetTriangles(pi, 0);
                mesh.RecalculateBounds();

                var go = new GameObject("Piece_" + p);
                go.transform.SetParent(root, false);
                go.transform.localPosition = center;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;

                Vector3 d = new Vector3(center.x, center.y, 0f);
                // 破片ごとの揺らぎ（毎回同じになるよう番号から）
                var rnd = new System.Random(7919 * (p + 1));
                pieces.Add(new Piece
                {
                    t = go.transform,
                    home = center,
                    dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.up,
                    jitter = new Vector3((float)rnd.NextDouble() * 2f - 1f, (float)rnd.NextDouble() * 2f - 1f, (float)rnd.NextDouble() * 2f - 1f),
                    radius = mesh.bounds.extents.magnitude,
                    pushZ = (float)rnd.NextDouble() * 2f - 1f,
                });
            }
            return pieces;
        }

        // ─── 松明が点いた ────────────────────────────────

        /// <summary>置けなかった松明の分だけ数字を減らす（宝物庫が置き直しても足りなかったとき）。0 になったら割れる。</summary>
        public void ReduceTorches(int n)
        {
            if (n <= 0 || _opening)
                return;
            _remaining = Mathf.Max(0, _remaining - n);
            _total = Mathf.Max(_remaining, _total - n);   // 置けなかった松明の穴は、栓で埋める
            Refresh();
            if (_remaining == 0 && _inFlight == 0)
                StartBreak(0.35f);
        }

        /// <summary>
        /// 松明が点いた: 光をそこから扉の数字へ飛ばし、着いたら 1 つ減らす。
        /// 最後の 1 本なら、世界を止めて扉が割れるまでを見せる（<see cref="VaultOpenCinematic"/>）。
        /// </summary>
        public void OnTorchLit(VaultTorch torch)
        {
            if (torch == null || _opening)
                return;
            bool last = _remaining - _inFlight <= 1;
            if (last && VaultOpenCinematic.TryPlay(this, torch))
                return;
            LaunchSpark(torch.HeadCenter, VaultTorch.SpellColor(torch.Wants), 0f, false, true);
        }

        /// <summary>
        /// 光の玉を <paramref name="from"/> から数字へ飛ばす。<paramref name="seconds"/> が 0 以下なら距離で決める。
        /// <paramref name="final"/> なら着いたときに残りを 0 にし、割るのは呼んだ側（演出）に任せる。
        /// </summary>
        public Transform LaunchSpark(Vector3 from, Color color, float seconds, bool final)
            => LaunchSpark(from, color, seconds, final, false);

        /// <param name="straight">まっすぐ飛ぶ（松明の光の線の先を走る。2026-11-06）。</param>
        public Transform LaunchSpark(Vector3 from, Color color, float seconds, bool final, bool straight)
        {
            var spark = new GameObject("VaultSpark");
            spark.transform.position = from;
            _inFlight++;
            StartCoroutine(CoFly(spark, from, color, seconds, final, straight));
            return spark.transform;
        }

        IEnumerator CoFly(GameObject spark, Vector3 from, Color color, float seconds, bool final, bool straight = false)
        {
            var l = spark.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = 5f;
            l.intensity = 4f;
            l.shadows = LightShadows.None;
            var trail = spark.AddComponent<TrailRenderer>();
            trail.time = 0.45f;
            trail.startWidth = 0.22f;
            trail.endWidth = 0f;
            trail.material = new Material(Shader.Find("Sprites/Default"));
            trail.startColor = new Color(color.r, color.g, color.b, 1f);
            trail.endColor = new Color(color.r, color.g, color.b, 0f);

            Vector3 to = NumeralPosition;
            float dist = Vector3.Distance(from, to);
            if (seconds <= 0f)
                seconds = Mathf.Clamp(dist / 18f, 0.6f, 2.2f);
            Vector3 mid = (from + to) * 0.5f + (straight ? Vector3.zero : Vector3.up * Mathf.Clamp(dist * 0.25f, 1.5f, 6f));
            for (float t = 0f; t < 1f; t += Dt() / seconds)
            {
                float e = t * t * (3f - 2f * t);
                Vector3 a = Vector3.Lerp(from, mid, e), b = Vector3.Lerp(mid, to, e);
                spark.transform.position = Vector3.Lerp(a, b, e);
                yield return null;
            }
            spark.transform.position = to;
            l.enabled = false;
            _inFlight = Mathf.Max(0, _inFlight - 1);

            _remaining = final ? 0 : Mathf.Max(0, _remaining - 1);
            _flash = 1.5f;
            Refresh();
            if (_remaining == 0 && !_opening && !final && !VaultOpenCinematic.IsPlaying)
                StartBreak(0.35f);

            // 尾を消す（時間が止まっていると TrailRenderer は自分では縮まないので、色で消す）
            trail.emitting = false;
            Color c0 = trail.startColor;
            for (float t = 0f; t < 0.35f; t += Dt())
            {
                float a = 1f - t / 0.35f;
                trail.startColor = new Color(c0.r, c0.g, c0.b, a);
                trail.endColor = new Color(c0.r, c0.g, c0.b, 0f);
                yield return null;
            }
            Destroy(spark);
        }

        /// <summary>割る（沈める）流れを始める。<paramref name="delay"/> 秒待ってから。</summary>
        public void StartBreak(float delay)
        {
            if (_opening)
                return;
            _opening = true;
            StartCoroutine(Breakable ? CoBreak(delay) : CoOpen(delay));
        }

        // ─── 割れて崩れる ───────────────────────────────

        IEnumerator CoBreak(float delay)
        {
            for (float t = 0f; t < delay; t += Dt())
                yield return null;
            for (float t = 0f; t < CrackSeconds; t += Dt())
            {
                PoseCrack(t / CrackSeconds);
                yield return null;
            }
            Burst();
            for (float t = 0f; t < FallSeconds; )
            {
                float dt = Mathf.Min(Dt(), 1f / 30f);
                StepFall(dt, t);
                t += dt;
                yield return null;
            }
            Finish();
        }

        /// <summary>割れ目が光って、破片が少しずつ離れる（k は 0〜1）。</summary>
        void PoseCrack(float k)
        {
            float e = k * k;
            float shake = 0.012f * k;
            float time = Time.unscaledTime;
            for (int i = 0; i < _pieces.Count; i++)
            {
                var p = _pieces[i];
                Vector3 off = p.home * (0.03f * e) + p.dir * (0.035f * e) + new Vector3(0f, 0f, p.pushZ * 0.04f * e);
                off += p.jitter * shake * Mathf.Sin(time * 47f + i * 1.7f);
                p.t.localPosition = p.home + off;
                p.t.localRotation = Quaternion.Euler(p.jitter * (2.5f * e));
            }
            SetGlow(k * k * 7f, CrackColor * (0.22f * e));
            if (_numeral != null)
            {
                Color c = _numeral.color;
                c.a = 1f - k;
                _numeral.color = c;
            }
            if (_glow != null)
                _glow.enabled = k < 0.6f;
        }

        void Burst()
        {
            HasBurst = true;
            if (_collider != null)
                _collider.enabled = false;
            if (_numeral != null)
                _numeral.gameObject.SetActive(false);
            if (_socketRoot != null)
                _socketRoot.gameObject.SetActive(false);
            if (_openClips != null && _openClips.Length > 0 && _openClips[0] != null && Application.isPlaying)
            {
                AudioClip clip = _openClips[Random.Range(0, _openClips.Length)];
                // 演出中はカメラが扉の前にいる（聞く位置はプレイヤーのまま）ので、2D で鳴らす
                if (VaultOpenCinematic.IsPlaying)
                    GameSfx.Play2D(clip, 1f);
                else
                    CombatOneShotAudio.PlayAtPoint(clip, transform.position, 1f, 0.75f, 0.85f);
            }
            for (int i = 0; i < _pieces.Count; i++)
            {
                var p = _pieces[i];
                var rnd = new System.Random(104729 * (i + 3));
                float R() => (float)rnd.NextDouble();
                // 外へ広がりながら、少し跳ね上がって、主に廊下の側（+Z）へ倒れ込む
                p.v = p.dir * Mathf.Lerp(1.2f, 3.0f, R()) + p.home * 0.5f
                    + new Vector3(0f, Mathf.Lerp(0.4f, 2.4f, R()), Mathf.Lerp(-0.8f, 2.2f, R()));
                p.w = new Vector3(R() * 2f - 1f, R() * 2f - 1f, R() * 2f - 1f) * Mathf.Lerp(60f, 260f, R());
            }
        }

        /// <summary>弾けたあと（tb は弾けてからの秒）。重力で落ち、床で跳ね、最後に小さくなって床へ消える。</summary>
        void StepFall(float dt, float tb)
        {
            float floor = -_size.y * 0.5f;
            float halfW = _size.x * 0.5f;
            float shrink = Mathf.Clamp01((tb - 1.45f) / (FallSeconds - 1.45f));
            float s = 1f - shrink * shrink;
            foreach (var p in _pieces)
            {
                p.v.y -= Gravity * dt;
                Vector3 pos = p.t.localPosition + p.v * dt;
                float rest = floor + p.radius * 0.3f * s;
                if (pos.y < rest)
                {
                    pos.y = rest;
                    if (p.v.y < 0f) p.v.y = -p.v.y * 0.25f;
                    p.v.x *= 0.6f;
                    p.v.z *= 0.6f;
                    p.w *= 0.55f;
                }
                // 出入口の両脇の壁を抜けない
                float lim = Mathf.Max(0f, halfW - p.radius * 0.35f);
                if (Mathf.Abs(pos.x) > lim)
                {
                    pos.x = Mathf.Sign(pos.x) * lim;
                    p.v.x *= -0.3f;
                }
                p.t.localPosition = pos;
                p.t.localRotation = Quaternion.Euler(p.w * dt) * p.t.localRotation;
                p.t.localScale = Vector3.one * Mathf.Max(0.001f, s);
            }
            // 弾けた瞬間に強く光って、すぐに引く
            float flash = Mathf.Clamp01(1f - tb / 0.5f);
            float stoneK = Mathf.Clamp01(1f - tb / 0.45f);   // 石の紫は早めに引く（2026-11-05 Play: 飛ぶ破片が薄紫一色に飛んで石に見えなかった）
            SetGlow(7f + 10f * flash * (1f - tb), CrackColor * (0.2f * stoneK * stoneK));
            if (_glowPlanes != null)
                foreach (var r in _glowPlanes)
                    if (r != null) r.enabled = tb < 0.12f;
            float li = 6f * flash * flash;
            if (_crackFront != null) _crackFront.intensity = li;
            if (_crackBack != null) _crackBack.intensity = li;
        }

        void Finish()
        {
            if (_collider != null)
                _collider.enabled = false;
            gameObject.SetActive(false);
        }

        void SetGlow(float glow, Color emission)
        {
            if (_glowMat != null)
            {
                Color c = CrackColor * Mathf.Max(0f, glow);
                c.a = 1f;
                if (_glowMat.HasProperty(BaseColorId)) _glowMat.SetColor(BaseColorId, c);
                if (_glowMat.HasProperty(ColorId)) _glowMat.SetColor(ColorId, c);
            }
            if (_glowPlanes != null)
                foreach (var r in _glowPlanes)
                    if (r != null) r.enabled = glow > 0.01f;
            if (_pieceMat != null && _pieceMat.HasProperty(EmissionId))
                _pieceMat.SetColor(EmissionId, emission);
            float li = Mathf.Clamp(glow, 0f, 7f);
            foreach (var l in new[] { _crackFront, _crackBack })
            {
                if (l == null) continue;
                l.enabled = li > 0.01f;
                l.intensity = li;
            }
        }

        /// <summary>
        /// 確かめ用（編集中の撮影）: 0 になったあとの <paramref name="seconds"/> 秒目の姿にする。
        /// 0〜<see cref="CrackSeconds"/> は割れ目が光る所、その先は弾けて崩れる所。
        /// </summary>
        public void DebugPoseBreak(float seconds)
        {
            if (!Breakable)
                return;
            if (seconds <= CrackSeconds)
            {
                PoseCrack(Mathf.Clamp01(seconds / CrackSeconds));
                return;
            }
            PoseCrack(1f);
            Burst();
            float tb = 0f, end = seconds - CrackSeconds;
            const float dt = 1f / 60f;
            while (tb < end)
            {
                float step = Mathf.Min(dt, end - tb);
                StepFall(step, tb);
                tb += step;
            }
        }

        /// <summary>分けられなかった扉（古い作り）: 床へ沈む。</summary>
        IEnumerator CoOpen(float delay)
        {
            for (float t = 0f; t < delay; t += Dt())
                yield return null;
            HasBurst = true;
            if (_openClips != null && _openClips.Length > 0 && _openClips[0] != null)
                CombatOneShotAudio.PlayAtPoint(_openClips[Random.Range(0, _openClips.Length)], transform.position, 1f, 0.8f, 0.9f);
            Vector3 start = transform.position;
            Vector3 end = start - Vector3.up * (_size.y + 0.1f);
            for (float t = 0f; t < 1f; t += Dt() / SinkSeconds)
            {
                float e = t * t;
                transform.position = Vector3.Lerp(start, end, e) + new Vector3(Mathf.Sin(Time.time * 60f) * 0.02f, 0f, 0f);
                yield return null;
            }
            transform.position = end;
            Finish();
        }

        void Update()
        {
            if (_opening)
                return;
            _flash = Mathf.MoveTowards(_flash, 0f, Dt() * 2f);
            if (_glow != null)
                _glow.intensity = 1.2f + 0.3f * Mathf.Sin(Time.unscaledTime * 1.8f) + _flash * 3f;
            if (_numeral != null)
                _numeral.color = Color.Lerp(_color, Color.white, Mathf.Clamp01(_flash * 0.6f));
            TickSockets();
        }

        void OnDestroy()
        {
            if (_pieces != null)
                foreach (var p in _pieces)
                    if (p.t != null)
                    {
                        var mf = p.t.GetComponent<MeshFilter>();
                        if (mf != null && mf.sharedMesh != null) DestroySafe(mf.sharedMesh);
                    }
            if (_pieceMat != null) DestroySafe(_pieceMat);
            if (_glowMat != null) DestroySafe(_glowMat);
            if (_socketPlugMat != null) DestroySafe(_socketPlugMat);
            if (_socketOrbMat != null) DestroySafe(_socketOrbMat);
        }

        void Refresh()
        {
            if (_numeral != null)
                _numeral.text = ToRoman(_remaining);
            RefreshSockets();
        }

        static void DestroySafe(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        static Bounds LocalBounds(Transform model, Transform space)
        {
            bool any = false;
            var b = new Bounds();
            foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null)
                    continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z);
                    Vector3 p = m.MultiplyPoint3x4(c);
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                    else b.Encapsulate(p);
                }
            }
            return any ? b : new Bounds(Vector3.zero, Vector3.one);
        }

        public static string ToRoman(int n)
        {
            switch (n)
            {
                case 0: return "";
                case 1: return "I";
                case 2: return "II";
                case 3: return "III";
                case 4: return "IV";
                case 5: return "V";
                default: return n.ToString();
            }
        }
    }
}
