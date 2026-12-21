using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 吸えた物の光の粒が、ドレインホールの体に沿って口（先端）から手元（根元）へ運ばれる（2026-10-21）。
/// 本人「渦がパーティクルを吸収してる感を出すために、先から根元までパーティクルが渦の体に沿って移動してくる」。
///
/// ・体の形はメッシュから測る（奥行き depth01 ごとの太さ）。曲がりはシェーダーと同じ式（_BendA / _BendB）をなぞる
/// ・粒は体の面のすぐ外側をらせんで回りながら（体は深度を書くので、内側だと隠れて見えない）、口ではゆっくり、手元へ近づくほど速く（飲み込まれる）
/// ・渦が先に消えても、最後の位置のまま手元まで流れきる
/// ・実時間で動く（ゴクンの止めの最中も見える）
/// 呼び方: PlayerDrainHoleSkill.PlayAbsorbBodyFeedback（CoGulp のゴクンの瞬間）
/// </summary>
// 渦の位置はスキルの LateUpdate で毎フレーム置き直される。先に読むと手元に戻った途中の位置を拾うので、一番最後に動く。
[DefaultExecutionOrder(32000)]
public sealed class AbsorbBodyFlowFx : MonoBehaviour
{
    public static bool Enabled = true;
    /// <summary>検証用: 最後に動かした粒の数。</summary>
    public static int LastAlive;

    const int Bins = 24;
    static readonly Dictionary<Mesh, float[]> s_profiles = new Dictionary<Mesh, float[]>();
    static readonly int BendAId = Shader.PropertyToID("_BendA");
    static readonly int BendBId = Shader.PropertyToID("_BendB");

    struct Meta { public float born, life, phase, turns, rf, size, enter; }

    ParticleSystem _ps;
    ParticleSystem.Particle[] _buf;
    readonly Dictionary<uint, Meta> _meta = new Dictionary<uint, Meta>();
    Transform _body;
    System.Func<Transform> _resolveBody;
    Material _bodyMat;
    Matrix4x4 _m;
    Vector4 _bendA, _bendB;
    float[] _prof;
    Color _color;
    float _t, _emitSeconds, _travel;
    float _sizeMul = 1f;
    int _total, _emitted;
    uint _nextSeed = 1;

    public static void Play(Material particleMaterial, Transform body, Mesh mesh, Material bodyMaterial, Color color,
        int count, float emitSeconds, float travelSeconds, System.Func<Transform> resolveBody = null)
    {
        if (!Enabled || particleMaterial == null || body == null || mesh == null || !Application.isPlaying)
            return;
        var go = new GameObject("AbsorbBodyFlowFx");
        var fx = go.AddComponent<AbsorbBodyFlowFx>();
        fx._resolveBody = resolveBody;
        fx.Init(particleMaterial, body, mesh, bodyMaterial, color, count, emitSeconds, travelSeconds);
    }

    static float[] Profile(Mesh mesh)
    {
        if (s_profiles.TryGetValue(mesh, out float[] p) && p != null)
            return p;
        p = new float[Bins];
        Vector3[] v = mesh.vertices;
        for (int i = 0; i < v.Length; i++)
        {
            float z01 = Mathf.Clamp01(v[i].z + 0.5f);
            int b = Mathf.Min(Bins - 1, (int)(z01 * Bins));
            float r = new Vector2(v[i].x, v[i].y).magnitude;
            if (r > p[b]) p[b] = r;
        }
        // 空の段は隣から埋める
        for (int pass = 0; pass < 2; pass++)
            for (int b = 0; b < Bins; b++)
                if (p[b] <= 1e-4f)
                {
                    float a = b > 0 ? p[b - 1] : 0f, c = b < Bins - 1 ? p[b + 1] : 0f;
                    p[b] = Mathf.Max(a, c);
                }
        // なめらかに
        var s = new float[Bins];
        for (int b = 0; b < Bins; b++)
            s[b] = (p[Mathf.Max(0, b - 1)] + p[b] * 2f + p[Mathf.Min(Bins - 1, b + 1)]) * 0.25f;
        s_profiles[mesh] = s;
        return s;
    }

    float RadiusAt(float z01)
    {
        float f = Mathf.Clamp01(z01) * (Bins - 1);
        int i = Mathf.Min(Bins - 2, (int)f);
        return Mathf.Lerp(_prof[i], _prof[i + 1], f - i);
    }

