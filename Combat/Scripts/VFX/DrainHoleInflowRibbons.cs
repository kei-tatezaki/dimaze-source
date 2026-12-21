using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ドレインホールへ流れ込む帯（スパイラル吸収ライン）。2026-10-25。
///
/// 10/19 の参考調べ（ルイージマンションの吸引線・原神の元素吸収の帯・和ゲーの「スパイラル吸収ライン」）で
/// 「渦本体は小さな紫の塊で、動いて見えるものがほとんど無い → 足すべきは流れとうねり」と出ていた流れの部分。
///
/// 口の前の空間から、両端が細く抜ける長い帯が何本も、傾いた軌道で渦を巻きながら半径を縮め、
/// 口の喉へ吸い込まれて消える。短い粒（SuctionShards・「安っぽい長方形」）の代わりに置くもの。
///
/// 渦そのもの（PlayerDrainHoleSkill のメッシュ・材質）には触らない。公開されている口の位置・向き・大きさ・開き具合を
/// 毎フレーム読んで、カメラ向きの帯メッシュを組み直すだけ。外せば元の見た目に戻る。
/// 帯はワールド座標で組む（オブジェクトは原点・単位）。
/// </summary>
[DefaultExecutionOrder(10001)] // DrainHoleMouthVisual（10000）の後。口の位置が決まってから
public class DrainHoleInflowRibbons : MonoBehaviour
{
    [SerializeField] PlayerDrainHoleSkill skill;

    [Tooltip("帯の材質（DIMAZE/Combat/DrainInflowRibbon）。")]
    [SerializeField] Material material;

    [Header("帯")]
    [Tooltip("帯の本数。")]
    [SerializeField, Range(1, 32)] int count = 10;

    [Tooltip("1 本あたりの分割数。多いほど滑らかな曲線。")]
    [SerializeField, Range(4, 64)] int segments = 28;

    [Tooltip("帯の長さ（道のり全体に対する比）。頭から尾までこの長さぶん後ろへ伸びる。")]
    [SerializeField, Range(0.1f, 1f)] float trailLength = 0.42f;

    [Tooltip("1 本が外から喉まで流れ込むのに掛かる秒数（実時間）の範囲。本ごとにこの中でばらつく。")]
    [SerializeField] Vector2 loopSeconds = new(1.0f, 1.6f);

    [Tooltip("湧き始める半径（口の半径に対する倍率）。")]
    [SerializeField, Min(0f)] float startRadius = 1.3f;

    [Tooltip("口の面に着いたときの半径（口の半径に対する倍率）。ここから喉へ潜る。")]
    [SerializeField, Min(0f)] float endRadius = 0.32f;

    [Tooltip("湧き始める位置の前後（口の半径に対する倍率。＋で口より前＝敵側）。")]
    [SerializeField] float startForward = 1.2f;

    [Tooltip("喉へ潜る深さ（口の半径に対する倍率。－で口より手前＝手側）。")]
    [SerializeField] float endForward = -0.45f;

    [Tooltip("口より手前（漏斗の周り）から湧いて、口を回り込んで吸われる帯の割合。"
        + " 後ろのカメラからは、こちらの帯が体の横を通り過ぎて口へ入るのが一番よく見える。")]
    [SerializeField, Range(0f, 1f)] float behindFraction = 0.4f;

    [Tooltip("手前から湧く帯の湧き位置（口の半径に対する倍率。－で手側）。")]
    [SerializeField] float behindStartForward = -0.9f;

    [Tooltip("外から口までに巻く回数。")]
    [SerializeField, Range(0f, 3f)] float swirlTurns = 1.15f;

    [Tooltip("巻く向き（+1 / -1）。渦本体の回転と同じ向きにする。")]
    [SerializeField, Range(-1f, 1f)] float swirlSign = 1f;

    [Tooltip("軌道全体が回る速さ（回/秒）。帯の流れとは別に、湧く位置そのものが回る。")]
    [SerializeField, Range(0f, 4f)] float orbitSpinRevPerSec = 0.45f;

    [Tooltip("軌道の傾きの上限（度）。0 だと全部同じ面で回って円盤に見える。")]
    [SerializeField, Range(0f, 70f)] float tiltDegrees = 32f;

    [Tooltip("帯の太さ（口の半径に対する倍率）。")]
    [SerializeField, Min(0f)] float width = 0.10f;

