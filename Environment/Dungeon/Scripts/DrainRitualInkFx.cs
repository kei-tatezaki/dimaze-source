using UnityEngine;

/// <summary>
/// ドレインホール取得演出 v3 の「全身を覆う墨の煙 → 左腕へ吸い寄せられる」（2026-10-18 本人「体を埋め尽くすエフェクトから、腕に絡みつく感じに」）。
///
/// 粒は自分で動かす（ParticleSystem は描くだけ）。世界の時間を止めている間も動くよう、GameplayWorldPause.DeltaTime で進める。
///  - 煙: 体の骨（胴・首・頭・両脚・右腕）にまとわりついて、ゆっくり渦を巻く。暗い紫のアルファ合成
///  - 集まる: <see cref="converge"/> が 0→1 に進むと、煙は 1 つずつ弧を描いて左の前腕〜手首へ吸い込まれ、届くと消える。
///    同じ道筋を明るい紫の小さな光が先に走る（どこへ集まっているかが読める）
/// </summary>
[DisallowMultipleComponent]
public sealed class DrainRitualInkFx : MonoBehaviour
{
    /// <summary>0 = 無い / 1 = 全身を覆っている。</summary>
    public float shroud;
    /// <summary>0 = 体にまとわりついている / 1 = 全部左腕へ吸い込まれた。</summary>
    public float converge;

    const int SmokeCount = 150, MoteCount = 70;

    ParticleSystem _smoke, _motes;
    ParticleSystem.Particle[] _sp, _mp;
    Transform[] _body;
    Transform _uaL, _faL, _hL;
    Vector3[] _off; int[] _bone; float[] _size, _delay, _phase, _armU; Vector3[] _arcSide;
    float[] _mDelay, _mArmU; int[] _mFrom; Vector3[] _mOff;
    float _time;
    Material _smokeMatCopy;

    void OnDestroy()
    {
        if (_smokeMatCopy != null) Destroy(_smokeMatCopy);
    }

    public static DrainRitualInkFx Create(Transform player, Material smokeMat, Material glowMat)
    {
        var go = new GameObject("DrainRitualInkFx");
        go.transform.SetParent(player, false);
        var fx = go.AddComponent<DrainRitualInkFx>();
        fx.Build(player, smokeMat, glowMat);
        return fx;
    }

