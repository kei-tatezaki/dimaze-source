using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 属性バフ中、体全体に属性をまとわせる（2026-10-12 太郎「もっとリアル調に。体全体を燃やしたり雷を散らしたりして、何の能力か分かりやすく」）。
/// <para>
/// 体のメッシュ（SkinnedMeshRenderer）の表面から粒を出す。パーティクルの Shape（Skinned Mesh Renderer）は、このキャラの
/// メッシュ（骨で 100 倍・向きも骨側）だと体の外へずれて出たので、0.1 秒ごとに今の形を焼いて（BakeMesh）、その頂点から自分で出す。
/// 資料:
/// ・炎: 焚き火の作例（80.lv）は炎を骨組みのメッシュの上の点から出し、出した直後はすぐ不透明にして（ぽんと出ない）、
///   動きの向きに伸ばす。写実の炎のコツ（realtimevfx.com）: 加算ではなく半透明で重ねる（加算だと暗い赤・橙が白く飛ぶ）、
///   色は黒体放射（熱いほど白→黄→橙→赤）、大きくゆっくりの炎と小さく速い炎を混ぜる、煙を足す、光を置いて周りを照らす<br/>
/// ・雷: 実物の落雷は 1 回の光で平均 3〜4 回の放電が、50〜85 ミリ秒おきに同じ道を通って光り直す（NHESS 2021）。
///   体の上の 2 点を結ぶ稲妻を、同じ道で 2〜3 回光らせる。芯は白、光は青紫。火花と、体の表面の淡いコロナ<br/>
/// ・氷: 霜は空気中の水蒸気が冷たい面で直接氷の結晶になり、空気を含むので白〜銀色に見える（Royal Meteorological Society）。
///   体の表面に白い霜の粒が付いては消え、冷たい空気は重いので白い冷気が下へ流れる<br/>
/// ・毒: 体から黄緑〜紫の毒気がゆっくり立ちのぼり、表面で泡が膨らんで弾け、雫が垂れる
/// </para>
/// 付いている属性は全部同時に出す。粒は体の大きいメッシュ（頭・腕／上着／脚／髪）から、頂点数に応じて分けて出す。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerElementBodyAura : MonoBehaviour
{
    sealed class Layer
    {
        public ParticleSystem Ps;
        public float Rate;
        public Vector2 Speed;
        public float Accum;
    }

    // 焼いた体の表面（ワールド座標の頂点と法線）
    readonly List<Vector3> _surfPos = new List<Vector3>(16000);
    readonly List<Vector3> _surfNrm = new List<Vector3>(16000);
    readonly List<Vector3> _tmpV = new List<Vector3>(8000);
    readonly List<Vector3> _tmpN = new List<Vector3>(8000);
    Mesh _bake;
    float _nextBake;

    static readonly string[] BodyMeshes = { "hero.001", "hero.009", "hero.008", "hero.005", "hero.002" };
    static readonly string[] ArcBones =
    {
        "spine", "chest", "neck", "head", "upper_arm.L", "forearm.L", "hand.L", "upper_arm.R", "forearm.R", "hand.R",
        "thigh.L", "shin.L", "foot.L", "thigh.R", "shin.R", "foot.R", "hips",
    };

    PlayerElementBuffController _buff;

    /// <summary>
    /// バフ以外で体にまとわせる属性（2026-11-16 火傷: 燃えている間は体全体から炎が上がる）。
    /// 敵にも付けて使う（<see cref="AnyBodyMesh"/> を ON に）。
    /// </summary>
    public ElementMask ExtraMask;
    /// <summary>ON: 体のメッシュの名前を問わず、読めるメッシュ全部から出す（敵用）。</summary>
    public bool AnyBodyMesh;

    /// <summary>この体に火傷の炎をまとわせる／やめる（敵にも付く）。</summary>
    public static void SetBurning(GameObject root, bool on)
    {
        if (root == null) return;
        var aura = root.GetComponent<PlayerElementBodyAura>();
        if (aura == null)
        {
            if (!on) return;
            aura = root.AddComponent<PlayerElementBodyAura>();
            aura.AnyBodyMesh = !root.CompareTag("Player");
        }
        if (on) aura.ExtraMask |= ElementMask.Fire;
        else aura.ExtraMask &= ~ElementMask.Fire;
    }
    readonly List<SkinnedMeshRenderer> _meshes = new List<SkinnedMeshRenderer>();
    readonly List<float> _weights = new List<float>();
    readonly List<Transform> _bones = new List<Transform>();
    readonly Dictionary<ElementKind, List<Layer>> _layers = new Dictionary<ElementKind, List<Layer>>();
    readonly List<Material> _ownedMats = new List<Material>();
    Light _light;
    float _nextArcBurst;
    float _intensity;   // 0〜1（付いた／切れたときになめらかに）

    struct Restrike { public Transform A, B; public Vector3 OffA, OffB; public float At; public float Width; }

    // 氷: 体の一部が凍りつく（2026-10-12 太郎「氷は一部体が凍ってる風に」）。骨に氷の結晶の塊を付ける
    static readonly string[] FrozenBones = { "shoulder.L", "upper_arm.L", "upper_arm.R", "forearm.L", "forearm.R", "hand.R", "chest", "spine", "thigh.L", "shin.L", "shin.R", "foot.L" };
    sealed class IceShard { public Transform T; public Vector3 Target; public float Delay; }
    readonly List<IceShard> _iceShards = new List<IceShard>();
    float _iceT;          // 凍りついてからの時間（負なら溶けている途中）
    bool _iceOn;
    readonly List<Restrike> _restrikes = new List<Restrike>();

    void Awake()
    {
        _buff = GetComponent<PlayerElementBuffController>();
    }

    void OnDestroy()
    {
        foreach (Material m in _ownedMats) if (m != null) Destroy(m);
        foreach (var kv in _layers)
            foreach (Layer l in kv.Value)
                if (l.Ps != null) Destroy(l.Ps.gameObject);
        if (_bake != null) Destroy(_bake);
        foreach (IceShard sh in _iceShards) if (sh.T != null) Destroy(sh.T.gameObject);
        if (_light != null) Destroy(_light.gameObject);
    }

    bool EnsureBody()
    {
        if (_meshes.Count > 0)
            return true;
        Transform root = transform.root;
        float total = 0f;
        foreach (SkinnedMeshRenderer r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.sharedMesh == null || !r.sharedMesh.isReadable)
                continue;
            if (!AnyBodyMesh && System.Array.IndexOf(BodyMeshes, r.name) < 0)
                continue;
            if (AnyBodyMesh && r.sharedMesh.vertexCount < 200)
                continue;   // 敵: 小さな飾り（目・欠片）は外す
            _meshes.Add(r);
            _weights.Add(r.sharedMesh.vertexCount);
            total += r.sharedMesh.vertexCount;
        }
        for (int i = 0; i < _weights.Count; i++) _weights[i] = _weights[i] / Mathf.Max(1f, total);
        foreach (string n in ArcBones)
        {
            Transform t = FindDeep(root, n);
            if (t != null) _bones.Add(t);
        }
        return _meshes.Count > 0;
    }

    static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform f = FindDeep(t.GetChild(i), name);
            if (f != null) return f;
        }
        return null;
    }

    void LateUpdate()
    {
        if ((_buff == null && ExtraMask == ElementMask.None && _intensity <= 0f) || !EnsureBody())
            return;
        ElementMask mask = (_buff != null ? _buff.ActiveMask : ElementMask.None) | ExtraMask;
        _intensity = Mathf.MoveTowards(_intensity, mask != ElementMask.None ? 1f : 0f, Time.deltaTime * 2f);

        if (_intensity > 0f && Time.time >= _nextBake)
        {
            _nextBake = Time.time + 0.1f;
            BakeSurface();
        }

        foreach (ElementKind k in ElementKinds.All)
        {
            bool on = mask.Has(k);
            if (on && !_layers.ContainsKey(k))
                Build(k);
            if (!on || !_layers.TryGetValue(k, out List<Layer> layers) || _surfPos.Count == 0)
                continue;
            foreach (Layer l in layers)
            {
                l.Accum += l.Rate * _intensity * Time.deltaTime;
                int n = Mathf.FloorToInt(l.Accum);
                l.Accum -= n;
                for (int i = 0; i < n; i++)
                {
                    int v = Random.Range(0, _surfPos.Count);
                    Vector3 nrm = _surfNrm[v];
                    var ep = new ParticleSystem.EmitParams
                    {
                        position = _surfPos[v] + nrm * 0.04f,   // 体の面に半分埋もれないよう、少し外から
                        velocity = nrm * Random.Range(l.Speed.x, l.Speed.y),
                        applyShapeToPosition = false,
                    };
                    l.Ps.Emit(ep, 1);
                }
            }
        }

        UpdateFrozen(mask.Has(ElementKind.Ice));
        UpdateLight(mask);
        if (mask.Has(ElementKind.Thunder))
            UpdateArcs();
        else
            _restrikes.Clear();
    }

    /// <summary>今の体の形を焼いて、表面の点（ワールド）を集め直す。</summary>
    void BakeSurface()
    {
        _surfPos.Clear();
        _surfNrm.Clear();
        if (_bake == null) _bake = new Mesh { name = "AuraBake" };
        foreach (SkinnedMeshRenderer r in _meshes)
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            r.BakeMesh(_bake, true);
            _bake.GetVertices(_tmpV);
            _bake.GetNormals(_tmpN);
            // 焼いた頂点はレンダラーのローカル（このキャラは 100 倍の拡大が transform 側にある）。そのままワールドへ
            Matrix4x4 tr = r.transform.localToWorldMatrix;
            int step = Mathf.Max(1, _tmpV.Count / 1500);   // メッシュごとに最大 1500 点
            for (int i = 0; i < _tmpV.Count; i += step)
            {
                _surfPos.Add(tr.MultiplyPoint3x4(_tmpV[i]));
                _surfNrm.Add(i < _tmpN.Count ? tr.MultiplyVector(_tmpN[i]).normalized : Vector3.up);
            }
        }
    }

    // ── 光（体の周りを照らす。炎は揺らぎ、雷は放電に合わせて明滅） ─────────

    void UpdateLight(ElementMask mask)
    {
        if (mask == ElementMask.None && (_light == null || !_light.enabled))
            return;
        if (_light == null)
        {
            var go = new GameObject("ElementBodyLight");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 1.1f, 0f);
            _light = go.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.shadows = LightShadows.None;
            _light.range = 3.2f;
        }
        _light.enabled = mask != ElementMask.None;
        if (!_light.enabled) return;
        float t = Time.time;
        if (mask.Has(ElementKind.Fire))
        {
            _light.color = new Color(1f, 0.55f, 0.2f);
            _light.intensity = (1.2f + Mathf.PerlinNoise(t * 9f, 0.2f) * 0.9f) * _intensity;
        }
        else if (mask.Has(ElementKind.Thunder))
        {
            _light.color = new Color(0.65f, 0.75f, 1f);
            _light.intensity = Mathf.MoveTowards(_light.intensity, 0.25f * _intensity, Time.deltaTime * 20f);
        }
        else if (mask.Has(ElementKind.Poison))
        {
            _light.color = new Color(0.4f, 0.65f, 1f);
            _light.intensity = (0.45f + Mathf.Sin(t * 2f) * 0.1f) * _intensity;
        }
        else
        {
            _light.color = new Color(0.7f, 0.88f, 1f);
            _light.intensity = 0.5f * _intensity;
        }
    }

    // ── 雷: 体の上の 2 点を結ぶ稲妻を、同じ道で何度か光らせる ─────────

    void UpdateArcs()
    {
        float now = Time.time;
        for (int i = _restrikes.Count - 1; i >= 0; i--)
        {
            Restrike r = _restrikes[i];
            if (now < r.At) continue;
            _restrikes.RemoveAt(i);
            if (r.A == null || r.B == null) continue;
            Fire(r.A.position + r.OffA, r.B.position + r.OffB, r.Width);
        }

        if (now < _nextArcBurst || _bones.Count < 2)
            return;
        _nextArcBurst = now + Random.Range(0.04f, 0.1f) / Mathf.Max(0.3f, _intensity);
        int arcs = Random.Range(3, 6);
        for (int n = 0; n < arcs; n++)
        {
            // 手足の骨の並び（肩→肘→手、腿→すね→足）に沿って走りやすくする: 隣の骨を選ぶ
            int ia = Random.Range(0, _bones.Count);
            int ib = Random.value < 0.6f ? Mathf.Clamp(ia + (Random.value < 0.5f ? 1 : -1), 0, _bones.Count - 1) : Random.Range(0, _bones.Count);
            Transform a = _bones[ia];
            Transform b = _bones[ib];
            float d = Vector3.Distance(a.position, b.position);
            if (a == b || d < 0.15f || d > 0.9f) continue;
            // 骨は体の中なので、骨どうしを結ぶと体に隠れて見えない。骨の近くの体の表面（少し外）を端にする
            Vector3 oa = SurfaceOffset(a.position), ob = SurfaceOffset(b.position);
            float w = Random.Range(0.05f, 0.08f);
            Fire(a.position + oa, b.position + ob, w);
            // 同じ道で光り直す（50〜85 ミリ秒おき、1〜2 回）
            float at = now;
            int re = Random.Range(1, 3);
            for (int k = 0; k < re; k++)
            {
                at += Random.Range(0.05f, 0.085f);
                _restrikes.Add(new Restrike { A = a, B = b, OffA = oa, OffB = ob, At = at, Width = w * 0.85f });
            }
        }
        // ときどき足元から床へ逃げる放電
        if (Random.value < 0.15f)
        {
            Transform foot = _bones[Random.Range(0, _bones.Count)];
            if (foot.name.StartsWith("foot") || foot.name.StartsWith("shin"))
            {
                Vector3 floor = transform.root.position + Random.insideUnitSphere.Flat() * 0.6f;
                Fire(foot.position, floor, 0.02f);
            }
        }
    }

    // ── 氷: 体の一部が凍りつく ─────────────────────────────

    void UpdateFrozen(bool on)
    {
        if (on && !_iceOn)
        {
            if (_surfPos.Count == 0) return;   // 体の形を焼いてから
            _iceOn = true;
            if (_iceShards.Count == 0) BuildFrozen();
            _iceT = 0f;
            foreach (IceShard sh in _iceShards) sh.T.gameObject.SetActive(true);
        }
        else if (!on && _iceOn)
        {
            _iceOn = false;
            // 溶けて割れる: 小さな氷の粒を散らして消える
            foreach (IceShard sh in _iceShards)
                if (sh.T != null && sh.T.gameObject.activeSelf && Random.value < 0.5f)
                    ElementLightning.SpawnSparks(sh.T.position, 3, false, 0.25f, new Color(0.8f, 0.93f, 1f));
            _iceT = -1f;
        }
        if (_iceShards.Count == 0) return;
        _iceT += Time.deltaTime;
        foreach (IceShard sh in _iceShards)
        {
            if (sh.T == null) continue;
            float k;
            if (_iceOn) k = Mathf.Clamp01((_iceT - sh.Delay) / 0.3f);              // ピキピキと順に凍りつく
            else k = 1f - Mathf.Clamp01((_iceT + 1f) / 0.25f);                      // 溶けて縮む
            k = 1f - (1f - k) * (1f - k);
            sh.T.localScale = sh.Target * k;
            if (!_iceOn && k <= 0f) sh.T.gameObject.SetActive(false);
        }
    }

    void BuildFrozen()
    {
        Transform root = transform.root;
        Material mat = ElementCatalog.Instance.Get(ElementKind.Ice).crystalMaterial;
        if (mat == null) mat = ElementCatalog.Instance.particleAlpha;
        float delay = 0f;
        // 2026-10-12「氷が空中に浮いてる」: 以前は 1 万点以上の表面から 48 点だけ抜き出して骨に一番近い点を使っていたので、
        // 数十 cm 離れた別の部位の表面を拾い、骨に付けたまま宙に浮いていた。
        // → その骨に一番強く付いている頂点（ボーンウェイト）だけを候補にして、そこの表面に根元を埋める。
        Dictionary<Transform, List<KeyValuePair<Vector3, Vector3>>> boneSurf = BakeBoneSurfaces();
        foreach (string name in FrozenBones)
        {
            Transform bone = FindDeep(root, name);
            if (bone == null) continue;
            boneSurf.TryGetValue(bone, out List<KeyValuePair<Vector3, Vector3>> cands);
            if (cands != null && cands.Count < 8) cands = null;
            int count = Random.Range(8, 13);
            for (int i = 0; i < count; i++)
            {
                // 表面から外へ突き出た細長い結晶（根元は体に埋める）と、表面に寝た薄い氷の殻を混ぜる
                bool crust = i < 3;
                Vector3 at, nrm;
                if (cands != null)
                {
                    var c = cands[Random.Range(0, cands.Count)];
                    at = c.Key; nrm = c.Value;
                }
                else NearestSurface(bone.position, out at, out nrm);
                Vector3 pos = at - nrm * 0.012f;   // 根元を少し体に埋める
                Vector3 dir = (nrm + Random.insideUnitSphere * (crust ? 1.5f : 0.6f)).normalized;
                var go = new GameObject("FrozenShard_" + name);
                go.AddComponent<MeshFilter>().sharedMesh = ElementFx.ShardMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.transform.SetParent(bone, true);
                go.transform.position = pos;
                go.transform.rotation = Quaternion.FromToRotation(Vector3.up, crust ? nrm : dir) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
                // 腕や脚の太さ（半径 4〜6cm）からはみ出さない大きさに（殻が横に張り出すと浮いて見える）
                Vector3 world = crust
                    ? new Vector3(Random.Range(0.07f, 0.12f), Random.Range(0.025f, 0.045f), Random.Range(0.06f, 0.10f))
                    : new Vector3(Random.Range(0.035f, 0.06f), Random.Range(0.09f, 0.18f), Random.Range(0.035f, 0.06f));
                float ps = Mathf.Max(0.0001f, bone.lossyScale.x);
                var sh = new IceShard { T = go.transform, Target = world / ps, Delay = delay + Random.Range(0f, 0.12f) };
                go.transform.localScale = Vector3.zero;
                _iceShards.Add(sh);
            }
            delay += 0.06f;
        }
    }

    /// <summary>今の姿勢を焼き、各頂点を「一番強く付いている骨」ごとに分ける（ワールドの位置と法線）。</summary>
    Dictionary<Transform, List<KeyValuePair<Vector3, Vector3>>> BakeBoneSurfaces()
    {
        var result = new Dictionary<Transform, List<KeyValuePair<Vector3, Vector3>>>();
        if (_bake == null) _bake = new Mesh { name = "AuraBake" };
        foreach (SkinnedMeshRenderer r in _meshes)
        {
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r.sharedMesh == null) continue;
            BoneWeight[] bw = r.sharedMesh.boneWeights;
            Transform[] bones = r.bones;
            if (bw == null || bw.Length == 0 || bones == null) continue;
            r.BakeMesh(_bake, true);
            _bake.GetVertices(_tmpV);
            _bake.GetNormals(_tmpN);
            Matrix4x4 tr = r.transform.localToWorldMatrix;
            int n = Mathf.Min(_tmpV.Count, bw.Length);
            for (int i = 0; i < n; i++)
            {
                BoneWeight w = bw[i];
                if (w.weight0 < 0.6f || w.boneIndex0 < 0 || w.boneIndex0 >= bones.Length) continue;
                Transform b = bones[w.boneIndex0];
                if (b == null) continue;
                if (!result.TryGetValue(b, out List<KeyValuePair<Vector3, Vector3>> list))
                {
                    list = new List<KeyValuePair<Vector3, Vector3>>();
                    result[b] = list;
                }
                Vector3 nrm = i < _tmpN.Count ? tr.MultiplyVector(_tmpN[i]).normalized : Vector3.up;
                list.Add(new KeyValuePair<Vector3, Vector3>(tr.MultiplyPoint3x4(_tmpV[i]), nrm));
            }
        }
        return result;
    }

    void NearestSurface(Vector3 p, out Vector3 at, out Vector3 nrm)
    {
        int best = 0; float bestD = float.MaxValue;
        for (int i = 0; i < 48; i++)
        {
            int v = Random.Range(0, _surfPos.Count);
            float d = (_surfPos[v] - p).sqrMagnitude;
            if (d < bestD) { bestD = d; best = v; }
        }
        at = _surfPos[best];
        nrm = _surfNrm[best];
    }

    /// <summary>骨の位置から、近くの体の表面の少し外への差分（表面がまだ無ければ少しだけ散らす）。</summary>
    Vector3 SurfaceOffset(Vector3 bone)
    {
        if (_surfPos.Count == 0) return Random.insideUnitSphere * 0.1f;
        int best = -1; float bestD = float.MaxValue;
        for (int i = 0; i < 16; i++)
        {
            int v = Random.Range(0, _surfPos.Count);
            float d = (_surfPos[v] - bone).sqrMagnitude;
            if (d < bestD) { bestD = d; best = v; }
        }
        return _surfPos[best] + _surfNrm[best] * 0.06f - bone;
    }

    void Fire(Vector3 a, Vector3 b, float width)
    {
        // 芯は白、光は青紫（実物の雷の色）。寿命はごく短く
        ElementLightning.SpawnBoltTinted(a, b, width, 0.2f, Vector3.Distance(a, b) * 0.18f,
            Color.Lerp(new Color(0.32f, 0.45f, 1f, 1f), new Color(0.5f, 0.3f, 1f, 1f), Random.value * 0.6f), new Color(0.95f, 0.97f, 1f, 1f), Random.value < 0.5f ? 1 : 0, 0f, false);
        if (_light != null)
            _light.intensity = 2.2f * _intensity;
    }

    // ── 粒を組む ─────────────────────────────────────────

    void Build(ElementKind k)
    {
        var layers = new List<Layer>();
        ElementCatalog cat = ElementCatalog.Instance;
        switch (k)
        {
            case ElementKind.Fire:
            {
                Material flame = FlameAlphaMaterial();
                // 炎: 半透明のコマ送りの炎。黒体の色（白→黄→橙→赤→煤）で、上へ揺らぎながら昇る
                layers.Add(Surface("BodyFlames", flame, 360f, ps =>
                {
                    Main(ps, new Vector2(0.35f, 0.6f), new Vector2(0.2f, 0.4f), new Vector2(0.05f, 0.25f));
                    Rise(ps, 0.9f, 0.5f);
                    Sheet(ps, 8, 8);
                    Fade(ps, new[] { Key(1f, 0.97f, 0.85f, 0f, 0f), Key(1f, 0.85f, 0.45f, 0.95f, 0.08f), Key(1f, 0.5f, 0.12f, 0.9f, 0.35f), Key(0.75f, 0.16f, 0.04f, 0.6f, 0.65f), Key(0.18f, 0.12f, 0.1f, 0f, 1f) });
                    Grow(ps, 0.6f, 1.2f, 0.4f);
                    var r = ps.GetComponent<ParticleSystemRenderer>(); r.sortingFudge = -5f;
                }));
                // 小さく速い炎の舌
                layers.Add(Surface("BodyFlameTongues", flame, 200f, ps =>
                {
                    Main(ps, new Vector2(0.2f, 0.32f), new Vector2(0.07f, 0.13f), new Vector2(0.4f, 0.9f));
                    Rise(ps, 1.6f, 0.9f);
                    Sheet(ps, 8, 8);
                    Fade(ps, new[] { Key(1f, 0.95f, 0.7f, 0f, 0f), Key(1f, 0.75f, 0.3f, 0.95f, 0.1f), Key(1f, 0.35f, 0.08f, 0.6f, 0.6f), Key(0.5f, 0.1f, 0.05f, 0f, 1f) });
                    Grow(ps, 1f, 0.5f, 0f);
                }));
                // 煙: 炎の上に暗い煙
                layers.Add(Surface("BodySmoke", cat.particleAlpha, 32f, ps =>
                {
                    Main(ps, new Vector2(1f, 1.6f), new Vector2(0.18f, 0.3f), new Vector2(0.1f, 0.3f));
                    Rise(ps, 0.9f, 0.4f);
                    Fade(ps, new[] { Key(0.25f, 0.2f, 0.18f, 0f, 0f), Key(0.22f, 0.18f, 0.16f, 0.3f, 0.25f), Key(0.4f, 0.38f, 0.37f, 0f, 1f) });
                    Grow(ps, 0.6f, 2.6f, 0f);
                }));
                // 火の粉
                layers.Add(Surface("BodyEmbers", cat.particleAdditive, 45f, ps =>
                {
                    Main(ps, new Vector2(0.5f, 1.1f), new Vector2(0.015f, 0.035f), new Vector2(0.3f, 1f));
                    Rise(ps, 1.2f, 1.2f);
                    Fade(ps, new[] { Key(1f, 0.9f, 0.6f, 1f, 0f), Key(1f, 0.55f, 0.15f, 1f, 0.5f), Key(0.9f, 0.25f, 0.05f, 0f, 1f) });
                    Stretch(ps, 0.06f);
                }));
                break;
            }
            case ElementKind.Thunder:
            {
                // 体の表面の淡いコロナ（青紫）。ちらつく
                layers.Add(Surface("BodyCorona", cat.particleAdditive, 130f, ps =>
                {
                    Main(ps, new Vector2(0.06f, 0.14f), new Vector2(0.12f, 0.26f), Vector2.zero);
                    Fade(ps, new[] { Key(0.6f, 0.65f, 1f, 0f, 0f), Key(0.5f, 0.58f, 1f, 0.75f, 0.2f), Key(0.65f, 0.45f, 1f, 0f, 1f) });
                }));
                // 火花（白〜青白）。重力で落ちる
                layers.Add(Surface("BodySparks", cat.particleAdditive, 70f, ps =>
                {
                    Main(ps, new Vector2(0.1f, 0.28f), new Vector2(0.012f, 0.025f), new Vector2(1.5f, 3.5f));
                    var m = ps.main; m.gravityModifier = 1.2f;
                    Fade(ps, new[] { Key(1f, 1f, 1f, 1f, 0f), Key(0.7f, 0.8f, 1f, 1f, 0.5f), Key(0.6f, 0.6f, 1f, 0f, 1f) });
                    Stretch(ps, 0.03f);
                }));
                break;
            }
            case ElementKind.Poison:
            {
                // 水気（2026-10-22 毒→水）: 水色〜青の霧がゆっくり立ちのぼる
                layers.Add(Surface("BodyFumes", cat.particleAlpha, 60f, ps =>
                {
                    Main(ps, new Vector2(1.1f, 1.7f), new Vector2(0.18f, 0.3f), new Vector2(0.05f, 0.2f));
                    Rise(ps, 0.35f, 0.3f);
                    var m = ps.main; m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.45f, 0.7f, 1f, 1f), new Color(0.15f, 0.35f, 0.85f, 1f));
                    Fade(ps, new[] { Key(1f, 1f, 1f, 0f, 0f), Key(1f, 1f, 1f, 0.55f, 0.2f), Key(1f, 1f, 1f, 0f, 1f) });
                    Grow(ps, 0.5f, 3f, 0f);
                }));
                // 表面の泡: 膨らんで弾ける
                layers.Add(Surface("BodyBubbles", cat.particleAlpha, 90f, ps =>
                {
                    Main(ps, new Vector2(0.3f, 0.5f), new Vector2(0.04f, 0.08f), Vector2.zero);
                    var m = ps.main; m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.75f, 0.92f, 1f, 0.85f), new Color(0.3f, 0.55f, 1f, 0.85f));
                    Grow(ps, 0.1f, 1.3f, 1.3f);
                    var sz = ps.sizeOverLifetime;
                    sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.1f), new Keyframe(0.85f, 1f), new Keyframe(0.9f, 1.25f), new Keyframe(1f, 0f)));
                }));
                // 雫
                layers.Add(Surface("BodyDrips", cat.particleAlpha, 30f, ps =>
                {
                    Main(ps, new Vector2(0.5f, 0.8f), new Vector2(0.035f, 0.06f), Vector2.zero);
                    var m = ps.main; m.gravityModifier = 1.6f;
                    m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.25f, 0.5f, 1f, 0.95f), new Color(0.7f, 0.9f, 1f, 0.95f));
                    Stretch(ps, 0.08f);
                }));
                // 体が毒々しく淡く光る（黄緑）
                layers.Add(Surface("BodyToxicGlow", cat.particleAdditive, 70f, ps =>
                {
                    Main(ps, new Vector2(0.25f, 0.45f), new Vector2(0.12f, 0.22f), Vector2.zero);
                    Fade(ps, new[] { Key(0.55f, 1f, 0.2f, 0f, 0f), Key(0.5f, 0.95f, 0.2f, 0.3f, 0.3f), Key(0.6f, 0.3f, 0.9f, 0f, 1f) });
                }));
                break;
            }
            case ElementKind.Grass:
            {
                // 草（2026-11-16）: 体の表面に若葉色の淡い光の粒が付いては消え、ときどき葉が離れて舞う
                layers.Add(Surface("BodyGrassGlow", cat.particleAdditive, 70f, ps =>
                {
                    Main(ps, new Vector2(0.4f, 0.7f), new Vector2(0.04f, 0.08f), Vector2.zero);
                    Fade(ps, new[] { Key(0.85f, 1f, 0.6f, 0f, 0f), Key(0.45f, 1f, 0.35f, 0.5f, 0.3f), Key(0.2f, 0.7f, 0.15f, 0f, 1f) });
                }));
                layers.Add(Surface("BodyGrassLeaves", cat.particleAlpha, 22f, ps =>
                {
                    Main(ps, new Vector2(1f, 1.6f), new Vector2(0.04f, 0.07f), new Vector2(0.05f, 0.25f));
                    var m = ps.main; m.gravityModifier = 0.15f;
                    m.startColor = new ParticleSystem.MinMaxGradient(new Color(0.55f, 0.9f, 0.3f, 0.95f), new Color(0.2f, 0.6f, 0.15f, 0.95f));
                    m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                }));
                break;
            }
            default:
            {
                // 霜: 体の表面に白い霜の粒が付いては消える（空気を含んで白〜銀）
                layers.Add(Surface("BodyFrost", cat.particleAlpha, 380f, ps =>
                {
                    Main(ps, new Vector2(0.7f, 1.3f), new Vector2(0.022f, 0.05f), Vector2.zero);
                    var m = ps.main; m.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, 0.9f), new Color(0.8f, 0.92f, 1f, 0.9f));
                    var sz = ps.sizeOverLifetime; sz.enabled = true;
                    sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.15f, 1f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0f)));
                }));
                // きらめき
                layers.Add(Surface("BodyFrostGlints", cat.particleAdditive, 45f, ps =>
                {
                    Main(ps, new Vector2(0.12f, 0.25f), new Vector2(0.03f, 0.06f), Vector2.zero);
                    Fade(ps, new[] { Key(1f, 1f, 1f, 0f, 0f), Key(0.85f, 0.95f, 1f, 1f, 0.3f), Key(0.7f, 0.9f, 1f, 0f, 1f) });
                }));
                // 冷気: 冷たい空気は重いので、白い靄が体から下へ流れる
                layers.Add(Surface("BodyColdVapor", cat.particleAlpha, 40f, ps =>
                {
                    Main(ps, new Vector2(1f, 1.5f), new Vector2(0.12f, 0.2f), new Vector2(0.02f, 0.1f));
                    Rise(ps, -0.35f, 0.15f);
                    Fade(ps, new[] { Key(0.92f, 0.97f, 1f, 0f, 0f), Key(0.9f, 0.96f, 1f, 0.22f, 0.25f), Key(0.85f, 0.92f, 1f, 0f, 1f) });
                    Grow(ps, 0.6f, 3.2f, 0f);
                }));
                break;
            }
        }
        _layers[k] = layers;
    }

    Layer Surface(string name, Material mat, float totalRate, System.Action<ParticleSystem> setup)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 1500;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var sh = ps.shape;
        sh.enabled = false;
        var em = ps.emission;
        em.enabled = false;   // 粒は LateUpdate で体の表面から出す
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        setup(ps);
        // 速さは EmitParams で法線の向きに与える（startSpeed は使わない）
        Vector2 speed = new Vector2(ps.main.startSpeed.constantMin, ps.main.startSpeed.constantMax);
        ps.Play();
        return new Layer { Ps = ps, Rate = totalRate, Speed = speed };
    }

    static void Main(ParticleSystem ps, Vector2 life, Vector2 size, Vector2 speed)
    {
        var m = ps.main;
        m.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
        m.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        m.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
    }

    /// <summary>上（負なら下）へ流す＋揺らぎ。</summary>
    static void Rise(ParticleSystem ps, float up, float turbulence)
    {
        var v = ps.velocityOverLifetime;
        v.enabled = true;
        v.space = ParticleSystemSimulationSpace.World;
        v.x = new ParticleSystem.MinMaxCurve(0f, 0f);   // 3 軸とも同じ形（2 つの値の間）にそろえる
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
        s.timeMode = ParticleSystemAnimationTimeMode.Lifetime;   // コマ打ちせず、寿命に合わせてなめらかに（写実）
        s.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.3f * x * y);
    }

    static GradientColorKey CK(Color c, float t) => new GradientColorKey(c, t);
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

    /// <summary>ファイアボールのコマ送りの炎（8×8）を、加算ではなく半透明で描く材質。</summary>
    Material FlameAlphaMaterial()
    {
        ElementCatalog cat = ElementCatalog.Instance;
        Texture tex = null;
        if (cat.fireFlipbookSource != null)
            foreach (ParticleSystem ps in cat.fireFlipbookSource.GetComponentsInChildren<ParticleSystem>(true))
                if (ps.name == "FlameShell")
                {
                    Material src = ps.GetComponent<ParticleSystemRenderer>().sharedMaterial;
                    if (src != null && src.HasProperty("_BaseMap")) tex = src.GetTexture("_BaseMap");
                }
        var m = new Material(cat.particleAlpha) { hideFlags = HideFlags.DontSave, name = "BodyFlameAlpha" };
        if (tex != null) m.SetTexture("_BaseMap", tex);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(1.6f, 1.6f, 1.6f, 1f));
        _ownedMats.Add(m);
        return m;
    }
}

static class ElementVecExt
{
    public static Vector3 Flat(this Vector3 v) { v.y = 0f; return v; }
}
