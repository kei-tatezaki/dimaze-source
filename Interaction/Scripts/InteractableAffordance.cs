using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 「これは触れる」を、どの物でも同じ見せ方にする（2026-11-17）。
/// </summary>
/// <remarks>
/// 決まりごと（本人と決めた。調べた内容は claude/interactable_affordance_1117.md）:
///   1. 遠く: 物の上に真鍮のひし形（◆）が小さく浮く。HUD の「目的 ◆」と同じ形。触れない物には絶対に出さない
///   2. 近く（調べるキーが効く）: ひし形は消え、物のふちを真鍮色の線で囲み、物のすぐ上に「キー＋名前」を出す
///   3. 色は真鍮だけ。紫は魔力、赤は危険のために空けておく
/// 付け方: <see cref="IWorldInteractable"/> と同じ GameObject に付ける。足元の縁（<see cref="WorldInteractableFloorFrame"/>）があれば一緒に光らせる。
/// </remarks>
[DisallowMultipleComponent]
public sealed class InteractableAffordance : MonoBehaviour
{
    const string MarkName = "TouchMark";
    const string OutlineName = "TouchOutline";
    const string FloorFrameName = "FloorFrame";
    // この物の上に浮かべる表示（要る素材の模型など）。見た目として数えない
    const string OverlayRootName = "CostDisplay";
    static readonly int WidthId = Shader.PropertyToID("_Width");

    static readonly Dictionary<IWorldInteractable, InteractableAffordance> ByTarget = new();
    static readonly Dictionary<Mesh, Mesh> SmoothedMeshes = new();
    static IWorldInteractable s_focused;
    static InteractableAffordance s_focusedAffordance;
    static Sprite s_markSprite;
    static Material s_outlineFallback;
    static Transform s_player;
    static float s_nextPlayerSearch;

    [Header("表示の位置")]
    [Tooltip("ON: 見た目（子の Renderer）のてっぺんから少し上に出す。OFF: 下の Prompt Offset を使う")]
    [SerializeField] bool autoAnchor = true;
    [Tooltip("自動の時: てっぺんからの高さ（m）。手動の時: この物からの位置")]
    [SerializeField] Vector3 promptOffset = new(0f, 0.4f, 0f);
    [Tooltip("自動の時に、足元からこれより高くはしない（m）")]
    [SerializeField, Min(0.5f)] float maxAnchorHeight = 3.0f;
    [Tooltip("見た目の根。空ならこの物")]
    [SerializeField] Transform visualRoot;
    [Tooltip("見た目として数えない子（壁の穴など、この物の上に付いているが本体ではない物）")]
    [SerializeField] Transform[] ignoreRoots;

    [Header("遠くの印（◆）")]
    [SerializeField] bool showMark = true;
    [SerializeField, Min(1f)] float showDistance = 16f;
    [SerializeField, Min(0.1f)] float fadeBand = 3f;
    [SerializeField, Min(0.05f)] float markSize = 0.36f;
    [SerializeField] Color markColor = new(1f, 0.8f, 0.46f, 0.95f);

    [Header("近くの線")]
    [SerializeField] bool outline = true;
    [SerializeField] Material outlineMaterial;
    [SerializeField, Min(0f)] float outlineWidth = 2.6f;
    [Tooltip("触れるようになった瞬間に、線を一度だけ太くする分")]
    [SerializeField, Min(0f)] float enterPulse = 2.2f;

    IWorldInteractable target;
    Behaviour targetBehaviour;
    WorldInteractableFloorFrame floorFrame;
    Transform mark;
    SpriteRenderer markRenderer;
    readonly List<MeshRenderer> outlineRenderers = new();
    MaterialPropertyBlock block;
    int visualSignature = int.MinValue;
    Vector3 anchorLocal;
    float nextAnchorRefresh;
    float markAlpha;
    float focus;
    float pulse;
    bool wasFocused;

    public static void SetFocused(IWorldInteractable focused)
    {
        if (ReferenceEquals(s_focused, focused))
            return;
        s_focused = focused;
        TryGet(focused, out s_focusedAffordance);
    }

    public static bool TryGet(IWorldInteractable t, out InteractableAffordance affordance)
    {
        affordance = null;
        if (t == null)
            return false;
        if (ByTarget.TryGetValue(t, out affordance) && affordance != null)
            return true;
        // 同じ設備にぶら下がる別の操作（「直す」など）は、親の見せ方を借りる
        if (t is Component c && c != null)
            affordance = c.GetComponentInParent<InteractableAffordance>();
        return affordance != null;
    }

    /// <summary>キーと名前を出す場所（物のすぐ上）。</summary>
    public Vector3 PromptWorldPosition => transform.TransformPoint(anchorLocal);

