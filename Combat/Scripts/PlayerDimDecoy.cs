using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// DIM DECOY — 入力のたびに「自分の形をしたホログラムの囮」をその場へ置く表示専用コンポーネント。
///
/// - 入力のたび（成功・失敗を問わず）に、その瞬間のポーズをホログラムとして1体だけ置く
/// - 当たらなければ判定猶予の間だけ立って、薄れて消える
/// - 敵の攻撃が当たった瞬間、<b>ホログラムが破片にばらけ</b>、その破片自身が渦を巻いて
///   中心へ吸い込まれる（＝吸収演出）。一部の破片は敵側から流れ込んでくる
///
/// 既存スクリプトは一切変更しない。<see cref="PlayerAbsorbState"/> の公開イベントだけを購読する。
/// Player に付けて使う。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(80)]
public sealed class PlayerDimDecoy : MonoBehaviour
{
    [Header("ホログラム")]
    [SerializeField]
    [Tooltip("未設定なら DIMAZE/Combat/DimDecoyHologram を自動で探す。")]
    Shader hologramShader;

    [SerializeField]
    [Tooltip("加算合成なので、暗い色を入れるとほぼ見えない。明度のある色を入れること。")]
    Color holoColor = new(0.70f, 0.84f, 0.92f, 1f);

    [SerializeField, Range(0f, 1f)]
    [Tooltip("立っている間の濃さ。はっきり見せたいので既定は高め。")]
    float standingAlpha = 0.9f;

    [SerializeField, Min(1f)]
    [Tooltip("走査線の密度（本/m）。上げるほど細かくなる。")]
    float scanDensity = 42f;

    [SerializeField, Range(0f, 1f)]
    [Tooltip("ちらつきの強さ。0 で完全に安定。")]
    float flickerAmount = 0.14f;

    [SerializeField, Range(0f, 4f)]
    [Tooltip("輪郭の縁光りの強さ。シルエットの立ち方が変わる。")]
    float rimStrength = 1.5f;

    [Header("設置と寿命")]
    [SerializeField]
    [Tooltip("ON: 表示時間に AbsorbWindowSeconds（判定猶予）をそのまま使う。判定が生きている間だけ囮が立つ。")]
    bool useLeadWindowAsHold = true;

    [SerializeField, Min(0.05f)]
    [Tooltip("useLeadWindowAsHold が OFF のときの表示時間（実時間）。")]
    float holdSecondsUnscaled = 0.5f;

    [SerializeField, Min(0.02f)]
    [Tooltip("当たらずに消えるときのフェード時間（実時間）。当たった場合はフェードしない。")]
    float fadeOutSecondsUnscaled = 0.14f;

    [Header("設置演出")]
    [SerializeField]
    [Tooltip("ON: 囮が下から組み上がる。OFF だとその場にポンと現れるだけで、"
        + "「スキルを撃った」に見えない。")]
    bool enableBuildUp = true;

    [SerializeField, Min(0.02f)]
    [Tooltip("組み上がりにかける秒数（実時間）。長いと設置が鈍く感じる。0.10〜0.20 が目安。")]
    float buildUpSecondsUnscaled = 0.26f;

    [SerializeField, Min(0.01f)]
    [Tooltip("組み上がり線の太さ（m）。太いほど柔らかい光になる。")]
    float buildEdgeThickness = 0.14f;

    [SerializeField, Range(0f, 12f)]
    [Tooltip("組み上がり線の明るさ。ここが設置の見せ場なので強めでよい。")]
    float buildEdgeGain = 6.5f;

    [SerializeField]
    [Tooltip("ON: 足元に輪が広がる。囮の位置がどこかを一目で伝える。")]
    bool enableSpawnRing = true;

    [SerializeField]
    [Tooltip("未設定なら DIMAZE/Combat/DimDecoyRing を自動で探す。"
        + "ビルドで剥がれるのを避けたいときは直接割り当てるか、"
        + "Graphics 設定の Always Included Shaders に入れておく。")]
    Shader ringShader;

    [SerializeField]
    [Tooltip("加算合成なので明度のある色を入れる。囮のホログラムと同系にする。")]
    Color ringColor = new(0.72f, 0.92f, 1f, 1f);

    [SerializeField, Range(1, 3)]
    [Tooltip("重ねる輪の数。2 にすると時間差で二重に広がって密度が出る。")]
    int ringCount = 2;

    [SerializeField, Min(0.2f)]
    [Tooltip("広がりきる半径（m）。プレイヤーの体幅より大きく取ると『置いた』感じになる。")]
    float ringMaxRadiusMeters = 2.4f;

    [SerializeField, Min(0.05f)]
    [Tooltip("1枚の輪が広がりきるまでの秒数（実時間）。")]
    float ringSecondsUnscaled = 0.7f;

    [SerializeField, Min(0.01f)]
    [Tooltip("2枚目以降を遅らせる秒数（実時間）。")]
    float ringDelaySecondsUnscaled = 0.12f;

    [SerializeField, Min(0f)]
    [Tooltip("床から浮かせる高さ（m）。0 だと床とチラついたり埋もれたりする。0.06〜0.12 が目安。")]
    float ringHeightOffset = 0.08f;

    [SerializeField]
    [Tooltip("ON: 真下へレイを飛ばして実際の床を探し、その上に輪を置く。"
        + "OFF だと囮のバウンズ下端を床とみなすので、"
        + "メッシュが床より下まで伸びている分だけ輪が埋まる。")]
    bool ringSnapToGround = true;

    [SerializeField]
    [Tooltip("床として拾うレイヤー。プレイヤー自身のレイヤーは外しておくと確実。")]
    LayerMask ringGroundMask = ~0;

