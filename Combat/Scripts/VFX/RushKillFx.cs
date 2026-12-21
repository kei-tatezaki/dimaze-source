using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 突進で倒した敵の「ぶっ飛んで弾ける」演出の部品（2026-11-19）。
/// 当たり絵（星・衝撃波・火花）、着地の砂煙とひび、体の色の破片をここで出す。
/// プレハブもマテリアルアセットも使わない。シェーダーと絵は Resources/RushKill から読む。
/// シェーダーが無ければ警告を 1 回だけ出して何もしない（例外は出さない）。絵が無い層は黙って飛ばす。
/// </summary>
public static class RushKillFx
{
    const string ShaderPath = "RushKill/S_RushSprite";
    const string TexturePrefix = "RushKill/";

    static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int ErodeId = Shader.PropertyToID("_Erode");
    static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
    static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");
    static readonly int AlphaModeId = Shader.PropertyToID("_AlphaMode");

    static Shader _shader;
    static bool _shaderWarned;
    static Mesh _quad;
    static Mesh[] _chunkVariants;
    static readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();
    static readonly HashSet<string> MissingTextures = new HashSet<string>();

    /// <summary>当たり絵 1 枚ぶんの指定。</summary>
    public struct SpriteSpec
    {
        public string Texture;
        public Vector3 Position;
        /// <summary>ゼロなら常にカメラへ向ける（ビルボード）。ゼロ以外なら、その向きを面の法線にして固定する。</summary>
        public Vector3 Normal;
        public float Lifetime;
        public float Delay;
        public float StartScale;
        public float EndScale;
        public float SpinDegPerSec;
        public bool RandomAngle;
        public Color Color;
        public float ErodeStart;
        public float ErodeEnd;
        /// <summary>この秒数まで侵食を始めない（ひびを保持してから消すため）。0 なら最初から。</summary>
        public float ErodeDelay;
        /// <summary>true: 通常の半透明（煙）。false: 加算。</summary>
        public bool Alpha;
        public Vector3 Drift;
    }

    // ---------------------------------------------------------------- 資源

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCaches()
    {
        _shaderWarned = false;
        Textures.Clear();
        MissingTextures.Clear();
    }

    static Shader GetShader()
    {
        if (_shader != null)
            return _shader;
        _shader = Resources.Load<Shader>(ShaderPath);
        if (_shader == null && !_shaderWarned)
        {
            _shaderWarned = true;
            Debug.LogWarning("[RushKillFx] Resources/" + ShaderPath + " が見つかりません。突進で倒したときの当たり絵を出しません。");
        }
        return _shader;
    }

    static Texture2D GetTexture(string name)
    {
        if (MissingTextures.Contains(name))
            return null;
        if (Textures.TryGetValue(name, out Texture2D cached) && cached != null)
            return cached;
        Texture2D t = Resources.Load<Texture2D>(TexturePrefix + name);
        if (t == null)
        {
            MissingTextures.Add(name);
            return null;
        }
        Textures[name] = t;
        return t;
    }

