using UnityEngine;

/// <summary>
/// 1層ゲート到着演出のゲート（見た目だけ）。<b>「時刻 → 位置・スケール」の計算だけ</b>を受け持つ。
///
/// <para>
/// 進行・スキップ・時計・音の合図は <see cref="DungeonWakeUpSequence"/> が握る。
/// ここは MonoBehaviour ではなく、呼び出し側が毎フレーム <see cref="Evaluate"/> に
/// 「上昇開始からの秒数」を渡して姿勢を当てるだけ。
/// 設計: <c>Docs/Design/1層ゲート到着演出_設計.md</c> §3。
/// </para>
///
/// <para>
/// <b>向き（<see cref="Orientation"/>）。</b>
/// <b>Flat（既定）</b> ― 円盤を床と平行に寝かせる。倒れた主人公を囲むように床の上で開き、
/// そのまま真上へ持ち上がって去る。持ち上がった跡に主人公が倒れている。
/// <b>Upright（旧）</b> ― 円盤を立て、面が体の長軸（腰 → 頭の水平成分）を含むように置く。
/// 床下から出てきて体の真上を抜ける。体を縦に切るように見えるので既定から外した（2026-09-10）。
/// </para>
///
/// <para>
/// <b>位置。</b> Prefab の root は円の中心ではない（実測で root から (-0.12, 0.65, 0.33) m ずれている。
/// Z は面の法線方向なので、Y だけ補正すると円盤が体から 30cm 以上横へずれる）。
/// そこで生成直後に Renderer の bounds から中心を取り、root との差を <b>3 軸とも</b> root のローカルで控える。
/// 以後は「円の中心をどこに置くか」で考え、root はそこから逆算する。
/// スケールを縮めるときも同じ逆算を通すので、円は中心を基準に縮む。
/// </para>
///
/// <para>
/// <b>動き。</b> 上昇は <see cref="Settings.riseCurve"/> で「沈んだ状態 → 解放（最下点が床 + releaseClearance）」。
/// 解放のあとは、<b>解放の瞬間の速度をそのまま引き継いで</b>一定の減速で止まる（速度が途切れない）。
/// 上がる距離は結果で決まり、<see cref="Settings.maxPostRiseDistance"/> は上限としてだけ使う
/// （超えそうなら早めに減速を終える）。同時に <see cref="Settings.closeCurve"/> で縮んで消える。
/// </para>
/// </summary>
public sealed class WakeUpGateArrival
{
    public enum Orientation
    {
        /// <summary>床と平行に寝かせる。床の上で開き、真上へ持ち上がる。</summary>
        Flat,
        /// <summary>立てる（旧）。床下からせり上がる。</summary>
        Upright,
    }

    public sealed class Settings
    {
        public Orientation orientation = Orientation.Flat;
        public float scaleMultiplier = 1f;

        // --- Flat 用 ---
        /// <summary>床の上で開ききるまでの秒数。</summary>
        public float flatOpenSeconds = 0.6f;
        public AnimationCurve flatOpenCurve;
        /// <summary>開くときに床から浮かせておく高さ（m）。床と面が重なってちらつかないように。</summary>
        public float flatStartHeight = 0.03f;
        /// <summary>持ち上がる高さ（m）。riseSeconds でここまで上がり、その後は速度を引き継いで減速しながら閉じる。</summary>
        public float flatRiseHeight = 2.6f;
        /// <summary>
        /// 面が倒れた体を下から上へ通り抜ける（＝体が下から現れていく）のにかける秒数。
        /// 0 なら従来どおり、面が床から releaseClearance 離れた瞬間に一度に現れる。
        /// </summary>
        public float flatEmergeSeconds = 1.0f;
        /// <summary>倒れた体の一番高いところ（床基準, m）。面がここを越えたら体は全部出ている＝解放。</summary>
        public float flatBodyTopHeight = 0.35f;

        public float riseSeconds = 2.2f;
        public AnimationCurve riseCurve;
        public float releaseClearance = 0.02f;
        public float maxPostRiseDistance = 1.5f;
        public float closeSeconds = 0.7f;
        public AnimationCurve closeCurve;
        public bool flipFacing;
        public LayerMask ceilingMask = ~0;
    }