    [SerializeField, Range(0.005f, 0.5f)]
    [Tooltip("輪の太さ（最大半径に対する比率）。細いと明るくても目に入らない。")]
    float ringThickness = 0.10f;

    [SerializeField, Range(0.005f, 0.5f)]
    [Tooltip("輪の縁のぼけ幅（最大半径に対する比率）。")]
    float ringSoftness = 0.12f;

    [SerializeField, Range(0f, 8f)]
    [Tooltip("輪の明るさ。加算合成なので、明るい床の上ではここを上げないと埋もれる。")]
    float ringCoreGain = 3.5f;

    [SerializeField, Range(0f, 0.9f)]
    [Tooltip("濃さを保ってから薄れ始める割合。0.35 なら『広がりきる手前まではっきり出る』。")]
    float ringHoldRatio = 0.35f;

    [Header("破砕・吸収")]
    [SerializeField]
    [Tooltip("任意。割り当てると破砕演出の代わりにこの Prefab を出す。位置=囮の中心／forward=敵→囮の向き。")]
    GameObject absorbVfxPrefab;

    [SerializeField, Min(0f)]
    [Tooltip("命中してから囮が砕けるまでの待ち（実時間）。"
        + " この間に敵のグリッチ（EnemyDimGlitch）を見せる。"
        + " 同時に出すと視線が割れて両方読めないので、順番に見せるための間。"
        + " 停止の長さ（PlayerDimDecoyImpactStop の Freeze Seconds）に合わせるのが基本。")]
    float shatterDelayUnscaled = 0.15f;

    [SerializeField, Min(0.1f)]
    [Tooltip("破砕から吸い込み終わりまでの長さ（実時間）。世界はスロー中なので実時間で回す。")]
    float absorbDurationUnscaled = 0.55f;

    [SerializeField, Range(4, 48)]
    [Tooltip("破片の数。多いほど細かく散るが、生成コストが上がる。")]
    int shardCount = 22;

    [SerializeField, Range(300, 6000)]
    [Tooltip("破片に使う三角形の総数の上限。元メッシュが重くても間引いてここに収める。")]
    int maxShardTriangles = 2400;

    [SerializeField, Min(0f)]
    [Tooltip("ばらける距離（m）。外へ弾けてから吸い込まれる。")]
    float burstDistance = 0.6f;

    [SerializeField, Range(0.05f, 0.6f)]
    [Tooltip("全体のうち「ばらける」に使う割合。残りが吸い込みに使われる。")]
    float burstRatio = 0.22f;

    [SerializeField, Range(0f, 3f)]
    [Tooltip("吸い込まれる間に中心の周りを何周するか。渦の強さ。")]
    float swirlTurns = 1.3f;

    [SerializeField, Range(0f, 1f)]
    [Tooltip("敵側から流れ込んでくる破片の割合。0 にすると囮の位置だけで完結する。")]
    float streamShardRatio = 0.35f;

    [SerializeField, Min(0f)]
    [Tooltip("破片自身の自転速度（度/秒）。")]
    float shardSpinDegreesPerSecond = 300f;

    [Header("吸収の終点")]
    [SerializeField]
    [Tooltip("ON: 破片が囮の中心で止まらず、最後にプレイヤー本体へ流れ込む。"
        + "『囮が受けた攻撃を自分が吸った』が画で繋がる。"
        + "OFF だと従来どおり囮の位置で完結する。")]
    bool absorbIntoPlayer = true;

    [SerializeField]
    [Tooltip("流れ込む先。未設定ならプレイヤーの足元＋Player Absorb Height を使う。"
        + "胸のボーンを入れると位置が正確になる。")]
    Transform playerAbsorbAnchor;

    [SerializeField, Min(0f)]
    [Tooltip("Player Absorb Anchor 未設定時の高さ（m）。胸のあたりを狙う。")]
    float playerAbsorbHeight = 1.15f;

    [SerializeField, Range(0f, 0.95f)]
    [Tooltip("吸収全体のうち、どこからプレイヤーへ向かい始めるか。"
        + "0.5 なら『前半は囮の位置で渦を巻き、後半で自分へ来る』。")]
    float playerHandoffStart = 0.5f;

    [SerializeField]
    [Tooltip("ON: 破片が届いた瞬間、プレイヤーの輪郭が一度光る。吸収の着地点になる。")]
    bool enablePlayerRimFlash = true;

    [SerializeField, Min(0.02f)]
    [Tooltip("輪郭が光ってから消えるまでの秒数（実時間）。")]
    float rimFlashSecondsUnscaled = 0.24f;

    [SerializeField, Range(1f, 1.2f)]
    [Tooltip("光る輪郭を本体より少しだけ大きくする倍率。1.0 だと本体と Z が競って点滅する。")]
    float rimFlashScale = 1.035f;

    [SerializeField, Range(0f, 4f)]
    [Tooltip("輪郭光りの強さ。囮より強くして『本体が受け取った』を目立たせる。")]
    float rimFlashRimStrength = 3.2f;

    [Header("デバッグ")]
    [SerializeField] bool enableDebugLog;

    // ── 内部状態 ──────────────────────────────────

    sealed class GhostPart
    {
        public GameObject Anchor;
        public Transform MeshTransform;
        public Mesh Mesh;
        public Material Material;
    }

    sealed class Shard
    {
        public GameObject Go;
        public Mesh Mesh;
        public Material Material;
        public Vector3 StartPos;
        public Vector3 BurstDir;
        public float BurstScale;
        public Vector3 SpinAxis;
        public float SpinSpeed;
        public bool IsStream;
        public Vector3 StreamStart;
        public float SwirlPhase;
    }