    void Init(Material particleMaterial, Transform body, Mesh mesh, Material bodyMaterial, Color color,
        int count, float emitSeconds, float travelSeconds)
    {
        _body = body;
        _bodyMat = bodyMaterial;
        _prof = Profile(mesh);
        _m = body.localToWorldMatrix;
        // 粒の大きさは体の太さに合わせる（口の半径 1m で 1 倍）
        _sizeMul = Mathf.Clamp(_m.MultiplyVector(Vector3.right).magnitude * (_prof[Bins - 1] > 1e-3f ? _prof[Bins - 1] : 1f), 0.5f, 2f);
        _color = color;
        _emitSeconds = Mathf.Max(0.01f, emitSeconds);
        _travel = Mathf.Max(0.08f, travelSeconds);
        _total = Mathf.Clamp(count, 4, 400);
        _buf = new ParticleSystem.Particle[_total];

        _ps = gameObject.AddComponent<ParticleSystem>();
        _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = _ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 5f;
        main.useUnscaledTime = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = _total;
        main.startLifetime = 10f;
        main.startSpeed = 0f;
        var em = _ps.emission; em.enabled = false;
        var shape = _ps.shape; shape.enabled = false;
        var r = GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = particleMaterial;
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.035f;
        r.lengthScale = 1.6f;
        r.sortingOrder = 300;
        r.minParticleSize = 0f;
        r.maxParticleSize = 1f;
        _ps.Play();
        LateUpdate();
    }

    Vector3 BodyPoint(float z01, float ang, float rf)
    {
        float iz = 1f - z01;
        Vector2 bend = 3f * iz * iz * z01 * new Vector2(_bendA.x, _bendA.y)
                     + 3f * iz * z01 * z01 * new Vector2(_bendA.z, _bendA.w)
                     + z01 * z01 * z01 * new Vector2(_bendB.x, _bendB.y);
        float r = RadiusAt(z01) * rf;
        var os = new Vector3(Mathf.Cos(ang) * r + bend.x, Mathf.Sin(ang) * r + bend.y, z01 - 0.5f);
        return _m.MultiplyPoint3x4(os);
    }

    void LateUpdate()
    {
        if (_ps == null) { Destroy(gameObject); return; }
        float dt = Time.unscaledDeltaTime;
        _t += dt;

        // 体が作り直されたら新しい方を追う（出始めに渦が作り直されることがある）
        if (_resolveBody != null)
        {
            Transform b = _resolveBody();
            if (b != null && b != _body) _body = b;
        }
        // 体が生きている間は追う。消えたら最後の形のまま
        if (_body != null && _body.gameObject.activeInHierarchy)
        {
            _m = _body.localToWorldMatrix;
            if (_bodyMat != null)
            {
                _bendA = _bodyMat.GetVector(BendAId);
                _bendB = _bodyMat.GetVector(BendBId);
            }
        }

        int want = Mathf.RoundToInt(_total * Mathf.Clamp01(_t / _emitSeconds));
        if (want > _emitted)
        {
            var ep = new ParticleSystem.EmitParams();
            for (int i = _emitted; i < want; i++)
            {
                uint seed = _nextSeed++;
                var m = new Meta
                {
                    born = _t,
                    life = _travel * Random.Range(0.8f, 1.2f),
                    phase = Random.Range(0f, Mathf.PI * 2f),
                    turns = Random.Range(0.6f, 1.3f) * (Random.value < 0.5f ? 1f : 1f),
                    rf = Random.Range(1.02f, 1.18f), // 体は深度を書くので、内側の粒は隠れる。面のすぐ外を這わせる
                    size = Random.Range(0.14f, 0.28f) * _sizeMul,
                    enter = Random.Range(0.88f, 1.0f),
                };
                ep.position = BodyPoint(m.enter, m.phase, m.rf);
                ep.startSize = m.size;
                ep.startColor = _color;
                ep.startLifetime = 10f;
                ep.velocity = Vector3.zero;
                ep.randomSeed = seed;
                _ps.Emit(ep, 1);
                _meta[seed] = m;
            }
            _emitted = want;
        }

        int c = _ps.GetParticles(_buf);
        int alive = 0;
        for (int i = 0; i < c; i++)
        {
            if (!_meta.TryGetValue(_buf[i].randomSeed, out Meta m))
            {
                _buf[i].remainingLifetime = 0f;
                continue;
            }
            float u = Mathf.Clamp01((_t - m.born) / Mathf.Max(0.01f, m.life));
            float e = Mathf.Pow(u, 1.7f);                // 口ではゆっくり、手元ほど速く
            float z01 = Mathf.Lerp(m.enter, 0.02f, e);
            float ang = m.phase + m.turns * Mathf.PI * 2f * e;
            float rf = m.rf;
            Vector3 pos = BodyPoint(z01, ang, rf);
            Vector3 vel = dt > 1e-5f ? (pos - _buf[i].position) / dt : Vector3.zero;
            _buf[i].position = pos;
            _buf[i].velocity = vel;
            _buf[i].startSize = m.size * Mathf.Lerp(1f, 0.55f, e);
            float alpha = Mathf.Clamp01(u / 0.1f) * (1f - Mathf.SmoothStep(0.82f, 1f, u));
            Color col = _color; col.a *= alpha;
            _buf[i].startColor = col;
            if (u >= 1f)
            {
                _buf[i].remainingLifetime = 0f;
                _meta.Remove(_buf[i].randomSeed);
            }
            else
            {
                _buf[i].remainingLifetime = 10f;
                alive++;
            }
        }
        _ps.SetParticles(_buf, c);
        LastAlive = alive;

        if ((_emitted >= _total && alive == 0 && _t > _emitSeconds + 0.05f) || _t > 5f)
            Destroy(gameObject);
    }
}
