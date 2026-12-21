using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 風の突進の主役の層（2026-10-28 本人「ごろつきの突進系魔法の見た目のエフェクトのクオリティを上げてほしい。
/// 今のエフェクトは安っぽすぎる。これをはじめに見られるんだから最高のクオリティにしたい」）。
///
/// 前の見た目の問題（撮った連写で確認）:
///   ・溜め: 細い線がばらばらの向きに回るだけで、形が読めない（主役がいない）
///   ・突進: 体を包む透明な球（シャボン玉に見える）が一番目立っていた
///
/// 方針（claude/vfx_quality_research_1015.md の続き）: 段階ごとに主役の形を 1 つだけ決め、脇役は控える。
///   溜め  … 足元から立ちのぼる <b>竜巻の帯</b> 3 本（太く、両端が鋭く抜ける）＋床で回る <b>砂と風の渦</b>。
///            溜まるほど細く締まり、速く、明るくなる。外から細い筋が吸い込まれる
///   発進  … 帯が外へ弾けて削れ、床の渦が衝撃になって一気に広がる（閃光・輪は WindRushFx）
///   突進  … 体の前の <b>風の円錐（鞘）</b>: 鼻先が光り、筋が後ろへ流れる。体に巻き付く 2 本のらせんの帯。
///            鼻先で空気が裂ける <b>欠けた輪</b> を一定間隔で後ろへ流す
///   終わり… 鞘が削れて消える
/// 色は風の 3 段（白い芯・ミント・濃い青緑）。床の渦だけ砂の色を混ぜる。
/// シェーダーは RogueAI/VFX/WindFlow（Resources/WindRush/M_WindFlow_*）。
/// 風の属性のときだけ WindRushFx から呼ばれる（炎・水は今までどおり）。
/// </summary>
[DisallowMultipleComponent]
public sealed class WindRushHeroFx : MonoBehaviour
{
    [Tooltip("OFF で前の見た目に戻る（WindRushFx が呼ばなくなる）。")]
    public static bool Enabled = true;

    const string Folder = "WindRush/";
    static Material s_ribbonMat, s_sheathMat, s_groundMat;
    static Mesh s_tornadoMesh, s_curlMesh, s_sheathMesh, s_discMesh, s_helixMesh, s_ripMesh;
    static readonly int ErodeId = Shader.PropertyToID("_Erode");
    static readonly int GlowId = Shader.PropertyToID("_Glow");
    static readonly int SpinId = Shader.PropertyToID("_Spin");
    static readonly int FadeId = Shader.PropertyToID("_Fade");

    [Tooltip("突進中に体へ巻き付くらせんの帯の本数（横から見ると角のように立って見えたので 0）。")]
    public static int DashHelixCount = 0;

    public float bodyRadius = 0.8f;
    public float centerHeight = 0.7f;
    bool _isPlayer;

    // ------------------------------------------------------------------ 属性の色（2026-10-28 本人「炎ごろつきと水ごろつきのエフェクトもこの突進みたく」）
    // 形・動き・割れ方は風と同じ。シェーダーの 4 色（芯・縁・縁取り・砂）と流れる速さだけ属性で変える。

    RushElement _element = RushElement.Wind;
    static readonly Dictionary<long, Material> s_elemMats = new();

    /// <summary>この層の属性。変えると、作り置きの帯・鞘・床の材質も差し替える。</summary>
    public RushElement Element
    {
        get => _element;
        set
        {
            if (value == _element) return;
            _element = value;
            for (int i = 0; i < _tornado.Count; i++) if (_tornado[i] != null) _tornado[i].sharedMaterial = RibbonMat;
            for (int i = 0; i < _helix.Count; i++) if (_helix[i] != null) _helix[i].sharedMaterial = RibbonMat;
            if (_ground != null) _ground.sharedMaterial = GroundMat;
            if (_sheath != null) _sheath.sharedMaterial = SheathMat;
        }
    }

    Material RibbonMat => ElemMat(s_ribbonMat, _element);
    Material SheathMat => ElemMat(s_sheathMat, _element);
    Material GroundMat => ElemMat(s_groundMat, _element);

    static Material ElemMat(Material baseMat, RushElement e)
    {
        if (baseMat == null || (e == RushElement.Wind && !RushPalette.GrassGreen)) return baseMat;
        long key = ((long)baseMat.GetInstanceID() << 4) | (long)e;
        if (s_elemMats.TryGetValue(key, out Material m) && m != null) return m;
        m = new Material(baseMat) { name = baseMat.name + "_" + e, hideFlags = HideFlags.DontSave };
        if (e == RushElement.White)
        {
            // 白（無属性）: 白い芯 → 銀の縁 → 薄い灰の縁取り。床は白い埃
            m.SetColor("_CoreColor", new Color(2.0f, 2.0f, 2.05f, 1f));
            m.SetColor("_EdgeColor", new Color(0.85f, 0.88f, 0.95f, 1f));
            m.SetColor("_RimColor", new Color(0.32f, 0.34f, 0.4f, 1f));
            m.SetColor("_DustColor", new Color(0.85f, 0.85f, 0.88f, 1f));
        }
        else if (e == RushElement.Wind)
        {
            // 草（2026-11-16）: 若葉の黄緑の芯 → 緑の縁 → 深い緑の縁取り。床は葉くず
            m.SetColor("_CoreColor", new Color(1.5f, 2.1f, 1.0f, 1f));
            m.SetColor("_EdgeColor", new Color(0.45f, 0.9f, 0.2f, 1f));
            m.SetColor("_RimColor", new Color(0.05f, 0.28f, 0.04f, 1f));
            m.SetColor("_DustColor", new Color(0.4f, 0.6f, 0.25f, 1f));
        }
        else if (e == RushElement.Fire)
        {
            // 炎: 黄白の芯 → 橙の縁 → 焦げた赤の縁取り。床は煤と残り火。速くちらつく
            m.SetColor("_CoreColor", new Color(2.3f, 1.55f, 0.7f, 1f));
            m.SetColor("_EdgeColor", new Color(1f, 0.4f, 0.05f, 1f));
            m.SetColor("_RimColor", new Color(0.36f, 0.04f, 0.02f, 1f));
            m.SetColor("_DustColor", new Color(0.32f, 0.11f, 0.05f, 1f));
            m.SetFloat("_Flow", m.GetFloat("_Flow") * 1.6f);
        }
        else
        {
            // 氷: 青白い芯 → 淡い水色の縁 → 深い青の縁取り。床は霜。ゆっくり流れ、少し濃い
            m.SetColor("_CoreColor", new Color(1.55f, 1.8f, 2.1f, 1f));
            m.SetColor("_EdgeColor", new Color(0.55f, 0.86f, 1f, 1f));
            m.SetColor("_RimColor", new Color(0.05f, 0.17f, 0.45f, 1f));
            m.SetColor("_DustColor", new Color(0.78f, 0.9f, 1f, 1f));
            m.SetFloat("_Flow", m.GetFloat("_Flow") * 0.75f);
            m.SetFloat("_Opacity", Mathf.Min(1f, m.GetFloat("_Opacity") * 1.15f));
        }
        s_elemMats[key] = m;
        return m;
    }