    /// <summary>開始時に床下へ余分に沈めておく量（m）。煙の縁が床の継ぎ目から覗かないように。</summary>
    const float SinkMargin = 0.02f;

    readonly GameObject _gate;
    readonly Transform _root;
    readonly Quaternion _rotation;
    readonly Vector3 _fullScale;
    readonly Vector3 _centerOffsetLocal;   // 原寸のときの「root → 円の中心」（root の回転を外したもの）
    readonly Vector2 _centerXZ;
    readonly float _floorY;
    readonly float _radius;
    readonly float _bottomStart;           // 最下点の高さ（床基準）: 開始
    readonly float _bottomRelease;         // 最下点の高さ（床基準）: 解放
    readonly float _releaseSpeed;          // 解放の瞬間の上昇速度（m/s）
    readonly float _decelSeconds;          // 解放後、速度 0 まで落とす秒数
    readonly Settings _settings;
    readonly bool _flat;

    // --- Flat の「体が下から現れていく」区間 ---
    readonly bool _emerge;                 // この区間を持つか（flatEmergeSeconds > 0）
    readonly float _emergeSeconds;
    readonly float _emergeTop;             // 区間の終わりの面の高さ（床基準）= 体の一番上
    readonly float _emergeEndSpeed;        // 区間の終わりの速度（riseCurve の続きへ速度を途切れさせずに渡す）
    readonly float _riseResumeU;           // 区間のあと riseCurve をどこから続けるか（0..1）

    /// <summary>
    /// Flat で、面が体を通り抜けている最中（体が下から現れていく区間）なら true。
    /// このあいだは <see cref="RevealPlaneWorldY"/> より下だけを描かせる（<see cref="GateRevealMask"/>）。
    /// </summary>
    public bool IsRevealing { get; private set; }

    /// <summary>今の面の高さ（ワールド）。体はこれより下だけが見えている。</summary>
    public float RevealPlaneWorldY { get; private set; }

    public GameObject Instance => _gate;
    public float Radius => _radius;
    public float RiseSeconds => Mathf.Max(0.01f, _settings.riseSeconds);
    public bool IsFlat => _flat;

    /// <summary>Flat: 開いてから持ち上がり始めるまで。Upright: 0。</summary>
    public float OpenSeconds => _flat ? Mathf.Max(0.01f, _settings.flatOpenSeconds) : 0f;

    /// <summary>上昇開始（<see cref="Evaluate"/> の t = 0）から解放までの予定秒数。ログ用。</summary>
    public float ReleaseEtaSeconds
    {
        get
        {
            if (!_flat)
                return RiseSeconds;

            if (_emerge)
                return OpenSeconds + _emergeSeconds;

            // riseCurve の中で「高さが releaseClearance を越える」時刻を数値で探す。
            float target = Mathf.Clamp01(_settings.releaseClearance / Mathf.Max(0.01f, _settings.flatRiseHeight));
            const int samples = 200;
            for (int i = 0; i <= samples; i++)
            {
                float u = (float)i / samples;
                if (EvaluateRise(u) >= target)
                    return OpenSeconds + u * RiseSeconds;
            }
            return OpenSeconds + RiseSeconds;
        }
    }
    public float CloseSeconds => Mathf.Max(0.01f, _settings.closeSeconds);
    public float ReleaseSpeed => _releaseSpeed;
    public float PostRiseDistance => _releaseSpeed * _decelSeconds * 0.5f;

    /// <summary>解放（最下点が床 + releaseClearance に達した）以降 true。</summary>
    public bool IsReleased { get; private set; }

    /// <summary>縮み始めた以降 true。Upright では解放と同時、Flat では上昇を終えたところ。</summary>
    public bool IsClosing { get; private set; }

    /// <summary>閉じきった以降 true。呼び出し側はこれを見て <see cref="Destroy"/> する。</summary>
    public bool IsFinished { get; private set; }

    /// <summary>解放の瞬間の円の中心。音を鳴らす位置などに使う。</summary>
    public Vector3 CenterAtRelease => _flat
        ? new Vector3(_centerXZ.x, _floorY + (_emerge ? _emergeTop : _settings.flatStartHeight + _settings.releaseClearance), _centerXZ.y)
        : new Vector3(_centerXZ.x, _floorY + _bottomRelease + _radius, _centerXZ.y);

