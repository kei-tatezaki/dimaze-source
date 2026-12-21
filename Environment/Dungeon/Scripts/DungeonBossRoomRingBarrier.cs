using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonGen
{
    /// <summary>
    /// ボス部屋を囲む円形（リング状）のバリア。
    /// Unity には円筒コライダーが無いため、円周上に <see cref="BoxCollider"/> を等間隔で並べて近似する。
    /// <see cref="innerRadius"/> を 0 より大きくすると内周リングも作られ、ドーナツ型の部屋を表現できる。
    ///
    /// 開放中は全 Collider が <c>isTrigger = true</c> なのでプレイヤーはすり抜けて入室できる。
    /// <see cref="SetSealed"/>(true) で <c>isTrigger = false</c> に切り替わり、物理的な壁になる。
    /// 見た目は持たない（<see cref="debugVisualize"/> を有効にした時のみ半透明 Cube を出す）。
    /// </summary>
    /// <remarks>
    /// 想定する使い方は <see cref="DungeonBossRoomDirector"/> から。
    /// 単体で使う場合は <see cref="Build"/> → <see cref="SetSealed"/> の順に呼ぶ。
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class DungeonBossRoomRingBarrier : MonoBehaviour
    {
        /// <summary>分割数の下限。これ未満だと円と呼べる形にならない。</summary>
        const int MinSegments = 6;

        /// <summary>セグメント同士の隙間を潰すための弦長の割り増し率。</summary>
        const float ChordOverlap = 1.08f;

        [Header("リング形状")]
        [Tooltip("バリアの中心。未設定なら自分の Transform。")]
        [SerializeField] Transform center;

        [Tooltip("外周リングの半径（メートル）。部屋の外壁の内側に合わせる。")]
        [SerializeField, Min(0.5f)] float outerRadius = 20f;

        [Tooltip("内周リングの半径（メートル）。0 なら内周を作らない。ドーナツ型の穴（中央の柱・奈落）を囲みたい時に使う。")]
        [SerializeField, Min(0f)] float innerRadius = 0f;

        [Tooltip("円周の分割数。多いほど滑らかだが Collider が増える。24 前後が目安。")]
        [SerializeField, Range(MinSegments, 96)] int segments = 24;

        [Header("壁のサイズ")]
        [Tooltip("床から上方向の壁の高さ（メートル）。ボスのジャンプや吹き飛びを越えられない高さにする。")]
        [SerializeField, Min(0.5f)] float wallHeight = 8f;

        [Tooltip("壁の厚み（メートル）。薄すぎると高速移動時にすり抜けるため 0.5 以上を推奨。")]
        [SerializeField, Min(0.05f)] float wallThickness = 0.6f;

        [Tooltip("床より下へ壁を伸ばす量（メートル）。足元の隙間からのすり抜けを防ぐ。")]
        [SerializeField, Min(0f)] float skirtBelowFloor = 1.5f;

        [Header("NavMesh")]
        [Tooltip("封鎖中に NavMeshObstacle を有効化して敵の経路も塞ぐ。Collider だけでは NavMeshAgent は止まらない。")]
        [SerializeField] bool useNavMeshObstacle = true;

        [Tooltip("NavMeshObstacle で NavMesh をくり抜く（carving）。確実に塞げるが分割数が多いと重い。")]
        [SerializeField] bool carveNavMesh = true;

        [Header("動作")]
        [Tooltip("Awake でリングを自動生成する。Director から呼ぶ場合も有効のままで構わない（二重生成はしない）。")]
        [SerializeField] bool buildOnAwake = true;

        [Tooltip("生成直後から封鎖状態にする。通常は false（プレイヤーが入室できなくなるため）。")]
        [SerializeField] bool startSealed = false;

        [Header("デバッグ")]
        [Tooltip("実行中もバリアを半透明の箱で可視化する。位置合わせ用。")]
        [SerializeField] bool debugVisualize = false;

        [Tooltip("生成・封鎖のタイミングを Console に出す。")]
        [SerializeField] bool logLifecycle = false;

        readonly List<BoxCollider> segmentColliders = new List<BoxCollider>();
        readonly List<NavMeshObstacle> segmentObstacles = new List<NavMeshObstacle>();
        Transform generatedRoot;
        bool built;
        bool sealedNow;

        /// <summary>リングを生成済みか。</summary>
        public bool IsBuilt => built;

        /// <summary>封鎖中か（true なら Collider が壁として機能している）。</summary>
        public bool IsSealed => sealedNow;

        /// <summary>リングの中心（ワールド座標）。</summary>
        public Vector3 CenterPosition => center != null ? center.position : transform.position;

        /// <summary>外周リングの半径。</summary>
        public float OuterRadius => outerRadius;

        /// <summary>内周リングの半径（0 なら内周なし）。</summary>
        public float InnerRadius => innerRadius;

        /// <summary>生成された Collider の数。</summary>
        public int SegmentCount => segmentColliders.Count;

        void Awake()
        {
            if (!buildOnAwake)
                return;

            Build();
            SetSealed(startSealed);
        }

        void OnDestroy() => TearDown();

        /// <summary>
        /// リングを生成する。生成済みなら何もしない（多重呼び出しは無視）。
        /// 形状を変えた後に作り直したい場合は <see cref="TearDown"/> してから呼ぶ。
        /// </summary>
        [ContextMenu("バリアを生成")]
        public void Build()
        {
            if (built)
                return;

            EnsureGeneratedRoot();

            int usedSegments = Mathf.Max(MinSegments, segments);
            BuildRing(outerRadius, usedSegments, "Outer");

            if (innerRadius > 0.01f && innerRadius < outerRadius)
                BuildRing(innerRadius, usedSegments, "Inner");

            built = true;
            sealedNow = false;
            ApplySealState(false);

            if (logLifecycle)
            {
                Debug.Log(
                    $"[{nameof(DungeonBossRoomRingBarrier)}] リング生成 外周R={outerRadius:F1} 内周R={innerRadius:F1}"
                    + $" 分割={usedSegments} Collider数={segmentColliders.Count}",
                    this);
            }
        }

        /// <summary>生成済みのリングを破棄する。</summary>
        [ContextMenu("バリアを削除")]
        public void TearDown()
        {
            segmentColliders.Clear();
            segmentObstacles.Clear();

            if (generatedRoot != null)
            {
                if (Application.isPlaying)
                    Destroy(generatedRoot.gameObject);
                else
                    DestroyImmediate(generatedRoot.gameObject);
            }

            generatedRoot = null;
            built = false;
            sealedNow = false;
        }

        /// <summary>
        /// 封鎖状態を切り替える。
        /// true で <c>isTrigger = false</c>（＝物理的な壁）、false で <c>isTrigger = true</c>（＝すり抜け可）。
        /// </summary>
        public void SetSealed(bool isSealed)
        {
            if (!built)
                Build();

            if (sealedNow == isSealed)
                return;

            sealedNow = isSealed;
            ApplySealState(isSealed);

            if (logLifecycle)
                Debug.Log($"[{nameof(DungeonBossRoomRingBarrier)}] 封鎖={isSealed}", this);
        }

        /// <summary>
        /// ワールド座標がリングの内側（ドーナツの帯の上）にあるかを XZ 平面で判定する。
        /// 内周が設定されている場合、中央の穴の中は「外」として扱う。
        /// </summary>
        /// <param name="worldPos">判定する座標。</param>
        /// <param name="margin">内側に見なす余白。壁の厚み分を差し引きたい時に使う。</param>
        public bool IsInsideXZ(Vector3 worldPos, float margin = 0f)
        {
            Vector3 c = CenterPosition;
            float dx = worldPos.x - c.x;
            float dz = worldPos.z - c.z;
            float distSqr = (dx * dx) + (dz * dz);

            float outer = Mathf.Max(0f, outerRadius - margin);
            if (distSqr > outer * outer)
                return false;

            if (innerRadius > 0.01f)
            {
                float inner = innerRadius + margin;
                if (distSqr < inner * inner)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// ワールド座標をリングの内側へ押し戻す（Y はそのまま）。
        /// ノックバックでボスが壁の外へ飛ぶのを補正する用途を想定（Phase2 以降で使用）。
        /// </summary>
        /// <param name="worldPos">補正したい座標。</param>
        /// <param name="entityRadius">対象の半径。壁にめり込まないよう内側に寄せる量。</param>
        public Vector3 ClampToRing(Vector3 worldPos, float entityRadius = 0f)
        {
            Vector3 c = CenterPosition;
            Vector3 flat = new Vector3(worldPos.x - c.x, 0f, worldPos.z - c.z);
            float dist = flat.magnitude;

            // 中心ぴったりは方向が決まらないので +X 方向を仮の外向きとする。
            Vector3 dir = dist > 0.0001f ? flat / dist : Vector3.right;

            float maxDist = Mathf.Max(0f, outerRadius - entityRadius);
            float minDist = innerRadius > 0.01f ? innerRadius + entityRadius : 0f;

            // 帯が潰れている（半径設定が矛盾している）場合は中間に寄せる。
            if (minDist > maxDist)
                minDist = maxDist = (minDist + maxDist) * 0.5f;

            float clamped = Mathf.Clamp(dist, minDist, maxDist);
            Vector3 result = c + (dir * clamped);
            result.y = worldPos.y;
            return result;
        }

        void EnsureGeneratedRoot()
        {
            if (generatedRoot != null)
                return;

            var root = new GameObject("[Generated] RingBarrier");
            root.transform.SetParent(center != null ? center : transform, worldPositionStays: false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;
            generatedRoot = root.transform;
        }

        /// <summary>指定半径の円周上に壁セグメントを並べる。</summary>
        void BuildRing(float radius, int usedSegments, string label)
        {
            float totalHeight = wallHeight + skirtBelowFloor;
            float centerY = (wallHeight - skirtBelowFloor) * 0.5f;

            // 隣接セグメントの隙間を塞ぐため、弦長を少しだけ長く取る。
            float chord = 2f * radius * Mathf.Sin(Mathf.PI / usedSegments) * ChordOverlap;

            for (int i = 0; i < usedSegments; i++)
            {
                float angle = (Mathf.PI * 2f / usedSegments) * i;
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));

                var go = new GameObject($"{label}_Seg{i:00}");
                go.transform.SetParent(generatedRoot, worldPositionStays: false);
                go.transform.localPosition = (radial * radius) + new Vector3(0f, centerY, 0f);
                // forward を半径方向へ向けると right が接線方向になる。
                go.transform.localRotation = Quaternion.LookRotation(radial, Vector3.up);
                go.transform.localScale = Vector3.one;

                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(chord, totalHeight, wallThickness);
                box.center = Vector3.zero;
                box.isTrigger = true;
                segmentColliders.Add(box);

                if (useNavMeshObstacle)
                {
                    var obstacle = go.AddComponent<NavMeshObstacle>();
                    obstacle.shape = NavMeshObstacleShape.Box;
                    obstacle.size = box.size;
                    obstacle.center = Vector3.zero;
                    obstacle.carving = carveNavMesh;
                    obstacle.enabled = false;
                    segmentObstacles.Add(obstacle);
                }

                if (debugVisualize)
                    AttachDebugVisual(go.transform, box.size);
            }
        }

        void ApplySealState(bool isSealed)
        {
            for (int i = 0; i < segmentColliders.Count; i++)
            {
                BoxCollider box = segmentColliders[i];
                if (box != null)
                    box.isTrigger = !isSealed;
            }

            for (int i = 0; i < segmentObstacles.Count; i++)
            {
                NavMeshObstacle obstacle = segmentObstacles[i];
                if (obstacle != null)
                    obstacle.enabled = isSealed;
            }
        }

        /// <summary>位置合わせ用の半透明 Cube を子に付ける（Collider は持たせない）。</summary>
        void AttachDebugVisual(Transform parent, Vector3 size)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "DebugVisual";
            Collider cubeCollider = cube.GetComponent<Collider>();
            if (cubeCollider != null)
            {
                // ContextMenu からエディタ実行される場合があるので Destroy を使い分ける。
                if (Application.isPlaying)
                    Destroy(cubeCollider);
                else
                    DestroyImmediate(cubeCollider);
            }

            cube.transform.SetParent(parent, worldPositionStays: false);
            cube.transform.localPosition = Vector3.zero;
            cube.transform.localRotation = Quaternion.identity;
            cube.transform.localScale = size;
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (innerRadius >= outerRadius)
                innerRadius = Mathf.Max(0f, outerRadius - 1f);
        }

        void OnDrawGizmosSelected()
        {
            Vector3 c = center != null ? center.position : transform.position;

            Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.9f);
            DrawGizmoRing(c, outerRadius, 0f);
            DrawGizmoRing(c, outerRadius, wallHeight);

            if (innerRadius > 0.01f)
            {
                Gizmos.color = new Color(0.2f, 0.7f, 1f, 0.9f);
                DrawGizmoRing(c, innerRadius, 0f);
                DrawGizmoRing(c, innerRadius, wallHeight);
            }
        }

        void DrawGizmoRing(Vector3 c, float radius, float height)
        {
            int usedSegments = Mathf.Max(MinSegments, segments);
            Vector3 prev = Vector3.zero;

            for (int i = 0; i <= usedSegments; i++)
            {
                float angle = (Mathf.PI * 2f / usedSegments) * i;
                Vector3 point = c + new Vector3(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);

                if (i > 0)
                    Gizmos.DrawLine(prev, point);

                prev = point;
            }
        }
#endif
    }
}