    readonly List<SkinnedMeshRenderer> skinnedSources = new();
    readonly List<GhostPart> ghostParts = new();
    readonly List<GhostPart> rimFlashParts = new();
    readonly List<GameObject> ringObjects = new();

    Coroutine ghostLifetimeRoutine;
    Coroutine shatterRoutine;
    Coroutine buildUpRoutine;
    Coroutine ringRoutine;
    Coroutine rimFlashRoutine;
    Vector3 ghostCenterWorld;
    bool ghostAlive;

    static Shader s_resolvedShader;
    static Shader s_resolvedRingShader;
    static Mesh s_ringQuad;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int ScanDensityId = Shader.PropertyToID("_ScanDensity");
    static readonly int FlickerAmountId = Shader.PropertyToID("_FlickerAmount");
    static readonly int RimStrengthId = Shader.PropertyToID("_RimStrength");
    static readonly int BuildProgressId = Shader.PropertyToID("_BuildProgress");
    static readonly int BuildMinYId = Shader.PropertyToID("_BuildMinY");
    static readonly int BuildMaxYId = Shader.PropertyToID("_BuildMaxY");
    static readonly int BuildEdgeId = Shader.PropertyToID("_BuildEdge");
    static readonly int BuildEdgeGainId = Shader.PropertyToID("_BuildEdgeGain");
    static readonly int RingRadiusId = Shader.PropertyToID("_Radius");
    static readonly int RingThicknessId = Shader.PropertyToID("_Thickness");
    static readonly int RingSoftnessId = Shader.PropertyToID("_Softness");
    static readonly int RingCoreGainId = Shader.PropertyToID("_CoreGain");

    void Awake()
    {
        CacheSkinnedSources();
    }

    void OnEnable()
    {
        PlayerAbsorbState.OnAbsorbWindowOpened += HandleAbsorbWindowOpened;
        PlayerAbsorbState.OnAbsorbSuccessWithDealer += HandleAbsorbSuccess;
    }

    void OnDisable()
    {
        PlayerAbsorbState.OnAbsorbWindowOpened -= HandleAbsorbWindowOpened;
        PlayerAbsorbState.OnAbsorbSuccessWithDealer -= HandleAbsorbSuccess;
        ClearGhostImmediate();
        ClearRimFlash();

        // 輪は片付けない。SkillGroundRing が自分の GameObject の上で自分を消すので、
        // このコンポーネントが無効になっても広がりきる。
        // 途中で消すと「出したのに消えた」が読めなくなる。
    }

    // ─────────────────────────────────────────────
    // 設置
    // ─────────────────────────────────────────────

    void HandleAbsorbWindowOpened()
    {
        // ドレインホール（手元から前方へ押し出す網）は「置いてきた自分」ではないので、
        // 人型のホログラムを出すと嘘の説明になる（DimDecoy_Redesign.md §4-3）。
        // 判定式は共通のまま、絵だけここで分岐させる。
        if (PlayerAbsorbState.ActiveCastSource == AbsorbCastSource.DrainHole)
        {
            ClearGhostImmediate();
            return;
        }

        // 連続入力では前の囮を引き継がない。常に最新の1体だけ。
        ClearGhostImmediate();
        CacheSkinnedSources();

        if (!SpawnGhost())
        {
            Log("囮を生成できなかった（SkinnedMeshRenderer が見つからない）。");
            return;
        }

        ghostCenterWorld = ResolveGhostCenter();
        ghostAlive = true;

        StartSpawnPresentation();

        float hold = useLeadWindowAsHold
            ? Mathf.Max(0.05f, PlayerAbsorbState.AbsorbWindowSeconds)
            : Mathf.Max(0.05f, holdSecondsUnscaled);

        ghostLifetimeRoutine = StartCoroutine(CoGhostLifetime(hold));
        Log($"DIM DECOY 設置。hold={hold:F2}s center={ghostCenterWorld}");
    }

    /// <summary>囮の中心。凍結された判定 Box があればそれを正にする（判定と絵をズラさない）。</summary>
    Vector3 ResolveGhostCenter()
    {
        if (PlayerAbsorbState.HasAbsorbBox)
        {
            Bounds snapshot = PlayerAbsorbState.AbsorbBoxBounds;
            if (snapshot.size.sqrMagnitude > 0f)
                return snapshot.center;
        }

        for (int i = 0; i < ghostParts.Count; i++)
        {
            Transform meshTransform = ghostParts[i]?.MeshTransform;
            if (meshTransform == null)
                continue;

            var renderer = meshTransform.GetComponent<Renderer>();
            if (renderer != null)
                return renderer.bounds.center;
        }

        return transform.position + Vector3.up;
    }

    IEnumerator CoGhostLifetime(float holdUnscaled)
    {
        float elapsed = 0f;
        while (elapsed < holdUnscaled && ghostAlive)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        if (!ghostAlive)
        {
            ghostLifetimeRoutine = null;
            yield break;
        }

        // 当たらなかった場合だけフェードで消える。
        float fade = Mathf.Max(0.02f, fadeOutSecondsUnscaled);
        float t = 0f;
        while (t < fade && ghostAlive)
        {
            t += Time.unscaledDeltaTime;
            SetGhostAlpha(standingAlpha * (1f - Mathf.Clamp01(t / fade)));
            yield return null;
        }

        ghostLifetimeRoutine = null;
        ClearGhostImmediate();
    }

    // ─────────────────────────────────────────────
    // 命中 → 破砕 → 吸収
    // ─────────────────────────────────────────────