    /// <summary>円の中心の真下の床。土煙を置く位置。</summary>
    public Vector3 FloorPointBelowCenter => new Vector3(_centerXZ.x, _floorY, _centerXZ.y);

    WakeUpGateArrival(
        GameObject gate,
        Quaternion rotation,
        Vector3 fullScale,
        Vector3 centerOffsetLocal,
        Vector2 centerXZ,
        float floorY,
        float radius,
        Settings settings)
    {
        _gate = gate;
        _root = gate.transform;
        _rotation = rotation;
        _fullScale = fullScale;
        _centerOffsetLocal = centerOffsetLocal;
        _centerXZ = centerXZ;
        _floorY = floorY;
        _radius = radius;
        _settings = settings;

        _flat = settings.orientation == Orientation.Flat;

        if (_flat)
        {
            // Flat では「高さ」は円盤の面の高さ（床基準）。開始＝床の上、上昇の終わり＝flatRiseHeight。
            // 解放は上昇の途中（面が床から releaseClearance 離れた瞬間）に起きる。
            _bottomStart = settings.flatStartHeight;
            _bottomRelease = settings.flatStartHeight + Mathf.Max(0.01f, settings.flatRiseHeight);
        }
        else
        {
            _bottomStart = -(2f * radius) - SinkMargin;
            _bottomRelease = settings.releaseClearance;
        }

        // 上昇の終わりの速度 = カーブ終端の傾き × 上昇距離 ÷ 上昇秒数。
        // これを引き継いで一定の減速で止める。距離 = v0 × T / 2。
        // （Upright ではここが解放の瞬間。Flat では上昇の終わり＝閉じ始め）
        float slope = EndSlope(settings.riseCurve);
        _releaseSpeed = Mathf.Max(0f, slope * (_bottomRelease - _bottomStart) / RiseSeconds);

        // --- Flat: 面が体を通り抜ける区間 ---
        // 面の高さを床の上から「体の一番上」まで、flatEmergeSeconds かけてゆっくり上げる。
        // そのあとは riseCurve の「同じ高さの地点」から続ける。区間の終わりの速度を riseCurve のその地点の
        // 速度に合わせるので、ゆっくり → 普通の上昇 の継ぎ目で速度が途切れない。
        _emergeSeconds = Mathf.Max(0f, settings.flatEmergeSeconds);
        _emerge = _flat && _emergeSeconds > 0.01f;
        if (_emerge)
        {
            float riseDistance = Mathf.Max(0.01f, _bottomRelease - _bottomStart);
            _emergeTop = Mathf.Clamp(settings.flatBodyTopHeight, _bottomStart + 0.05f, _bottomRelease - 0.05f);

            float target = (_emergeTop - _bottomStart) / riseDistance;
            _riseResumeU = 1f;
            const int samples = 400;
            for (int i = 0; i <= samples; i++)
            {
                float u = (float)i / samples;
                if (EvaluateRiseCurve(settings.riseCurve, u) >= target)
                {
                    _riseResumeU = u;
                    break;
                }
            }

            const float h = 0.005f;
            float u0 = Mathf.Clamp(_riseResumeU, h, 1f);
            float curveSlope = (EvaluateRiseCurve(settings.riseCurve, u0) - EvaluateRiseCurve(settings.riseCurve, u0 - h)) / h;
            _emergeEndSpeed = Mathf.Max(0f, curveSlope * riseDistance / RiseSeconds);

            // Hermite の終端の傾きが距離の 3 倍を超えると行き過ぎて戻る。そうならないよう抑える
            // （抑えたぶん継ぎ目で少しだけ速度が上がるが、戻るよりずっと目立たない）。
            float emergeDistance = _emergeTop - _bottomStart;
            _emergeEndSpeed = Mathf.Min(_emergeEndSpeed, 2.9f * emergeDistance / _emergeSeconds);
        }

        _decelSeconds = CloseSeconds;
        float naturalDistance = _releaseSpeed * _decelSeconds * 0.5f;
        float cap = Mathf.Max(0f, settings.maxPostRiseDistance);
        if (naturalDistance > cap && _releaseSpeed > 1e-4f)
            _decelSeconds = 2f * cap / _releaseSpeed;   // 上限を超えるなら早めに止める（速度は途切れない）
    }

    // ------------------------------------------------------------- 生成

