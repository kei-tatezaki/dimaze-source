using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// スペルイーターの枝の画面の右に出す「今の姿」（2026-11-13 夜）。
///
/// <para>
/// 本人 16:58「右側のタブは現在の状態って感じで見た目を見せたい」17:12「手から外れてる状態のものを写したい」。
/// 手から外れたスペルイーター（首と口と、根元のつる）を、画面の外（地下 3000m）の撮影台で毎コマ組み立てて、専用のカメラで小さな絵（RenderTexture）に撮る。
/// 組み立ては本物と同じ <see cref="DrainMawAnim.Build"/>。枝の段を変えると、首の長さ・口の大きさが本物と同じ決まりで変わる。
/// 吸い込める範囲は口のまわりの水色の輪（実際の m。長いと絵からはみ出る）。足元の目盛りは 1m ごと。
/// </para>
/// </summary>
public sealed class SpellEaterTreePreview : MonoBehaviour
{
    static readonly Vector3 Stage = new Vector3(0f, -3000f, 0f);
    const float BaseTravelMeters = 3.0f;   // PlayerDrainHoleSkill.travelDistanceMeters の既定（枝の「長さ」はこれに掛ける）

    public RenderTexture Texture { get; private set; }
    /// <summary>撮る形（毎コマ外から入れる）。</summary>
    public int ReachLevel, SuctionLevel;
    /// <summary>口の数（0 なら今の枝のまま）。つぼみの「解放すると」を見せる時に入れる。</summary>
    public int MouthCount;
    public bool SuctionGhost;    // 吸い込みの輪を点滅させる（次の段を見せている）
    /// <summary>
    /// 出すか。パネルが毎コマ true を入れる。入れられなくなったら（パネルが閉じた・消えた）2 コマで止まる
    /// （11-14: パネルを閉じた後も true のまま残り、絵の入れ物が無くなった時に撮影台の絵が画面いっぱいに出た）。
    /// </summary>
    public bool Visible { get => _visible && Time.frameCount - _visibleFrame <= 2; set { _visible = value; _visibleFrame = Time.frameCount; } }
    bool _visible; int _visibleFrame = -10;

    Camera _cam;
    GameObject _built;
    LineRenderer _ring;
    Transform _ruler;
    readonly List<Light> _lights = new List<Light>();
    SpellEaterVisual _vis;
    float _nextFind;
    int _layer;
    float _camDist = -1f; Vector3 _camLook;
    float _restShown = -1f, _headShown = -1f, _ringShown = -1f;