    MaterialPropertyBlock _mpb;

    // 溜め
    Transform _gatherRoot;
    readonly List<MeshRenderer> _tornado = new(4);
    readonly List<Transform> _tornadoT = new(4);
    // 風の巻き（三日月の先が渦を巻いて閉じる「風」の形）ごとの置き方: 傾き X, 傾き Z, 高さ（中心高さに対する倍率）, 半径, 回る速さ, 位相, 太さ
    static readonly float[,] CurlLayout =
    {
        {  14f,  -8f, 0.45f, 1.00f, 1.00f,   0f, 0.30f },
        { -18f,  12f, 1.05f, 1.08f, 0.86f, 140f, 0.26f },
        {   8f,  22f, 1.55f, 0.92f, 1.18f, 250f, 0.22f },
        { -26f, -16f, 0.80f, 1.18f, 0.72f, 320f, 0.20f },
    };
    MeshRenderer _ground;
    Transform _groundT;
    bool _gathering;
    float _g, _appear, _release, _spinAngle, _chargeScale = 1f, _punch;
    const float ReleaseSeconds = 0.16f;

    // 突進
    Transform _dashRoot;
    MeshRenderer _sheath;
    Transform _sheathT;
    readonly List<MeshRenderer> _helix = new(2);
    readonly List<Transform> _helixT = new(2);
    bool _dashing;
    float _dashAppear, _roll, _nextRip;
    Vector3 _dir = Vector3.forward;

    sealed class Transient
    {
        public Transform t;
        public MeshRenderer r;
        public float age, life;
        public Vector3 s0, s1;
        public Vector3 p0, vel;
        public float spin, roll;
        public bool ground;
        // 割れた鞘のかけら（2026-10-28）
        public bool shard;
        public Vector3 axis;
        public float angSpeed, drag, grav;
        public Mesh ownMesh;
    }
    readonly List<Transient> _transients = new(16);

    public static WindRushHeroFx For(Transform host, float bodyRadius, float centerHeight)
    {
        if (host == null || !Enabled)
            return null;
        if (!EnsureShared())
            return null;
        var fx = host.GetComponent<WindRushHeroFx>();
        if (fx == null)
            fx = host.gameObject.AddComponent<WindRushHeroFx>();
        fx.bodyRadius = Mathf.Max(0.2f, bodyRadius);
        fx.centerHeight = centerHeight;
        fx._isPlayer = host.CompareTag("Player") || host.root.CompareTag("Player");
        return fx;
    }

    static bool EnsureShared()
    {
        if (s_ribbonMat == null) s_ribbonMat = Resources.Load<Material>(Folder + "M_WindFlow_Ribbon");
        if (s_sheathMat == null) s_sheathMat = Resources.Load<Material>(Folder + "M_WindFlow_Sheath");
        if (s_groundMat == null) s_groundMat = Resources.Load<Material>(Folder + "M_WindFlow_Ground");
        if (s_curlMesh == null) s_curlMesh = BuildCurl(56, 200f, 26, 0.3f, 1.25f);
        if (s_sheathMesh == null) s_sheathMesh = BuildSheath(24, 40);
        if (s_discMesh == null) s_discMesh = BuildDisc();
        if (s_helixMesh == null) s_helixMesh = BuildDashHelix(64);
        if (s_ripMesh == null) s_ripMesh = BuildOpenRing(56, 290f, 0.16f);
        return s_ribbonMat != null && s_sheathMat != null && s_groundMat != null;
    }

    // ------------------------------------------------------------------ 溜め

    // ------------------------------------------------------------------ 魔法陣に溜める（2026-10-28 本人「魔方陣を先に出して、魔方陣に力が溜まってるようにしたい」）
    // 置き場所（魔法陣の中心・向き・半径）を渡されている間は、巻きは体ではなく魔法陣のまわりを回り、
    // 溜まるほど陣の縁へ吸い込まれて陣の面にそろう。魔法陣が先に見えるよう、巻きは少し遅れて現れる。
    bool _hasAnchor;
    Vector3 _anchorC, _anchorN = Vector3.forward;
    float _anchorR = 1f, _gatherAge;
    [Tooltip("魔法陣が出てから巻きが現れ始めるまで（秒）。")]
    public static float AnchorAppearDelay = 0.2f;

    public void SetGatherAnchor(Vector3 center, Vector3 normal, float radius)
    {
        _hasAnchor = true;
        _anchorC = center;
        _anchorN = normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector3.forward;
        _anchorR = Mathf.Max(0.2f, radius);
    }

    public void ClearGatherAnchor() => _hasAnchor = false;

    public void BeginGather(Vector3 dir)
    {
        EnsureGatherParts();
        _hasAnchor = false;
        _gatherAge = 0f;
        _gathering = true;
        _release = 0f;
        _g = 0f;
        _appear = 0f;
        _chargeScale = 1f;
        _punch = 0f;
        _spinAngle = Random.Range(0f, 360f);
        _gatherRoot.gameObject.SetActive(true);
    }

    public void TickGather(float t01, Vector3 dir)
    {
        if (_gathering)
            _g = Mathf.Clamp01(t01);
    }

    public void ChargeStep(float sizeScale)
    {
        _chargeScale = Mathf.Max(1f, sizeScale);
        _punch = 1f;
    }

    public void CancelGather()
    {
        _gathering = false;
        _release = 0f;
        if (_gatherRoot != null)
            _gatherRoot.gameObject.SetActive(false);
    }

    // ------------------------------------------------------------------ 発進