    /// <summary>
    /// ゲートを生成し、床下に完全に沈めて置く。失敗したら null（理由は <paramref name="failReason"/>）。
    /// </summary>
    /// <param name="prefab">FloorAscendGate。</param>
    /// <param name="bodyCenter">円の中心を合わせる点（倒れた姿勢の腰）。XZ だけ使う。</param>
    /// <param name="bodyAxis">体の長軸（腰 → 頭）。面がこれを含むように立てる。水平成分だけ使う。</param>
    /// <param name="fallbackAxis">長軸が測れなかったときの代わり（主人公の forward など）。</param>
    /// <param name="floorY">床の高さ（主人公の足元）。</param>
    /// <param name="viewPoint">
    /// 画を撮るカメラの位置（Wide）。面の表をこちらへ向ける。
    /// <see cref="DungeonPortalArrivalSequence"/> と同じく「カメラは法線の + 側」に揃える。null なら向きを変えない。
    /// </param>
    public static WakeUpGateArrival TryCreate(
        GameObject prefab,
        Vector3 bodyCenter,
        Vector3 bodyAxis,
        Vector3 fallbackAxis,
        float floorY,
        Vector3? viewPoint,
        Settings settings,
        out string failReason)
    {
        failReason = null;
        if (prefab == null)
        {
            failReason = "ゲート Prefab が見つかりません";
            return null;
        }

        settings ??= new Settings();

        // --- 向き: 法線 = up × 体の長軸。これで面が体の長軸を含む ---
        Vector3 axis = Flatten(bodyAxis);
        if (axis.sqrMagnitude < 1e-4f)
            axis = Flatten(fallbackAxis);
        if (axis.sqrMagnitude < 1e-4f)
            axis = Vector3.forward;
        axis.Normalize();

        Quaternion rotation;
        if (settings.orientation == Orientation.Flat)
        {
            // 寝かせる: 法線 = 上（カメラは上から見下ろすので、表は上）。円の「上」は体の長軸に揃える。
            Vector3 normal = Vector3.up;
            if (viewPoint.HasValue && viewPoint.Value.y < floorY)
                normal = -normal;
            if (settings.flipFacing)
                normal = -normal;

            rotation = Quaternion.LookRotation(normal, axis);
        }
        else
        {
            Vector3 normal = Vector3.Cross(Vector3.up, axis).normalized;
            if (viewPoint.HasValue && Vector3.Dot(normal, Flatten(viewPoint.Value - bodyCenter)) < 0f)
                normal = -normal;
            if (settings.flipFacing)
                normal = -normal;

            rotation = Quaternion.LookRotation(normal, Vector3.up);
        }

        // --- 生成（向きとスケールを決めた状態で）→ 機能を落とす ---
        Vector3 spawnAt = new Vector3(bodyCenter.x, floorY, bodyCenter.z);
        GameObject gate = Object.Instantiate(prefab, spawnAt, rotation);
        gate.name = prefab.name + "(WakeUpArrival)";

        Vector3 fullScale = gate.transform.localScale * Mathf.Max(0.05f, settings.scaleMultiplier);
        gate.transform.localScale = fullScale;
        CinematicGateUtility.NeutralizePortalInstance(gate);

        // --- 半径と中心は Renderer の bounds から取る（値をハードコードしない）---
        if (!TryGetVisualBounds(gate, out Bounds bounds))
        {
            Object.Destroy(gate);
            failReason = "ゲートに Renderer が無く、大きさを測れません";
            return null;
        }

        Vector3 offsetWorld = bounds.center - gate.transform.position;
        Vector3 centerOffsetLocal = Quaternion.Inverse(rotation) * offsetWorld;
        // 煙の Quad 込み。立てたときは縦の半径、寝かせたときは水平の半径（Y は厚みしか無い）。
        float radius = settings.orientation == Orientation.Flat
            ? Mathf.Max(0.05f, Mathf.Max(bounds.extents.x, bounds.extents.z))
            : Mathf.Max(0.05f, bounds.extents.y);

        var arrival = new WakeUpGateArrival(
            gate,
            rotation,
            fullScale,
            centerOffsetLocal,
            new Vector2(bodyCenter.x, bodyCenter.z),
            floorY,
            radius,
            settings);

        // 同じフレームのうちに開始の姿勢へ（Upright は床下へ沈める／Flat は極小にしておく）。
        // 生成位置・原寸のままだと、明転前でも 1 フレーム丸ごと見えることがある。
        arrival.Evaluate(-1f);
        return arrival;
    }