    /// <summary>ふちの線のマテリアルを後から渡す（コードで付けた時）。</summary>
    public void SetOutlineMaterial(Material material)
    {
        if (material != null)
            outlineMaterial = material;
    }

    /// <summary>遠くの印（◆）を出すか。値段など別の物が印の役目をする時は消す。</summary>
    public void SetMarkVisible(bool visible) => showMark = visible;

    /// <summary>コードから付ける時に呼ぶ。</summary>
    public void Configure(bool useAutoAnchor, Vector3 offset, Transform visuals, bool useOutline)
    {
        autoAnchor = useAutoAnchor;
        promptOffset = offset;
        visualRoot = visuals;
        outline = useOutline;
        visualSignature = int.MinValue;
        nextAnchorRefresh = 0f;
    }

    void OnEnable()
    {
        target = GetComponent<IWorldInteractable>();
        targetBehaviour = target as Behaviour;
        floorFrame = GetComponent<WorldInteractableFloorFrame>();
        if (target != null)
            ByTarget[target] = this;
        anchorLocal = autoAnchor ? new Vector3(0f, 1.6f, 0f) : promptOffset;
        nextAnchorRefresh = 0f;
    }

    void OnDisable()
    {
        if (target != null && ByTarget.TryGetValue(target, out var mine) && mine == this)
            ByTarget.Remove(target);
        if (s_focusedAffordance == this)
        {
            s_focused = null;
            s_focusedAffordance = null;
        }
        if (markRenderer != null)
            markRenderer.enabled = false;
        SetOutlineEnabled(false);
        focus = 0f;
        markAlpha = 0f;
    }

    void LateUpdate()
    {
        Transform player = ResolvePlayer();
        Camera cam = Camera.main;
        bool usable = target != null && player != null && cam != null
            && (targetBehaviour == null || targetBehaviour.isActiveAndEnabled);

        if (Time.unscaledTime >= nextAnchorRefresh)
        {
            nextAnchorRefresh = Time.unscaledTime + 0.5f;
            RefreshAnchor();
            // 見た目を入れ替える仕組み（区画の段階など）が子を消すと、足元の縁も一緒に消える。無ければ敷き直す
            if (floorFrame != null && floorFrame.isActiveAndEnabled && transform.Find(FloorFrameName) == null)
                floorFrame.Rebuild();
        }

        bool focused = usable && s_focusedAffordance == this;
        float dt = Time.unscaledDeltaTime;

        // ── 遠くの印
        float markTarget = 0f;
        Vector3 anchor = PromptWorldPosition;
        if (usable && !focused && showMark)
        {
            float d = Vector3.Distance(player.position, anchor);
            markTarget = 1f - Mathf.Clamp01((d - (showDistance - fadeBand)) / Mathf.Max(0.01f, fadeBand));
        }
        markAlpha = Mathf.MoveTowards(markAlpha, markTarget, dt * 5f);
        UpdateMark(cam, anchor);

        // ── 近くの線
        if (focused && !wasFocused)
            pulse = 1f;
        wasFocused = focused;
        focus = Mathf.MoveTowards(focus, focused ? 1f : 0f, dt * 9f);
        pulse = Mathf.MoveTowards(pulse, 0f, dt * 3.5f);
        UpdateOutline();

        // ── 足元の縁
        if (floorFrame != null && usable)
        {
            float dist = Mathf.Sqrt(Mathf.Max(0f, target.GetDistanceSqr(player)));
            floorFrame.SetPlayerState(target.IsAvailable(player), dist);
        }
    }

    static Transform ResolvePlayer()
    {
        if (s_player != null && s_player.gameObject.activeInHierarchy)
            return s_player;
        if (Time.unscaledTime < s_nextPlayerSearch)
            return null;
        s_nextPlayerSearch = Time.unscaledTime + 0.5f;
        GameObject go = GameObject.FindGameObjectWithTag("Player");
        s_player = go != null ? go.transform : null;
        return s_player;
    }

    Transform VisualRoot => visualRoot != null ? visualRoot : transform;