    void HandleAbsorbSuccess(Transform dealerRoot)
    {
        // 囮が立っていないなら破砕するものが無い（ドレインホール で成立した場合など）。
        if (!ghostAlive)
            return;

        if (shatterRoutine != null)
            StopCoroutine(shatterRoutine);

        shatterRoutine = StartCoroutine(CoShatterAfterDelay(dealerRoot));
    }

    /// <summary>
    /// 敵のグリッチを先に見せてから囮を砕く。
    /// 同時に出すと視線が割れて両方読めないので、時間で分ける。
    /// 遅延中は囮を立たせたまま保持する（寿命フェードだけ止める）。
    /// </summary>
    IEnumerator CoShatterAfterDelay(Transform dealerRoot)
    {
        float delay = Mathf.Max(0f, shatterDelayUnscaled);

        if (delay > 0f && ghostAlive && ghostLifetimeRoutine != null)
        {
            StopCoroutine(ghostLifetimeRoutine);
            ghostLifetimeRoutine = null;
            SetGhostAlpha(standingAlpha);
        }

        float elapsed = 0f;
        while (elapsed < delay)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        shatterRoutine = null;
        Shatter(dealerRoot);
    }

    void Shatter(Transform dealerRoot)
    {
        Vector3 center = ghostAlive ? ghostCenterWorld : ResolveFallbackCenter();
        Vector3 from = ResolveDealerPosition(dealerRoot, center);

        if (absorbVfxPrefab != null)
        {
            Vector3 dir = center - from;
            Quaternion rot = dir.sqrMagnitude > 1e-4f
                ? Quaternion.LookRotation(dir.normalized, Vector3.up)
                : Quaternion.identity;

            GameObject instance = Instantiate(absorbVfxPrefab, center, rot);
            RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(instance, this);
            Destroy(instance, absorbDurationUnscaled + 2f);
            ClearGhostImmediate();
            Log("命中 → 差し替え Prefab で吸収演出。");
            return;
        }

        List<Shard> shards = BuildShards(center, from);

        // 破片を作り終えた瞬間に、囮の本体は消える。
        ClearGhostImmediate();

        if (shards.Count == 0)
        {
            Log("命中したが破片を作れなかった。");
            return;
        }

        StartCoroutine(CoAbsorb(shards, from, center));
        Log($"命中 → 破砕 {shards.Count} 片。from={from} to={center} dealer={dealerRoot?.name}");
    }

    Vector3 ResolveFallbackCenter()
    {
        if (PlayerAbsorbState.HasAbsorbBox)
        {
            Bounds snapshot = PlayerAbsorbState.AbsorbBoxBounds;
            if (snapshot.size.sqrMagnitude > 0f)
                return snapshot.center;
        }

        return transform.position + Vector3.up;
    }

    /// <summary>吸収の始点。dealer が取れない／遠すぎるときは向きだけ使う。</summary>
    Vector3 ResolveDealerPosition(Transform dealerRoot, Vector3 center)
    {
        if (dealerRoot == null)
            return center - transform.forward * 2.2f + Vector3.up * 0.5f;

        Vector3 pos = dealerRoot.position + Vector3.up;
        Vector3 delta = pos - center;
        float distance = delta.magnitude;

        // ダンジョン親などが渡ってきた場合の保険。
        if (distance > 20f || distance < 0.05f)
        {
            Vector3 dir = distance > 0.05f ? delta.normalized : -transform.forward;
            return center + dir * 2.5f;
        }

        return pos;
    }

    // ─────────────────────────────────────────────
    // 破片の生成
    // ─────────────────────────────────────────────

    List<Shard> BuildShards(Vector3 center, Vector3 enemyPos)
    {
        var result = new List<Shard>();
        if (!EnsureShader())
            return result;

        // 1) ワールド空間の三角形を集める（重いメッシュは間引く）
        var triangles = new List<(Vector3 a, Vector3 b, Vector3 c)>();
        int totalTriangles = 0;

        for (int i = 0; i < ghostParts.Count; i++)
        {
            GhostPart part = ghostParts[i];
            if (part?.Mesh == null || part.MeshTransform == null)
                continue;
            totalTriangles += part.Mesh.triangles.Length / 3;
        }

        if (totalTriangles <= 0)
            return result;

        int budget = Mathf.Max(64, maxShardTriangles);
        int stride = Mathf.Max(1, Mathf.CeilToInt(totalTriangles / (float)budget));

        for (int i = 0; i < ghostParts.Count; i++)
        {
            GhostPart part = ghostParts[i];
            if (part?.Mesh == null || part.MeshTransform == null)
                continue;

            Vector3[] vertices = part.Mesh.vertices;
            int[] indices = part.Mesh.triangles;
            Matrix4x4 toWorld = part.MeshTransform.localToWorldMatrix;

            for (int tri = 0; tri < indices.Length / 3; tri += stride)
            {
                int i0 = indices[tri * 3];
                int i1 = indices[tri * 3 + 1];
                int i2 = indices[tri * 3 + 2];

                triangles.Add((
                    toWorld.MultiplyPoint3x4(vertices[i0]),
                    toWorld.MultiplyPoint3x4(vertices[i1]),
                    toWorld.MultiplyPoint3x4(vertices[i2])));
            }
        }

        if (triangles.Count == 0)
            return result;

        // 2) 体の上から種を選び、最も近い種へ三角形を配る（＝空間的にまとまった破片になる）
        int shards = Mathf.Clamp(shardCount, 1, Mathf.Min(48, triangles.Count));
        var seeds = new Vector3[shards];
        for (int i = 0; i < shards; i++)
        {
            var t = triangles[(int)((i + 0.5f) / shards * triangles.Count) % triangles.Count];
            seeds[i] = (t.a + t.b + t.c) / 3f;
        }

        var buckets = new List<(Vector3 a, Vector3 b, Vector3 c)>[shards];
        for (int i = 0; i < shards; i++)
            buckets[i] = new List<(Vector3, Vector3, Vector3)>();

        for (int i = 0; i < triangles.Count; i++)
        {
            Vector3 centroid = (triangles[i].a + triangles[i].b + triangles[i].c) / 3f;

            int best = 0;
            float bestDistance = float.MaxValue;
            for (int s = 0; s < shards; s++)
            {
                float d = (seeds[s] - centroid).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = s;
                }
            }

            buckets[best].Add(triangles[i]);
        }

