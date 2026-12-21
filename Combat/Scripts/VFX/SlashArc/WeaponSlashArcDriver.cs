using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 武器の剣筋を出す（2026-10-11）。<see cref="SimpleSwordAttack"/> と同じ物に付く（無ければ SimpleSwordAttack が足す）。
/// <para>
/// 装備中の武器の <see cref="ItemData.slashArcProfile"/> があれば、段ごとの <see cref="SlashArcProfile.Stroke"/> の時間に
/// <see cref="SlashArcEffect"/> を出す。プロファイルが無い武器では何もしない（今までの見た目のまま）。
/// プロファイルがある武器は、本体の刀の残像（刀の写し）を出さない。
/// </para>
/// <para>
/// 記録モード（<see cref="recordToProfile"/>、エディターのみ）: 振るたびに刀身の切っ先・根元をキャラ基準で記録し、
/// 段が終わったら、切っ先が速く走った区間に円をあてはめて（面 = ニューウェル法、円 = 最小二乗）、プロファイルの段に書き込む。
/// 刀身の切っ先・根元は、武器の子の "BladeTip"/"BladeBase"（無ければ "Tip"/"Base"）、それも無ければ当たり判定の箱の両端を使う。
/// </para>
/// </summary>
[DefaultExecutionOrder(210)]
public sealed class WeaponSlashArcDriver : MonoBehaviour
{
    [Tooltip("エディターのみ: 振った軌道から、装備中の武器のプロファイルの段を書き直す")]
    public bool recordToProfile;

    /// <summary>剣筋の色を差し替えたいとき（属性の剣筋 ElementSlashFx）。null を返すと今までどおり。</summary>
    public System.Func<Color?> TintOverride;
    /// <summary>帯の奥の色を上書き（null なら剣筋の設定どおり）。</summary>
    public System.Func<Color?> BodyTintOverride;

    /// <summary>剣筋を 1 本出したとき（属性の剣筋が弧に沿って炎・稲妻などを足す）。</summary>
    public event System.Action<SlashArcEffect, SlashArcProfile.Stroke> Spawned;

    SimpleSwordAttack _melee;
    ParticleSystem _sparks;
    Material _sparkMat;
    readonly List<SlashArcEffect> _pool = new List<SlashArcEffect>();
    int _lastStage = -1;
    float _lastN = -1f;
    bool _fired;

    struct Sample { public float n, time; public Vector3 tip, root; }
    readonly List<Sample> _rec = new List<Sample>(256);
    int _recStage = -1;
    Transform _tipT, _baseT;

    void Awake()
    {
        _melee = GetComponent<SimpleSwordAttack>();
    }

    void OnDestroy()
    {
        for (int i = 0; i < _pool.Count; i++)
            if (_pool[i] != null) Destroy(_pool[i].gameObject);
        if (_sparks != null) Destroy(_sparks.gameObject);
    }

    void LateUpdate()
    {
        if (_melee == null)
            return;
        ItemData data = _melee.EquippedWeaponData;
        SlashArcProfile prof = data != null ? data.slashArcProfile : null;
        _melee.SetSwordGhostSuppressed(prof != null);

        // 上半身だけ攻撃を続けている間（脚は移動）も同じ振りとして扱う。攻撃としては終わっていても、刀はまだ振っている
        int stage;
        float n;
        if (!_melee.TryGetSwingPhase(out stage, out n))
        {
            stage = -1;
            n = -1f;
        }
        // 段の終わりで再生位置が 1 を越えて 0 に戻ることがある（ヒットストップで長引いたとき）。
        // それを「振り直し」と見ると、同じ段の剣筋がもう一度出ていた（2026-10-11）。終わり際（0.85 以降）からの戻りは振り直しにしない
        bool restarted = stage != _lastStage || (n >= 0f && n + 0.2f < _lastN && _lastN < 0.85f);
        if (restarted)
        {
            FinishRecording(prof);
            _fired = false;
            _lastStage = stage;
            if (recordToProfile && prof != null && stage >= 0)
                BeginRecording(stage);
        }
        _lastN = n;
        if (_recStage >= 0 && stage == _recStage && n >= 0f)
            RecordSample(n);

        // 出ている剣筋の先頭を、刀身の今の位置（段の正規化時間 → 弧の進み）に合わせる
        if (_active != null)
        {
            if (stage == _activeStage && n >= 0f && n <= _activeStroke.endN + 0.002f)
                _active.Drive(_activeStroke.progress != null && _activeStroke.progress.length > 1 ? _activeStroke.progress.Evaluate(n) : Mathf.InverseLerp(_activeStroke.startN, _activeStroke.endN, n));
            else
            {
                _active.Release();
                _active = null;
            }
        }

        if (prof == null || stage < 0 || _fired || n < 0f)
            return;
        SlashArcProfile.Stroke s = prof.FindStroke(stage);
        if (s == null || n < s.startN)
            return;
        _fired = true;
        if (n > s.startN + 0.15f)
            return;   // 途中から入った（切り替えで飛ばした）ときは出さない
        Spawn(prof, s);
    }