    static bool TryGetVisualBounds(GameObject root, out Bounds bounds)
    {
        bounds = default;
        bool any = false;

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(false);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || !r.enabled)
                continue;

            // パーティクルの bounds は再生前だと当てにならない（0 か巨大）。円盤そのものだけで測る。
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            if (!any)
            {
                bounds = r.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        return any;
    }

    // ------------------------------------------------------------- 毎フレーム

    /// <summary>
    /// 上昇開始からの秒数 <paramref name="t"/> で位置とスケールを当てる。負なら開始位置で待つ。
    /// </summary>
    public void Evaluate(float t)
    {
        if (_root == null)
            return;

        if (_flat)
        {
            EvaluateFlat(t);
            return;
        }

        float bottom;
        float scale01;

        if (t < RiseSeconds)
        {
            float u = Mathf.Clamp01(t / RiseSeconds);
            float p = _settings.riseCurve != null ? _settings.riseCurve.Evaluate(u) : u * u;
            bottom = Mathf.LerpUnclamped(_bottomStart, _bottomRelease, p);
            scale01 = 1f;
        }
        else
        {
            IsReleased = true;
            IsClosing = true;

            float tau = t - RiseSeconds;
            bottom = _bottomRelease + PostDistance(tau);

            float closeT = Mathf.Clamp01(tau / CloseSeconds);
            scale01 = _settings.closeCurve != null ? _settings.closeCurve.Evaluate(closeT) : 1f - closeT;

            if (tau >= CloseSeconds)
                IsFinished = true;
        }

        ApplyPose(bottom, scale01);
    }

    /// <summary>
    /// Flat の時間割。
    /// <code>
    /// t &lt; 0              : 床の上で極小（見えない）
    /// 0 .. open          : 床の上で開く（flatOpenCurve で 0 → 1）。主人公は円の中で伏せられている
    /// （flatEmergeSeconds &gt; 0 のとき）
    /// open .. +emerge    : 面が体を下から上へゆっくり通り抜ける。面より下だけ見える＝体が下から現れていく。
    ///                      面が体の一番上を越えたところで解放
    /// その後             : riseCurve の同じ高さの地点から続けて持ち上がる
    /// （flatEmergeSeconds = 0 のとき）
    /// open .. open+rise  : 真上へ持ち上がる（riseCurve）。面が床から releaseClearance 離れた瞬間に解放
    /// それ以降           : 上昇の終わりの速度を引き継いで減速しつつ closeCurve で縮んで消える
    /// </code>
    /// </summary>
    void EvaluateFlat(float t)
    {
        if (_emerge)
        {
            EvaluateFlatWithEmerge(t);
            return;
        }

        float open = OpenSeconds;
        float height;
        float scale01;

        if (t < 0f)
        {
            height = _bottomStart;
            scale01 = 0.0005f;
        }
        else if (t < open)
        {
            float u = Mathf.Clamp01(t / open);
            height = _bottomStart;
            scale01 = _settings.flatOpenCurve != null ? _settings.flatOpenCurve.Evaluate(u) : u;
        }
        else if (t < open + RiseSeconds)
        {
            float u = Mathf.Clamp01((t - open) / RiseSeconds);
            height = Mathf.LerpUnclamped(_bottomStart, _bottomRelease, EvaluateRise(u));
            scale01 = 1f;

            if (height >= _bottomStart + _settings.releaseClearance)
                IsReleased = true;
        }
        else
        {
            IsReleased = true;
            IsClosing = true;

            float tau = t - open - RiseSeconds;
            height = _bottomRelease + PostDistance(tau);

            float closeT = Mathf.Clamp01(tau / CloseSeconds);
            scale01 = _settings.closeCurve != null ? _settings.closeCurve.Evaluate(closeT) : 1f - closeT;

            if (tau >= CloseSeconds)
                IsFinished = true;
        }

        float k = Mathf.Max(0.0005f, scale01);
        Vector3 center = new Vector3(_centerXZ.x, _floorY + height, _centerXZ.y);
        _root.localScale = _fullScale * k;
        _root.SetPositionAndRotation(center - _rotation * (_centerOffsetLocal * k), _rotation);
    }