    [Tooltip("帯の色（発光の強さは材質側）。")]
    [SerializeField, ColorUsage(false)] Color color = new(0.62f, 0.26f, 1f);

    [Tooltip("開き具合の下限。0 に近いと出始めが点になる。")]
    [SerializeField, Range(0f, 1f)] float minOpen = 0.3f;

    [SerializeField, Min(0.01f)] float fadeInSeconds = 0.18f;
    [SerializeField, Min(0.01f)] float fadeOutSeconds = 0.12f;

    [Header("飲み込んだ瞬間・粘っている間")]
    [Tooltip("飲み込んだ瞬間に帯が染まる色。")]
    [SerializeField, ColorUsage(false)] Color absorbColor = new(0.95f, 0.55f, 1f);

    [Tooltip("飲み込んだ瞬間の流れの加速（倍の上乗せ）。")]
    [SerializeField, Min(0f)] float absorbSpeedBoost = 1.6f;

    [Tooltip("飲み込んだ瞬間の明るさの上乗せ（倍）。")]
    [SerializeField, Min(0f)] float absorbBrightBoost = 1.2f;

    [Tooltip("飲み込みの勢いが収まるまでの秒数（実時間）。")]
    [SerializeField, Min(0.05f)] float absorbSeconds = 0.45f;

    [Tooltip("弾が口で粘っている間の流れの加速（倍の上乗せ）。")]
    [SerializeField, Min(0f)] float struggleSpeedBoost = 0.9f;

    struct Ribbon
    {
        public float period;
        public float phase;
        public float theta0;
        public Vector3 tiltAxis;
        public float tilt;
        public float widthMul;
        public float brightMul;
        public float radiusMul;
        public float zStart;    // 口の半径に対する倍率
        public float zEnd;
    }

    Ribbon[] _ribbons;
    GameObject _go;
    Mesh _mesh;
    Material _materialInstance;
    List<Vector3> _verts;
    List<Color> _colors;
    List<Vector2> _uvs;
    int[] _tris;
    float _fade;
    float _flowTime;
    float _orbitSpin;
    float _absorbAt = -100f;
    int _builtCount = -1, _builtSegments = -1;

    void Awake()
    {
        if (skill == null)
            skill = GetComponent<PlayerDrainHoleSkill>();
    }

    void OnEnable()
    {
        if (skill != null)
            skill.Absorbed += HandleAbsorbed;
    }

    void OnDisable()
    {
        if (skill != null)
            skill.Absorbed -= HandleAbsorbed;
        if (_go != null)
            _go.SetActive(false);
        _fade = 0f;
    }

    void OnDestroy()
    {
        if (_go != null)
            Destroy(_go);
        if (_mesh != null)
            Destroy(_mesh);
        if (_materialInstance != null)
            Destroy(_materialInstance);
    }

    void HandleAbsorbed(Vector3 point)
    {
        _absorbAt = Time.unscaledTime;
    }

    /// <summary>飲み込みの勢い 1 → 0（実時間）。</summary>
    float Absorb01()
    {
        float t = (Time.unscaledTime - _absorbAt) / absorbSeconds;
        if (t < 0f || t >= 1f)
            return 0f;
        float k = 1f - t;
        return k * k;
    }