    void Spawn(SlashArcProfile prof, SlashArcProfile.Stroke s)
    {
        SlashArcEffect fx = null;
        for (int i = 0; i < _pool.Count; i++)
            if (_pool[i] != null && !_pool[i].IsPlaying) { fx = _pool[i]; break; }
        if (fx == null)
        {
            fx = SlashArcEffect.Create("SlashArc" + _pool.Count);
            _pool.Add(fx);
        }
        Color tint = prof.tint;
        var provider = GetComponentInChildren<ISlashArcTint>();
        if (provider != null && provider.TryGetSlashArcTint(out Color t))
            tint = t;
        if (TintOverride != null)
        {
            Color? over = TintOverride();
            if (over.HasValue)
                tint = over.Value;
        }
        fx.Play(transform, prof, s, tint, EnsureSparks(prof), BodyTintOverride != null ? BodyTintOverride() : null);
        Spawned?.Invoke(fx, s);
        _active = fx;
        _activeStage = s.comboStage;
        _activeStroke = s;
    }

    SlashArcEffect _active;
    int _activeStage = -1;
    SlashArcProfile.Stroke _activeStroke;

    ParticleSystem EnsureSparks(SlashArcProfile prof)
    {
        if (prof.sparkMaterial == null || prof.sparkCount <= 0)
            return null;
        if (_sparks == null)
        {
            var go = new GameObject("SlashArcSparks");
            go.hideFlags = HideFlags.DontSave;
            _sparks = go.AddComponent<ParticleSystem>();
            _sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _sparks.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 512;
            main.gravityModifier = 0.35f;
            main.startSpeed = 0f;
            var em = _sparks.emission;
            em.enabled = false;
            var shape = _sparks.shape;
            shape.enabled = false;
            var col = _sparks.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = _sparks.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));
            var drag = _sparks.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 4f;
            drag.dampen = 0f;
            var r = _sparks.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.06f;
            r.lengthScale = 1.5f;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            _sparks.Play();
        }
        var rr = _sparks.GetComponent<ParticleSystemRenderer>();
        if (rr.sharedMaterial != prof.sparkMaterial)
            rr.sharedMaterial = prof.sparkMaterial;
        if (!_sparks.isPlaying)
            _sparks.Play();
        return _sparks;
    }

    // ================================================================ 記録モード

    void BeginRecording(int stage)
    {
        _rec.Clear();
        _recStage = stage;
        ResolveBladePoints();
    }

    void ResolveBladePoints()
    {
        _tipT = _baseT = null;
        Transform tip = null, bas = null;
        foreach (var t in GetComponentsInChildren<Transform>(false))
        {
            string nm = t.name.ToLowerInvariant();
            if (tip == null && nm == "bladetip") tip = t;
            if (bas == null && nm == "bladebase") bas = t;
        }
        if (tip == null || bas == null)
            foreach (var t in GetComponentsInChildren<Transform>(false))
            {
                string nm = t.name.ToLowerInvariant();
                if (tip == null && nm == "tip") tip = t;
                if (bas == null && nm == "base") bas = t;
            }
        _tipT = tip;
        _baseT = bas;
    }

    bool TryGetBladePoints(out Vector3 tip, out Vector3 bas)
    {
        if (_tipT != null && _baseT != null)
        {
            tip = _tipT.position;
            bas = _baseT.position;
            return true;
        }
        // 印が無い武器: 当たり判定の箱、それも無ければ武器のメッシュの外形から（WeaponBladePoints。2026-10-11）
        Collider c = _melee != null ? _melee.CurrentWeaponHitbox : null;
        return WeaponBladePoints.TryGet(c, null, out tip, out bas);
    }

    Vector3 ToLocal(Vector3 world)
    {
        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        Quaternion yaw = fwd.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(fwd.normalized, Vector3.up) : Quaternion.identity;
        return Quaternion.Inverse(yaw) * (world - transform.position);
    }

    void RecordSample(float n)
    {
        if (!TryGetBladePoints(out Vector3 tip, out Vector3 bas))
            return;
        _rec.Add(new Sample { n = n, time = Time.time, tip = ToLocal(tip), root = ToLocal(bas) });
    }

    void FinishRecording(SlashArcProfile prof)
    {
        int stage = _recStage;
        _recStage = -1;
        if (stage < 0 || prof == null)
            return;
        // 武器の攻撃タイミング（WeaponComboTiming）が「刃が走り出す時間」と「当たり判定の終わり」を持つなら、
        // その範囲の点だけで円をあてはめる。引き（振り始めの逆方向の動き）を振りと見て角度が広がるのを防ぐ（2026-10-25）
        ItemData wd = _melee != null ? _melee.EquippedWeaponData : null;
        WeaponComboTiming.Stage ts = wd != null && wd.comboTiming != null ? wd.comboTiming.Get(stage) : null;
        if (ts != null && ts.swingStart >= 0f && ts.hitWindow.y > ts.swingStart)
        {
            float lo = ts.swingStart - 0.01f, hi = ts.hitWindow.y + 0.08f;
            _rec.RemoveAll(x => x.n < lo || x.n > hi);
        }
        if (_rec.Count < 6)
        {
            Debug.LogWarning($"[SlashArc] 段{stage + 1} を記録できなかった（点が {_rec.Count} 個しかない）");
            _rec.Clear();
            return;
        }
        if (SlashArcFit.TryFit(_rec.ConvertAll(x => x.tip), _rec.ConvertAll(x => x.root), _rec.ConvertAll(x => x.n),
                _rec.ConvertAll(x => x.time), out SlashArcFit.Result r))
        {
            SlashArcProfile.Stroke s = prof.GetOrAddStroke(stage);
            s.label = _melee.EquippedWeaponData != null ? _melee.EquippedWeaponData.name + " 段" + (stage + 1) : "段" + (stage + 1);
            s.startN = Mathf.Max(0f, r.startN - 0.008f);
            s.endN = r.endN;
            s.center = r.center;
            s.euler = r.rotation.eulerAngles;
            s.radius = r.radius;
            s.innerRadius = r.innerRadius;
            s.spanDeg = r.spanDeg;
            s.drawSeconds = r.seconds;
            s.heightCoeffs = r.heightCoeffs;
            s.progress = r.progress;
            s.fitErrorCm = new Vector2(r.errMaxCm, r.errMeanCm);
            s.baked = true;
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(prof);
            UnityEditor.AssetDatabase.SaveAssetIfDirty(prof);
#endif
            _rec.Clear();
            Debug.Log($"[SlashArc] 段{stage + 1} を記録: N {s.startN:F3}〜{s.endN:F3}  半径 {s.radius:F2}（根元 {s.innerRadius:F2}）  角度 {s.spanDeg:F0}°  {s.drawSeconds:F3} 秒  中心 {s.center}  向き {s.euler}  ずれ 最大 {s.fitErrorCm.x:F1}cm 平均 {s.fitErrorCm.y:F1}cm");
        }
        else
            Debug.LogWarning($"[SlashArc] 段{stage + 1} の円をあてはめられなかった（点 {_rec.Count} 個・N {_rec[0].n:F3}〜{_rec[_rec.Count - 1].n:F3}）。前の値のまま");
        _rec.Clear();
    }
}