    void EvaluateFlatWithEmerge(float t)
    {
        float open = OpenSeconds;
        float riseRemaining = RiseSeconds * (1f - _riseResumeU);
        float riseDistance = _bottomRelease - _bottomStart;
        float height;
        float scale01 = 1f;
        IsRevealing = false;

        if (t < 0f)
        {
            height = _bottomStart;
            scale01 = 0.0005f;
        }
        else if (t < open)
        {
            float u = Mathf.Clamp01(t / open);
            height = _bottomStart;
            scale01 = _settings.flatOpenCurve != null ? _settings.flatOpenCurve.Evaluate(u) : u;
        }
        else if (t < open + _emergeSeconds)
        {
            // 静止から動き出し、区間の終わりで riseCurve の続きと同じ速度になる（3 次 Hermite）。
            float u = Mathf.Clamp01((t - open) / _emergeSeconds);
            float u2 = u * u;
            float u3 = u2 * u;
            float distance = _emergeTop - _bottomStart;
            float m1 = _emergeEndSpeed * _emergeSeconds;
            height = _bottomStart + (-2f * u3 + 3f * u2) * distance + (u3 - u2) * m1;
            IsRevealing = true;
        }
        else if (t < open + _emergeSeconds + riseRemaining)
        {
            IsReleased = true;
            float u = Mathf.Lerp(_riseResumeU, 1f, Mathf.Clamp01((t - open - _emergeSeconds) / Mathf.Max(0.0001f, riseRemaining)));
            height = _bottomStart + riseDistance * EvaluateRise(u);
        }
        else
        {
            IsReleased = true;
            IsClosing = true;

            float tau = t - open - _emergeSeconds - riseRemaining;
            height = _bottomRelease + PostDistance(tau);

            float closeT = Mathf.Clamp01(tau / CloseSeconds);
            scale01 = _settings.closeCurve != null ? _settings.closeCurve.Evaluate(closeT) : 1f - closeT;

            if (tau >= CloseSeconds)
                IsFinished = true;
        }

        RevealPlaneWorldY = _floorY + height;

        float k = Mathf.Max(0.0005f, scale01);
        Vector3 center = new Vector3(_centerXZ.x, _floorY + height, _centerXZ.y);
        _root.localScale = _fullScale * k;
        _root.SetPositionAndRotation(center - _rotation * (_centerOffsetLocal * k), _rotation);
    }

    float EvaluateRise(float u) => EvaluateRiseCurve(_settings.riseCurve, u);

    static float EvaluateRiseCurve(AnimationCurve curve, float u) =>
        curve != null && curve.length > 0 ? curve.Evaluate(u) : u * u;

    /// <summary>解放後に上がった距離。解放の速度から一定の減速で止まる。</summary>
    float PostDistance(float tau)
    {
        if (_releaseSpeed <= 0f || _decelSeconds <= 0f)
            return 0f;

        float x = Mathf.Min(tau, _decelSeconds);
        return _releaseSpeed * (x - x * x / (2f * _decelSeconds));
    }

    /// <summary>
    /// 「原寸での最下点の高さ」と「縮み具合」から root の姿勢を決める。
    /// 円の中心の高さは原寸の最下点 + 半径で決め、縮むのはその中心を基準にする。
    /// </summary>
    void ApplyPose(float bottomAtFullScale, float scale01)
    {
        float k = Mathf.Max(0.0005f, scale01);
        Vector3 center = new Vector3(_centerXZ.x, _floorY + bottomAtFullScale + _radius, _centerXZ.y);

        _root.localScale = _fullScale * k;
        _root.SetPositionAndRotation(center - _rotation * (_centerOffsetLocal * k), _rotation);
    }

    // ------------------------------------------------------------- 音

    /// <summary>
    /// ゲートが開いているあいだのループ。ゲートの子に付けるので、ゲートを Destroy すれば一緒に止まる。
    /// 起床演出の「耳の籠り（リスナーのローパス）」は解放で掛かるので、ゲートの音はそれを素通りさせる。
    /// </summary>
    public AudioSource AttachLoop(AudioClip clip, float volume)
    {
        if (clip == null || _gate == null)
            return null;

        var go = new GameObject("GateLoop");
        go.transform.SetParent(_root, false);
        go.transform.position = CenterAtRelease;

        AudioSource source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 3f;
        source.maxDistance = 40f;
        source.volume = volume;
        source.bypassListenerEffects = true;

        GameSfx.Route(source, GameSfxBus.Sfx);
        source.Play();
        return source;
    }