    int ComputeSignature()
    {
        Transform root = VisualRoot;
        int sig = root.childCount;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform c = root.GetChild(i);
            if (c.name == MarkName || c.name == FloorFrameName || c.name == OverlayRootName)
                continue;
            sig = unchecked(sig * 31 + c.GetInstanceID() + (c.gameObject.activeSelf ? 1 : 0));
        }
        return sig;
    }

    void RefreshAnchor()
    {
        int sig = ComputeSignature();
        bool changed = sig != visualSignature;
        if (changed)
        {
            visualSignature = sig;
            DestroyOutline();
        }

        if (!autoAnchor)
        {
            anchorLocal = promptOffset;
            return;
        }
        if (!changed)
            return;

        bool any = false;
        Bounds bounds = default;
        foreach (Renderer r in VisualRoot.GetComponentsInChildren<Renderer>(false))
        {
            if (!IsVisualRenderer(r))
                continue;
            if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }

        if (!any)
        {
            anchorLocal = new Vector3(0f, 1.6f, 0f) + promptOffset;
            return;
        }

        float top = Mathf.Min(bounds.max.y, transform.position.y + maxAnchorHeight);
        Vector3 world = new Vector3(bounds.center.x, top, bounds.center.z);
        anchorLocal = transform.InverseTransformPoint(world) + promptOffset;
    }

    bool IsVisualRenderer(Renderer r)
    {
        if (r == null || !r.enabled)
            return false;
        if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer))
            return false;
        string n = r.gameObject.name;
        if (n == OutlineName || n == FloorFrameName || n == MarkName)
            return false;
        // 子に別の「触れる物」（台に並んだ品など）がある時、その見た目は数えない
        if (r.GetComponentInParent<InteractableAffordance>() != this)
            return false;
        Transform overlay = transform.Find(OverlayRootName);
        if (overlay != null && r.transform.IsChildOf(overlay))
            return false;
        if (ignoreRoots != null)
            for (int i = 0; i < ignoreRoots.Length; i++)
                if (ignoreRoots[i] != null && r.transform.IsChildOf(ignoreRoots[i]))
                    return false;
        Material m = r.sharedMaterial;
        return m == null || m.renderQueue < 2500;
    }

    // ───────────────────────── 遠くの印（◆）

    void UpdateMark(Camera cam, Vector3 anchor)
    {
        if (markAlpha <= 0.002f)
        {
            if (markRenderer != null && markRenderer.enabled)
                markRenderer.enabled = false;
            return;
        }

        if (mark == null)
        {
            var go = new GameObject(MarkName) { hideFlags = HideFlags.DontSave };
            mark = go.transform;
            mark.SetParent(transform, false);
            markRenderer = go.AddComponent<SpriteRenderer>();
            markRenderer.sprite = MarkSprite();
            markRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            markRenderer.receiveShadows = false;
            markRenderer.sortingOrder = 20;
        }

        if (!markRenderer.enabled)
            markRenderer.enabled = true;

        float t = Time.unscaledTime;
        float bob = Mathf.Sin(t * 1.7f + transform.position.x) * 0.045f;
        mark.position = anchor + Vector3.up * (0.12f + bob);
        mark.rotation = cam.transform.rotation;
        // 親の拡大に引っぱられないよう、世界での大きさをそろえる
        Vector3 ls = transform.lossyScale;
        float breathe = 1f + Mathf.Sin(t * 2.3f) * 0.05f;
        mark.localScale = new Vector3(
            markSize * breathe / Mathf.Max(0.0001f, Mathf.Abs(ls.x)),
            markSize * breathe / Mathf.Max(0.0001f, Mathf.Abs(ls.y)),
            markSize * breathe / Mathf.Max(0.0001f, Mathf.Abs(ls.z)));
        Color c = markColor;
        c.a *= markAlpha;
        markRenderer.color = c;
    }

    /// <summary>真鍮のひし形。外の枠・暗い中身・真ん中の点。128px をコードで描く（1 ユニット = 1 枚）。</summary>
    static Sprite MarkSprite()
    {
        if (s_markSprite != null)
            return s_markSprite;

        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "TouchMark",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
        };
        var px = new Color32[size * size];
        const float aa = 0.035f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * 2f - 1f;
                float v = (y + 0.5f) / size * 2f - 1f;
                float d = Mathf.Abs(u) + Mathf.Abs(v);

                float ring = Smooth(0.60f - aa, 0.60f + aa, d) * (1f - Smooth(0.80f - aa, 0.80f + aa, d));
                float fill = 1f - Smooth(0.60f - aa, 0.60f + aa, d);
                float dot = 1f - Smooth(0.20f - aa, 0.20f + aa, d);
                float halo = (1f - Smooth(0.80f, 1.0f, d)) * Smooth(0.78f, 0.82f, d) * 0.28f;

                // 白で描いて、色は SpriteRenderer.color で掛ける。中身だけ暗くする
                float bright = Mathf.Clamp01(ring + dot);
                float lum = Mathf.Lerp(0.10f, 1f, bright);
                float alpha = Mathf.Clamp01(Mathf.Max(Mathf.Max(ring, dot), Mathf.Max(fill * 0.62f, halo)));
                byte l = (byte)Mathf.RoundToInt(lum * 255f);
                px[y * size + x] = new Color32(l, l, l, (byte)Mathf.RoundToInt(alpha * 255f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        s_markSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        s_markSprite.hideFlags = HideFlags.DontSave;
        return s_markSprite;
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / Mathf.Max(1e-5f, b - a));
        return t * t * (3f - 2f * t);
    }

    // ───────────────────────── 近くの線

    void UpdateOutline()
    {
        if (!outline || focus <= 0.002f)
        {
            SetOutlineEnabled(false);
            return;
        }

        if (outlineRenderers.Count == 0)
            BuildOutline();
        if (outlineRenderers.Count == 0)
            return;

        block ??= new MaterialPropertyBlock();
        float eased = focus * focus * (3f - 2f * focus);
        block.SetFloat(WidthId, outlineWidth * eased + enterPulse * pulse * pulse);
        for (int i = 0; i < outlineRenderers.Count; i++)
        {
            MeshRenderer r = outlineRenderers[i];
            if (r == null)
                continue;
            if (!r.enabled)
                r.enabled = true;
            r.SetPropertyBlock(block);
        }
    }

    void SetOutlineEnabled(bool on)
    {
        for (int i = 0; i < outlineRenderers.Count; i++)
            if (outlineRenderers[i] != null && outlineRenderers[i].enabled != on)
                outlineRenderers[i].enabled = on;
    }

    void DestroyOutline()
    {
        for (int i = 0; i < outlineRenderers.Count; i++)
            if (outlineRenderers[i] != null)
                Destroy(outlineRenderers[i].gameObject);
        outlineRenderers.Clear();
    }

    void BuildOutline()
    {
        Material mat = ResolveOutlineMaterial();
        if (mat == null)
            return;

        foreach (MeshFilter mf in VisualRoot.GetComponentsInChildren<MeshFilter>(false))
        {
            if (mf == null || mf.sharedMesh == null)
                continue;
            var source = mf.GetComponent<MeshRenderer>();
            if (!IsVisualRenderer(source))
                continue;

            var go = new GameObject(OutlineName) { hideFlags = HideFlags.DontSave, layer = mf.gameObject.layer };
            go.transform.SetParent(mf.transform, false);
            Mesh mesh = SmoothedCopy(mf.sharedMesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            var mats = new Material[Mathf.Max(1, mesh.subMeshCount)];
            for (int i = 0; i < mats.Length; i++)
                mats[i] = mat;
            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            r.enabled = false;
            outlineRenderers.Add(r);
        }
    }

    Material ResolveOutlineMaterial()
    {
        if (outlineMaterial != null)
            return outlineMaterial;
        if (s_outlineFallback == null)
        {
            Shader shader = Shader.Find("DIMAZE/InteractOutline");
            if (shader == null)
                return null;
            s_outlineFallback = new Material(shader) { name = "InteractOutline (runtime)", hideFlags = HideFlags.DontSave };
        }
        return s_outlineFallback;
    }

    /// <summary>
    /// 同じ位置の頂点の法線をならした写しを作る。角ばった物でも、押し出した線が角で切れない。
    /// 読めないメッシュ（Read/Write が OFF）はそのまま使う。
    /// </summary>
    static Mesh SmoothedCopy(Mesh source)
    {
        if (SmoothedMeshes.TryGetValue(source, out Mesh cached) && cached != null)
            return cached;

        Mesh result = source;
        try
        {
            if (source.isReadable && source.vertexCount > 0 && source.vertexCount <= 65000)
            {
                Vector3[] verts = source.vertices;
                Vector3[] normals = source.normals;
                if (normals != null && normals.Length == verts.Length)
                {
                    var sums = new Dictionary<Vector3Int, Vector3>(verts.Length);
                    var keys = new Vector3Int[verts.Length];
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 p = verts[i];
                        var key = new Vector3Int(Mathf.RoundToInt(p.x * 2000f), Mathf.RoundToInt(p.y * 2000f), Mathf.RoundToInt(p.z * 2000f));
                        keys[i] = key;
                        sums.TryGetValue(key, out Vector3 sum);
                        sums[key] = sum + normals[i];
                    }
                    var smoothed = new Vector3[verts.Length];
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 n = sums[keys[i]];
                        smoothed[i] = n.sqrMagnitude > 1e-8f ? n.normalized : normals[i];
                    }
                    result = Instantiate(source);
                    result.name = source.name + " (outline)";
                    result.hideFlags = HideFlags.DontSave;
                    result.normals = smoothed;
                }
            }
        }
        catch (System.Exception)
        {
            result = source;
        }

        SmoothedMeshes[source] = result;
        return result;
    }
}