/// <summary>切っ先の軌道に円弧をあてはめる（記録モード用）。</summary>
public static class SlashArcFit
{
    public struct Result
    {
        public Vector3 center;
        public Quaternion rotation;   // ローカル X = 振り始めの方向、Y = 面の法線、Z = 振る向き
        public float radius, innerRadius, spanDeg, startN, endN, seconds;
        public Vector4 heightCoeffs;
        public AnimationCurve progress;
        public float errMaxCm, errMeanCm;
    }

    public static bool TryFit(List<Vector3> tips, List<Vector3> roots, List<float> ns, List<float> times, out Result r)
    {
        r = default;
        int count = tips.Count;
        // 切っ先が速く走った区間（いちばん速い所のまわりで、速さが最大の 30% 以上の続き）
        var speed = new float[count];
        // 最初の 1 区間は使わない: 溶かさずに攻撃へ入る武器（剣など）は、待機の姿勢から振りの姿勢へ 1 コマで飛ぶ。
        // その飛びを「いちばん速い所」と見て、振りの頭の 3 点だけで円を作っていた（2026-10-11）
        // 飛びが 2 コマにまたがる武器もあるので、頭のほうで「次の 2 コマより 2.2 倍以上速い」区間は飛びとみなして飛ばす
        for (int i = 1; i < count; i++)
        {
            float dt = Mathf.Max(1e-4f, times[i] - times[i - 1]);
            speed[i] = (tips[i] - tips[i - 1]).magnitude / dt;
        }
        int first = 2;
        for (int i = 1; i <= 4 && i + 2 < count; i++)
            if (speed[i] > 2.2f * Mathf.Max(speed[i + 1], speed[i + 2]))
                first = Mathf.Max(first, i + 1);
        if (count <= first + 2)
            return false;
        int best = first;
        for (int i = first; i < count; i++)
            if (speed[i] > speed[best]) best = i;
        // しきい値: 最大の 15%（6〜12 m/秒の間）。30% だと、斬った後の振り抜き（右へ回り込む所など）が切れていた
        float th = Mathf.Clamp(speed[best] * 0.15f, 6f, 12f);
        // 振りかぶり→斬りのように、速いまま切っ先が折り返す所（向きが 100° 以上変わる）で区切る。
        // 区切らないと、振りかぶりと斬りを 1 つの円にあてはめて、向きも範囲も外れていた（刀の 1 撃目を袈裟にした後・2026-10-11）
        var vel = new Vector3[count];
        for (int i = 1; i < count; i++)
            vel[i] = (tips[i] - tips[i - 1]) / Mathf.Max(1e-4f, times[i] - times[i - 1]);
        System.Func<int, bool> sharpTurnAt = i =>
        {
            if (i < 2 || i >= count) return false;
            if (vel[i].sqrMagnitude < 1e-6f || vel[i - 1].sqrMagnitude < 1e-6f) return false;
            if (Vector3.Angle(vel[i], vel[i - 1]) > 100f) return true;
            return i >= 3 && vel[i - 2].sqrMagnitude > 1e-6f && Vector3.Angle(vel[i], vel[i - 2]) > 120f;
        };
        int a = best, b = best;
        while (a > first && speed[a - 1] >= th && !sharpTurnAt(a)) a--;
        while (b < count - 1 && speed[b + 1] >= th && !sharpTurnAt(b + 1)) b++;
        a = Mathf.Max(first - 1, a - 1);   // 速さは前のコマとの差なので、1 つ前の位置から
        if (b - a + 1 < 3)
            return false;

        var pts = new List<Vector3>();
        Vector3 mean = Vector3.zero;
        for (int i = a; i <= b; i++) { pts.Add(tips[i]); mean += tips[i]; }
        mean /= pts.Count;

        // 面: ニューウェル法（中心から見た隣どうしの位置の外積を足す。円弧ならその面の法線になる）
        Vector3 normal = Vector3.zero;
        for (int i = 0; i + 1 < pts.Count; i++)
            normal += Vector3.Cross(pts[i] - mean, pts[i + 1] - mean);
        if (normal.sqrMagnitude < 1e-10f)
            return false;
        normal.Normalize();
        Vector3 u = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 v = Vector3.Cross(normal, u).normalized;

        // 円: 最小二乗（x² + y² + Dx + Ey + F = 0）
        double sxx = 0, sxy = 0, syy = 0, sx = 0, sy = 0, sxz = 0, syz = 0, sz = 0;
        int m = pts.Count;
        foreach (var p in pts)
        {
            Vector3 d = p - mean;
            double x = Vector3.Dot(d, u), y = Vector3.Dot(d, v), z = x * x + y * y;
            sxx += x * x; sxy += x * y; syy += y * y; sx += x; sy += y; sxz += x * z; syz += y * z; sz += z;
        }
        if (!Solve3(sxx, sxy, sx, sxy, syy, sy, sx, sy, m, -sxz, -syz, -sz, out double D, out double E, out double F))
            return false;
        double cx = -D / 2, cy = -E / 2;
        double rr = cx * cx + cy * cy - F;
        if (rr <= 1e-6) return false;
        float radius = (float)System.Math.Sqrt(rr);
        Vector3 c = mean + u * (float)cx + v * (float)cy;
        if (radius > 4f)
        {
            // ほぼまっすぐ: 中心を手元側へ寄せて、半径を抑える
            radius = 4f;
        }

        // 角度（振る向きに増えるようにそろえる）
        var ang = new List<float>();
        float prev = 0f, acc = 0f;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 d = pts[i] - c;
            float aa = Mathf.Atan2(Vector3.Dot(d, v), Vector3.Dot(d, u));
            if (i == 0) { acc = aa; }
            else
            {
                float dd = Mathf.DeltaAngle(prev * Mathf.Rad2Deg, aa * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                acc += dd;
            }
            prev = aa;
            ang.Add(acc);
        }
        float a0 = ang[0], a1 = ang[ang.Count - 1];
        if (a1 < a0)
        {
            // 逆向き: v を反転して増える向きに
            v = -v; normal = -normal;
            for (int i = 0; i < ang.Count; i++) ang[i] = -ang[i];
            a0 = ang[0]; a1 = ang[ang.Count - 1];
        }
        Vector3 X = (u * Mathf.Cos(a0) + v * Mathf.Sin(a0)).normalized;
        Vector3 Z = (-u * Mathf.Sin(a0) + v * Mathf.Cos(a0)).normalized;
        Vector3 Y = Vector3.Cross(Z, X).normalized;

        // 根元の半径（面に投影した中心からの距離の平均）
        float inner = 0f;
        int ic = 0;
        for (int i = a; i <= b; i++)
        {
            Vector3 d = roots[i] - c;
            d -= Y * Vector3.Dot(d, Y);
            inner += d.magnitude; ic++;
        }
        inner = ic > 0 ? inner / ic : radius * 0.4f;

        // 高さ: 面からのずれを弧の進み s の 3 次式で（最小二乗）
        int pc = pts.Count;
        var sArr = new float[pc];
        var hArr = new float[pc];
        for (int i = 0; i < pc; i++)
        {
            sArr[i] = (ang[i] - a0) / Mathf.Max(1e-4f, a1 - a0);
            hArr[i] = Vector3.Dot(pts[i] - c, Y);
        }
        Vector4 hc = FitCubic(sArr, hArr);
        // ずれ: 円（半径一定）＋高さの式と、実際の切っ先の距離
        float emax = 0f, esum = 0f;
        for (int i = 0; i < pc; i++)
        {
            Vector3 d = pts[i] - c;
            float h = Vector3.Dot(d, Y);
            Vector3 inPlane = d - Y * h;
            float hs = hc.x * sArr[i] * sArr[i] * sArr[i] + hc.y * sArr[i] * sArr[i] + hc.z * sArr[i] + hc.w;
            float e = Mathf.Sqrt(Mathf.Pow(inPlane.magnitude - radius, 2) + Mathf.Pow(h - hs, 2));
            emax = Mathf.Max(emax, e); esum += e;
        }
        // 時間と弧の進み（剣筋の先頭を刀身に合わせる）
        var prog = new AnimationCurve();
        for (int i = 0; i < pc; i++)
        {
            float nn = ns[a + i];
            if (prog.length > 0 && nn <= prog.keys[prog.length - 1].time + 1e-5f) continue;
            prog.AddKey(new Keyframe(nn, Mathf.Clamp01(sArr[i])));
        }
        for (int i = 0; i < prog.length; i++) prog.SmoothTangents(i, 0f);
        r.heightCoeffs = hc;
        r.progress = prog;
        r.errMaxCm = emax * 100f;
        r.errMeanCm = esum / pc * 100f;

        r.center = c;
        r.rotation = Quaternion.LookRotation(Z, Y);
        r.radius = radius;
        r.innerRadius = Mathf.Clamp(inner, 0f, radius * 0.95f);
        r.spanDeg = (a1 - a0) * Mathf.Rad2Deg;
        r.startN = ns[a];
        r.endN = ns[b];
        r.seconds = times[b] - times[a];
        return r.spanDeg > 5f;
    }

