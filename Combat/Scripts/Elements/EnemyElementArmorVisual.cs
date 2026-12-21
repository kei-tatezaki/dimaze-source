using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 属性の鎧の見た目（2026-10-21 本人「鎧が全体的に属性風になるように。赤になって燃えてるとか」）。
///
/// <para>
/// 作りは <see cref="PlayerElementBodyAura"/> と同じ: 0.1 秒ごとに体のメッシュを焼いて（BakeMesh）、その表面の点から粒を出す。
/// ・炎: 体が赤橙に光り、全身から炎・炎の舌・火の粉・煙が昇る。割れると白い蒸気が噴き上がって消える<br/>
/// ・水: 体が青く光り、表面を水の膜（半透明の粒）が覆い、きらめきと雫が垂れる。割れると水しぶきが飛び散る<br/>
/// ・風: 体が淡い翠に光り、体のまわりを風の筋が回る。割れると風が輪になって吹き抜ける
/// </para>
/// 体の色: ① 地の色は <see cref="EnemyHitFlash.SetBaseTint"/> に任せる（点滅と同じ _BaseColor なので 1 か所で書く）。
/// ② 光は DIMAZE/Character の <c>_HealGlow</c>（キーワード無しで効く「薄い全体の塗り＋縁」）を、
/// マテリアル番号ごとの MaterialPropertyBlock で足す（点滅が番号ごとの MPB を使うので、Renderer 全体の MPB は無視される）。
/// <para>
/// 2026-10-22 本人「顔には属性を付けない。殻だけ」「攻撃中も崩れないように」:
/// ・メッシュを「殻」と「顔・柔らかい体」に分ける（つながった塊のうち一番大きく体の端から端まで伸びる塊が顔の付いた体。
///   残りの帯・トゲが殻）。分けたメッシュは番号 0 = 殻・1 = 顔の 2 つの番号を持ち、色と光は 0 だけ、粒も殻の点からだけ出す。<br/>
/// ・粒は敵の Transform の中で動かす（Local）。突進・跳躍で体が速く動いても置いていかれない。焼き直しは毎フレーム（回転にも付いていく）。
/// </para>
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyElementArmorVisual : MonoBehaviour
{
    enum VelMode { Normal, Tangent, Down }

    sealed class Layer
    {
        public ParticleSystem Ps;
        public float Rate;
        public Vector2 Speed;
        public VelMode Mode;
        public float Accum;
    }

    static readonly int GlowId = Shader.PropertyToID("_HealGlow");
    static readonly int SweepId = Shader.PropertyToID("_HealSweep");
    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

    EnemyElementArmor _armor;
    ArmorElement _element;
    bool _built;
    readonly List<Layer> _layers = new List<Layer>();
    readonly List<SkinnedMeshRenderer> _meshes = new List<SkinnedMeshRenderer>();
    readonly List<bool[]> _shellMasks = new List<bool[]>();
    readonly HashSet<Renderer> _splitRenderers = new HashSet<Renderer>();
    readonly HashSet<Renderer> _plateRenderers = new HashSet<Renderer>();   // ごろつきの殻の板（番号 0 = 板、1 = 顔、2 = 剥がれた所の柔らかい節）
    GorotsukiShellPlates _plates;

    sealed class SplitInfo { public Mesh Split; public Mesh ShellOnly; public bool[] Shell; }

    // 水の殻（2026-10-22 本人「ゴロツキ水が全然水らしくない」）: 殻の形を少し膨らませた透明の水の膜。骨を共有して体と一緒に動く
    SkinnedMeshRenderer _waterShell;
    MaterialPropertyBlock _shellMpb;
    static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    static readonly int InflateId = Shader.PropertyToID("_Inflate");
    float _shellPop;              // 割れた瞬間、水の膜がふくらんではじけて消える（1 → 0）
    ParticleSystem _splash;       // 割れたときに膜の表面から飛び散る雫
    Material _dropMat;
    static readonly Dictionary<Mesh, SplitInfo> s_splits = new Dictionary<Mesh, SplitInfo>();
    readonly List<Renderer> _tintTargets = new List<Renderer>();
    EnemyHitFlash _flashComp;
    readonly List<Vector3> _surfPos = new List<Vector3>(4000);
    readonly List<Vector3> _surfNrm = new List<Vector3>(4000);
    readonly List<Vector3> _tmpV = new List<Vector3>(4000);
    readonly List<Vector3> _tmpN = new List<Vector3>(4000);
    readonly List<Material> _ownedMats = new List<Material>();
    readonly List<GameObject> _owned = new List<GameObject>();
    Mesh _bake;
    float _nextBake;
    float _intensity;
    float _flash;          // 削れた・戻った瞬間に光を強める
    Light _light;
    MaterialPropertyBlock _mpb;
    ParticleSystem _burst;     // 割れる・削れる・戻るの一発もの（属性ごとの色）
    ParticleSystem _burstSoft; // 煙・蒸気・水しぶきの柔らかい一発もの
    Vector3 _center;

    void Awake()
    {
        _armor = GetComponent<EnemyElementArmor>();
        _mpb = new MaterialPropertyBlock();
    }

    void Start()
    {
        if (_armor != null)
            SetElement(_armor.Element);
    }

    void OnDestroy()
    {
        foreach (Material m in _ownedMats) if (m != null) Destroy(m);
        foreach (GameObject g in _owned) if (g != null) Destroy(g);
        if (_bake != null) Destroy(_bake);
    }

    void OnDisable() => ClearTint();

    public void SetElement(ArmorElement e)
    {
        if (_built && e == _element)
            return;
        _element = e;
        Teardown();
        Build();
    }

    // ------------------------------------------------------------------ 毎フレーム

    void LateUpdate()
    {
        if (!_built)
            return;

        bool armored = _armor != null && _armor.IsArmored;
        _intensity = Mathf.MoveTowards(_intensity, armored ? 1f : 0f, Time.deltaTime * (armored ? 1.2f : 5f));
        _flash = Mathf.MoveTowards(_flash, 0f, Time.deltaTime * 3f);

        RefreshCenter();

        // 焼き直しは毎フレーム（回転・叩きつけの宙返りでも点が体からずれない）。1 体 1800 頂点なので軽い
        if (_intensity > 0.001f)
            BakeSurface();

        if (_intensity > 0.001f && _surfPos.Count > 0)
            EmitSurface(Time.deltaTime);

        ApplyTint();
        UpdateLight();
        UpdateWaterShell();
    }

    void UpdateWaterShell()
    {
        if (_waterShell == null) return;
        _shellPop = Mathf.MoveTowards(_shellPop, 0f, Time.deltaTime * 4f);
        bool armored = _armor != null && _armor.IsArmored;
        float k = armored ? Mathf.Clamp01(_intensity + _flash * 0.5f) : _shellPop;
        bool on = k > 0.01f;
        if (_waterShell.enabled != on) _waterShell.enabled = on;
        if (!on) return;
        if (_shellMpb == null) _shellMpb = new MaterialPropertyBlock();
        _waterShell.GetPropertyBlock(_shellMpb);
        _shellMpb.SetFloat(IntensityId, k * (_element == ArmorElement.Fire ? 0.5f : 1f));
        // はじける間は膜が外へふくらむ
        _shellMpb.SetFloat(InflateId, armored ? 0.03f : 0.03f + (1f - _shellPop) * 0.12f);
        _waterShell.SetPropertyBlock(_shellMpb);
    }

    /// <summary>水の膜の表面から雫が外へ飛び散る（割れたとき）。</summary>
    void EmitSplash(int count)
    {
        if (_splash == null || _surfPos.Count == 0) return;
        Matrix4x4 toWorld = SimToLocal().inverse;
        for (int i = 0; i < count; i++)
        {
            int v = Random.Range(0, _surfPos.Count);
            Vector3 p = toWorld.MultiplyPoint3x4(_surfPos[v]);
            Vector3 n = toWorld.MultiplyVector(_surfNrm[v]).normalized;
            var ep = new ParticleSystem.EmitParams
            {
                position = p,
                velocity = (n * Random.Range(2.5f, 6f) + Vector3.up * Random.Range(1f, 3f)),
                startLifetime = Random.Range(0.5f, 0.9f),
                startSize = Random.Range(0.05f, 0.11f),
                applyShapeToPosition = false,
            };
            _splash.Emit(ep, 1);
        }
    }

    static Material s_fireArmorShell;

    /// <summary>炎の鎧の殻の上を、炎の膜（DIMAZE/FireShell）が這い上がる（2026-10-22 本人「炎もそんな感じのを」）。</summary>
    void CreateFireShell(ElementCatalog cat)
    {
        if (cat.fireShellMaterial == null) return;
        if (s_fireArmorShell == null)
        {
            s_fireArmorShell = new Material(cat.fireShellMaterial) { name = "FireArmorShell (runtime)", hideFlags = HideFlags.DontSave };
            s_fireArmorShell.SetFloat("_UseUVHeight", 0f);
            s_fireArmorShell.SetVector("_FlowAxis", new Vector4(0f, 1f, 0f, 0f));
            s_fireArmorShell.SetFloat("_Cull", 2f);
            s_fireArmorShell.SetFloat("_Inflate", 0.02f);
            s_fireArmorShell.SetFloat("_NoiseScale", 7f);
            s_fireArmorShell.SetFloat("_FlowSpeed", 1.8f);
            s_fireArmorShell.SetFloat("_Burn", 0.35f);   // 殻の形が見えるよう、炎はところどころ
        }
        CreateShellRenderer(s_fireArmorShell, "FireShell");
    }

    /// <summary>氷の鎧の殻（2026-10-28 水 → 氷）。氷の材質が無ければ前の水の膜。</summary>
    void CreateIceShell(ElementCatalog cat)
    {
        Material m = cat.armorIceShellMaterial != null ? cat.armorIceShellMaterial : cat.armorWaterShellMaterial;
        if (m == null) return;
        CreateShellRenderer(m, "IceShell");
    }

    void CreateShellRenderer(Material mat, string goName)
    {
        SkinnedMeshRenderer src = _meshes.Count > 0 ? _meshes[0] : null;
        if (src == null || src.sharedMesh == null) return;
        Mesh mesh;
        if (_plates != null && _plates.Owns(src))
            mesh = _plates.ArmorShellMesh;   // 板が剥がれるたびに板つきの側で更新される
        else
        {
            SplitInfo info = GetSplit(src.sharedMesh);
            mesh = info != null && info.ShellOnly != null ? info.ShellOnly : src.sharedMesh;
        }
        var go = new GameObject(goName);
        go.transform.SetParent(src.transform.parent, false);
        go.transform.localPosition = src.transform.localPosition;
        go.transform.localRotation = src.transform.localRotation;
        go.transform.localScale = src.transform.localScale;
        var smr = go.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = mesh;
        smr.bones = src.bones;
        smr.rootBone = src.rootBone;
        smr.localBounds = src.localBounds;
        smr.updateWhenOffscreen = src.updateWhenOffscreen;
        smr.sharedMaterial = mat;
        smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        smr.receiveShadows = false;
        smr.enabled = false;
        _waterShell = smr;
    }

    Material DropletMaterial(ElementCatalog cat)
    {
        if (cat.waterDropletTexture == null || cat.particleAdditive == null) return null;
        var m = new Material(cat.particleAdditive) { name = "ArmorWaterDrop", hideFlags = HideFlags.DontSave };   // 雫の絵は黒背景なので加算
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", cat.waterDropletTexture);
        if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", cat.waterDropletTexture);
        _ownedMats.Add(m);
        return m;
    }

    /// <summary>
    /// 粒の Local 空間（敵の位置・向き。大きさは含まない: 粒の scalingMode は Local なので親の大きさを無視する）へ。
    /// ゴロツキは 1.65 倍で置かれているので、worldToLocalMatrix を使うと点が体の内側へ縮む。
    /// </summary>
    Matrix4x4 SimToLocal() => Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one).inverse;

    void RefreshCenter()
    {
        if (_meshes.Count > 0 && _meshes[0] != null)
            _center = _meshes[0].bounds.center;
        else
            _center = transform.position + Vector3.up * 0.6f;
    }

    void EmitSurface(float dt)
    {
        // 点・法線・中心は敵の Transform のローカル（粒も Local で動かす）
        Vector3 centerLocal = SimToLocal().MultiplyPoint3x4(_center);
        foreach (Layer l in _layers)
        {
            l.Accum += l.Rate * _intensity * dt;
            int n = Mathf.FloorToInt(l.Accum);
            l.Accum -= n;
            for (int i = 0; i < n; i++)
            {
                int v = Random.Range(0, _surfPos.Count);
                // 炎は上を向いた面から多く出す（下向きの面は 3 回に 2 回引き直す）。上の殻が燃えて見えるように
                if (_element == ArmorElement.Fire && _surfNrm[v].y < 0.1f && Random.value < 0.67f)
                    v = Random.Range(0, _surfPos.Count);
                Vector3 p = _surfPos[v];
                Vector3 nrm = _surfNrm[v];
                float sp = Random.Range(l.Speed.x, l.Speed.y);
                Vector3 vel;
                switch (l.Mode)
                {
                    case VelMode.Tangent:
                    {
                        Vector3 r = p - centerLocal; r.y = 0f;
                        if (r.sqrMagnitude < 1e-4f) r = Vector3.right;
                        Vector3 tan = Vector3.Cross(Vector3.up, r.normalized);
                        vel = tan * sp + r.normalized * (sp * 0.15f) + Vector3.up * Random.Range(0.1f, 0.6f);
                        p += r.normalized * 0.12f;
                        break;
                    }
                    case VelMode.Down:
                        vel = nrm * (sp * 0.2f) + Vector3.down * sp;
                        break;
                    default:
                        vel = nrm * sp;
                        break;
                }
                var ep = new ParticleSystem.EmitParams
                {
                    // 炎の材質は表面に近いと薄くなる（ソフトパーティクル）ので、炎は表面から少し浮かせて出す
                    position = p + nrm * (_element == ArmorElement.Fire ? 0.12f : 0.03f),
                    velocity = vel,
                    applyShapeToPosition = false,
                };
                l.Ps.Emit(ep, 1);
            }
        }
    }

    void BakeSurface()
    {
        _surfPos.Clear();
        _surfNrm.Clear();
        if (_bake == null) _bake = new Mesh { name = "ArmorBake" };
        Matrix4x4 toLocal = SimToLocal();
        for (int mi = 0; mi < _meshes.Count; mi++)
        {
            SkinnedMeshRenderer r = _meshes[mi];
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            bool[] shell = mi < _shellMasks.Count ? _shellMasks[mi] : null;
            r.BakeMesh(_bake, true);
            _bake.GetVertices(_tmpV);
            _bake.GetNormals(_tmpN);
            Matrix4x4 tr = toLocal * r.transform.localToWorldMatrix;
            int step = Mathf.Max(1, _tmpV.Count / 1200);
            for (int i = 0; i < _tmpV.Count; i += step)
            {
                if (shell != null && (i >= shell.Length || !shell[i])) continue;   // 顔からは出さない
                _surfPos.Add(tr.MultiplyPoint3x4(_tmpV[i]));
                _surfNrm.Add(i < _tmpN.Count ? tr.MultiplyVector(_tmpN[i]).normalized : Vector3.up);
            }
        }
    }

    // ------------------------------------------------------------------ 体の色・光

    Color GlowColor()
    {
        float t = Time.time;
        switch (_element)
        {
            case ArmorElement.Fire:
            {
                float flick = 0.75f + Mathf.PerlinNoise(t * 7f, 0.3f) * 0.5f;
                return new Color(1.25f, 0.42f, 0.06f) * flick;
            }
            case ArmorElement.Ice:
            {
                // 氷の色は殻（IceShell）で出すので、体の光は冷たい青白で控えめに
                float wave = 0.9f + Mathf.Sin(t * 1.6f) * 0.1f;
                return new Color(0.35f, 0.65f, 1f) * wave * 0.5f;
            }
            default:
            {
                float wave = 0.8f + Mathf.Sin(t * 5f) * 0.2f;
                return new Color(0.45f, 1.1f, 0.75f) * wave * 0.8f;
            }
        }
    }

    void SetGlow(Color c)
    {
        if (_mpb == null) _mpb = new MaterialPropertyBlock();
        for (int i = 0; i < _tintTargets.Count; i++)
        {
            Renderer r = _tintTargets[i];
            if (r == null) continue;
            int n = _splitRenderers.Contains(r) ? 1 : r.sharedMaterials.Length;   // 分けたメッシュは殻（0）だけ光らせる
            bool plates = _plateRenderers.Contains(r);
            for (int m = 0; m < (plates ? 3 : n); m++)
            {
                if (plates && m == 1) continue;   // 板つき: 板（0）と柔らかい節（2）を光らせ、顔（1）は光らせない
                r.GetPropertyBlock(_mpb, m);
                _mpb.SetColor(GlowId, c);
                _mpb.SetVector(SweepId, new Vector4(-100f, 1f, 0f, 0f));
                _mpb.SetColor(EmissionId, c * 0.45f);   // URP Lit の殻（リアル調）は _HealGlow が無いので発光で光らせる
                r.SetPropertyBlock(_mpb, m);
            }
        }
    }

    /// <summary>地の色（白い体に掛ける）。炎は焼けた赤、水は青、風は淡い翠。</summary>
    Color BaseTint() => BaseTintOf(_element);

    /// <summary>属性ごとの地の色（剥がれた殻の欠片の色にも使う）。</summary>
    public static Color BaseTintOf(ArmorElement element)
    {
        switch (element)
        {
            case ArmorElement.Fire: return new Color(0.62f, 0.16f, 0.05f);   // 焼けた赤（明るい桃色にならないよう暗め。光は _HealGlow の橙で足す）
            case ArmorElement.Ice: return new Color(0.7f, 0.85f, 1f);   // 霜をかぶった青白
            default: return new Color(0.62f, 0.92f, 0.74f);
        }
    }

    float FillAmount()
    {
        switch (_element)
        {
            case ArmorElement.Fire: return 0.32f;   // 体全体を橙に光らせる（燃えている）
            case ArmorElement.Ice: return 0.08f;
            default: return 0.15f;
        }
    }

    void ApplyTint()
    {
        float k = _intensity + _flash * 1.5f;
        Color c = GlowColor() * (k * 0.7f);
        c.a = FillAmount() * k;   // 体全体の塗り（a）＋縁（rgb）
        SetGlow(k > 0.001f ? c : Color.clear);
        if (_flashComp != null)
            _flashComp.SetBaseTint(Color.Lerp(Color.white, BaseTint(), Mathf.Clamp01(_intensity)));
    }

    void ClearTint()
    {
        SetGlow(Color.clear);
        if (_flashComp != null)
            _flashComp.SetBaseTint(Color.white);
    }

    void UpdateLight()
    {
        if (_light == null) return;
        float k = _intensity + _flash;
        _light.enabled = k > 0.01f;
        if (!_light.enabled) return;
        _light.transform.position = _center + Vector3.up * 0.4f;
        float t = Time.time;
        switch (_element)
        {
            case ArmorElement.Fire:
                _light.color = new Color(1f, 0.5f, 0.18f);
                _light.intensity = (1.4f + Mathf.PerlinNoise(t * 9f, 0.2f) * 1.0f) * k;
                break;
            case ArmorElement.Ice:
                _light.color = new Color(0.6f, 0.85f, 1f);
                _light.intensity = 0.8f * k;
                break;
            default:
                _light.color = new Color(0.6f, 1f, 0.8f);
                _light.intensity = 0.55f * k;
                break;
        }
    }

    // ------------------------------------------------------------------ 一発もの

    public void PlayChip(Vector3 at, float remain01)
    {
        _flash = 1f;
        EmitBurst(at, 14, 2.5f, 0.35f);
    }

    public void PlayResist(Vector3 at)
    {
        _flash = 0.6f;
        EmitBurst(at, 8, 1.2f, 0.25f);
    }

    public void PlayBreak(Vector3 at, bool weakness)
    {
        _flash = 0f;
        _intensity = Mathf.Min(_intensity, 0.6f);
        Vector3 c = _center;
        switch (_element)
        {
            case ArmorElement.Fire:
                // 消火: 白い蒸気が勢いよく噴き上がり、火の粉が散る
                EmitSoft(c, weakness ? 38 : 26, new Vector2(1.2f, 3.2f), new Vector2(0.5f, 1.2f), new Color(0.92f, 0.92f, 0.95f, 0.55f), up: 1.6f);
                EmitBurst(c, 40, 4.5f, 0.6f);
                break;
            case ArmorElement.Ice:
                // 吹き砕く: 氷の殻が割れて、表面から氷のかけらが飛び散り、白い冷気が広がる（2026-10-28 水 → 氷）
                if (ElementCatalog.Instance != null)
                    ElementHitVfx.SpawnOreBreak(ElementKind.Ice, c, transform.position);
                _shellPop = 1f;
                EmitSplash(weakness ? 120 : 85);
                EmitBurst(c, 50, 4.5f, 0.45f);
                EmitSoft(c, 16, new Vector2(0.8f, 2f), new Vector2(0.5f, 1f), new Color(0.9f, 0.96f, 1f, 0.4f), up: 0.2f);
                break;
            default:
                // 風が輪になって吹き抜ける
                EmitRing(c, 70, 7f);
                EmitSoft(c, 12, new Vector2(2f, 4f), new Vector2(0.4f, 0.8f), new Color(0.85f, 0.95f, 0.9f, 0.25f), up: 0.2f);
                break;
        }
    }

    public void PlayReform()
    {
        _flash = 1f;
        if (_surfPos.Count == 0) BakeSurface();
        for (int i = 0; i < 40 && _surfPos.Count > 0; i++)
        {
            int v = Random.Range(0, _surfPos.Count);
            EmitBurst(SimToLocal().inverse.MultiplyPoint3x4(_surfPos[v]), 1, 1.2f, 0.3f);
        }
    }

    void EmitBurst(Vector3 at, int count, float speed, float life)
    {
        if (_burst == null) return;
        for (int i = 0; i < count; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            if (_element == ArmorElement.Fire) dir.y = Mathf.Abs(dir.y) + 0.3f;
            var ep = new ParticleSystem.EmitParams
            {
                position = at,
                velocity = dir.normalized * Random.Range(speed * 0.4f, speed),
                startLifetime = Random.Range(life * 0.6f, life * 1.4f),
                applyShapeToPosition = false,
            };
            _burst.Emit(ep, 1);
        }
    }

    void EmitRing(Vector3 at, int count, float speed)
    {
        if (_burst == null) return;
        for (int i = 0; i < count; i++)
        {
            float a = i / (float)count * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(a), Random.Range(-0.05f, 0.15f), Mathf.Sin(a));
            var ep = new ParticleSystem.EmitParams
            {
                position = at + dir * 0.3f,
                velocity = dir * Random.Range(speed * 0.7f, speed),
                startLifetime = Random.Range(0.3f, 0.5f),
                applyShapeToPosition = false,
            };
            _burst.Emit(ep, 1);
        }
    }

    void EmitSoft(Vector3 at, int count, Vector2 speed, Vector2 size, Color color, float up)
    {
        if (_burstSoft == null) return;
        for (int i = 0; i < count; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.5f + up * 0.5f;
            var ep = new ParticleSystem.EmitParams
            {
                position = at + Random.insideUnitSphere * 0.3f,
                velocity = dir.normalized * Random.Range(speed.x, speed.y),
                startSize = Random.Range(size.x, size.y),
                startColor = color,
                startLifetime = Random.Range(0.9f, 1.8f),
                applyShapeToPosition = false,
            };
            _burstSoft.Emit(ep, 1);
        }
    }

    // ------------------------------------------------------------------ 組み立て

    void CollectBody()
    {
        _meshes.Clear();
        _shellMasks.Clear();
        _tintTargets.Clear();
        _flashComp = GetComponent<EnemyHitFlash>();
        _plates = GetComponent<GorotsukiShellPlates>();
        _plateRenderers.Clear();
        foreach (SkinnedMeshRenderer r in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r == null) continue;
            _meshes.Add(r);
            _shellMasks.Add(SplitFace(r));
            _tintTargets.Add(r);
        }
    }

    /// <summary>
    /// 顔（顔の付いた柔らかい体）と殻を分ける。分けたメッシュに差し替え、番号 1（顔）には地の色を乗せない。
    /// 返り値: 頂点ごとの「殻か」。分けられないメッシュは null（全体に付ける）。
    /// </summary>
    bool[] SplitFace(SkinnedMeshRenderer r)
    {
        Mesh src = r.sharedMesh;
        if (src == null) return null;
        if (_plates != null && _plates.Owns(r))
        {
            // 板つきのごろつき: 板つきの側がもう 3 つに分けている。顔（1）と柔らかい節（2）には地の色を乗せない
            _splitRenderers.Add(r);
            _plateRenderers.Add(r);
            if (_flashComp != null)
            {
                _flashComp.SetTintExcluded(r, 1, true);
                _flashComp.SetTintExcluded(r, 2, true);
            }
            return _plates.ArmorMask;
        }
        SplitInfo info = GetSplit(src);
        if (info == null || info.Split == null) return null;
        if (r.sharedMesh != info.Split)
        {
            Material[] mats = r.sharedMaterials;
            if (mats.Length != 1) return null;
            r.sharedMesh = info.Split;
            r.sharedMaterials = new[] { mats[0], mats[0] };
        }
        _splitRenderers.Add(r);
        if (_flashComp != null)
            _flashComp.SetTintExcluded(r, 1, true);
        return info.Shell;
    }

    static SplitInfo GetSplit(Mesh src)
    {
        if (s_splits.TryGetValue(src, out SplitInfo hit)) return hit;
        SplitInfo info = null;
        try { info = BuildSplit(src); }
        catch (System.Exception e) { Debug.LogWarning("[ElementArmorVisual] 顔と殻を分けられなかった: " + e.Message); }
        s_splits[src] = info;
        if (info != null && info.Split != null) s_splits[info.Split] = info;
        return info;
    }

    static SplitInfo BuildSplit(Mesh src)
    {
        if (!src.isReadable || src.subMeshCount != 1) return null;
        Vector3[] v = src.vertices;
        int[] tri = src.triangles;
        int n = v.Length;
        int[] par = new int[n];
        for (int i = 0; i < n; i++) par[i] = i;
        int Find(int x) { while (par[x] != x) { par[x] = par[par[x]]; x = par[x]; } return x; }
        void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) par[a] = b; }
        var weld = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < n; i++)
        {
            var k = new Vector3Int(Mathf.RoundToInt(v[i].x * 1e4f), Mathf.RoundToInt(v[i].y * 1e4f), Mathf.RoundToInt(v[i].z * 1e4f));
            if (weld.TryGetValue(k, out int j)) Union(i, j); else weld[k] = i;
        }
        for (int i = 0; i + 2 < tri.Length; i += 3) { Union(tri[i], tri[i + 1]); Union(tri[i + 1], tri[i + 2]); }
        var mins = new Dictionary<int, Vector3>();
        var maxs = new Dictionary<int, Vector3>();
        for (int i = 0; i < n; i++)
        {
            int c = Find(i);
            if (!mins.ContainsKey(c)) { mins[c] = v[i]; maxs[c] = v[i]; }
            else { mins[c] = Vector3.Min(mins[c], v[i]); maxs[c] = Vector3.Max(maxs[c], v[i]); }
        }
        if (mins.Count < 2) return null;
        int best = -1; float bestD = 0f, secondD = 0f;
        foreach (var kv in mins)
        {
            float d = (maxs[kv.Key] - kv.Value).magnitude;
            if (d > bestD) { secondD = bestD; bestD = d; best = kv.Key; }
            else if (d > secondD) secondD = d;
        }
        // 体の端から端まで伸びる塊がはっきり一番大きいときだけ「顔の付いた体」とみなす
        if (best < 0 || bestD < secondD * 1.25f) return null;
        var shell = new bool[n];
        for (int i = 0; i < n; i++) shell[i] = Find(i) != best;
        var shellTris = new List<int>(tri.Length);
        var faceTris = new List<int>(tri.Length / 4);
        for (int i = 0; i + 2 < tri.Length; i += 3)
        {
            List<int> dst = shell[tri[i]] ? shellTris : faceTris;
            dst.Add(tri[i]); dst.Add(tri[i + 1]); dst.Add(tri[i + 2]);
        }
        if (faceTris.Count == 0 || shellTris.Count == 0) return null;
        Mesh split = Object.Instantiate(src);
        split.name = src.name + "_ArmorSplit";
        split.subMeshCount = 2;
        split.SetTriangles(shellTris, 0, false);
        split.SetTriangles(faceTris, 1, false);
        split.UploadMeshData(false);
        Mesh shellOnly = Object.Instantiate(src);
        shellOnly.name = src.name + "_ArmorShellOnly";
        shellOnly.subMeshCount = 1;
        shellOnly.SetTriangles(shellTris, 0, false);
        shellOnly.UploadMeshData(false);
        return new SplitInfo { Split = split, ShellOnly = shellOnly, Shell = shell };
    }

    void Teardown()
    {
        ClearTint();
        if (_waterShell != null) { Destroy(_waterShell.gameObject); _waterShell = null; }
        if (_splash != null) { Destroy(_splash.gameObject); _splash = null; }
        foreach (Layer l in _layers) if (l.Ps != null) Destroy(l.Ps.gameObject);
        _layers.Clear();
        if (_burst != null) Destroy(_burst.gameObject);
        if (_burstSoft != null) Destroy(_burstSoft.gameObject);
        _burst = null;
        _burstSoft = null;
        _built = false;
    }

    void Build()
    {
        CollectBody();
        ElementCatalog cat = ElementCatalog.Instance;
        if (cat == null)
        {
            Debug.LogWarning("[ElementArmorVisual] ElementCatalog が見つからないので鎧の粒を出せません", this);
            _built = true;
            return;
        }

        switch (_element)
        {
            case ArmorElement.Fire:
            {
                Material flameMat = cat.armorFlameMaterial != null ? cat.armorFlameMaterial : cat.particleAdditive;
                Material tongueMat = cat.armorFlameStretchMaterial != null ? cat.armorFlameStretchMaterial : cat.particleAdditive;
                // 炎: 縦長のしずく形の炎が体中から立ちのぼる（黒体の色: 黄 → 橙 → 赤）
                _layers.Add(Surface("ArmorFlames", flameMat, 620f, VelMode.Normal, ps =>
                {
                    Main(ps, new Vector2(0.26f, 0.44f), new Vector2(0.2f, 0.34f), new Vector2(0f, 0.08f));
                    var m = ps.main;
                    m.startSize3D = true;
                    m.startSizeX = new ParticleSystem.MinMaxCurve(0.2f, 0.34f);
                    m.startSizeY = new ParticleSystem.MinMaxCurve(0.38f, 0.66f);
                    m.startSizeZ = 1f;
                    m.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
                    Rise(ps, 1.1f, 0.35f);
                    Fade(ps, new[] { Key(1f, 0.62f, 0.2f, 0f, 0f), Key(1f, 0.42f, 0.08f, 1f, 0.12f), Key(0.95f, 0.2f, 0.03f, 0.85f, 0.5f), Key(0.5f, 0.05f, 0.02f, 0f, 1f) });
                    Grow(ps, 0.7f, 1f, 0.35f);
                }));
                // 炎の舌: 上へ伸びる細い光の筋（加算・伸ばし）。これがあると「燃えている」に見える
                _layers.Add(Surface("ArmorFlameTongues", tongueMat, 220f, VelMode.Normal, ps =>
                {
                    Main(ps, new Vector2(0.16f, 0.3f), new Vector2(0.05f, 0.09f), new Vector2(0.2f, 0.5f));
                    Rise(ps, 2.6f, 0.9f);
                    Fade(ps, new[] { Key(1f, 0.95f, 0.65f, 0f, 0f), Key(1f, 0.75f, 0.3f, 0.9f, 0.15f), Key(1f, 0.35f, 0.06f, 0.55f, 0.6f), Key(0.6f, 0.1f, 0.03f, 0f, 1f) });
                    Stretch(ps, 0.09f);
                }));
                _layers.Add(Surface("ArmorSmoke", cat.particleAlpha, 20f, VelMode.Normal, ps =>
                {
                    Main(ps, new Vector2(0.9f, 1.4f), new Vector2(0.16f, 0.26f), new Vector2(0.1f, 0.3f));
                    Rise(ps, 0.9f, 0.4f);
                    Fade(ps, new[] { Key(0.25f, 0.2f, 0.18f, 0f, 0f), Key(0.22f, 0.18f, 0.16f, 0.28f, 0.25f), Key(0.4f, 0.38f, 0.37f, 0f, 1f) });
                    Grow(ps, 0.6f, 2.4f, 0f);
                }));
                _layers.Add(Surface("ArmorEmbers", cat.particleAdditive, 35f, VelMode.Normal, ps =>
                {
                    Main(ps, new Vector2(0.5f, 1.1f), new Vector2(0.015f, 0.035f), new Vector2(0.3f, 1f));
                    Rise(ps, 1.2f, 1.2f);
                    Fade(ps, new[] { Key(1f, 0.9f, 0.6f, 1f, 0f), Key(1f, 0.55f, 0.15f, 1f, 0.5f), Key(0.9f, 0.25f, 0.05f, 0f, 1f) });
                    Stretch(ps, 0.06f);
                }));
                CreateFireShell(cat);   // 殻の上を炎の膜が這い上がる
                _burst = OneShot("ArmorBurst", cat.particleAdditive, ps =>
                {
                    Main(ps, new Vector2(0.3f, 0.6f), new Vector2(0.025f, 0.06f), Vector2.zero);
                    var m = ps.main; m.gravityModifier = -0.2f;
                    Fade(ps, new[] { Key(1f, 0.95f, 0.7f, 1f, 0f), Key(1f, 0.5f, 0.12f, 1f, 0.5f), Key(0.8f, 0.2f, 0.05f, 0f, 1f) });
                    Stretch(ps, 0.05f);
                });
                break;
            }
            case ArmorElement.Ice:
            {
                // 氷の殻（結晶の面・ひび・霜・きらめき）。粒は「沈む冷気」「霜のきらめき」「こぼれる氷の粒」（2026-10-28 水 → 氷）
                CreateIceShell(cat);
                _splash = OneShot("ArmorIceShards", cat.particleAdditive, ps =>
                {
                    Main(ps, new Vector2(0.45f, 0.8f), new Vector2(0.04f, 0.09f), Vector2.zero);
                    var m = ps.main; m.gravityModifier = 1.6f;
                    m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                    Fade(ps, new[] { Key(1f, 1f, 1f, 1f, 0f), Key(0.75f, 0.92f, 1f, 0.95f, 0.6f), Key(0.5f, 0.78f, 1f, 0f, 1f) });
                    var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-8f, 8f);
                });
                // 体から沈んで床へ流れる白い冷気（ドライアイスの煙のように、下へ・ゆっくり）
                _layers.Add(Surface("ArmorFrostMist", cat.particleAlpha, 16f, VelMode.Down, ps =>
                {
                    Main(ps, new Vector2(1f, 1.6f), new Vector2(0.18f, 0.3f), new Vector2(0.05f, 0.2f));
                    var m = ps.main; m.gravityModifier = 0.04f;
                    Fade(ps, new[] { Key(0.92f, 0.97f, 1f, 0f, 0f), Key(0.85f, 0.93f, 1f, 0.22f, 0.3f), Key(0.8f, 0.9f, 1f, 0f, 1f) });
                    Grow(ps, 0.6f, 1.8f, 2.4f);
                }));
                // 一瞬光る霜のきらめき（小さく鋭く）
                _layers.Add(Surface("ArmorIceGlints", cat.particleAdditive, 60f, VelMode.Normal, ps =>
                {
                    Main(ps, new Vector2(0.08f, 0.2f), new Vector2(0.025f, 0.055f), Vector2.zero);
                    Fade(ps, new[] { Key(1f, 1f, 1f, 0f, 0f), Key(1f, 1f, 1f, 1f, 0.25f), Key(0.75f, 0.92f, 1f, 0f, 1f) });
                    Grow(ps, 0.4f, 1.2f, 0.2f);
                }));
                // 表面からこぼれ落ちる細かい氷の粒
                _layers.Add(Surface("ArmorIceDust", cat.particleAdditive, 22f, VelMode.Down, ps =>
                {
                    Main(ps, new Vector2(0.5f, 0.9f), new Vector2(0.012f, 0.025f), new Vector2(0.05f, 0.2f));
                    var m = ps.main; m.gravityModifier = 0.35f;
                    Fade(ps, new[] { Key(1f, 1f, 1f, 0.9f, 0f), Key(0.8f, 0.93f, 1f, 0.8f, 0.6f), Key(0.6f, 0.85f, 1f, 0f, 1f) });
                }));
                _burst = OneShot("ArmorBurst", cat.particleAdditive, ps =>
                {
                    Main(ps, new Vector2(0.35f, 0.6f), new Vector2(0.03f, 0.07f), Vector2.zero);
                    var m = ps.main; m.gravityModifier = 1.4f;
                    Fade(ps, new[] { Key(1f, 1f, 1f, 1f, 0f), Key(0.75f, 0.92f, 1f, 0.9f, 0.6f), Key(0.5f, 0.78f, 1f, 0f, 1f) });
                    Stretch(ps, 0.03f);
                });
                break;
            }
            default:
            {
                _layers.Add(Surface("ArmorWindStreaks", cat.particleAdditive, 240f, VelMode.Tangent, ps =>
                {
                    Main(ps, new Vector2(0.28f, 0.5f), new Vector2(0.035f, 0.06f), new Vector2(2.4f, 4f));
                    Fade(ps, new[] { Key(0.85f, 1f, 0.92f, 0f, 0f), Key(0.75f, 1f, 0.88f, 1f, 0.2f), Key(0.65f, 0.95f, 0.82f, 0f, 1f) });
                    Stretch(ps, 0.12f);
                    var n = ps.noise; n.enabled = true; n.strength = 0.6f; n.frequency = 2f; n.quality = ParticleSystemNoiseQuality.Low;
                }));
                _layers.Add(Surface("ArmorWindWisps", cat.particleAlpha, 26f, VelMode.Tangent, ps =>
                {
                    Main(ps, new Vector2(0.5f, 0.9f), new Vector2(0.25f, 0.45f), new Vector2(0.8f, 1.6f));
                    Fade(ps, new[] { Key(0.85f, 0.97f, 0.92f, 0f, 0f), Key(0.8f, 0.97f, 0.9f, 0.28f, 0.3f), Key(0.8f, 0.97f, 0.9f, 0f, 1f) });
                    Grow(ps, 0.6f, 1.2f, 1.6f);
                }));
                _burst = OneShot("ArmorBurst", cat.particleAdditive, ps =>
                {
                    Main(ps, new Vector2(0.3f, 0.5f), new Vector2(0.03f, 0.06f), Vector2.zero);
                    Fade(ps, new[] { Key(0.9f, 1f, 0.95f, 1f, 0f), Key(0.8f, 1f, 0.9f, 0.8f, 0.5f), Key(0.7f, 0.95f, 0.85f, 0f, 1f) });
                    Stretch(ps, 0.1f);
                });
                break;
            }
        }

        _burstSoft = OneShot("ArmorBurstSoft", cat.particleAlpha, ps =>
        {
            Main(ps, new Vector2(1f, 1.8f), new Vector2(0.5f, 1f), Vector2.zero);
            Rise(ps, 0.5f, 0.4f);
            Fade(ps, new[] { Key(1f, 1f, 1f, 0f, 0f), Key(1f, 1f, 1f, 1f, 0.15f), Key(1f, 1f, 1f, 0f, 1f) });
            Grow(ps, 0.6f, 1.6f, 2.2f);
            var d = ps.limitVelocityOverLifetime; d.enabled = true; d.dampen = 0.08f; d.limit = 0.6f;
        });

        if (_light == null)
        {
            var lg = new GameObject("ArmorLight");
            lg.transform.SetParent(transform, false);
            _light = lg.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.shadows = LightShadows.None;
            _light.range = 3f;
            _owned.Add(lg);
        }

        _intensity = 0f;
        _built = true;
    }

    Layer Surface(string name, Material mat, float rate, VelMode mode, System.Action<ParticleSystem> setup)
    {
        ParticleSystem ps = CreatePs(name, mat, setup);
        // 体に付く粒は敵の中で動かす（突進・跳躍で置いていかれない）。親は敵のルートで位置・回転とも 0 なので Local = 敵の空間
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        Vector2 speed = new Vector2(ps.main.startSpeed.constantMin, ps.main.startSpeed.constantMax);
        var l = new Layer { Ps = ps, Rate = rate, Speed = speed, Mode = mode };
        return l;
    }

    ParticleSystem OneShot(string name, Material mat, System.Action<ParticleSystem> setup) => CreatePs(name, mat, setup);

    ParticleSystem CreatePs(string name, Material mat, System.Action<ParticleSystem> setup)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;   // 体に付く粒は Surface() で Local にする
        main.maxParticles = 1200;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var sh = ps.shape; sh.enabled = false;
        var em = ps.emission; em.enabled = false;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        setup(ps);
        ps.Play();
        return ps;
    }

    static void Main(ParticleSystem ps, Vector2 life, Vector2 size, Vector2 speed)
    {
        var m = ps.main;
        m.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
        m.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        m.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
    }

    static void Rise(ParticleSystem ps, float up, float turbulence)
    {
        var v = ps.velocityOverLifetime;
        v.enabled = true;
        v.space = ParticleSystemSimulationSpace.World;
        v.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        v.y = new ParticleSystem.MinMaxCurve(up * 0.7f, up * 1.3f);
        v.z = new ParticleSystem.MinMaxCurve(0f, 0f);
        if (turbulence > 0f)
        {
            var n = ps.noise;
            n.enabled = true;
            n.strength = turbulence;
            n.frequency = 1.6f;
            n.scrollSpeed = 1.2f;
            n.quality = ParticleSystemNoiseQuality.Low;
        }
    }

    static void Sheet(ParticleSystem ps, int x, int y)
    {
        var s = ps.textureSheetAnimation;
        s.enabled = true;
        s.numTilesX = x;
        s.numTilesY = y;
        s.timeMode = ParticleSystemAnimationTimeMode.Lifetime;
        s.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.3f * x * y);
    }

    struct K { public Color C; public float T; }
    static K Key(float r, float g, float b, float a, float t) => new K { C = new Color(r, g, b, a), T = t };

    static void Fade(ParticleSystem ps, K[] keys)
    {
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        var ck = new GradientColorKey[keys.Length];
        var ak = new GradientAlphaKey[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            ck[i] = new GradientColorKey(new Color(keys[i].C.r, keys[i].C.g, keys[i].C.b), keys[i].T);
            ak[i] = new GradientAlphaKey(keys[i].C.a, keys[i].T);
        }
        g.SetKeys(ck, ak);
        col.color = g;
    }

    static void Grow(ParticleSystem ps, float start, float mid, float end)
    {
        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, start), new Keyframe(0.5f, mid), new Keyframe(1f, end)));
    }

    static void Stretch(ParticleSystem ps, float velocityScale)
    {
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = velocityScale;
        r.lengthScale = 1.5f;
    }

    Material FlameAlphaMaterial(ElementCatalog cat)
    {
        Texture tex = null;
        if (cat.fireFlipbookSource != null)
            foreach (ParticleSystem ps in cat.fireFlipbookSource.GetComponentsInChildren<ParticleSystem>(true))
                if (ps.name == "FlameShell")
                {
                    Material src = ps.GetComponent<ParticleSystemRenderer>().sharedMaterial;
                    if (src != null && src.HasProperty("_BaseMap")) tex = src.GetTexture("_BaseMap");
                }
        var m = new Material(cat.particleAlpha) { hideFlags = HideFlags.DontSave, name = "ArmorFlameAlpha" };
        if (tex != null) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(1.6f, 1.6f, 1.6f, 1f));
        _ownedMats.Add(m);
        return m;
    }
}