    void LateUpdate()
    {
        if (skill == null || material == null)
            return;

        bool active = skill.IsNetActive;
        float dt = GameplayWorldPause.DeltaTime;
        _fade = Mathf.MoveTowards(_fade, active ? 1f : 0f, dt / (active ? fadeInSeconds : fadeOutSeconds));

        if (_fade <= 0f)
        {
            if (_go != null && _go.activeSelf)
                _go.SetActive(false);
            return;
        }

        EnsureBuilt();
        if (!_go.activeSelf)
            _go.SetActive(true);

        Vector3 center = skill.VisualMouthCenter;
        Quaternion rot = skill.VisualRotation;
        Vector3 box = skill.CurrentBoxSize;
        float open = Mathf.Max(minOpen, skill.CurrentOpen01);
        // 口の半径。渦本体（SyncVisual の mouthRadius＝直径）と同じ式の半分。
        float radius = Mathf.Max(0.05f, (box.x + box.y) * 0.25f * skill.VisualRadiusScale * open);
        // 開き切るまでは帯も薄い。開いた瞬間に大きな輪だけが先に見えると、口より輪が主役になる。
        float openFade = Mathf.Clamp01(skill.CurrentOpen01 / Mathf.Max(0.05f, minOpen));

        float struggle = EnemyRangedProjectile.VortexStruggle01;
        float absorb = Absorb01();
        float speed = 1f + struggleSpeedBoost * struggle + absorbSpeedBoost * absorb;
        _flowTime += dt * speed;
        _orbitSpin += dt * orbitSpinRevPerSec * speed * Mathf.PI * 2f * swirlSign;

        Color tint = Color.Lerp(color, absorbColor, absorb);
        float bright = _fade * openFade * (1f + absorbBrightBoost * absorb);

        Camera cam = Camera.main;
        Vector3 camPos = cam != null ? cam.transform.position : center - rot * Vector3.forward * 5f;

        _verts.Clear();
        _colors.Clear();

        float extraU = trailLength;             // 頭が喉の中まで進む余分（尾が口の外で突然消えないように）
        float du = 1f / segments;

        for (int i = 0; i < _ribbons.Length; i++)
        {
            Ribbon rb = _ribbons[i];
            float uHead = Mathf.Repeat(_flowTime / rb.period + rb.phase, 1f) * (1f + extraU);

            Vector3 prevSide = Vector3.zero;
            for (int k = 0; k <= segments; k++)
            {
                float s = k * du;                                  // 0=尾 / 1=頭
                float u = uHead - trailLength * (1f - s);
                float vis = u < 0f ? 0f : 1f;
                u = Mathf.Max(0f, u);

                Vector3 p = PathPoint(rb, u, radius, center, rot);
                Vector3 pa = PathPoint(rb, Mathf.Max(0f, u - 0.01f), radius, center, rot);
                Vector3 pb = PathPoint(rb, u + 0.01f, radius, center, rot);
                Vector3 tangent = pb - pa;
                Vector3 view = camPos - p;
                Vector3 side = Vector3.Cross(tangent, view);
                if (side.sqrMagnitude < 1e-8f)
                    side = prevSide.sqrMagnitude > 1e-8f ? prevSide : rot * Vector3.up;
                side.Normalize();
                prevSide = side;

                float taper = Mathf.Pow(Mathf.Sin(s * Mathf.PI), 0.65f);
                float throatFade = 1f - SmoothStep01(1f, 1f + extraU, u);   // 喉の中へ潜った所は消える
                float w = width * radius * rb.widthMul * taper * vis * throatFade;
                Vector3 half = side * (w * 0.5f);

                float a = taper * vis * throatFade * bright * rb.brightMul * (0.45f + 0.55f * Mathf.Min(u, 1f));
                Color c = new Color(tint.r, tint.g, tint.b, a);

                _verts.Add(p - half);
                _verts.Add(p + half);
                _colors.Add(c);
                _colors.Add(c);
            }
        }

        _mesh.SetVertices(_verts);
        _mesh.SetColors(_colors);
        _mesh.bounds = new Bounds(center, Vector3.one * (radius * 8f + 2f));
    }

    /// <summary>
    /// 帯 1 本の道のり。u=0 で外（口より前）、u=1 で口の面、1 を超えると喉の中へ潜る。
    /// 半径は最初ゆっくり、口の手前で一気に縮む（漏斗の壁が急になるのと同じ）。
    /// </summary>
    Vector3 PathPoint(in Ribbon rb, float u, float radius, Vector3 center, Quaternion rot)
    {
        float uu = Mathf.Min(u, 1f);
        float extra = Mathf.Max(0f, u - 1f);

        float r = (endRadius + (startRadius * rb.radiusMul - endRadius) * Mathf.Pow(1f - uu, 0.85f)) * radius;
        r *= 1f - Mathf.Clamp01(extra / Mathf.Max(0.01f, trailLength)) * 0.7f;

        float theta = rb.theta0 + _orbitSpin
                    + swirlSign * Mathf.PI * 2f * swirlTurns * (uu + 0.6f * uu * uu)
                    + swirlSign * extra * 5f;

        float z = Mathf.Lerp(rb.zStart, rb.zEnd, SmoothStep01(0f, 1f, uu)) * radius
                - extra * radius * 0.9f;

        Vector3 onOrbit = new(r * Mathf.Cos(theta), r * Mathf.Sin(theta), 0f);
        // 軌道の傾き。口の面に着く頃には傾きを抜いて、全部が口の中心へ集まるようにする。
        float tiltNow = rb.tilt * (1f - SmoothStep01(0.55f, 1f, uu));
        Vector3 local = Quaternion.AngleAxis(tiltNow, rb.tiltAxis) * onOrbit + new Vector3(0f, 0f, z);
        return center + rot * local;
    }

