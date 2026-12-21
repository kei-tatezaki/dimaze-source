using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ドレインホールの判定 Box が、インスペクタの設定どおりに動いているかを実測する検証用コンポーネント。
///
/// <b>見た目より先にこれを通す。</b>
/// 渦の絵がどれだけ良くても、判定 Box が思ったところに無ければ技として成立しない。
/// 絵は判定の説明でしかないので、順番を逆にすると「絵は出ているのに当たらない」を
/// 延々と絵のせいにして追うことになる。
///
/// Player に付けて、キャストするたびに実測値をコンソールへ1回だけ出す。
/// 確認が済んだらコンポーネントごと外してよい。
///
/// 見ているのは4つ。
/// <list type="number">
/// <item><b>起点</b> ―― 手の位置から出ているか（体に食い込んでいないか）</item>
/// <item><b>到達距離</b> ―― Travel Distance Meters まで実際に届いているか</item>
/// <item><b>大きさ</b> ―― End Size まで実際に開いているか</item>
/// <item><b>AABB の膨らみ</b> ―― 判定に渡している箱が、狙った箱よりどれだけ大きいか</item>
/// </list>
///
/// 4 が本題。判定側（<see cref="PlayerAbsorbGeometry"/>）は <see cref="Bounds"/> ＝
/// ワールド軸沿いの箱しか扱えないので、斜めを向くと<b>狙った箱より大きい範囲で当たる</b>。
/// この倍率が実用に耐えるかどうかを、数字で見るためのもの。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(95)]   // スキル(70)の後、判定(100)の前
public sealed class DrainHoleBoxProbe : MonoBehaviour
{
    [Tooltip("キャストが終わるたびにコンソールへ実測値を出す。")]
    [SerializeField] bool logOnCastEnd = true;

    [Tooltip("毎フレームの生の値も出す。長いので、時間を引き伸ばして1回だけ見るとき用。")]
    [SerializeField] bool logEverySample;

    [Tooltip("Scene ビューに、狙った箱（青）と判定に渡している箱（白）を描く。")]
    [SerializeField] bool drawGizmos = true;

    [Header("Game ビューでの可視化")]
    [Tooltip("ON: 判定 Box のワイヤ枠を実行時に出す。Gizmo は Scene ビューにしか出ないので、"
        + " 実際に遊びながら判定の位置を見るにはこちらが要る。")]
    [SerializeField] bool showBoxInGameView = true;

    [Tooltip("枠の色。")]
    [SerializeField] Color boxWireColor = new(0.30f, 1f, 0.55f, 1f);

    [Tooltip("ON: 粗い足切り用の AABB も薄く出す。向き付き判定との差を目で見たいとき用。")]
    [SerializeField] bool alsoShowJudgeAabb;

    [SerializeField] Color aabbWireColor = new(1f, 1f, 1f, 0.35f);

    GameObject wireObject;
    GameObject aabbWireObject;
    Material wireMaterial;
    Material aabbWireMaterial;
    Mesh wireMesh;

    public struct Sample
    {
        public float ElapsedUnscaled;
        public Vector3 Center;
        public Vector3 Size;
        public Bounds Judge;
        public float Open01;
        public float ReachFromOrigin;
    }

    /// <summary>直近のキャストの全フレーム分。外部（エディタ拡張・自動テスト）から読む用。</summary>
    public static readonly List<Sample> LastCastSamples = new();

    /// <summary>直近のキャストの要約。読みやすい1行を組み立て済みで持つ。</summary>
    public static string LastSummary { get; private set; } = "(まだキャストしていない)";

    PlayerDrainHoleSkill skill;
    bool recording;
    float castStartedUnscaled;
    Vector3 originAtCast;
    Quaternion rotationAtCast;

    void Awake()
    {
        if (skill == null)
            skill = GetComponent<PlayerDrainHoleSkill>();
    }

    void OnEnable()
    {
        PlayerAbsorbState.OnAbsorbWindowOpened += HandleCastStarted;
    }

    void OnDisable()
    {
        PlayerAbsorbState.OnAbsorbWindowOpened -= HandleCastStarted;
        recording = false;
        DestroyWire();
    }

    // ─────────────────────────────────────────────
    // Game ビューでのワイヤ枠
    // ─────────────────────────────────────────────

    /// <summary>
    /// 箱の12辺を <see cref="MeshTopology.Lines"/> で描く。
    /// 面ではなく線なので、渦の絵と重ねても中が見える。
    /// </summary>
    void SyncWire()
    {
        bool want = showBoxInGameView && skill != null && skill.IsNetActive;

        if (!want)
        {
            if (wireObject != null) wireObject.SetActive(false);
            if (aabbWireObject != null) aabbWireObject.SetActive(false);
            return;
        }

        EnsureWire();

        wireObject.SetActive(true);
        wireObject.transform.SetPositionAndRotation(skill.CurrentBoxCenter, skill.CastRotation);
        wireObject.transform.localScale = skill.CurrentBoxSize;

        if (aabbWireObject != null)
        {
            aabbWireObject.SetActive(alsoShowJudgeAabb);
            if (alsoShowJudgeAabb)
            {
                Bounds judge = skill.CurrentJudgeBounds;
                aabbWireObject.transform.SetPositionAndRotation(judge.center, Quaternion.identity);
                aabbWireObject.transform.localScale = judge.size;
            }
        }
    }