    static Transform Find(Transform root, string n)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
        return null;
    }

    void Build(Transform player, Material smokeMat, Material glowMat)
    {
        string[] names = { "hips", "spine", "chest", "chest", "neck", "head", "upper_arm.R", "forearm.R", "thigh.L", "shin.L", "thigh.R", "shin.R", "upper_arm.L", "spine" };
        var list = new System.Collections.Generic.List<Transform>();
        foreach (string n in names) { Transform t = Find(player, n); if (t != null) list.Add(t); }
        _body = list.ToArray();
        _uaL = Find(player, "upper_arm.L"); _faL = Find(player, "forearm.L"); _hL = Find(player, "hand.L");

        // 渡された煙の材質は色が暗い灰色（火山の煙用）。紫を掛けても黒になって暗い部屋で消えるので、複製して白にしてから使う
        if (smokeMat != null)
        {
            _smokeMatCopy = new Material(smokeMat) { name = smokeMat.name + "_RitualInk" };
            if (_smokeMatCopy.HasProperty("_BaseColor")) _smokeMatCopy.SetColor("_BaseColor", Color.white);
            if (_smokeMatCopy.HasProperty("_Color")) _smokeMatCopy.SetColor("_Color", Color.white);
            smokeMat = _smokeMatCopy;
        }
        _smoke = MakeSystem("Smoke", smokeMat, SmokeCount);
        _motes = MakeSystem("Motes", glowMat, MoteCount);
        _sp = new ParticleSystem.Particle[SmokeCount];
        _mp = new ParticleSystem.Particle[MoteCount];
        _off = new Vector3[SmokeCount]; _bone = new int[SmokeCount]; _size = new float[SmokeCount]; _delay = new float[SmokeCount];
        _phase = new float[SmokeCount]; _armU = new float[SmokeCount]; _arcSide = new Vector3[SmokeCount];
        for (int i = 0; i < SmokeCount; i++)
        {
            _bone[i] = _body.Length > 0 ? Random.Range(0, _body.Length) : 0;
            _off[i] = Random.insideUnitSphere * 0.17f;
            _size[i] = Random.Range(0.16f, 0.34f);
            _delay[i] = Random.Range(0f, 0.55f);      // 集まり始める順番（ばらけて吸い込まれる）
            _phase[i] = Random.Range(0f, Mathf.PI * 2f);
            _armU[i] = Random.Range(0.15f, 1f);       // 肘〜手首のどこへ吸い込まれるか
            _arcSide[i] = Random.onUnitSphere;
        }
        _mDelay = new float[MoteCount]; _mArmU = new float[MoteCount]; _mFrom = new int[MoteCount]; _mOff = new Vector3[MoteCount];
        for (int i = 0; i < MoteCount; i++)
        {
            _mFrom[i] = _body.Length > 0 ? Random.Range(0, _body.Length) : 0;
            _mOff[i] = Random.insideUnitSphere * 0.12f;
            _mDelay[i] = Random.Range(0f, 0.6f);
            _mArmU[i] = Random.Range(0.2f, 1f);
        }
        _smoke.Emit(SmokeCount);
        _motes.Emit(MoteCount);
        Debug.Log($"[DrainRitualInkFx] 煙 {_smoke.particleCount} 粒・光 {_motes.particleCount} 粒・骨 {_body.Length}（材質 {(smokeMat != null ? smokeMat.name : "なし")} / {(glowMat != null ? glowMat.name : "なし")}）");
    }

    ParticleSystem MakeSystem(string n, Material mat, int max)
    {
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.maxParticles = max;
        main.startLifetime = 1000f;
        main.startSpeed = 0f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.useUnscaledTime = true;
        main.simulationSpeed = 0f;
        var em = ps.emission; em.enabled = false;
        var sh = ps.shape; sh.enabled = false;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.sortingFudge = n == "Motes" ? -10f : 0f;
        ps.Play();
        return ps;
    }

    Vector3 ArmPoint(float u)
    {
        if (_faL == null || _hL == null) return transform.position + Vector3.up * 1.2f;
        Vector3 elbow = _faL.position, wrist = _hL.position;
        return Vector3.Lerp(elbow, wrist, u);
    }

    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    void LateUpdate()
    {
        if (_smoke == null || _body == null || _body.Length == 0) return;
        float dt = GameplayWorldPause.DeltaTime;
        _time += dt;

        int n = _smoke.GetParticles(_sp);
        for (int i = 0; i < n; i++)
        {
            Transform b = _body[_bone[i]];
            float ang = _time * (0.9f + 0.4f * Mathf.Sin(_phase[i])) + _phase[i];
            Vector3 swirl = Quaternion.AngleAxis(ang * Mathf.Rad2Deg, Vector3.up) * _off[i];
            Vector3 onBody = (b != null ? b.position : transform.position) + swirl + Vector3.up * 0.04f * Mathf.Sin(_time * 3f + _phase[i]);
            // 集まる: 1 つずつ時間差で、弧を描いて左腕へ
            float u = Smooth((converge * 1.55f - _delay[i]) / 1f);
            Vector3 target = ArmPoint(_armU[i]);
            Vector3 mid = Vector3.Lerp(onBody, target, 0.5f) + _arcSide[i] * 0.18f;
            Vector3 pos = Bezier(onBody, mid, target, u);
            float appear = Smooth((shroud * 1.3f - _delay[i] * 0.5f) / 0.8f);
            float alpha = appear * (1f - Smooth((u - 0.82f) / 0.18f));
            float size = _size[i] * Mathf.Lerp(1f, 0.35f, u) * (0.6f + 0.4f * appear);
            _sp[i].position = pos;
            _sp[i].startSize = size;
            // 暗いダンジョンで読めるよう、黒ではなく濃い紫に少し光を持たせる
            _sp[i].startColor = new Color(0.42f, 0.14f, 0.82f, 0.55f * alpha);
            _sp[i].remainingLifetime = 1000f;
            _sp[i].rotation = ang * 20f;
        }
        _smoke.SetParticles(_sp, n);

        int m = _motes.GetParticles(_mp);
        for (int i = 0; i < m; i++)
        {
            Transform b = _body[_mFrom[i]];
            Vector3 from = (b != null ? b.position : transform.position) + _mOff[i];
            float u = Smooth((converge * 1.6f - _mDelay[i]) / 0.7f);
            Vector3 target = ArmPoint(_mArmU[i]);
            Vector3 mid = Vector3.Lerp(from, target, 0.5f) + Vector3.up * 0.12f;
            _mp[i].position = Bezier(from, mid, target, u);
            float vis = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI); // 走っている間だけ見える
            _mp[i].startSize = 0.09f * vis;
            _mp[i].startColor = new Color(0.75f, 0.4f, 1f, vis);
            _mp[i].remainingLifetime = 1000f;
        }
        _motes.SetParticles(_mp, m);
    }

    static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float t)
    {
        float u = 1f - t;
        return u * u * a + 2f * u * t * b + t * t * c;
    }
}