    public void Launch(Vector3 dir)
    {
        _dir = Flat(dir, transform.forward);
        if (_gathering)
        {
            _gathering = false;
            _release = ReleaseSeconds;
        }
        float r = bodyRadius * _chargeScale;
        // 床を払う衝撃: 床に寝かせた欠けた輪が 2 枚、一気に広がって削れる（砂のぼやけた塊は出さない）
        Vector3 floor = transform.position + Vector3.up * 0.05f;
        SpawnRip(floor, Vector3.up, r * 1.2f, r * 4.6f, 0.3f, Vector3.zero);
        SpawnRip(floor + Vector3.up * 0.02f, Vector3.up, r * 0.9f, r * 3.3f, 0.24f, Vector3.zero);
        // 背中で空気が裂ける欠けた輪を 2 枚（進む向きに正対）
        Vector3 c = transform.position + Vector3.up * centerHeight;
        SpawnRip(c - _dir * (r * 0.4f), _dir, r * 1.0f, r * 3.2f, 0.26f, -_dir * (r * 2f));
        SpawnRip(c - _dir * (r * 0.2f), _dir, r * 0.7f, r * 2.3f, 0.2f, -_dir * (r * 1.2f));
    }

    // ------------------------------------------------------------------ 突進

    public void BeginDash(Vector3 dir)
    {
        EnsureDashParts();
        _dashing = true;
        _dashAppear = 0f;
        _dir = Flat(dir, transform.forward);
        _nextRip = 0f;
        _dashRoot.gameObject.SetActive(true);
        PoseDash();
    }

    public void TickDash(Vector3 dir)
    {
        if (dir.sqrMagnitude > 1e-6f)
            _dir = Flat(dir, _dir);
    }

    public void EndDash()
    {
        _dashing = false;
    }