        // 3) 破片ごとに GameObject を作る
        int streamTarget = Mathf.RoundToInt(shards * Mathf.Clamp01(streamShardRatio));
        int streamMade = 0;

        for (int s = 0; s < shards; s++)
        {
            var bucket = buckets[s];
            if (bucket.Count == 0)
                continue;

            Vector3 pivot = Vector3.zero;
            for (int i = 0; i < bucket.Count; i++)
                pivot += (bucket[i].a + bucket[i].b + bucket[i].c) / 3f;
            pivot /= bucket.Count;

            var verts = new Vector3[bucket.Count * 3];
            var idx = new int[bucket.Count * 3];
            for (int i = 0; i < bucket.Count; i++)
            {
                verts[i * 3] = bucket[i].a - pivot;
                verts[i * 3 + 1] = bucket[i].b - pivot;
                verts[i * 3 + 2] = bucket[i].c - pivot;
                idx[i * 3] = i * 3;
                idx[i * 3 + 1] = i * 3 + 1;
                idx[i * 3 + 2] = i * 3 + 2;
            }

            var mesh = new Mesh { name = "DimDecoyShard" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(idx, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject($"DimDecoyShard_{s}");
            go.transform.position = pivot;
            RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(go, this);

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;

            var renderer = go.AddComponent<MeshRenderer>();
            Material material = CreateHoloMaterial(standingAlpha);
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            Vector3 outward = pivot - center;
            if (outward.sqrMagnitude < 1e-4f)
                outward = Random.onUnitSphere;
            outward.Normalize();

            bool isStream = streamMade < streamTarget;
            if (isStream)
                streamMade++;

            result.Add(new Shard
            {
                Go = go,
                Mesh = mesh,
                Material = material,
                StartPos = pivot,
                BurstDir = (outward + Random.onUnitSphere * 0.35f).normalized,
                BurstScale = Random.Range(0.65f, 1.35f),
                SpinAxis = Random.onUnitSphere,
                SpinSpeed = shardSpinDegreesPerSecond * Random.Range(0.5f, 1.5f),
                IsStream = isStream,
                StreamStart = Vector3.Lerp(pivot, enemyPos, Random.Range(0.55f, 1f))
                              + Random.insideUnitSphere * 0.35f,
                SwirlPhase = Random.Range(0.75f, 1.35f),
            });
        }

        return result;
    }

    // ─────────────────────────────────────────────
    // 吸収アニメーション
    // ─────────────────────────────────────────────

    IEnumerator CoAbsorb(List<Shard> shards, Vector3 from, Vector3 center)
    {
        float duration = Mathf.Max(0.1f, absorbDurationUnscaled);

        Vector3 axis = center - from;
        axis = axis.sqrMagnitude > 1e-4f ? axis.normalized : Vector3.up;

        float burst = Mathf.Clamp(burstRatio, 0.05f, 0.6f);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            float dt = Time.unscaledDeltaTime;
            elapsed += dt;
            float t = Mathf.Clamp01(elapsed / duration);

            // 吸い込み先。後半だけ囮の位置からプレイヤー本体へ移す。
            // 最初からプレイヤーを狙わせると「囮が砕けた」に見えず、ただ吸い寄せられただけになる。
            Vector3 sink = center;
            if (absorbIntoPlayer)
            {
                float handoff = Mathf.SmoothStep(
                    0f, 1f, Mathf.InverseLerp(Mathf.Clamp01(playerHandoffStart), 1f, t));
                sink = Vector3.Lerp(center, ResolveAbsorbPointWorld(), handoff);
            }

            for (int i = 0; i < shards.Count; i++)
            {
                Shard shard = shards[i];
                if (shard.Go == null)
                    continue;

                Vector3 position;
                if (shard.IsStream)
                {
                    // 敵側から中心へ流れ込む
                    float u = Mathf.SmoothStep(0f, 1f, t);
                    position = Vector3.Lerp(shard.StreamStart, sink, u);
                }
                else if (t < burst)
                {
                    // ばらける
                    float tb = t / burst;
                    float eased = 1f - (1f - tb) * (1f - tb);
                    position = shard.StartPos + shard.BurstDir * (burstDistance * shard.BurstScale * eased);
                }
                else
                {
                    // 吸い込まれる
                    float tb = (t - burst) / (1f - burst);
                    float eased = tb * tb;
                    Vector3 burstPos = shard.StartPos + shard.BurstDir * (burstDistance * shard.BurstScale);
                    position = Vector3.Lerp(burstPos, sink, eased);
                }

                // 中心まわりの渦
                Vector3 offset = position - sink;
                float angle = swirlTurns * 360f * t * shard.SwirlPhase;
                offset = Quaternion.AngleAxis(angle, axis) * offset;
                position = sink + offset;

                shard.Go.transform.position = position;
                shard.Go.transform.rotation *= Quaternion.AngleAxis(shard.SpinSpeed * dt, shard.SpinAxis);

                float scale = Mathf.Lerp(1f, 0.12f, t * t);
                shard.Go.transform.localScale = Vector3.one * scale;

                // 終盤で消える
                float alpha = standingAlpha * (1f - Mathf.Clamp01((t - 0.55f) / 0.45f));
                if (shard.Material != null)
                    shard.Material.SetFloat(AlphaId, alpha);
            }

            yield return null;
        }

        for (int i = 0; i < shards.Count; i++)
        {
            Shard shard = shards[i];
            if (shard.Material != null)
                Destroy(shard.Material);
            if (shard.Mesh != null)
                Destroy(shard.Mesh);
            if (shard.Go != null)
                Destroy(shard.Go);
        }

        if (absorbIntoPlayer && enablePlayerRimFlash)
            StartRimFlash();
    }