    public static SpellEaterTreePreview Create()
    {
        // 前の Play から残った物があれば消す（エディタで Play を止めても DontSave の物は残っていた）
        foreach (var old in FindObjectsByType<SpellEaterTreePreview>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (old != null) Destroy(old.gameObject);
        var go = new GameObject("__SpellEaterTreePreview");
        DontDestroyOnLoad(go);
        return go.AddComponent<SpellEaterTreePreview>();
    }

    void Awake()
    {
        Texture = new RenderTexture(900, 560, 24, RenderTextureFormat.ARGB32) { name = "SpellEaterTreePreview", antiAliasing = 4 };
        Texture.Create();
        var cg = new GameObject("Camera");
        cg.transform.SetParent(transform, false);
        _cam = cg.AddComponent<Camera>();
        _cam.targetTexture = Texture;
        _cam.clearFlags = CameraClearFlags.SolidColor;
        _cam.backgroundColor = new Color(0.07f, 0.06f, 0.055f, 1f);
        _cam.fieldOfView = 28f; _cam.nearClipPlane = 0.05f; _cam.farClipPlane = 60f;
        _cam.enabled = false;
        // 本編の後処理（体力が減った時の赤いふち・ぼかし等）を拾わない（11-13 夜: 絵の左に赤い弧が出た）
        var urp = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(_cam);
        if (urp != null) { urp.renderPostProcessing = false; urp.volumeLayerMask = 0; urp.renderShadows = false; }
        // 明かり: 撮影台のまわりだけ（点光源なので本編には届かない）
        AddLight(new Vector3(-1.5f, 2.5f, -3f), new Color(1f, 0.92f, 0.85f), 3.2f, 14f);
        AddLight(new Vector3(3f, 1.2f, 2.5f), new Color(0.75f, 0.55f, 1f), 2.2f, 12f);
    }

    void AddLight(Vector3 offset, Color c, float intensity, float range)
    {
        var lg = new GameObject("Light");
        lg.transform.SetParent(transform, false);
        lg.transform.position = Stage + offset;
        var l = lg.AddComponent<Light>();
        l.type = LightType.Point; l.color = c; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None;
        l.enabled = false;
        _lights.Add(l);
    }

    void OnDestroy()
    {
        if (_built != null) Destroy(_built);
        if (Texture != null) { Texture.Release(); Destroy(Texture); }
    }

    void LateUpdate()
    {
        if (_built != null) { _built.SetActive(false); Destroy(_built); _built = null; }
        // 絵の入れ物が無い・壊れた時は作り直す。入れ物が無いまま撮ると画面に直接出てしまう
        if (Texture == null || !Texture.IsCreated())
        {
            if (Texture == null) Texture = new RenderTexture(900, 560, 24, RenderTextureFormat.ARGB32) { name = "SpellEaterTreePreview", antiAliasing = 4 };
            Texture.Create();
        }
        if (_cam.targetTexture != Texture) _cam.targetTexture = Texture;
        bool on = Visible && FindVisual() && _cam.targetTexture != null;
        _cam.enabled = on;
        foreach (var l in _lights) l.enabled = on;
        if (_ring != null) _ring.gameObject.SetActive(on);
        if (_ruler != null) _ruler.gameObject.SetActive(on);
        if (!on) return;

        int lv = Mathf.Clamp(ReachLevel, 0, SpellEaterTree.MaxLevelPerBranch);
        float size = SpellEaterTree.SizeScaleByLevel[lv];
        float restTarget = Mathf.Clamp(BaseTravelMeters * SpellEaterTree.ReachScaleByLevel[lv], Mathf.Lerp(0.26f, 0.3f, Mathf.InverseLerp(0.25f, 0.8f, size)), 4.5f);
        float headTarget = Mathf.Lerp(1f, 1.1f, Mathf.InverseLerp(0.25f, 1f, size));
        // 段が変わったら、首がにゅっと伸びて（縮んで）新しい長さへ（レベルアップの演出）
        float kk = _restShown < 0f ? 1f : 1f - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, 0.1f) * 5f);
        _restShown = _restShown < 0f ? restTarget : Mathf.Lerp(_restShown, restTarget, kk);
        _headShown = _headShown < 0f ? headTarget : Mathf.Lerp(_headShown, headTarget, kk);
        float restLen = _restShown, headScale = _headShown;
        Vector3 f = new Vector3(1f, 0.28f, 0f).normalized;
        Vector3 root = Stage;
        BuildCreature(root, f, restLen, headScale);
        Vector3 mouth = root + f * restLen;
        UpdateRing(mouth);
        UpdateRuler(root);
        // 吸い込みの輪（2.5〜7m）も上半分くらいは絵に入るように引く（4m だと輪が絵の外で見えなかった）
        float ringR = SpellEaterTree.SuctionPreviewRadiusByLevel[Mathf.Clamp(SuctionLevel, 0, SpellEaterTree.MaxLevelPerBranch)];
        _ringShown = _ringShown < 0f ? ringR : Mathf.Lerp(_ringShown, ringR, 1f - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, 0.1f) * 5f));
        Frame(root, mouth, restLen, _ringShown);
    }

    bool FindVisual()
    {
        if (_vis != null) return true;
        if (Time.unscaledTime < _nextFind) return false;
        _nextFind = Time.unscaledTime + 0.5f;
        _vis = FindFirstObjectByType<SpellEaterVisual>();
        if (_vis != null) _layer = _vis.gameObject.layer;
        if (_cam != null) _cam.cullingMask = 1 << _layer;
        return _vis != null;
    }

    void BuildCreature(Vector3 root, Vector3 f, float restLen, float headScale)
    {
        _vis.PrepareForExternal();
        Vector3 r = Vector3.Cross(Vector3.up, f).normalized;
        var frame = new DrainMawConcept.Frame { o = root, f = f, r = r, u = Vector3.Cross(f, r) };
        // 本物の静的な状態を退避して、撮った後に戻す（本編の口の組み立てと混ざらないように）
        float sRest = DrainMawAnim.RestLen, sRetract = DrainMawAnim.RetractFrom, sTint = DrainMawAnim.TintOverride, sHead = DrainMawAnim.HeadScale;
        float sSpeed = DrainMawAnim.FireSpeed, sStart = DrainMawAnim.FireStart, sSnap = DrainMawAnim.PetalSnap;
        bool sHas = DrainMawAnim.HasRest, sSpring = DrainMawAnim.UseSpringCache;
        Vector3 sShoulder = DrainMawAnim.Shoulder;
        int tempBefore = DrainMawConcept.Temp.Count;
        try
        {
            float idle = Time.unscaledTime;
            float t = 0.10f + Mathf.PingPong(idle, 0.17f);   // 構えて待つ形（本物の Wait と同じ揺れ）
            DrainMawAnim.UseSpringCache = false;
            DrainMawAnim.HasRest = false;
            DrainMawAnim.RetractFrom = 0.78f;
            DrainMawAnim.RestLen = restLen;
            DrainMawAnim.TintOverride = 0f;
            DrainMawAnim.PetalSnap = -1f;
            DrainMawAnim.HeadScale = headScale;
            DrainMawAnim.FireSpeed = 10f;
            DrainMawAnim.FireStart = restLen + 3.75f;
            // 手から外れているので、腕の代わりに根元のつるを後ろへ短く垂らす
            Vector3 elbow = root - f * 0.22f + Vector3.down * 0.08f;
            DrainMawAnim.Shoulder = root - f * 0.45f + Vector3.down * 0.2f;
            _built = DrainMawAnim.Build(t, frame, elbow, root, out _, out _);
            // つぼみの数だけ口（本物と同じ扇）。腕のつるは 1 つ目だけ
            int mouths = MouthCount > 0 ? MouthCount : SpellEaterTree.MouthCount;
            if (mouths > 1)
            {
                // 口ごとに向き・長さ・大きさ・拍をずらす（本物と同じ SpellEaterExtraMouths。2026-11-15）
                for (int i = 1; i < mouths && i < SpellEaterTree.MouthAngles.Length; i++)
                {
                    var pose = SpellEaterExtraMouths.Get(i, frame, idle);
                    DrainMawAnim.HeadScale = headScale * SpellEaterTree.MouthScale(mouths) * pose.sizeK;
                    DrainMawAnim.RestLen = Mathf.Max(restLen * pose.lenK, 0.22f);
                    DrainMawAnim.NeckBow = pose.bowPerMeter * DrainMawAnim.RestLen;
                    DrainMawAnim.Shoulder = pose.root - f * 0.08f;
                    float tx = SpellEaterExtraMouths.Time01(i, t, true, idle, DrainMawAnim.tRetract1);
                    var extra = DrainMawAnim.Build(tx, pose.frame, pose.root - f * 0.04f, pose.root, out _, out _);
                    extra.transform.SetParent(_built.transform, true);
                }
            }
        }
        finally
        {
            DrainMawAnim.RestLen = sRest; DrainMawAnim.RetractFrom = sRetract; DrainMawAnim.TintOverride = sTint; DrainMawAnim.HeadScale = sHead;
            DrainMawAnim.FireSpeed = sSpeed; DrainMawAnim.FireStart = sStart; DrainMawAnim.PetalSnap = sSnap;
            DrainMawAnim.HasRest = sHas; DrainMawAnim.UseSpringCache = sSpring; DrainMawAnim.Shoulder = sShoulder;
            DrainMawAnim.NeckBow = Vector3.zero;
        }
        // 使い捨てのメッシュ・マテリアル（UseMeshPool が切れている時だけ出る）は、自分の物と一緒に消す
        if (DrainMawConcept.Temp.Count > tempBefore)
        {
            var holder = _built.AddComponent<TempHolder>();
            for (int i = tempBefore; i < DrainMawConcept.Temp.Count; i++) holder.Items.Add(DrainMawConcept.Temp[i]);
            DrainMawConcept.Temp.RemoveRange(tempBefore, DrainMawConcept.Temp.Count - tempBefore);
        }
        _built.transform.SetParent(transform, true);
        SetLayer(_built.transform);
    }

    void SetLayer(Transform t)
    {
        t.gameObject.layer = _layer;
        for (int i = 0; i < t.childCount; i++)
        {
            var c = t.GetChild(i);
            if (c.name == "halo" && _cam != null) c.rotation = Quaternion.LookRotation(c.position - _cam.transform.position, _cam.transform.up);
            SetLayer(c);
        }
    }

    sealed class TempHolder : MonoBehaviour
    {
        public readonly List<Object> Items = new List<Object>();
        void OnDestroy() { foreach (var o in Items) if (o != null) Destroy(o); }
    }

    static Material s_lineMat;
    static Material LineMat()
    {
        if (s_lineMat != null) return s_lineMat;
        var sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default");
        s_lineMat = new Material(sh) { name = "SpellEaterTreePreviewLine", hideFlags = HideFlags.DontSave };
        return s_lineMat;
    }

    void UpdateRing(Vector3 mouth)
    {
        if (_ring == null)
        {
            var g = new GameObject("SuctionRing") { hideFlags = HideFlags.DontSave };
            g.transform.SetParent(transform, false);
            _ring = g.AddComponent<LineRenderer>();
            _ring.useWorldSpace = true; _ring.loop = true; _ring.positionCount = 96;
            _ring.sharedMaterial = LineMat();
            _ring.numCapVertices = 0; _ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        _ring.gameObject.layer = _layer;
        int lv = Mathf.Clamp(SuctionLevel, 0, SpellEaterTree.MaxLevelPerBranch);
        float radius = _ringShown > 0f ? _ringShown : SpellEaterTree.SuctionPreviewRadiusByLevel[lv];   // 段が変わると輪もふわっと広がる
        for (int i = 0; i < _ring.positionCount; i++)
        {
            float a = i / (float)_ring.positionCount * Mathf.PI * 2f;
            _ring.SetPosition(i, mouth + new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius);
        }
        float blink = SuctionGhost ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / 0.8f) : 1f;
        var c = new Color(0.45f, 0.85f, 1f, Mathf.Lerp(0.15f, 0.9f, blink));
        _ring.startColor = _ring.endColor = c;
        if (s_lineMat != null && s_lineMat.HasProperty("_BaseColor")) s_lineMat.SetColor("_BaseColor", c);
        float w = 0.025f * Mathf.Max(1f, _camDist / 3f);
        _ring.startWidth = _ring.endWidth = w;
    }

    void UpdateRuler(Vector3 root)
    {
        if (_ruler == null)
        {
            var g = new GameObject("Ruler") { hideFlags = HideFlags.DontSave };
            g.transform.SetParent(transform, false);
            _ruler = g.transform;
            var mat = new Material(LineMat()) { name = "Ruler", hideFlags = HideFlags.DontSave };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.32f, 0.28f, 0.22f, 1f));
            mat.color = new Color(0.32f, 0.28f, 0.22f, 1f);
            var baseLine = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(baseLine.GetComponent<Collider>());
            baseLine.transform.SetParent(_ruler, false);
            baseLine.transform.localPosition = new Vector3(2.5f, 0f, 0f); baseLine.transform.localScale = new Vector3(6f, 0.012f, 0.012f);
            baseLine.GetComponent<Renderer>().sharedMaterial = mat;
            for (int m = 0; m <= 5; m++)
            {
                var tick = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(tick.GetComponent<Collider>());
                tick.transform.SetParent(_ruler, false);
                tick.transform.localPosition = new Vector3(m, 0.04f, 0f); tick.transform.localScale = new Vector3(0.012f, 0.08f, 0.012f);
                tick.GetComponent<Renderer>().sharedMaterial = mat;
            }
        }
        _ruler.position = root + Vector3.down * 0.35f;
        SetLayerOnly(_ruler);
    }

    void SetLayerOnly(Transform t)
    {
        t.gameObject.layer = _layer;
        for (int i = 0; i < t.childCount; i++) SetLayerOnly(t.GetChild(i));
    }

    /// <summary>首の根元から口の先までが収まるように寄る（段が変わると、ゆっくり寄り引きする）。</summary>
    void Frame(Vector3 root, Vector3 mouth, float restLen, float ringR)
    {
        Vector3 look = Vector3.Lerp(root, mouth, 0.5f) + Vector3.up * 0.18f;   // 口は上へ開くので、少し上を見る（花びらが上で切れていた）
        float span = restLen + 1.3f;
        float ringSpan = ringR * 1.15f;
        if (ringSpan > span) { look = Vector3.Lerp(look, mouth + Vector3.up * ringR * 0.35f, 0.6f); span = ringSpan; }
        float dist = Mathf.Max(1.6f, span * 0.5f / Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / _cam.aspect * 1.25f);
        if (_camDist < 0f) { _camDist = dist; _camLook = look; }
        float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 6f);
        _camDist = Mathf.Lerp(_camDist, dist, k);
        _camLook = Vector3.Lerp(_camLook, look, k);
        Vector3 dir = new Vector3(-0.2f, -0.18f, 1f).normalized;   // 手前・少し上から。根元が左、口が右に来る向き
        _cam.transform.position = _camLook - dir * _camDist;
        _cam.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
    }
}