    /// <summary>3 次式 h = x·s³ + y·s² + z·s + w の最小二乗（点が少なければ次数を下げる）。</summary>
    static Vector4 FitCubic(float[] s, float[] h)
    {
        int n = s.Length;
        int deg = n >= 6 ? 3 : n >= 4 ? 2 : 1;
        int m = deg + 1;
        var A = new double[m, m];
        var b = new double[m];
        for (int i = 0; i < n; i++)
        {
            var p = new double[m];
            for (int k = 0; k < m; k++) p[k] = System.Math.Pow(s[i], k);
            for (int r = 0; r < m; r++) { b[r] += p[r] * h[i]; for (int q = 0; q < m; q++) A[r, q] += p[r] * p[q]; }
        }
        // ガウスの消去法
        for (int col = 0; col < m; col++)
        {
            int piv = col;
            for (int r = col + 1; r < m; r++) if (System.Math.Abs(A[r, col]) > System.Math.Abs(A[piv, col])) piv = r;
            if (System.Math.Abs(A[piv, col]) < 1e-12) return new Vector4(0, 0, 0, 0);
            for (int q = 0; q < m; q++) { var t = A[col, q]; A[col, q] = A[piv, q]; A[piv, q] = t; }
            { var t = b[col]; b[col] = b[piv]; b[piv] = t; }
            for (int r = 0; r < m; r++)
            {
                if (r == col) continue;
                double f = A[r, col] / A[col, col];
                for (int q = col; q < m; q++) A[r, q] -= f * A[col, q];
                b[r] -= f * b[col];
            }
        }
        var c = new double[4];
        for (int k = 0; k < m; k++) c[k] = b[k] / A[k, k];
        return new Vector4((float)c[3], (float)c[2], (float)c[1], (float)c[0]);
    }

    static bool Solve3(double a11, double a12, double a13, double a21, double a22, double a23, double a31, double a32, double a33,
                       double b1, double b2, double b3, out double x1, out double x2, out double x3)
    {
        double det = a11 * (a22 * a33 - a23 * a32) - a12 * (a21 * a33 - a23 * a31) + a13 * (a21 * a32 - a22 * a31);
        x1 = x2 = x3 = 0;
        if (System.Math.Abs(det) < 1e-12) return false;
        x1 = (b1 * (a22 * a33 - a23 * a32) - a12 * (b2 * a33 - a23 * b3) + a13 * (b2 * a32 - a22 * b3)) / det;
        x2 = (a11 * (b2 * a33 - a23 * b3) - b1 * (a21 * a33 - a23 * a31) + a13 * (a21 * b3 - b2 * a31)) / det;
        x3 = (a11 * (a22 * b3 - b2 * a32) - a12 * (a21 * b3 - b2 * a31) + b1 * (a21 * a32 - a22 * a31)) / det;
        return true;
    }
}