    static Mesh GetQuad()
    {
        if (_quad != null)
            return _quad;
        var m = new Mesh { name = "RushKillQuad" };
        m.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
            new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f),
        };
        m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
        m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
        m.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        m.bounds = new Bounds(Vector3.zero, new Vector3(1f, 1f, 0.1f));
        _quad = m;
        return _quad;
    }

    static Vector3 FlatDirOrForward(Vector3 dir)
    {
        dir.y = 0f;
        return dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
    }

    static Color Opaque(Color c)
    {
        c.a = 1f;
        return c;
    }

    /// <summary>tint を白へ寄せて明るさを掛ける（加算用）。</summary>
    static Color Glow(Color tint, float whiteMix, float intensity)
    {
        Color c = Color.Lerp(Opaque(tint), Color.white, whiteMix);
        return new Color(c.r * intensity, c.g * intensity, c.b * intensity, 1f);
    }

    static RushSpriteFx SpawnSprite(SpriteSpec s)
    {
        Shader shader = GetShader();
        if (shader == null)
            return null;
        Texture2D tex = GetTexture(s.Texture);
        if (tex == null)
            return null;

        s.StartScale *= RushKillTuning.FxScale;
        s.EndScale *= RushKillTuning.FxScale;
        var go = new GameObject("RushKill_" + s.Texture);
        go.transform.position = s.Position;
        go.AddComponent<MeshFilter>().sharedMesh = GetQuad();
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

        var mat = new Material(shader) { name = "RushKillSprite_" + s.Texture };
        mat.SetTexture(MainTexId, tex);
        if (s.Alpha)
        {
            mat.SetFloat(SrcBlendId, 5f);    // SrcAlpha
            mat.SetFloat(DstBlendId, 10f);   // OneMinusSrcAlpha
            mat.SetFloat(AlphaModeId, 1f);
        }
        else
        {
            mat.SetFloat(SrcBlendId, 1f);    // One
            mat.SetFloat(DstBlendId, 1f);    // One
            mat.SetFloat(AlphaModeId, 0f);
        }
        mr.sharedMaterial = mat;

        RushSpriteFx fx = go.AddComponent<RushSpriteFx>();
        fx.Begin(s, mat, mr, ColorId, ErodeId);
        return fx;
    }

    // ---------------------------------------------------------------- 倒した瞬間

    /// <summary>突進で倒した瞬間の当たり絵（星・衝撃波・火花）。</summary>
    public static void PlayHit(Vector3 center, Vector3 dir, Color tint)
    {
        if (GetShader() == null)
            return;
        dir = FlatDirOrForward(dir);

        SpawnSprite(new SpriteSpec
        {
            Texture = "Hit_Star",
            Position = center,
            Lifetime = 0.07f,
            StartScale = 0.6f,
            EndScale = 2.6f,
            RandomAngle = true,
            Color = new Color(3f, 3f, 3f, 1f),
        });

        SpawnSprite(new SpriteSpec
        {
            Texture = "Shockwave_Ring",
            Position = center,
            Normal = dir,
            Lifetime = 0.18f,
            StartScale = 0.5f,
            EndScale = 3.2f,
            Color = Glow(tint, 0.5f, 1.5f),
            ErodeStart = 0f,
            ErodeEnd = 0.9f,
        });

        SpawnSprite(new SpriteSpec
        {
            Texture = "Spark_Burst",
            Position = center,
            Lifetime = 0.26f,
            StartScale = 0.8f,
            EndScale = 3.0f,
            SpinDegPerSec = 140f,
            RandomAngle = true,
            Color = Glow(tint, 0.5f, 2f),
            ErodeStart = 0f,
            ErodeEnd = 1f,
        });
    }

    // ---------------------------------------------------------------- 着地して弾ける

    /// <summary>突進の終わりに滑って止まるときの、足元の土煙（2026-11-19）。</summary>
    public static void PlaySkidDust(Vector3 feet, Vector3 dir)
    {
        if (GetShader() == null) return;
        dir = FlatDirOrForward(dir);
        Color dust = new Color(0.62f, 0.58f, 0.52f, 0.55f);
        for (int i = 0; i < 3; i++)
        {
            SpawnSprite(new SpriteSpec
            {
                Texture = i == 1 ? "Smoke_Puff" : "Dust_Cloud",
                Position = feet + dir * (0.25f + 0.22f * i) + Vector3.up * 0.18f + new Vector3(Random.Range(-0.15f, 0.15f), 0f, Random.Range(-0.15f, 0.15f)),
                Lifetime = Random.Range(0.4f, 0.55f),
                StartScale = 0.35f,
                EndScale = 1.1f,
                SpinDegPerSec = Random.Range(-50f, 50f),
                RandomAngle = true,
                Color = dust,
                ErodeStart = 0.1f,
                ErodeEnd = 1f,
                Alpha = true,
                Drift = dir * 1.2f + Vector3.up * 0.4f,
                Delay = 0.03f * i,
            });
        }
    }

    /// <summary>飛んでいった死体が壁・床・敵にぶつかって弾ける所の絵。</summary>
    public static void PlayLanding(Vector3 point, Vector3 dir, Color tint, bool onFloor, Vector3 surfaceNormal)
    {
        dir = FlatDirOrForward(dir);
        Vector3 normal = surfaceNormal.sqrMagnitude > 0.01f ? surfaceNormal.normalized : Vector3.up;

        if (GetShader() != null)
        {
            SpawnSprite(new SpriteSpec
            {
                Texture = "Shockwave_Ring",
                Position = point + normal * 0.03f,
                Normal = normal,
                Lifetime = 0.22f,
                StartScale = 0.4f,
                EndScale = 3.6f,
                Color = Glow(tint, 0.5f, 1.5f),
                ErodeStart = 0f,
                ErodeEnd = 0.9f,
            });

            SpawnSprite(new SpriteSpec
            {
                Texture = "Spark_Burst",
                Position = point + normal * 0.4f,
                Lifetime = 0.22f,
                StartScale = 0.6f,
                EndScale = 2.4f,
                RandomAngle = true,
                Color = Glow(tint, 0.5f, 2f),
                ErodeStart = 0f,
                ErodeEnd = 1f,
            });

            // 砂煙 2 つと煙 2 つ（暗めの半透明）
            Color smoke = Opaque(tint) * 0.6f;
            smoke.a = 0.75f;
            for (int i = 0; i < 4; i++)
            {
                Vector3 jitter = new Vector3(Random.Range(-0.35f, 0.35f), Random.Range(0.1f, 0.5f), Random.Range(-0.35f, 0.35f));
                SpawnSprite(new SpriteSpec
                {
                    Texture = i % 2 == 0 ? "Dust_Cloud" : "Smoke_Puff",
                    Position = point + normal * 0.15f + jitter,
                    Lifetime = Random.Range(0.55f, 0.7f),
                    StartScale = 0.7f,
                    EndScale = 2.2f,
                    SpinDegPerSec = Random.Range(-40f, 40f),
                    RandomAngle = true,
                    Color = smoke,
                    ErodeStart = 0.1f,
                    ErodeEnd = 1f,
                    Alpha = true,
                    Drift = dir * 1.5f + Vector3.up * 0.6f,
                });
            }

            if (onFloor)
            {
                // 床のひび：瞬間に出て、少し保って、あとから侵食で消える
                Color crack = Opaque(tint) * 0.9f;
                crack.a = 1f;
                SpawnSprite(new SpriteSpec
                {
                    Texture = "Ground_Crack",
                    Position = point + Vector3.up * 0.02f,
                    Normal = Vector3.up,
                    Lifetime = 3.0f,
                    StartScale = 2.4f,
                    EndScale = 2.4f,
                    RandomAngle = true,
                    Color = crack,
                    ErodeStart = 0f,
                    ErodeEnd = 1f,
                    ErodeDelay = 1.2f,
                });
            }
        }

        GameplayCameraShake.Impulse(0.10f, 0.16f, 22f, 0.5f);
    }

    // ---------------------------------------------------------------- 体の色の破片

    /// <summary>体のマテリアルを使った破片を、突進の向きの円錐へ撒く。</summary>
    public static void SpawnChunks(Vector3 center, Vector3 dir, Material bodyMaterial, Color tint, float floorY)
    {
        Shader shader = GetShader();
        if (shader == null && bodyMaterial == null)
            return;   // 描く材料が何も無い

        dir = FlatDirOrForward(dir);
        Mesh[] variants = GetChunkVariants();
        int count = Random.Range(RushKillTuning.ChunkCountMin, Mathf.Max(RushKillTuning.ChunkCountMin, RushKillTuning.ChunkCountMax) + 1);

        // 破片が使う材料。体のマテリアルが無いときだけ、色つきの無地を自前で作る（ShaderFind は使わない）
        var owned = new List<Material>();
        Material chunkMat = bodyMaterial;
        if (chunkMat == null)
        {
            chunkMat = new Material(shader) { name = "RushKillChunk" };
            chunkMat.SetTexture(MainTexId, Texture2D.whiteTexture);
            chunkMat.SetFloat(SrcBlendId, 5f);
            chunkMat.SetFloat(DstBlendId, 10f);
            chunkMat.SetFloat(AlphaModeId, 1f);
            chunkMat.SetFloat(ErodeId, 0f);
            Color body = Opaque(tint) * 0.7f;
            body.a = 1f;
            chunkMat.SetColor(ColorId, body);
            owned.Add(chunkMat);
        }

        // 尾を引く線の材料と色
        Material trailMat = null;
        Gradient trailGradient = null;
        if (shader != null)
        {
            trailMat = new Material(shader) { name = "RushKillTrail" };
            Texture2D streaks = GetTexture("Trail_Streaks");
            trailMat.SetTexture(MainTexId, streaks != null ? streaks : Texture2D.whiteTexture);
            trailMat.SetFloat(SrcBlendId, 1f);
            trailMat.SetFloat(DstBlendId, 1f);
            trailMat.SetFloat(AlphaModeId, 0f);
            trailMat.SetFloat(ErodeId, 0f);
            trailMat.SetColor(ColorId, new Color(1.5f, 1.5f, 1.5f, 1f));
            owned.Add(trailMat);

            Color t0 = Glow(tint, 0.3f, 1f);
            trailGradient = new Gradient();
            trailGradient.SetKeys(
                new[] { new GradientColorKey(t0, 0f), new GradientColorKey(t0, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        }

        float life = Mathf.Max(0.2f, RushKillTuning.ChunkLife);
        if (owned.Count > 0)
        {
            var ownerGo = new GameObject("RushKill_MaterialOwner");
            ownerGo.AddComponent<RushKillMaterialOwner>().Materials = owned;
            Object.Destroy(ownerGo, life * 1.3f);
        }

        for (int i = 0; i < count; i++)
        {
            float size = Random.Range(RushKillTuning.ChunkSizeMin, Mathf.Max(RushKillTuning.ChunkSizeMin, RushKillTuning.ChunkSizeMax));

            // 欠片ごとに自分用のメッシュ（ShellPlateDebris が消えるとき破棄する）。大きさは頂点へ焼く（scale は毎フレーム上書きされる）
            Mesh mesh = Object.Instantiate(variants[Random.Range(0, variants.Length)]);
            Vector3[] v = mesh.vertices;
            for (int k = 0; k < v.Length; k++)
                v[k] *= size;
            mesh.vertices = v;
            mesh.RecalculateBounds();
            mesh.name = "RushKillChunk";

            var go = new GameObject("RushKill_Chunk");
            go.transform.position = center + Random.insideUnitSphere * 0.25f;
            go.transform.rotation = Random.rotation;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = chunkMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            // 左右に割れて飛ぶ（真ん中は空ける）
            Vector3 cone = Quaternion.AngleAxis(
                RushKillTuning.SplitYaw(RushKillTuning.ChunkConeMinDegrees, RushKillTuning.ChunkConeDegrees), Vector3.up) * dir;
            Vector3 vel = cone * Random.Range(RushKillTuning.ChunkSpeedMin, RushKillTuning.ChunkSpeedMax)
                + Vector3.up * Random.Range(RushKillTuning.ChunkUpMin, RushKillTuning.ChunkUpMax);

            go.AddComponent<ShellPlateDebris>().Init(
                mesh, vel, Random.onUnitSphere, Random.Range(300f, 900f), floorY,
                life * Random.Range(0.85f, 1.15f), size);

            if (trailMat != null)
            {
                TrailRenderer tr = go.AddComponent<TrailRenderer>();
                tr.time = 0.18f;
                tr.startWidth = 0.12f;
                tr.endWidth = 0f;
                tr.minVertexDistance = 0.05f;
                tr.autodestruct = false;
                tr.alignment = LineAlignment.View;
                tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                tr.receiveShadows = false;
                tr.sharedMaterial = trailMat;
                tr.colorGradient = trailGradient;
            }
        }
    }

    /// <summary>形の違う不規則な四面体を 4 つ。法線は面ごと（フラット）、UV は全部 (0.5, 0.5)。</summary>
    static Mesh[] GetChunkVariants()
    {
        if (_chunkVariants != null && _chunkVariants.Length > 0 && _chunkVariants[0] != null)
            return _chunkVariants;

        var arr = new Mesh[4];
        for (int i = 0; i < arr.Length; i++)
            arr[i] = BuildChunk(new System.Random(7919 * (i + 1)));
        _chunkVariants = arr;
        return _chunkVariants;
    }

    static Mesh BuildChunk(System.Random rng)
    {
        float R() => (float)(rng.NextDouble() * 2.0 - 1.0);

        Vector3[] basis =
        {
            new Vector3(1f, 1f, 1f), new Vector3(1f, -1f, -1f), new Vector3(-1f, 1f, -1f), new Vector3(-1f, -1f, 1f),
        };
        var p = new Vector3[4];
        Vector3 axisScale = new Vector3(1f + 0.3f * R(), 1f + 0.3f * R(), 1f + 0.3f * R());
        for (int i = 0; i < 4; i++)
        {
            Vector3 b = basis[i] + new Vector3(R(), R(), R()) * 0.3f;
            b = Vector3.Scale(b, axisScale).normalized * (0.75f + 0.25f * (R() * 0.5f + 0.5f));
            p[i] = b;
        }

        Vector3 centroid = (p[0] + p[1] + p[2] + p[3]) * 0.25f;
        int[,] faces = { { 0, 1, 2 }, { 0, 3, 1 }, { 0, 2, 3 }, { 1, 3, 2 } };

        var verts = new List<Vector3>(12);
        var norms = new List<Vector3>(12);
        var uvs = new List<Vector2>(12);
        var cols = new List<Color>(12);
        var tris = new List<int>(12);
        for (int f = 0; f < 4; f++)
        {
            Vector3 a = p[faces[f, 0]];
            Vector3 b = p[faces[f, 1]];
            Vector3 c = p[faces[f, 2]];
            Vector3 n = Vector3.Cross(b - a, c - a);
            Vector3 fc = (a + b + c) / 3f;
            if (Vector3.Dot(n, fc - centroid) < 0f)
            {
                Vector3 tmp = b; b = c; c = tmp;
                n = -n;
            }
            n = n.sqrMagnitude > 1e-12f ? n.normalized : Vector3.up;

            int baseIdx = verts.Count;
            verts.Add(a); verts.Add(b); verts.Add(c);
            for (int k = 0; k < 3; k++)
            {
                norms.Add(n);
                uvs.Add(new Vector2(0.5f, 0.5f));
                cols.Add(Color.white);
                tris.Add(baseIdx + k);
            }
        }

        var m = new Mesh { name = "RushKillChunkVariant" };
        m.SetVertices(verts);
        m.SetNormals(norms);
        m.SetUVs(0, uvs);
        m.SetColors(cols);
        m.SetTriangles(tris, 0);
        m.RecalculateBounds();
        return m;
    }
}

/// <summary>
/// 当たり絵 1 枚。大きくなりながら侵食されて消える。
/// ヒットストップ中もほんの少し動かすため、時間は deltaTime と unscaledDeltaTime の 1/4 の大きいほうで進める。
/// </summary>
public sealed class RushSpriteFx : MonoBehaviour
{
    RushKillFx.SpriteSpec _s;
    Material _mat;
    MeshRenderer _mr;
    int _colorId;
    int _erodeId;
    float _age;
    float _angle;
    Quaternion _fixedRot = Quaternion.identity;
    bool _billboard;

    public void Begin(RushKillFx.SpriteSpec spec, Material mat, MeshRenderer mr, int colorId, int erodeId)
    {
        _s = spec;
        _mat = mat;
        _mr = mr;
        _colorId = colorId;
        _erodeId = erodeId;
        _s.Lifetime = Mathf.Max(0.01f, _s.Lifetime);
        _angle = _s.RandomAngle ? Random.Range(0f, 360f) : 0f;
        _billboard = _s.Normal.sqrMagnitude < 1e-6f;
        if (!_billboard)
        {
            Vector3 n = _s.Normal.normalized;
            Vector3 up = Mathf.Abs(Vector3.Dot(n, Vector3.up)) > 0.99f ? Vector3.forward : Vector3.up;
            _fixedRot = Quaternion.LookRotation(n, up);
        }
        _mr.enabled = _s.Delay <= 0f;
        Apply(0f, 0f);
    }

    void LateUpdate()
    {
        float dt = Mathf.Max(Time.deltaTime, GameplayWorldPause.DeltaTime * 0.25f);   // 止めの間も少し動く。ポーズ中は止まる
        _age += dt;
        float local = _age - _s.Delay;
        if (local < 0f)
            return;
        if (local >= _s.Lifetime)
        {
            Destroy(gameObject);
            return;
        }

        if (!_mr.enabled)
            _mr.enabled = true;
        _angle += _s.SpinDegPerSec * dt;
        if (_s.Drift.sqrMagnitude > 0f)
            transform.position += _s.Drift * dt;
        Apply(local, dt);
    }

    void Apply(float local, float dt)
    {
        float t = Mathf.Clamp01(local / _s.Lifetime);
        float inv = 1f - t;
        float ease = 1f - inv * inv * inv;   // ease-out
        transform.localScale = Vector3.one * Mathf.Lerp(_s.StartScale, _s.EndScale, ease);

        Quaternion baseRot = _fixedRot;
        if (_billboard)
        {
            Camera cam = Camera.main;
            if (cam != null)
                baseRot = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
            else
                baseRot = transform.rotation;
        }
        transform.rotation = _billboard && Camera.main == null
            ? baseRot
            : baseRot * Quaternion.AngleAxis(_angle, Vector3.forward);

        float erodeT = t;
        if (_s.ErodeDelay > 0f)
            erodeT = Mathf.Clamp01((local - _s.ErodeDelay) / Mathf.Max(0.01f, _s.Lifetime - _s.ErodeDelay));
        float erode = Mathf.Clamp(Mathf.Lerp(_s.ErodeStart, _s.ErodeEnd, erodeT), 0f, 0.999f);

        Color c = _s.Color;
        c.a *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.8f, 1f, t));   // 終わりの 2 割で薄くして消す
        if (_mat != null)
        {
            _mat.SetColor(_colorId, c);
            _mat.SetFloat(_erodeId, erode);
        }
    }

    void OnDestroy()
    {
        if (_mat != null)
            Destroy(_mat);
    }
}

/// <summary>破片が使った材料を、役目が終わったら破棄する。</summary>
sealed class RushKillMaterialOwner : MonoBehaviour
{
    public List<Material> Materials;

    void OnDestroy()
    {
        if (Materials == null)
            return;
        for (int i = 0; i < Materials.Count; i++)
        {
            if (Materials[i] != null)
                Destroy(Materials[i]);
        }
    }
}