    // ─────────────────────────────────────────────
    // 囮そのものの生成・破棄
    // ─────────────────────────────────────────────

    bool SpawnGhost() =>
        SpawnGhostInto(ghostParts, detach: true, extraScale: 1f, alpha: standingAlpha, rimOverride: -1f);

    /// <summary>
    /// その瞬間のポーズを焼いてホログラムを作る。
    ///
    /// <paramref name="detach"/> を false にすると親から切り離さないので、
    /// プレイヤー本体に貼り付いたまま光る「リムフラッシュ」に使える。
    /// 囮（＝その場に置き去りにするもの）は true で呼ぶ。
    /// </summary>
    bool SpawnGhostInto(List<GhostPart> target, bool detach, float extraScale, float alpha, float rimOverride)
    {
        if (skinnedSources.Count == 0 || !EnsureShader())
            return false;

        bool spawnedAny = false;

        for (int i = 0; i < skinnedSources.Count; i++)
        {
            SkinnedMeshRenderer source = skinnedSources[i];
            if (source == null || source.sharedMesh == null)
                continue;

            var baked = new Mesh { name = source.sharedMesh.name + "_DimDecoy" };
            source.BakeMesh(baked, false);

            if (baked.vertexCount <= 0)
            {
                Destroy(baked);
                continue;
            }

            Bounds sourceBounds = source.bounds;
            Transform sourceTransform = source.transform;

            var anchor = new GameObject("DimDecoyAnchor");
            anchor.transform.SetParent(sourceTransform, false);
            anchor.transform.localPosition = Vector3.zero;
            anchor.transform.localRotation = Quaternion.identity;
            anchor.transform.localScale = Vector3.one;

            var meshObject = new GameObject("DimDecoyMesh");
            meshObject.transform.SetParent(anchor.transform, false);
            meshObject.transform.localPosition = Vector3.zero;
            meshObject.transform.localRotation = Quaternion.identity;
            meshObject.transform.localScale = Vector3.one;

            var filter = meshObject.AddComponent<MeshFilter>();
            filter.sharedMesh = baked;

            var renderer = meshObject.AddComponent<MeshRenderer>();
            Material material = CreateHoloMaterial(alpha, rimOverride);
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.renderingLayerMask = source.renderingLayerMask;

            FitAnchor(anchor, renderer, sourceBounds);

            if (extraScale > 1.0001f)
                anchor.transform.localScale *= extraScale;

            if (detach)
            {
                // 親から切り離してその場に固定する（プレイヤーが動いても囮は動かない）。
                anchor.transform.SetParent(null, true);
                RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(anchor, this);
            }

            target.Add(new GhostPart
            {
                Anchor = anchor,
                MeshTransform = meshObject.transform,
                Mesh = baked,
                Material = material,
            });
            spawnedAny = true;
        }

        return spawnedAny;
    }

    static void FitAnchor(GameObject anchor, Renderer renderer, Bounds sourceBounds)
    {
        float sourceMax = MaxComponent(sourceBounds.size);
        float ghostMax = MaxComponent(renderer.bounds.size);
        if (sourceMax > 0.01f && ghostMax > 0.01f)
        {
            float ratio = sourceMax / ghostMax;
            if (ratio < 0.8f || ratio > 1.25f)
                anchor.transform.localScale = Vector3.one * ratio;
        }

        Vector3 delta = sourceBounds.center - renderer.bounds.center;
        if (delta.sqrMagnitude > 1e-8f)
            anchor.transform.position += delta;
    }

    static float MaxComponent(Vector3 value) => Mathf.Max(value.x, Mathf.Max(value.y, value.z));

    void SetGhostAlpha(float alpha) => SetPartsAlpha(ghostParts, alpha);