    /// <summary>
    /// 吸われた瞬間（2026-10-28）: 今見えている風の形（巻き・鞘）を点にして返し、絵はその場で消す。
    /// 点は呼ぶ側が粒にして口へ吸い込ませる（AbsorbDissolveFx.PlayFromPoints）。
    /// </summary>
    public Vector3[] CollectPointsAndHide(int count = 380)
    {
        var all = new List<Vector3>(count + 64);
        bool gatherOn = _gatherRoot != null && _gatherRoot.gameObject.activeSelf;
        bool dashOn = _dashRoot != null && _dashRoot.gameObject.activeSelf;
        if (gatherOn)
        {
            // 床の渦は板なので、形（細い腕）とは違う所まで拾ってしまう。巻きだけ拾い、床は輪で足す
            if (_ground != null) _ground.enabled = false;
            all.AddRange(AbsorbShapeSampler.FromRenderers(_gatherRoot.gameObject, Mathf.RoundToInt(count * (dashOn ? 0.5f : 0.85f))));
            if (_ground != null)
            {
                _ground.enabled = true;
                float gr = _groundT.lossyScale.x;
                int n = Mathf.RoundToInt(count * 0.15f);
                for (int i = 0; i < n; i++)
                {
                    float ang = Random.value * Mathf.PI * 2f;
                    float rr = gr * Random.Range(0.3f, 0.7f);
                    all.Add(_groundT.position + new Vector3(Mathf.Cos(ang) * rr, 0.03f, Mathf.Sin(ang) * rr));
                }
            }
        }
        if (dashOn && _sheath != null && _sheath.enabled)
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            all.AddRange(AbsorbShapeSampler.FromRenderers(_dashRoot.gameObject, Mathf.RoundToInt(count * (gatherOn ? 0.5f : 1f))));
        }
        // 絵はその場で消す（粒に置き換わる）
        _gathering = false;
        _release = 0f;
        if (_gatherRoot != null) _gatherRoot.gameObject.SetActive(false);
        _dashing = false;
        _dashAppear = 0f;
        if (_dashRoot != null) _dashRoot.gameObject.SetActive(false);
        return all.ToArray();
    }

    [Tooltip("当たった瞬間に風の鞘が割れて飛ぶかけらの数。")]
    public static int BarrierShardCount = 38;

    /// <summary>
    /// 突進が当たった瞬間（2026-10-28 本人「風のバリアみたいなエフェクトが当たった時、バリアが割れる感じに」）。
    /// 今の鞘の形のまま、曲面のかけらに割って、当たった点から外へ飛ばす。鞘そのものはその場で消す。
    /// 鞘が見えていなければ何もしないで false。
    /// </summary>
    public bool ShatterBarrier(Vector3 hitPoint)
    {
        if (_dashRoot == null || !_dashRoot.gameObject.activeSelf || _sheath == null || _dashAppear < 0.25f)
            return false;
        if (_mpb == null) _mpb = new MaterialPropertyBlock();
        PoseDash();
        Matrix4x4 m = _sheathT.localToWorldMatrix;
        Vector3 axisStart = _sheathT.position;
        Vector3 nose = m.MultiplyPoint3x4(new Vector3(0f, 0f, 1f));
        Vector3 fwd = (nose - axisStart).sqrMagnitude > 1e-6f ? (nose - axisStart).normalized : _dir;
        float size = _isPlayer ? 0.85f : 1f;
        float r = bodyRadius * size;
        float glow = _isPlayer ? 0.95f : 1.35f;

        int count = Mathf.Max(6, BarrierShardCount);
        for (int i = 0; i < count; i++)
        {
            // 鼻先寄りに多く（当たる面が割れる）。一周は均等にばらす
            float u = Mathf.Lerp(0.12f, 0.93f, Mathf.Sqrt(Random.value));
            float a = (i + Random.value * 0.8f) / count * Mathf.PI * 2f * 3f;
            float du = Random.Range(0.06f, 0.2f);
            float da = Random.Range(0.28f, 0.55f) / Mathf.Max(0.35f, Mathf.Sqrt(1f - u));
            int k = Random.Range(3, 6);
            Mesh mesh = BuildShardMesh(m, u, a, du, da, k, out Vector3 centroid);
            if (mesh == null) continue;

            var go = new GameObject("WindBarrierShard");
            go.transform.SetPositionAndRotation(centroid, Quaternion.identity);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = RibbonMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.GetPropertyBlock(_mpb);
            float shardGlow = glow * Random.Range(0.85f, 1.2f);
            _mpb.SetFloat(GlowId, shardGlow * 3f);
            _mpb.SetFloat(ErodeId, 0f);
            mr.SetPropertyBlock(_mpb);

            // 飛ぶ向き: 軸から外へ ＋ 当たった点から離れる向き ＋ 突進の勢いを少し残す
            Vector3 onAxis = axisStart + fwd * Vector3.Dot(centroid - axisStart, fwd);
            Vector3 radial = centroid - onAxis;
            radial = radial.sqrMagnitude > 1e-6f ? radial.normalized : Random.onUnitSphere;
            Vector3 away = centroid - hitPoint;
            away = away.sqrMagnitude > 1e-6f ? away.normalized : radial;
            float near = Mathf.Clamp01(1f - Vector3.Distance(centroid, hitPoint) / Mathf.Max(0.3f, r * 2.5f));
            Vector3 vel = (radial * 0.75f + away * 0.55f + fwd * 0.25f + Random.insideUnitSphere * 0.25f).normalized
                * (r * Random.Range(5.5f, 9.5f) * (0.75f + 0.6f * near));
            float life = Random.Range(0.42f, 0.7f);
            _transients.Add(new Transient
            {
                t = go.transform, r = mr, life = life,
                s0 = Vector3.one, s1 = Vector3.one * Random.Range(0.55f, 0.8f),
                p0 = centroid, vel = vel,
                shard = true, ownMesh = mesh, spin = shardGlow,
                axis = Random.onUnitSphere, angSpeed = Random.Range(380f, 900f),
                drag = 3.2f, grav = 6f,
            });
        }

        // 割れた瞬間の輪（風の殻が弾ける）
        SpawnRip(hitPoint, -fwd, r * 0.5f, r * 2.6f, 0.16f, Vector3.zero);
        SpawnRip(hitPoint - fwd * (r * 0.3f), -fwd, r * 0.35f, r * 1.9f, 0.22f, Vector3.zero);

        _dashing = false;
        _dashAppear = 0f;
        _dashRoot.gameObject.SetActive(false);
        return true;
    }

    /// <summary>
    /// 鞘の曲面（放物面 r^2 = 1 - z）の上に、(u, 角度) の中心から k 角形のかけらを作る。
    /// 中心は芯（明るい）、縁は抜ける UV にする（帯のシェーダーの太さの式: 中心 uv.y=0.5、縁 uv.y=0）。
    /// 辺の中点も曲面に乗せて、平らな板に見えないようにする。頂点はかけらの重心を原点にした座標。
    /// </summary>
    static Mesh BuildShardMesh(Matrix4x4 m, float u, float a, float du, float da, int k, out Vector3 centroid)
    {
        Vector3 Surf(float uu, float aa)
        {
            uu = Mathf.Clamp(uu, 0.02f, 0.985f);
            float rr = Mathf.Sqrt(1f - uu);
            return m.MultiplyPoint3x4(new Vector3(Mathf.Cos(aa) * rr, Mathf.Sin(aa) * rr, uu));
        }
        var cu = new float[k]; var ca = new float[k];
        float phase = Random.value * Mathf.PI * 2f;
        for (int j = 0; j < k; j++)
        {
            float ph = phase + (j + Random.Range(-0.3f, 0.3f)) / k * Mathf.PI * 2f;
            float f = Random.Range(0.55f, 1.05f);
            cu[j] = u + Mathf.Cos(ph) * du * f;
            ca[j] = a + Mathf.Sin(ph) * da * f;
        }
        // 頂点: 0 = 中心, 1..k = 角, k+1..2k = 辺の中点（曲面上）
        var v = new Vector3[1 + 2 * k];
        v[0] = Surf(u, a);
        for (int j = 0; j < k; j++)
        {
            v[1 + j] = Surf(cu[j], ca[j]);
            int n = (j + 1) % k;
            v[1 + k + j] = Surf((cu[j] + cu[n]) * 0.5f, (ca[j] + ca[n]) * 0.5f);
        }
        centroid = Vector3.zero;
        for (int j = 0; j < v.Length; j++) centroid += v[j];
        centroid /= v.Length;
        for (int j = 0; j < v.Length; j++) v[j] -= centroid;

        var uv = new Vector2[v.Length];
        var col = new Color[v.Length];
        uv[0] = new Vector2(0.62f, 0.5f);
        for (int j = 1; j < v.Length; j++) uv[j] = new Vector2(0.62f, 0f);
        for (int j = 0; j < v.Length; j++) col[j] = Color.white;
        var tris = new int[k * 2 * 3];
        int t = 0;
        for (int j = 0; j < k; j++)
        {
            int c0 = 1 + j, c1 = 1 + (j + 1) % k, mid = 1 + k + j;
            tris[t++] = 0; tris[t++] = c0; tris[t++] = mid;
            tris[t++] = 0; tris[t++] = mid; tris[t++] = c1;
        }
        var mesh = new Mesh { name = "WindBarrierShard" };
        mesh.vertices = v; mesh.uv = uv; mesh.colors = col; mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    public void StopAll()
    {
        CancelGather();
        _dashing = false;
        _dashAppear = 0f;
        if (_dashRoot != null)
            _dashRoot.gameObject.SetActive(false);
    }

    void OnDisable() => StopAll();

    void OnDestroy()
    {
        for (int i = 0; i < _transients.Count; i++)
        {
            if (_transients[i].t != null)
                Destroy(_transients[i].t.gameObject);
            if (_transients[i].ownMesh != null)
                Destroy(_transients[i].ownMesh);
        }
        _transients.Clear();
        if (_gatherRoot != null) Destroy(_gatherRoot.gameObject);
        if (_dashRoot != null) Destroy(_dashRoot.gameObject);
    }

    // ------------------------------------------------------------------ 毎フレーム

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (_mpb == null)
            _mpb = new MaterialPropertyBlock();
        TickGather(dt);
        TickDash(dt);
        TickTransients(dt);
    }

    void TickGather(float dt)
    {
        if (_gatherRoot == null || !_gatherRoot.gameObject.activeSelf)
            return;

        float release01 = 0f;
        if (_gathering)
            _appear = Mathf.MoveTowards(_appear, 1f, dt / 0.3f);
        else if (_release > 0f)
        {
            _release -= dt;
            release01 = 1f - Mathf.Clamp01(_release / ReleaseSeconds);
            if (_release <= 0f)
            {
                _gatherRoot.gameObject.SetActive(false);
                return;
            }
        }
        else
        {
            _gatherRoot.gameObject.SetActive(false);
            return;
        }

        float g = _g;
        float gg = g * g;
        _punch = Mathf.MoveTowards(_punch, 0f, dt / 0.3f);
        float punch = 1f + 0.28f * _punch * _punch;
        float r = bodyRadius * _chargeScale * punch;

        if (_hasAnchor)
        {
            TickGatherIntoCircle(dt, g, gg, punch, release01);
            return;
        }

        _gatherRoot.position = transform.position;
        _gatherRoot.rotation = Quaternion.identity;

        // 風の巻き: 広く緩く回る巻きが、溜まるほど体に寄って速くなる。満ちる直前にもう一段締まる。
        float pinch = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.82f, 1f, g));
        float radius = Mathf.Lerp(r * 1.75f, r * 1.12f, gg) * (1f - 0.1f * pinch) * (1f + release01 * 1.8f);
        float hk = Mathf.Max(0.35f, centerHeight);
        float spin = Mathf.Lerp(160f, 820f, gg) + 260f * pinch;
        _spinAngle += spin * dt;
        float erode = Mathf.Lerp(1f, Mathf.Lerp(0.38f, 0.02f, g), Mathf.SmoothStep(0f, 1f, _appear));
        erode = Mathf.Lerp(erode, 1f, release01 * release01);
        float glow = Mathf.Lerp(0.85f, 1.35f, gg) + 0.35f * pinch + 0.12f * Mathf.Sin(Time.time * 30f) * pinch;

        for (int i = 0; i < _tornadoT.Count; i++)
        {
            Transform t = _tornadoT[i];
            float tiltK = Mathf.Lerp(0.85f, 0.45f, gg);   // 溜まるほど水平にそろって、ひとつの渦になる
            t.localPosition = Vector3.up * (hk * CurlLayout[i, 2] * Mathf.Lerp(1.15f, 1f, gg));
            t.localRotation = Quaternion.Euler(0f, _spinAngle * CurlLayout[i, 4] + CurlLayout[i, 5], 0f)
                * Quaternion.Euler(CurlLayout[i, 0] * tiltK, 0f, CurlLayout[i, 1] * tiltK);
            float rr = radius * CurlLayout[i, 3];
            float w = r * CurlLayout[i, 6] * Mathf.Lerp(1.15f, 0.8f, gg) * (1f + 0.4f * pinch);
            t.localScale = new Vector3(rr, w, rr);
            SetProps(_tornado[i], erode, glow);
        }

        // 床の渦: 竜巻の足元で、溜まるほど速く回り、砂から風の色へ寄る
        _groundT.position = transform.position + Vector3.up * 0.035f;
        _groundT.rotation = Quaternion.identity;
        float gs = Mathf.Lerp(r * 2.2f, r * 1.7f, gg) * (1f + release01 * 0.6f);
        _groundT.localScale = new Vector3(gs, 1f, gs);
        _ground.GetPropertyBlock(_mpb);
        _mpb.SetFloat(ErodeId, Mathf.Clamp01(Mathf.Lerp(1f, Mathf.Lerp(0.55f, 0.12f, g), Mathf.SmoothStep(0f, 1f, _appear)) + release01));
        _mpb.SetFloat(SpinId, Mathf.Lerp(0.5f, 2.6f, gg));
        _mpb.SetFloat(GlowId, Mathf.Lerp(0.8f, 1.15f, g));
        _ground.SetPropertyBlock(_mpb);
    }

    /// <summary>魔法陣に溜める形の溜め。巻きは陣の軸のまわりを回り、外から陣の縁へ締まって、陣の面にそろう。</summary>
    void TickGatherIntoCircle(float dt, float g, float gg, float punch, float release01)
    {
        _gatherAge += dt;
        // 魔法陣が先。巻きは少し遅れて、外からにじみ出てくる
        float show = Mathf.Clamp01((_gatherAge - AnchorAppearDelay) / 0.35f);
        float appear = Mathf.SmoothStep(0f, 1f, Mathf.Min(_appear, show));
        float R = _anchorR * punch;
        _gatherRoot.position = _anchorC;
        _gatherRoot.rotation = Quaternion.FromToRotation(Vector3.up, _anchorN);

        float pinch = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.82f, 1f, g));
        // 外（陣の 2.5 倍）から陣の縁（1.05 倍）へ。放つ瞬間は陣の中へ吸い込まれて消える
        float radius = Mathf.Lerp(R * 2.1f, R * 1.05f, gg) * (1f - 0.08f * pinch) * (1f - release01 * 0.7f);
        float spin = Mathf.Lerp(140f, 760f, gg) + 260f * pinch;
        _spinAngle += spin * dt;
        float erode = Mathf.Lerp(1f, Mathf.Lerp(0.42f, 0.03f, g), appear);
        erode = Mathf.Lerp(erode, 1f, release01 * release01);
        float glow = Mathf.Lerp(0.85f, 1.45f, gg) + 0.4f * pinch + 0.12f * Mathf.Sin(Time.time * 30f) * pinch;

        for (int i = 0; i < _tornadoT.Count; i++)
        {
            Transform t = _tornadoT[i];
            // 最初は陣の前後にばらけて傾いている。溜まるほど陣の面に集まり、傾きも無くなって陣の縁に重なる
            float spread = (1f - gg) * (1f - pinch);
            t.localPosition = Vector3.up * (R * (CurlLayout[i, 2] - 0.95f) * 0.9f * spread);
            float tiltK = Mathf.Lerp(0.8f, 0.08f, gg);
            t.localRotation = Quaternion.Euler(0f, _spinAngle * CurlLayout[i, 4] + CurlLayout[i, 5], 0f)
                * Quaternion.Euler(CurlLayout[i, 0] * tiltK, 0f, CurlLayout[i, 1] * tiltK);
            float rr = radius * Mathf.Lerp(CurlLayout[i, 3], 1f, gg);
            float w = R * CurlLayout[i, 6] * Mathf.Lerp(1.1f, 0.65f, gg) * (1f + 0.4f * pinch);
            t.localScale = new Vector3(rr, w, rr);
            SetProps(_tornado[i], erode, glow);
        }

        // 床の渦は陣の真下の床に（陣が床へ落とす力の影）
        Vector3 under = _anchorC; under.y = transform.position.y + 0.035f;
        _groundT.position = under;
        _groundT.rotation = Quaternion.identity;
        float gs = Mathf.Lerp(R * 2.4f, R * 1.6f, gg) * (1f + release01 * 0.6f);
        _groundT.localScale = new Vector3(gs, 1f, gs);
        _ground.GetPropertyBlock(_mpb);
        _mpb.SetFloat(ErodeId, Mathf.Clamp01(Mathf.Lerp(1f, Mathf.Lerp(0.6f, 0.2f, g), appear) + release01));
        _mpb.SetFloat(SpinId, Mathf.Lerp(0.5f, 2.6f, gg));
        _mpb.SetFloat(GlowId, Mathf.Lerp(0.75f, 1.05f, g));
        _ground.SetPropertyBlock(_mpb);
    }

    void TickDash(float dt)
    {
        if (_dashRoot == null || !_dashRoot.gameObject.activeSelf)
            return;
        _dashAppear = Mathf.MoveTowards(_dashAppear, _dashing ? 1f : 0f, dt / (_dashing ? 0.07f : 0.16f));
        if (!_dashing && _dashAppear <= 0.001f)
        {
            _dashRoot.gameObject.SetActive(false);
            return;
        }
        PoseDash();
        _roll += 260f * dt;

        float r = bodyRadius;
        float size = _isPlayer ? 0.85f : 1f;
        float appear = Mathf.SmoothStep(0f, 1f, _dashAppear);
        // 鞘: 鼻先は体の前。後ろの口は体を半分ほど包む
        _sheathT.localPosition = new Vector3(0f, 0f, -r * 0.35f);
        _sheathT.localRotation = Quaternion.Euler(0f, 0f, _roll);
        float open = Mathf.Lerp(1.35f, 1f, appear);
        _sheathT.localScale = new Vector3(r * 1.3f * size * open, r * 1.15f * size * open, r * 2.25f * size * Mathf.Lerp(0.6f, 1f, appear));
        float flicker = 1f + 0.12f * Mathf.Sin(Time.time * 47f) + 0.08f * Mathf.Sin(Time.time * 29f + 1.3f);
        SetProps(_sheath, Mathf.Lerp(1f, 0.04f, appear), (_isPlayer ? 0.75f : 1.1f) * flicker);

        for (int i = 0; i < _helixT.Count; i++)
        {
            _helixT[i].localPosition = Vector3.zero;
            _helixT[i].localRotation = Quaternion.Euler(0f, 0f, _roll * 3.4f + i * 180f);
            _helixT[i].localScale = Vector3.one * r * size;
            SetProps(_helix[i], Mathf.Lerp(1f, 0.08f, appear), _isPlayer ? 0.8f : 1.05f);
        }

        // 鼻先で空気が裂ける欠けた輪を、一定間隔で後ろへ流す
        if (_dashing)
        {
            _nextRip -= dt;
            if (_nextRip <= 0f)
            {
                _nextRip = 0.085f;
                Vector3 c = transform.position + Vector3.up * centerHeight;
                Vector3 nose = c + _dir * (r * 1.5f * size);
                SpawnRip(nose, _dir, r * 0.75f * size, r * 1.55f * size, 0.2f, -_dir * (r * 6f));
            }
        }
    }

    void PoseDash()
    {
        _dashRoot.position = transform.position + Vector3.up * centerHeight;
        _dashRoot.rotation = Quaternion.LookRotation(_dir, Vector3.up);
    }

    void TickTransients(float dt)
    {
        for (int i = _transients.Count - 1; i >= 0; i--)
        {
            Transient tr = _transients[i];
            if (tr.t == null)
            {
                _transients.RemoveAt(i);
                continue;
            }
            tr.age += dt;
            float k = Mathf.Clamp01(tr.age / tr.life);
            float ease = 1f - Mathf.Pow(1f - k, 3.5f);
            tr.t.localScale = Vector3.LerpUnclamped(tr.s0, tr.s1, ease);
            if (tr.shard)
            {
                // 割れた瞬間がいちばん速く、空気に止められながら少し落ちる
                float travel = tr.drag > 0f ? (1f - Mathf.Exp(-tr.drag * tr.age)) / tr.drag : tr.age;
                tr.t.position = tr.p0 + tr.vel * travel + Vector3.down * (0.5f * tr.grav * tr.age * tr.age);
                tr.t.rotation = Quaternion.AngleAxis(tr.angSpeed * dt * Mathf.Exp(-tr.drag * 0.5f * tr.age), tr.axis) * tr.t.rotation;
            }
            else
                tr.t.position = tr.p0 + tr.vel * (tr.age);
            if (!tr.ground && !tr.shard)
                tr.t.rotation = tr.t.rotation * Quaternion.Euler(0f, 0f, tr.roll * dt);
            float erode = Mathf.Clamp01((k - 0.3f) / 0.7f);
            tr.r.GetPropertyBlock(_mpb);
            _mpb.SetFloat(ErodeId, erode * erode * 0.55f + erode * 0.45f);
            if (tr.ground)
                _mpb.SetFloat(SpinId, tr.spin * (1f - k * 0.6f));
            if (tr.shard)
                _mpb.SetFloat(GlowId, tr.spin * (1f + 2f * Mathf.Exp(-tr.age * 22f))); // 割れた瞬間だけ白く光る
            tr.r.SetPropertyBlock(_mpb);
            if (k >= 1f)
            {
                if (tr.ownMesh != null) Destroy(tr.ownMesh);
                Destroy(tr.t.gameObject);
                _transients.RemoveAt(i);
            }
        }
    }

    void SetProps(Renderer r, float erode, float glow)
    {
        r.GetPropertyBlock(_mpb);
        _mpb.SetFloat(ErodeId, Mathf.Clamp01(erode));
        _mpb.SetFloat(GlowId, glow);
        r.SetPropertyBlock(_mpb);
    }

    // ------------------------------------------------------------------ 使い捨て

    void SpawnGroundBurst(Vector3 pos, float s0, float s1, float life, float spin, float dustMix)
    {
        if (_mpb == null) _mpb = new MaterialPropertyBlock();
        var go = new GameObject("WindGroundBurst");
        go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        go.AddComponent<MeshFilter>().sharedMesh = s_discMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = GroundMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.GetPropertyBlock(_mpb);
        _mpb.SetFloat(SpinId, spin);
        _mpb.SetFloat("_DustMix", dustMix);
        mr.SetPropertyBlock(_mpb);
        _transients.Add(new Transient { t = go.transform, r = mr, life = life, s0 = new Vector3(s0, 1f, s0), s1 = new Vector3(s1, 1f, s1), p0 = pos, spin = spin, ground = true });
    }

    void SpawnRip(Vector3 pos, Vector3 facing, float s0, float s1, float life, Vector3 vel)
    {
        if (_mpb == null) _mpb = new MaterialPropertyBlock();
        var go = new GameObject("WindRip");
        Quaternion rot = Quaternion.LookRotation(facing, Vector3.up) * Quaternion.Euler(90f, 0f, 0f) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        go.transform.SetPositionAndRotation(pos, rot);
        go.AddComponent<MeshFilter>().sharedMesh = s_ripMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = RibbonMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.GetPropertyBlock(_mpb);
        _mpb.SetFloat(GlowId, _isPlayer ? 0.8f : 1.1f);
        mr.SetPropertyBlock(_mpb);
        _transients.Add(new Transient { t = go.transform, r = mr, life = life, s0 = Vector3.one * s0, s1 = Vector3.one * s1, p0 = pos, vel = vel, roll = 0f });
    }

    // ------------------------------------------------------------------ 部品

    void EnsureGatherParts()
    {
        if (_gatherRoot != null)
            return;
        _gatherRoot = new GameObject("WindHeroGather").transform;
        _gatherRoot.SetParent(transform, false);
        for (int i = 0; i < CurlLayout.GetLength(0); i++)
        {
            var go = new GameObject("WindCurl" + i);
            go.transform.SetParent(_gatherRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = s_curlMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = RibbonMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _tornado.Add(mr);
            _tornadoT.Add(go.transform);
        }
        var g = new GameObject("GroundSwirl");
        g.transform.SetParent(_gatherRoot, false);
        g.AddComponent<MeshFilter>().sharedMesh = s_discMesh;
        _ground = g.AddComponent<MeshRenderer>();
        _ground.sharedMaterial = GroundMat;
        _ground.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _ground.receiveShadows = false;
        _groundT = g.transform;
        _gatherRoot.gameObject.SetActive(false);
    }

    void EnsureDashParts()
    {
        if (_dashRoot != null)
            return;
        _dashRoot = new GameObject("WindHeroDash").transform;
        _dashRoot.SetParent(transform, false);
        var s = new GameObject("WindSheath");
        s.transform.SetParent(_dashRoot, false);
        s.AddComponent<MeshFilter>().sharedMesh = s_sheathMesh;
        _sheath = s.AddComponent<MeshRenderer>();
        _sheath.sharedMaterial = SheathMat;
        _sheath.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _sheath.receiveShadows = false;
        _sheathT = s.transform;
        for (int i = 0; i < DashHelixCount; i++)
        {
            var h = new GameObject("WindHelix" + i);
            h.transform.SetParent(_dashRoot, false);
            h.AddComponent<MeshFilter>().sharedMesh = s_helixMesh;
            var mr = h.AddComponent<MeshRenderer>();
            mr.sharedMaterial = RibbonMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            _helix.Add(mr);
            _helixT.Add(h.transform);
        }
        _dashRoot.gameObject.SetActive(false);
    }

    static Vector3 Flat(Vector3 d, Vector3 fallback)
    {
        d.y = 0f;
        if (d.sqrMagnitude < 1e-6f)
        {
            d = fallback;
            d.y = 0f;
        }
        return d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
    }

    // ------------------------------------------------------------------ メッシュ

    static int[] Strip(int segments)
    {
        var tris = new int[segments * 6];
        for (int i = 0; i < segments; i++)
        {
            int v = i * 2, t = i * 6;
            tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
            tris[t + 3] = v + 1; tris[t + 4] = v + 3; tris[t + 5] = v + 2;
        }
        return tris;
    }

    /// <summary>
    /// 竜巻の帯（単位の大きさ: 半径 1・高さ 1）。足元（尾）から上（先）へ、+Y まわりに turns 周巻き上がる。
    /// 幅は縦。下は細く寄り、上へ広がる漏斗。UV.x = 尾 0 → 先 1、UV.y = 幅。法線は外向き。
    /// </summary>
    static Mesh BuildTornadoRibbon(int segments, float turns)
    {
        int n = segments + 1;
        var v = new Vector3[n * 2];
        var nrm = new Vector3[n * 2];
        var uv = new Vector2[n * 2];
        var col = new Color[n * 2];
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)segments;
            float a = -u * turns * Mathf.PI * 2f;      // 上から見て時計回りに巻き上がる（回す向きと揃える）
            float y = Mathf.Lerp(0.02f, 1f, u);
            float r = Mathf.Lerp(0.55f, 1.05f, Mathf.Pow(u, 1.25f));
            float w = Mathf.Lerp(0.05f, 0.13f, Mathf.Sin(u * Mathf.PI) * 0.7f + u * 0.3f);
            var c = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
            var outN = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            // 帯は少し内側へ傾ける（上から覗いても見える）
            Vector3 up = (Vector3.up + outN * -0.25f).normalized;
            v[i * 2] = c - up * w * 0.5f;
            v[i * 2 + 1] = c + up * w * 0.5f;
            nrm[i * 2] = nrm[i * 2 + 1] = outN;
            uv[i * 2] = new Vector2(u, 0f);
            uv[i * 2 + 1] = new Vector2(u, 1f);
            col[i * 2] = col[i * 2 + 1] = Color.white;
        }
        var m = new Mesh { name = "WindTornadoRibbon" };
        m.vertices = v; m.normals = nrm; m.uv = uv; m.colors = col; m.triangles = Strip(segments);
        m.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(2.6f, 1.4f, 2.6f));
        return m;
    }

    /// <summary>
    /// 風の巻き（単位: 半径 1、XZ 面、幅は Y で 1）。三日月の弧（arcDeg）を回る向きに進み、先が外側へ渦を巻いて閉じる
    /// （アニメの「風」の記号の形）。UV.x = 尾 0 → 先 1（先は渦の芯）、UV.y = 幅。法線は外向き。
    /// </summary>
    static Mesh BuildCurl(int arcSegments, float arcDeg, int hookSegments, float hookRadius, float hookTurns)
    {
        int segments = arcSegments + hookSegments;
        var pts = new Vector3[segments + 1];
        for (int i = 0; i <= arcSegments; i++)
        {
            float a = -(i / (float)arcSegments) * arcDeg * Mathf.Deg2Rad;
            pts[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
        }
        Vector3 p1 = pts[arcSegments];
        Vector3 d = (p1 - pts[arcSegments - 1]).normalized;
        Vector3 outward = new Vector3(p1.x, 0f, p1.z).normalized;
        Vector3 c = p1 + outward * hookRadius;
        float th0 = Mathf.Atan2(p1.z - c.z, p1.x - c.x);
        Vector3 tPlus = new Vector3(-Mathf.Sin(th0), 0f, Mathf.Cos(th0));
        float sign = Vector3.Dot(tPlus, d) >= 0f ? 1f : -1f;
        for (int k = 1; k <= hookSegments; k++)
        {
            float f = k / (float)hookSegments;
            float th = th0 + sign * f * hookTurns * Mathf.PI * 2f;
            float rr = hookRadius * (1f - 0.78f * f);
            pts[arcSegments + k] = c + new Vector3(Mathf.Cos(th), 0f, Mathf.Sin(th)) * rr;
        }
        // 長さに沿った UV（弧と渦の速さをそろえる）
        var len = new float[segments + 1];
        for (int i = 1; i <= segments; i++) len[i] = len[i - 1] + Vector3.Distance(pts[i], pts[i - 1]);
        int n = segments + 1;
        var v = new Vector3[n * 2];
        var nrm = new Vector3[n * 2];
        var uv = new Vector2[n * 2];
        var col = new Color[n * 2];
        for (int i = 0; i < n; i++)
        {
            float u = len[i] / len[segments];
            Vector3 o = new Vector3(pts[i].x, 0f, pts[i].z);
            if (o.sqrMagnitude < 1e-6f) o = Vector3.forward;
            o.Normalize();
            v[i * 2] = pts[i] + Vector3.down * 0.5f;
            v[i * 2 + 1] = pts[i] + Vector3.up * 0.5f;
            nrm[i * 2] = nrm[i * 2 + 1] = o;
            uv[i * 2] = new Vector2(u, 0f);
            uv[i * 2 + 1] = new Vector2(u, 1f);
            col[i * 2] = col[i * 2 + 1] = Color.white;
        }
        var m = new Mesh { name = "WindCurl" };
        m.vertices = v; m.normals = nrm; m.uv = uv; m.colors = col; m.triangles = Strip(segments);
        m.bounds = new Bounds(Vector3.zero, new Vector3(3.4f, 1.2f, 3.4f));
        return m;
    }

    /// <summary>
    /// 突進の鞘（単位: 半径 1・長さ 1、+Z が鼻先）。放物面: 後ろ（u=0, z=0）は半径 1、鼻先（u=1, z=1）で閉じる。
    /// UV.x = 後ろ 0 → 鼻先 1、UV.y = 一周 0 → 1。
    /// </summary>
    static Mesh BuildSheath(int rings, int sides)
    {
        int cols = sides + 1;
        var v = new Vector3[(rings + 1) * cols];
        var nrm = new Vector3[v.Length];
        var uv = new Vector2[v.Length];
        var col = new Color[v.Length];
        for (int j = 0; j <= rings; j++)
        {
            float u = j / (float)rings;
            float rr = Mathf.Sqrt(Mathf.Max(0f, 1f - u));
            float z = u;
            // 放物面 r^2 = 1 - z の法線: (2x, 2y, 1) を正規化
            for (int i = 0; i <= sides; i++)
            {
                float w = i / (float)sides;
                float a = w * Mathf.PI * 2f;
                float x = Mathf.Cos(a) * rr, y = Mathf.Sin(a) * rr;
                int idx = j * cols + i;
                v[idx] = new Vector3(x, y, z);
                nrm[idx] = new Vector3(2f * x, 2f * y, 1f).normalized;
                uv[idx] = new Vector2(u, w);
                col[idx] = Color.white;
            }
        }
        var tris = new int[rings * sides * 6];
        int t = 0;
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < sides; i++)
            {
                int a = j * cols + i, b = a + 1, c = a + cols, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
        var m = new Mesh { name = "WindSheath" };
        m.vertices = v; m.normals = nrm; m.uv = uv; m.colors = col; m.triangles = tris;
        m.bounds = new Bounds(new Vector3(0f, 0f, 0.5f), new Vector3(2.2f, 2.2f, 1.2f));
        return m;
    }

    /// <summary>XZ 面の 2×2 の板（UV 0〜1、中心 0.5）。法線は上。</summary>
    static Mesh BuildDisc()
    {
        var m = new Mesh { name = "WindDisc" };
        m.vertices = new[] { new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f), new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, 1f) };
        m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
        m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        m.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        m.bounds = new Bounds(Vector3.zero, new Vector3(2f, 0.2f, 2f));
        return m;
    }

    /// <summary>
    /// 突進中に体へ巻き付くらせんの帯（単位: 体の半径、+Z が進む向き）。尾は体の後ろで広く、先は鼻先で細く締まる。幅は軸方向。
    /// </summary>
    static Mesh BuildDashHelix(int segments)
    {
        int n = segments + 1;
        var v = new Vector3[n * 2];
        var nrm = new Vector3[n * 2];
        var uv = new Vector2[n * 2];
        var col = new Color[n * 2];
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)segments;
            float a = u * 300f * Mathf.Deg2Rad;
            float z = Mathf.Lerp(-1.7f, 1.0f, u);
            float r = Mathf.Lerp(0.95f, 0.62f, u * u);
            float w = Mathf.Lerp(0.2f, 0.09f, u);
            var c = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r * 0.9f, z);
            var outN = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            v[i * 2] = c + new Vector3(0f, 0f, -w * 0.5f);
            v[i * 2 + 1] = c + new Vector3(0f, 0f, w * 0.5f);
            nrm[i * 2] = nrm[i * 2 + 1] = outN;
            uv[i * 2] = new Vector2(u, 0f);
            uv[i * 2 + 1] = new Vector2(u, 1f);
            col[i * 2] = col[i * 2 + 1] = Color.white;
        }
        var m = new Mesh { name = "WindDashHelix" };
        m.vertices = v; m.normals = nrm; m.uv = uv; m.colors = col; m.triangles = Strip(segments);
        m.bounds = new Bounds(new Vector3(0f, 0f, -0.6f), new Vector3(3.2f, 3.2f, 4f));
        return m;
    }

    /// <summary>欠けた輪（XZ 面・外径 1）。UV.x = 弧に沿って尾 0 → 先 1（帯の形で両端が抜ける）、UV.y = 幅。</summary>
    static Mesh BuildOpenRing(int segments, float arcDeg, float thickness)
    {
        int n = segments + 1;
        var v = new Vector3[n * 2];
        var nrm = new Vector3[n * 2];
        var uv = new Vector2[n * 2];
        var col = new Color[n * 2];
        float inner = 1f - thickness;
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)segments;
            float a = -u * arcDeg * Mathf.Deg2Rad;
            float x = Mathf.Cos(a), z = Mathf.Sin(a);
            v[i * 2] = new Vector3(x * inner, 0f, z * inner);
            v[i * 2 + 1] = new Vector3(x, 0f, z);
            nrm[i * 2] = nrm[i * 2 + 1] = Vector3.up;
            uv[i * 2] = new Vector2(u, 0f);
            uv[i * 2 + 1] = new Vector2(u, 1f);
            col[i * 2] = col[i * 2 + 1] = Color.white;
        }
        var m = new Mesh { name = "WindOpenRing" };
        m.vertices = v; m.normals = nrm; m.uv = uv; m.colors = col; m.triangles = Strip(segments);
        m.bounds = new Bounds(Vector3.zero, new Vector3(2.2f, 0.2f, 2.2f));
        return m;
    }
}