    // ------------------------------------------------------------- 片付け・検査

    public void Destroy()
    {
        if (_gate != null)
            Object.Destroy(_gate);
    }

    /// <summary>
    /// 解放以降でゲートの上端が一番高くなる値（床基準）。縮みと上昇を同時に見て数値で探す。
    /// </summary>
    public float EstimatePeakTopAboveFloor()
    {
        // Flat は厚みしか無いので、面の高さの最大がそのまま上端。
        if (_flat)
            return _bottomRelease + PostRiseDistance;

        float peak = _bottomRelease + 2f * _radius;
        const int samples = 40;
        for (int i = 0; i <= samples; i++)
        {
            float tau = CloseSeconds * i / samples;
            float k = _settings.closeCurve != null
                ? Mathf.Max(0f, _settings.closeCurve.Evaluate(tau / CloseSeconds))
                : 1f - tau / CloseSeconds;
            float centerY = _bottomRelease + PostDistance(tau) + _radius;
            peak = Mathf.Max(peak, centerY + _radius * k);
        }

        return peak;
    }

    /// <summary>
    /// 解放時の円の中心から真上へ Raycast して、天井までの高さ（床基準）を返す。当たらなければ null。
    /// 開始時の中心は床下なので、そこから撃つと床そのものに当たる。解放時の中心から撃つ。
    /// </summary>
    public float? MeasureCeilingAboveFloor()
    {
        Vector3 origin = CenterAtRelease;
        if (Physics.Raycast(origin, Vector3.up, out RaycastHit hit, 60f, _settings.ceilingMask, QueryTriggerInteraction.Ignore))
            return hit.point.y - _floorY;

        return null;
    }

    public string DescribeGeometry()
    {
        if (_emerge)
        {
            return $"寝かせ / 半径 {_radius:F2}m / 床の上で {OpenSeconds:F2}秒かけて開く"
                + $" / 面が体を {_bottomStart:F2} → {_emergeTop:F2}m まで {_emergeSeconds:F2}秒かけて通り抜ける（体が下から現れる）"
                + $" / 通り抜けた瞬間に解放（上昇開始から {ReleaseEtaSeconds:F2}秒、そのときの速度 {_emergeEndSpeed:F2}m/s）"
                + $" / そこから {_bottomRelease:F2}m まで {RiseSeconds * (1f - _riseResumeU):F2}秒"
                + $" / その後 {PostRiseDistance:F2}m 上がりながら {CloseSeconds:F2}秒で閉じる";
        }

        if (_flat)
        {
            return $"寝かせ / 半径 {_radius:F2}m / 床の上で {OpenSeconds:F2}秒かけて開く"
                + $" / 高さ {_bottomStart:F2} → {_bottomRelease:F2}m（{RiseSeconds:F2}秒）"
                + $" / 解放は面が床から {_settings.releaseClearance:F2}m 離れた瞬間（上昇開始から {ReleaseEtaSeconds:F2}秒）"
                + $" / その後 {PostRiseDistance:F2}m 上がりながら {CloseSeconds:F2}秒で閉じる";
        }

        return $"半径 {_radius:F2}m / 中心のずれ(root ローカル) {_centerOffsetLocal.ToString("F2")}"
            + $" / 最下点 {_bottomStart:F2} → {_bottomRelease:F2}m（{RiseSeconds:F2}秒）"
            + $" / 解放の速度 {_releaseSpeed:F2}m/s → 解放後 {PostRiseDistance:F2}m 上がって {_decelSeconds:F2}秒で停止"
            + $" / 閉じ {CloseSeconds:F2}秒";
    }

    // ------------------------------------------------------------- 補助

    static float EndSlope(AnimationCurve curve)
    {
        if (curve == null || curve.length == 0)
            return 2f;   // 既定の u² の終端傾き

        const float h = 0.005f;
        return (curve.Evaluate(1f) - curve.Evaluate(1f - h)) / h;
    }

    static Vector3 Flatten(Vector3 v)
    {
        v.y = 0f;
        return v;
    }
}