    static void SetPartsAlpha(List<GhostPart> parts, float alpha)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            Material material = parts[i]?.Material;
            if (material != null)
                material.SetFloat(AlphaId, Mathf.Clamp01(alpha));
        }
    }

    void DestroyParts(List<GhostPart> parts)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            GhostPart part = parts[i];
            if (part == null)
                continue;

            if (part.Material != null)
                Destroy(part.Material);
            if (part.Mesh != null)
                Destroy(part.Mesh);
            if (part.Anchor != null)
                Destroy(part.Anchor);
        }

        parts.Clear();
    }

    void ClearGhostImmediate()
    {
        ghostAlive = false;

        // 保留中の破砕は捨てる（新しい入力・無効化で置き換わるため）。
        if (shatterRoutine != null)
        {
            StopCoroutine(shatterRoutine);
            shatterRoutine = null;
        }

        if (ghostLifetimeRoutine != null)
        {
            StopCoroutine(ghostLifetimeRoutine);
            ghostLifetimeRoutine = null;
        }

        if (buildUpRoutine != null)
        {
            StopCoroutine(buildUpRoutine);
            buildUpRoutine = null;
        }

        DestroyParts(ghostParts);
    }

    // ─────────────────────────────────────────────
    // 参照解決
    // ─────────────────────────────────────────────

    Material CreateHoloMaterial(float alpha) => CreateHoloMaterial(alpha, -1f);

    /// <param name="rimOverride">0 以上なら縁光りの強さを上書きする。負なら既定値。</param>
    Material CreateHoloMaterial(float alpha, float rimOverride)
    {
        var material = new Material(s_resolvedShader) { name = "DimDecoyHoloMat" };
        material.SetColor(BaseColorId, holoColor);
        material.SetFloat(AlphaId, Mathf.Clamp01(alpha));
        material.SetFloat(ScanDensityId, Mathf.Max(1f, scanDensity));
        material.SetFloat(FlickerAmountId, Mathf.Clamp01(flickerAmount));
        material.SetFloat(RimStrengthId, rimOverride >= 0f ? rimOverride : Mathf.Max(0f, rimStrength));
        material.SetFloat(BuildEdgeId, Mathf.Max(0.01f, buildEdgeThickness));
        material.SetFloat(BuildEdgeGainId, Mathf.Max(0f, buildEdgeGain));
        return material;
    }

    bool EnsureShader()
    {
        if (s_resolvedShader != null)
            return true;

        if (hologramShader != null)
        {
            s_resolvedShader = hologramShader;
            return true;
        }

        s_resolvedShader = Shader.Find("DIMAZE/Combat/DimDecoyHologram");
        if (s_resolvedShader != null)
            return true;

        Debug.LogError(
            $"[{nameof(PlayerDimDecoy)}] {name}: シェーダー 'DIMAZE/Combat/DimDecoyHologram' が見つかりません。" +
            " S_DimDecoyHologram.shader が Assets 内にあるか、Hologram Shader に直接割り当ててください。",
            this);
        return false;
    }

    void CacheSkinnedSources()
    {
        skinnedSources.Clear();

        Animator animator = this.GetComponentOrNull<Animator>() ?? GetComponentInChildren<Animator>(true);
        Transform searchRoot = animator != null ? animator.transform : transform;

        if (CollectSkinnedMeshes(searchRoot) == 0 && searchRoot != transform)
            CollectSkinnedMeshes(transform);
    }

    int CollectSkinnedMeshes(Transform searchRoot)
    {
        if (searchRoot == null)
            return 0;

        SkinnedMeshRenderer[] renderers = searchRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        int added = 0;
        for (int i = 0; i < renderers.Length; i++)
        {
            SkinnedMeshRenderer renderer = renderers[i];
            if (renderer == null || !renderer.enabled || renderer.sharedMesh == null)
                continue;
            if (renderer.GetComponentInParent<Canvas>(true) != null)
                continue;

            skinnedSources.Add(renderer);
            added++;
        }

        return added;
    }

    // ─────────────────────────────────────────────
    // 設置演出（組み上がり／足元の輪）
    // ─────────────────────────────────────────────

    /// <summary>囮を置いた直後の見せ場。組み上がりと輪を同時に走らせる。</summary>
    void StartSpawnPresentation()
    {
        if (!TryGetGhostWorldBounds(out Bounds bounds))
        {
            Log("設置演出を出せない（囮の Renderer が取れない）。");
            return;
        }

        Log($"設置演出。bounds=({bounds.min.y:F2}〜{bounds.max.y:F2}) "
            + $"buildUp={enableBuildUp} ring={enableSpawnRing}");

        if (enableBuildUp && buildUpSecondsUnscaled > 0.02f)
        {
            if (buildUpRoutine != null)
                StopCoroutine(buildUpRoutine);

            buildUpRoutine = StartCoroutine(CoBuildUp(bounds));
        }

        if (enableSpawnRing)
        {
            // 輪は共通部品（SkillGroundRing）に出した。他のスキルも同じ輪を使う ――
            // 「今、技が出た」という同じ意味なので、スキルごとに別の絵を作る理由が無い。
            // 見た目のつまみはこのコンポーネントの Inspector に残してあるので、
            // 囮だけ別の色・大きさにしたければここで変えられる。
            Vector3 foot = new(bounds.center.x, ResolveRingGroundY(bounds), bounds.center.z);
            SkillGroundRing.Play(this, foot, BuildRingSettings());
        }
    }

    /// <summary>Inspector の値を共通部品へ渡す形にまとめる。</summary>
    SkillGroundRing.Settings BuildRingSettings() => new()
    {
        Color = ringColor,
        Count = ringCount,
        MaxRadiusMeters = ringMaxRadiusMeters,
        SecondsUnscaled = ringSecondsUnscaled,
        DelaySecondsUnscaled = ringDelaySecondsUnscaled,
        HeightOffset = ringHeightOffset,

        // 床はこちらで既に探したあとなので、共通部品側では探し直さない。
        SnapToGround = false,
        GroundMask = ringGroundMask,
        Thickness = ringThickness,
        Softness = ringSoftness,
        CoreGain = ringCoreGain,
        HoldRatio = ringHoldRatio,
    };

    /// <summary>
    /// ワールド Y のしきい値を足元から頭まで走らせて、下から像を組み上げる。
    /// しきい値の位置には明るい線が乗るので、走査線が1本だけ上へ抜けて見える。
    /// </summary>
    IEnumerator CoBuildUp(Bounds bounds)
    {
        // 端で切れて見えないよう、上下に少しはみ出させる。
        float minY = bounds.min.y - 0.05f;
        float maxY = bounds.max.y + 0.05f;

        for (int i = 0; i < ghostParts.Count; i++)
        {
            Material material = ghostParts[i]?.Material;
            if (material == null)
                continue;

            material.SetFloat(BuildMinYId, minY);
            material.SetFloat(BuildMaxYId, maxY);
            material.SetFloat(BuildProgressId, 0f);
        }

        float duration = Mathf.Max(0.02f, buildUpSecondsUnscaled);
        float elapsed = 0f;

        while (elapsed < duration && ghostAlive)
        {
            elapsed += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(elapsed / duration);

            // 立ち上がりを速く、頭で少し詰まらせる（等速だと機械的に見える）。
            float eased = 1f - (1f - k) * (1f - k);

            for (int i = 0; i < ghostParts.Count; i++)
            {
                Material material = ghostParts[i]?.Material;
                if (material != null)
                    material.SetFloat(BuildProgressId, eased);
            }

            yield return null;
        }

        // 組み上がり終了。以後は通常の表示（線を消す）。
        for (int i = 0; i < ghostParts.Count; i++)
        {
            Material material = ghostParts[i]?.Material;
            if (material != null)
                material.SetFloat(BuildProgressId, 1f);
        }

        buildUpRoutine = null;
    }

    /// <summary>
    /// 輪を置く高さ。
    ///
    /// バウンズの下端は「メッシュが届いている一番下」であって床ではない。
    /// スカートや尻尾、あるいは単に厚めのバウンズがあるだけで床より下に潜るので、
    /// そのまま使うと輪が地面に埋まる。実際にレイを落として床を取る。
    /// </summary>
    float ResolveRingGroundY(Bounds bounds)
    {
        if (!ringSnapToGround)
            return bounds.min.y;

        Vector3 origin = new(bounds.center.x, bounds.max.y, bounds.center.z);
        float distance = (bounds.max.y - bounds.min.y) + 2f;

        RaycastHit[] hits = Physics.RaycastAll(
            origin, Vector3.down, distance, ringGroundMask, QueryTriggerInteraction.Ignore);

        // 一番高い床候補を採る。ただし足元より明らかに上のもの（机の天板など）は無視する。
        float ceiling = bounds.min.y + 0.4f;
        float best = float.NegativeInfinity;

        for (int i = 0; i < hits.Length; i++)
        {
            Collider collider = hits[i].collider;
            if (collider == null)
                continue;

            // 自分の当たり判定を床と間違えない。
            if (collider.transform == transform || collider.transform.IsChildOf(transform))
                continue;

            float y = hits[i].point.y;
            if (y <= ceiling && y > best)
                best = y;
        }

        if (best > float.NegativeInfinity)
            return best;

        Log("床が見つからなかった（空中設置など）。バウンズ下端に輪を置く。");
        return bounds.min.y;
    }






    // ─────────────────────────────────────────────
    // 吸収の着地（プレイヤーの輪郭光り）
    // ─────────────────────────────────────────────

    /// <summary>破片が最後に向かう点。胸のあたり。</summary>
    Vector3 ResolveAbsorbPointWorld()
    {
        if (playerAbsorbAnchor != null)
            return playerAbsorbAnchor.position;

        return transform.position + Vector3.up * Mathf.Max(0f, playerAbsorbHeight);
    }

    void StartRimFlash()
    {
        ClearRimFlash();
        rimFlashRoutine = StartCoroutine(CoRimFlash());
    }

    /// <summary>
    /// 本体の今のポーズをもう1体焼いて、少しだけ大きく被せてから消す。
    /// 縁光りを強めに振ってあるので、輪郭だけが一瞬光ったように見える。
    /// </summary>
    IEnumerator CoRimFlash()
    {
        CacheSkinnedSources();

        if (!SpawnGhostInto(
                rimFlashParts,
                detach: false,
                extraScale: Mathf.Max(1f, rimFlashScale),
                alpha: 1f,
                rimOverride: Mathf.Max(0f, rimFlashRimStrength)))
        {
            rimFlashRoutine = null;
            yield break;
        }

        // 組み上がりは使わない（本体は最初から全部見えている）。
        for (int i = 0; i < rimFlashParts.Count; i++)
        {
            Material material = rimFlashParts[i]?.Material;
            if (material != null)
                material.SetFloat(BuildProgressId, 1f);
        }

        float duration = Mathf.Max(0.02f, rimFlashSecondsUnscaled);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float k = 1f - Mathf.Clamp01(elapsed / duration);
            SetPartsAlpha(rimFlashParts, k * k);
            yield return null;
        }

        DestroyParts(rimFlashParts);
        rimFlashRoutine = null;
    }

    void ClearRimFlash()
    {
        if (rimFlashRoutine != null)
        {
            StopCoroutine(rimFlashRoutine);
            rimFlashRoutine = null;
        }

        DestroyParts(rimFlashParts);
    }

    /// <summary>今立っている囮のワールド境界。組み上がりの上下端と輪の位置に使う。</summary>
    bool TryGetGhostWorldBounds(out Bounds bounds)
    {
        bounds = default;
        bool found = false;

        for (int i = 0; i < ghostParts.Count; i++)
        {
            Transform meshTransform = ghostParts[i]?.MeshTransform;
            if (meshTransform == null)
                continue;

            var renderer = meshTransform.GetComponent<Renderer>();
            if (renderer == null)
                continue;

            if (!found)
            {
                bounds = renderer.bounds;
                found = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return found;
    }

    void Log(string message)
    {
        if (!enableDebugLog)
            return;

        Debug.Log($"[PlayerDimDecoy] {message}", this);
    }
}