    void EnsureWire()
    {
        if (wireMesh == null)
            wireMesh = BuildUnitWireBox();

        if (wireMaterial == null)
            wireMaterial = BuildWireMaterial(boxWireColor);

        if (wireObject == null)
        {
            wireObject = new GameObject("DrainHoleBoxWire");
            wireObject.AddComponent<MeshFilter>().sharedMesh = wireMesh;
            var r = wireObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = wireMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(wireObject, this);
        }

        if (alsoShowJudgeAabb && aabbWireObject == null)
        {
            if (aabbWireMaterial == null)
                aabbWireMaterial = BuildWireMaterial(aabbWireColor);

            aabbWireObject = new GameObject("DrainHoleJudgeAabbWire");
            aabbWireObject.AddComponent<MeshFilter>().sharedMesh = wireMesh;
            var r = aabbWireObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = aabbWireMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            RuntimeGeneratedGameObjectUtil.PrepareRuntimeHierarchyObject(aabbWireObject, this);
        }
    }

    static Material BuildWireMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Unlit/Color")
            ?? Shader.Find("Sprites/Default");
        if (shader == null)
            return null;

        var m = new Material(shader) { name = "DrainHoleWireMat" };
        m.SetColor("_BaseColor", color);
        m.color = color;

        // 壁の裏でも判定の位置が見えるようにしたいので、深度は書かない。
        m.SetFloat("_Surface", 1f);
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Overlay;
        return m;
    }

    /// <summary>1m 立方の12辺。スケールを掛けて使う。</summary>
    static Mesh BuildUnitWireBox()
    {
        var v = new Vector3[8];
        int i = 0;
        for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
                for (int z = -1; z <= 1; z += 2)
                    v[i++] = new Vector3(x, y, z) * 0.5f;

        // 頂点は (x,y,z) の符号をビットにした並び。1ビットだけ違う組が辺になる。
        var lines = new System.Collections.Generic.List<int>();
        for (int a = 0; a < 8; a++)
            for (int b = a + 1; b < 8; b++)
            {
                int diff = a ^ b;
                if (diff == 1 || diff == 2 || diff == 4)
                {
                    lines.Add(a);
                    lines.Add(b);
                }
            }

        var mesh = new Mesh { name = "DrainHoleWireBox" };
        mesh.SetVertices(v);
        mesh.SetIndices(lines.ToArray(), MeshTopology.Lines, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    void DestroyWire()
    {
        if (wireObject != null) Destroy(wireObject);
        if (aabbWireObject != null) Destroy(aabbWireObject);
        if (wireMaterial != null) Destroy(wireMaterial);
        if (aabbWireMaterial != null) Destroy(aabbWireMaterial);
        if (wireMesh != null) Destroy(wireMesh);

        wireObject = null;
        aabbWireObject = null;
        wireMaterial = null;
        aabbWireMaterial = null;
        wireMesh = null;
    }

    void HandleCastStarted()
    {
        if (skill == null || PlayerAbsorbState.ActiveCastSource != AbsorbCastSource.DrainHole)
            return;

        LastCastSamples.Clear();
        recording = true;
        castStartedUnscaled = Time.unscaledTime;
        originAtCast = skill.CastOriginWorld;
        rotationAtCast = skill.CastRotation;

        // 出た瞬間を必ず1件残す。
        // 寿命(0.5s)より長いフレーム落ちが挟まると、最初の LateUpdate では
        // もうキャストが終わっていてサンプル0件になる。
        Record();
    }

    void LateUpdate()
    {
        SyncWire();

        if (!recording || skill == null)
            return;

        if (!skill.IsNetActive)
        {
            recording = false;
            if (logOnCastEnd)
                ReportSummary();
            return;
        }

        Record();
    }

    void Record()
    {
        Vector3 center = skill.CurrentBoxCenter;
        Vector3 size = skill.CurrentBoxSize;
        Bounds judge = skill.CurrentJudgeBounds;

        // 起点から見て、押し出し方向へ何 m 進んだか（近い面の位置）。
        Vector3 forward = rotationAtCast * Vector3.forward;
        float reach = Vector3.Dot(center - originAtCast, forward) - size.z * 0.5f;

        var sample = new Sample
        {
            ElapsedUnscaled = Time.unscaledTime - castStartedUnscaled,
            Center = center,
            Size = size,
            Judge = judge,
            Open01 = skill.CurrentOpen01,
            ReachFromOrigin = reach,
        };
        LastCastSamples.Add(sample);

        if (logEverySample)
        {
            Debug.Log(
                $"[DrainHoleBoxProbe] t={sample.ElapsedUnscaled:F3} reach={reach:F3} "
                + $"size={size.x:F2}x{size.y:F2}x{size.z:F2} "
                + $"judge={judge.size.x:F2}x{judge.size.y:F2}x{judge.size.z:F2} open={sample.Open01:F2}");
        }
    }

    /// <summary>キャスト1回ぶんの実測をまとめて1回だけ出す。</summary>
    void ReportSummary()
    {
        if (LastCastSamples.Count == 0)
        {
            LastSummary = "サンプル0件（キャストが即終了した）";
            Debug.LogWarning("[DrainHoleBoxProbe] " + LastSummary, this);
            return;
        }

        Sample first = LastCastSamples[0];
        Sample last = LastCastSamples[LastCastSamples.Count - 1];

        float maxReach = 0f;
        Vector3 maxSize = Vector3.zero;
        float maxInflation = 1f;
        float maxInflationAt = 0f;

        for (int i = 0; i < LastCastSamples.Count; i++)
        {
            Sample s = LastCastSamples[i];
            if (s.ReachFromOrigin > maxReach)
                maxReach = s.ReachFromOrigin;

            maxSize = Vector3.Max(maxSize, s.Size);

            // 狙った箱の体積に対して、判定に渡している箱が何倍あるか。
            float aimed = Mathf.Max(1e-6f, s.Size.x * s.Size.y * s.Size.z);
            float judged = s.Judge.size.x * s.Judge.size.y * s.Judge.size.z;
            float ratio = judged / aimed;
            if (ratio > maxInflation)
            {
                maxInflation = ratio;
                maxInflationAt = s.ElapsedUnscaled;
            }
        }

        // 起点が手元から離れすぎていないか（体に食い込む／浮くの検出）。
        float originToHand = Vector3.Distance(first.Center, originAtCast);

        Vector3 aim = rotationAtCast * Vector3.forward;
        float pitch = Mathf.Asin(Mathf.Clamp(aim.y, -1f, 1f)) * Mathf.Rad2Deg;

        LastSummary =
            $"samples={LastCastSamples.Count} 実測時間={last.ElapsedUnscaled:F2}s ピッチ={pitch:F1}° / "
            + $"到達 {maxReach:F2}m (設定 {skill.TravelDistanceMeters:F2}m) / "
            + $"開始サイズ {first.Size.x:F2}x{first.Size.y:F2}x{first.Size.z:F2} "
            + $"(設定 {skill.StartSize.x:F2}x{skill.StartSize.y:F2}x{skill.StartSize.z:F2}) / "
            + $"最大サイズ {maxSize.x:F2}x{maxSize.y:F2}x{maxSize.z:F2} "
            + $"(設定 {skill.EndSize.x:F2}x{skill.EndSize.y:F2}x{skill.EndSize.z:F2}) / "
            + $"AABB膨らみ 最大 {maxInflation:F2}倍 (t={maxInflationAt:F2}s) "
            + $"向き付き判定={(PlayerAbsorbState.HasOrientedCastBox ? "有効" : "無効")} / "
            + $"起点ズレ {originToHand:F2}m";

        Debug.Log("[DrainHoleBoxProbe] " + LastSummary, this);

        // AABB が膨らむこと自体は問題ない。粗い足切りにしか使っていないので、
        // 最終判断は向き付きの箱がやる。ここが false なら向きが渡っていない＝膨らんだまま当たる。
        if (!PlayerAbsorbState.HasOrientedCastBox && maxInflation > 1.5f)
        {
            Debug.LogWarning(
                $"[DrainHoleBoxProbe] 向き付きの判定 Box が渡っていないのに、"
                + $" AABB が狙った箱の {maxInflation:F2} 倍ある。"
                + " このままだと渦に入っていない攻撃でも成立する。"
                + " PlayerDrainHoleSkill が UpdateExternalCastBox を呼んでいるか確認すること。", this);
        }
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || !Application.isPlaying || skill == null || !skill.IsNetActive)
            return;

        // 狙った箱（向きを持っている）
        Gizmos.color = new Color(0.35f, 0.95f, 1f, 0.9f);
        Gizmos.matrix = Matrix4x4.TRS(skill.CurrentBoxCenter, skill.CastRotation, Vector3.one);
        Gizmos.DrawWireCube(Vector3.zero, skill.CurrentBoxSize);
        Gizmos.matrix = Matrix4x4.identity;

        // 実際に判定へ渡している箱
        Bounds judge = skill.CurrentJudgeBounds;
        Gizmos.color = new Color(1f, 1f, 1f, 0.35f);
        Gizmos.DrawWireCube(judge.center, judge.size);
    }
}