    /// <summary>HLSL の smoothstep(edge0, edge1, x)。Mathf.SmoothStep は from→to の補間で意味が違うので混同しないこと。</summary>
    static float SmoothStep01(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / Mathf.Max(1e-5f, edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    void EnsureBuilt()
    {
        if (_go != null && _builtCount == count && _builtSegments == segments)
            return;

        if (_go == null)
        {
            _go = new GameObject("DrainHoleInflow");
            var filter = _go.AddComponent<MeshFilter>();
            var renderer = _go.AddComponent<MeshRenderer>();
            _mesh = new Mesh { name = "DrainHoleInflowRibbons" };
            _mesh.MarkDynamic();
            filter.sharedMesh = _mesh;
            _materialInstance = new Material(material) { name = material.name + " (inflow)" };
            renderer.sharedMaterial = _materialInstance;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        _builtCount = count;
        _builtSegments = segments;

        var rng = new System.Random(20261025);
        _ribbons = new Ribbon[count];
        for (int i = 0; i < count; i++)
        {
            float axisAngle = (float)rng.NextDouble() * Mathf.PI * 2f;
            _ribbons[i] = new Ribbon
            {
                period = Mathf.Lerp(loopSeconds.x, loopSeconds.y, (float)rng.NextDouble()),
                phase = (float)rng.NextDouble(),
                theta0 = (i / (float)count) * Mathf.PI * 2f + (float)rng.NextDouble() * 0.6f,
                tiltAxis = new Vector3(Mathf.Cos(axisAngle), Mathf.Sin(axisAngle), 0f),
                tilt = Mathf.Lerp(-tiltDegrees, tiltDegrees, (float)rng.NextDouble()),
                widthMul = Mathf.Lerp(0.7f, 1.3f, (float)rng.NextDouble()),
                brightMul = Mathf.Lerp(0.7f, 1.2f, (float)rng.NextDouble()),
                radiusMul = Mathf.Lerp(0.8f, 1.45f, (float)rng.NextDouble()),
            };
            bool behind = Mathf.Repeat(i * 0.618034f, 1f) < behindFraction;   // 黄金比で散らす（角度の偏りを避ける）
            if (behind)
            {
                _ribbons[i].zStart = behindStartForward * Mathf.Lerp(0.8f, 1.3f, (float)rng.NextDouble());
                _ribbons[i].zEnd = 0.05f;
            }
            else
            {
                _ribbons[i].zStart = startForward * Mathf.Lerp(0.7f, 1.3f, (float)rng.NextDouble());
                _ribbons[i].zEnd = endForward;
            }
        }

        int vertsPerRibbon = (segments + 1) * 2;
        _verts = new List<Vector3>(count * vertsPerRibbon);
        _colors = new List<Color>(count * vertsPerRibbon);
        _uvs = new List<Vector2>(count * vertsPerRibbon);
        _tris = new int[count * segments * 6];

        int t = 0;
        for (int i = 0; i < count; i++)
        {
            int baseIndex = i * vertsPerRibbon;
            for (int k = 0; k <= segments; k++)
            {
                float s = k / (float)segments;
                _uvs.Add(new Vector2(s, 0f));
                _uvs.Add(new Vector2(s, 1f));
                _verts.Add(Vector3.zero);
                _verts.Add(Vector3.zero);
                _colors.Add(Color.clear);
                _colors.Add(Color.clear);
            }
            for (int k = 0; k < segments; k++)
            {
                int a = baseIndex + k * 2;
                _tris[t++] = a; _tris[t++] = a + 2; _tris[t++] = a + 1;
                _tris[t++] = a + 1; _tris[t++] = a + 2; _tris[t++] = a + 3;
            }
        }

        _mesh.Clear();
        _mesh.SetVertices(_verts);
        _mesh.SetUVs(0, _uvs);
        _mesh.SetColors(_colors);
        _mesh.SetTriangles(_tris, 0, false);
    }
}
