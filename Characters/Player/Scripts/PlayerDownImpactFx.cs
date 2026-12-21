using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

/// <summary>
/// 吹っ飛び・ダウンを痛そうに見せる演出（2026-10-19）。すべてのダウンに共通。
/// 参考: 地面に激突して砂煙と破片が噴き、重い一撃では画面が白黒反転＋集中線で止まる動画。
///
///  1. インパクトフレーム … 重い一撃だけ。ヒットストップの頭で 2 コマ、
///     「白黒反転＋白い集中線」→「白黒＋黒い集中線」を出す（実時間）。
///  2. 激突の砂煙と破片 … 吹っ飛んで地面に落ちた瞬間。砂煙が横へ噴いて、石の破片が跳ねる。カメラも揺れる。
///  3. 滑った跡の土煙 … 落ちてから滑って止まるまで、体の下から土煙が出る（滑りは PlayerKnockbackController）。
///  4. 飛んでいる間の集中線 … 吹っ飛んでいる間、画面の端に速さの線。
///
/// どれも下のチェックで切れる。enabled を切れば全部止まる。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerDownImpactFx : MonoBehaviour
{
    [Header("1. インパクトフレーム（重い一撃だけ）")]
    [Tooltip("白黒＋集中線のコマ。2026-10-19 本人「このゲームに合ってない」で既定は切る。")]
    [SerializeField] bool impactFrame = false;
    [Tooltip("一撃の重さ（0-1, PlayerHitImpact と同じ物差し）がこれ以上のときだけ出す。とどめは常に出す。")]
    [SerializeField, Range(0f, 1f)] float impactHeavyThreshold = 0.8f;
    [Tooltip("1 コマの長さ（実時間・秒）。")]
    [SerializeField] float impactFrameSeconds = 0.06f;
    [Tooltip("白黒の強さ。ColorAdjustments の contrast。")]
    [SerializeField, Range(0f, 100f)] float impactContrast = 85f;

    [Header("2. 激突の砂煙と破片")]
    [SerializeField] bool crashDust = true;
    [SerializeField] Texture2D smokeTexture;
    [SerializeField] Color dustColor = new Color(0.78f, 0.72f, 0.64f, 0.85f);
    [SerializeField] Color debrisColor = new Color(0.62f, 0.58f, 0.52f, 1f);
    [SerializeField] int dustCount = 26;
    [SerializeField] int debrisCount = 22;
    [Tooltip("落ちた瞬間のカメラの揺れ。")]
    [SerializeField] float crashShake = 0.32f;
    [Tooltip("この水平速度（m/s）で最大の強さ。遅く落ちたときは控えめになる。")]
    [SerializeField] float fullStrengthSpeed = 8f;

    [Header("3. 滑った跡の土煙")]
    [SerializeField] bool skidDust = true;
    [SerializeField] float skidRatePerMeter = 22f;

    [Header("4. 飛んでいる間の集中線")]
    [SerializeField] bool speedLines = true;
    [SerializeField, Range(0f, 1f)] float speedLineAlpha = 0.42f;
    [SerializeField] float speedLineMaxSeconds = 1.4f;

    [Header("5. 倒れた音（2026-10-19 夕方）")]
    [Tooltip("地面に落ちた瞬間の音。体が床を打つ重い音＋服が擦れる音を重ねる。声は入れない。")]
    [SerializeField] bool downSfx = true;
    [Tooltip("体が床を打つ重い音。")]
    [SerializeField] AudioClip[] bodyThudClips;
    [SerializeField, Range(0f, 1f)] float bodyThudVolume = 0.85f;
    [Tooltip("服が床を叩く音（軽い・高め）。")]
    [SerializeField] AudioClip[] clothClips;
    [SerializeField, Range(0f, 1f)] float clothVolume = 0.45f;
    [Tooltip("滑ったときの擦れる音（滑りが速いときだけ）。")]
    [SerializeField] AudioClip[] skidClips;
    [SerializeField, Range(0f, 1f)] float skidVolume = 0.4f;
    [Tooltip("手に持った武器が床に当たる音。武器を持っているときだけ、体の音の少し後に重ねる（素手のときは鳴らさない）。")]
    [SerializeField] AudioClip[] gearClips;
    [SerializeField, Range(0f, 1f)] float gearVolume = 0.3f;
    [SerializeField, Min(0f)] float gearDelaySeconds = 0.05f;
    [Tooltip("床を滑る「ずざざー」の音（ループ）。落ちた勢いに合わせた長さだけ鳴らし、滑りが遅くなるほど小さく・低くする。空なら下の擦れる音（1 発）を使う。")]
    [SerializeField] AudioClip[] slideLoopClips;
    [SerializeField, Range(0f, 1f)] float slideVolume = 0.55f;
    [Tooltip("滑る音の長さ = 落ちた水平速度 × この秒数（下限・上限あり）。")]
    [SerializeField] float slideSecondsPerSpeed = 0.1f;
    [SerializeField] Vector2 slideSecondsRange = new Vector2(0.45f, 1.1f);
    [Tooltip("この水平速度（m/s）以上で落ちたら擦れる音も出す。")]
    [SerializeField] float skidSoundMinSpeed = 3f;
    float _nextDownSfx;

    [Header("シェーダ（空なら名前で探す）")]
    [SerializeField] Shader raysShader;
    [SerializeField] Shader invertShader;

    PlayerKnockbackController _kb;
    Canvas _canvas;
    RawImage _invertImg, _raysImg, _speedImg;
    Material _raysMat, _speedMat, _invertMat;
    Volume _volume;
    ColorAdjustments _colorAdj;
    ParticleSystem _dust, _debris, _skid;
    Transform _groundPlane;
    Coroutine _impactCo;
    float _speedT = -1f, _speedReseed;
    Vector3 _lastSkidPos;
    static Material s_dustMat, s_debrisMat;

    static readonly int ColorId = Shader.PropertyToID("_Color");
    static readonly int CenterId = Shader.PropertyToID("_Center");
    static readonly int AspectId = Shader.PropertyToID("_Aspect");
    static readonly int SeedId = Shader.PropertyToID("_Seed");
    static readonly int DensityId = Shader.PropertyToID("_Density");
    static readonly int InnerId = Shader.PropertyToID("_Inner");
    static readonly int InnerJitterId = Shader.PropertyToID("_InnerJitter");
    static readonly int WidthId = Shader.PropertyToID("_Width");
    static readonly int TaperId = Shader.PropertyToID("_Taper");
    static readonly int CountId = Shader.PropertyToID("_Count");

    void Awake() { _kb = GetComponent<PlayerKnockbackController>(); }

    void OnEnable()
    {
        PlayerHitImpact.Played -= OnHitPlayed; PlayerHitImpact.Played += OnHitPlayed;
        PlayerKnockbackController.KnockbackStarted -= OnLaunched; PlayerKnockbackController.KnockbackStarted += OnLaunched;
        PlayerKnockbackController.KnockbackLanded -= OnLanded; PlayerKnockbackController.KnockbackLanded += OnLanded;
    }

    void OnDisable()
    {
        PlayerHitImpact.Played -= OnHitPlayed;
        PlayerKnockbackController.KnockbackStarted -= OnLaunched;
        PlayerKnockbackController.KnockbackLanded -= OnLanded;
        if (_impactCo != null) { StopCoroutine(_impactCo); _impactCo = null; }
        SetImpactState(0);
        _speedT = -1f;
        if (_speedImg != null) _speedImg.enabled = false;
    }

    void OnDestroy()
    {
        if (_canvas != null) Destroy(_canvas.gameObject);
        if (_volume != null) Destroy(_volume.gameObject);
        if (_dust != null) Destroy(_dust.transform.parent.gameObject);
    }

    // ---------------- 1. インパクトフレーム ----------------

    void OnHitPlayed(Vector3 pos, float heavy01, bool lethal)
    {
        if (!impactFrame || !isActiveAndEnabled) return;
        if (!lethal && heavy01 < impactHeavyThreshold) return;
        EnsureOverlay();
        if (_impactCo != null) StopCoroutine(_impactCo);
        _impactCo = StartCoroutine(ImpactRoutine());
    }

    IEnumerator ImpactRoutine()
    {
        float sec = Mathf.Max(0.016f, impactFrameSeconds);
        SetImpactState(1);
        yield return new WaitForSecondsRealtime(sec);
        SetImpactState(2);
        yield return new WaitForSecondsRealtime(sec);
        SetImpactState(0);
        _impactCo = null;
    }

    /// <summary>0=なし, 1=白黒＋白い線（暗いコマ）, 2=白黒反転＋黒い線（明るいコマ）</summary>
    void SetImpactState(int st)
    {
        if (_volume != null) _volume.weight = st == 0 ? 0f : 1f;
        if (_colorAdj != null) _colorAdj.contrast.value = impactContrast;
        if (_invertImg != null) _invertImg.enabled = st == 2;
        HideRedEdge(st != 0);
        if (_raysImg != null)
        {
            _raysImg.enabled = st != 0;
            if (st != 0)
            {
                UpdateCenter(_raysMat);
                _raysMat.SetColor(ColorId, st == 1 ? Color.white : Color.black);
                _raysMat.SetFloat(SeedId, Random.Range(0f, 100f));
            }
        }
    }

    // 被弾の赤いふち（UI）は Volume の白黒に乗らないので、白黒のコマの間だけ隠す
    static System.Reflection.FieldInfo s_edgeCanvasField;
    readonly System.Collections.Generic.List<Canvas> _hiddenEdges = new System.Collections.Generic.List<Canvas>();
    void HideRedEdge(bool hide)
    {
        if (!hide)
        {
            foreach (var c in _hiddenEdges) if (c != null) c.enabled = true;
            _hiddenEdges.Clear();
            return;
        }
        if (s_edgeCanvasField == null)
            s_edgeCanvasField = typeof(PlayerDamageScreenEdgeFeedback).GetField("canvas", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (s_edgeCanvasField == null) return;
        foreach (var f in FindObjectsByType<PlayerDamageScreenEdgeFeedback>(FindObjectsSortMode.None))
        {
            var c = s_edgeCanvasField.GetValue(f) as Canvas;
            if (c != null && c.enabled && !_hiddenEdges.Contains(c)) { c.enabled = false; _hiddenEdges.Add(c); }
        }
    }

    // ---------------- 4. 集中線 ----------------

    void OnLaunched()
    {
        if (!speedLines || !isActiveAndEnabled) return;
        EnsureOverlay();
        _speedT = 0f;
    }

    void LateUpdate()
    {
        if (_speedT < 0f || _speedImg == null) return;
        _speedT += Time.unscaledDeltaTime;
        bool moving = Time.timeScale > 0.3f;
        if (_speedT > speedLineMaxSeconds) { _speedT = -1f; _speedImg.enabled = false; return; }
        _speedImg.enabled = moving;
        if (!moving) return;
        // 出だしは強く、だんだん薄く
        float k = 1f - Mathf.Clamp01(_speedT / speedLineMaxSeconds);
        _speedMat.SetColor(ColorId, new Color(1f, 1f, 1f, speedLineAlpha * (0.4f + 0.6f * k)));
        UpdateCenter(_speedMat);
        _speedReseed -= Time.deltaTime;
        if (_speedReseed <= 0f) { _speedReseed = 0.05f; _speedMat.SetFloat(SeedId, Random.Range(0f, 100f)); }
    }

    void UpdateCenter(Material m)
    {
        Camera cam = Camera.main;
        Vector2 c = new Vector2(0.5f, 0.5f);
        if (cam != null)
        {
            Vector3 vp = cam.WorldToViewportPoint(transform.position + Vector3.up * 0.9f);
            if (vp.z > 0f) c = new Vector2(Mathf.Clamp01(vp.x), Mathf.Clamp01(vp.y));
            m.SetFloat(AspectId, cam.aspect);
        }
        m.SetVector(CenterId, new Vector4(c.x, c.y, 0f, 0f));
    }

    // ---------------- 2・3. 激突と滑り ----------------

    void OnLanded(Transform body, Vector3 horizontal, float vertical)
    {
        if (body != transform || !isActiveAndEnabled) return;
        _speedT = -1f;
        if (_speedImg != null) _speedImg.enabled = false;
        PlayDownSfx(horizontal.magnitude, vertical);
        if (!crashDust && !skidDust) return;
        EnsureParticles();

        float speed = horizontal.magnitude;
        float k = Mathf.Clamp01(Mathf.Max(speed / Mathf.Max(0.1f, fullStrengthSpeed), Mathf.Abs(vertical) / 10f));
        k = Mathf.Lerp(0.45f, 1f, k);
        Vector3 ground = GroundPoint(transform.position);
        Vector3 dir = speed > 0.1f ? horizontal / speed : transform.forward;

        if (crashDust)
        {
            _dust.transform.parent.position = ground;
            _groundPlane.position = ground; _groundPlane.rotation = Quaternion.identity;

            var ep = new ParticleSystem.EmitParams();
            int n = Mathf.RoundToInt(dustCount * k);
            for (int i = 0; i < n; i++)
            {
                // 横へ噴く輪。進んでいた向きへ少し偏らせる
                float a = Random.Range(0f, Mathf.PI * 2f);
                Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 v = (radial * Random.Range(2.5f, 5.5f) + dir * Random.Range(0.5f, 2.5f)) * k + Vector3.up * Random.Range(0.3f, 1.4f);
                ep.position = ground + radial * Random.Range(0.1f, 0.4f) + Vector3.up * 0.15f;
                ep.velocity = v;
                ep.startSize = Random.Range(0.9f, 1.6f) * Mathf.Lerp(0.8f, 1.2f, k);
                ep.startLifetime = Random.Range(0.7f, 1.2f);
                ep.rotation = Random.Range(0f, 360f);
                ep.startColor = dustColor;
                _dust.Emit(ep, 1);
            }
            // 真上へのもくもく
            for (int i = 0; i < Mathf.RoundToInt(6 * k); i++)
            {
                ep.position = ground + Random.insideUnitSphere * 0.3f + Vector3.up * 0.3f;
                ep.velocity = Vector3.up * Random.Range(1.2f, 2.6f) + dir * Random.Range(0f, 1.2f);
                ep.startSize = Random.Range(0.9f, 1.5f);
                ep.startLifetime = Random.Range(0.9f, 1.4f);
                ep.rotation = Random.Range(0f, 360f);
                ep.startColor = dustColor;
                _dust.Emit(ep, 1);
            }

            var dp = new ParticleSystem.EmitParams();
            int m = Mathf.RoundToInt(debrisCount * k);
            for (int i = 0; i < m; i++)
            {
                Vector3 rnd = Random.insideUnitSphere; rnd.y = 0f;
                Vector3 v = (rnd * Random.Range(2f, 5.5f) + dir * Random.Range(1f, 3.5f)) * k + Vector3.up * Random.Range(3.5f, 7f) * k;
                dp.position = ground + Vector3.up * 0.1f + rnd * 0.25f;
                dp.velocity = v;
                float s = Random.Range(0.04f, 0.12f);
                dp.startSize3D = new Vector3(s * Random.Range(0.7f, 1.4f), s * Random.Range(0.6f, 1.2f), s * Random.Range(0.7f, 1.4f));
                dp.rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f));
                dp.angularVelocity3D = Random.insideUnitSphere * 720f;
                dp.startLifetime = Random.Range(0.9f, 1.5f);
                dp.startColor = Color.Lerp(debrisColor, debrisColor * 1.35f, Random.value);
                _debris.Emit(dp, 1);
            }

            GameplayCameraShake.Impulse(crashShake * k, 0.32f);
        }
        _lastSkidPos = transform.position;
    }

    void PlayDownSfx(float speed, float vertical)
    {
        if (!downSfx || Time.time < _nextDownSfx) return;
        _nextDownSfx = Time.time + 0.35f;
        // 強さ: 速く・高く落ちたほど大きく、低く
        float k = Mathf.Clamp01(Mathf.Max(speed / Mathf.Max(0.1f, fullStrengthSpeed), Mathf.Abs(vertical) / 10f));
        float vol = Mathf.Lerp(0.6f, 1f, k);
        Vector3 at = transform.position + Vector3.up * 0.3f;
        AudioClip thud = Pick(bodyThudClips);
        if (thud != null) CombatOneShotAudio.PlayAtPoint(thud, at, bodyThudVolume * vol, Mathf.Lerp(1.04f, 0.9f, k), Mathf.Lerp(1.08f, 0.95f, k));
        AudioClip cloth = Pick(clothClips);
        if (cloth != null) CombatOneShotAudio.PlayAtPoint(cloth, at, clothVolume * vol, 0.92f, 1.05f);
        if (gearClips != null && gearClips.Length > 0)
        {
            var sword = GetComponentInChildren<SimpleSwordAttack>();
            if (sword != null && !sword.IsBareHanded)
                StartCoroutine(CoGear(Pick(gearClips), gearVolume * vol));
        }
        if (speed >= skidSoundMinSpeed && slideLoopClips != null && slideLoopClips.Length > 0)
        {
            AudioClip loop = Pick(slideLoopClips);
            if (loop != null) StartCoroutine(CoSlide(loop, speed, k));
        }
        else if (speed >= skidSoundMinSpeed)
        {
            AudioClip skid = Pick(skidClips);
            if (skid != null) CombatOneShotAudio.PlayAtPoint(skid, at, skidVolume * Mathf.Lerp(0.6f, 1f, k), 0.95f, 1.05f);
        }
    }

    IEnumerator CoSlide(AudioClip clip, float speed, float k)
    {
        var go = new GameObject("PlayerDownSlideSfx");
        go.transform.position = transform.position;
        var src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(src);
        src.clip = clip; src.loop = true;
        src.spatialBlend = 1f; src.minDistance = 3f; src.maxDistance = 28f; src.rolloffMode = AudioRolloffMode.Linear;
        src.time = Random.Range(0f, clip.length * 0.9f);
        float basePitch = Random.Range(0.94f, 1.04f);
        float T = Mathf.Clamp(speed * slideSecondsPerSpeed + 0.2f, slideSecondsRange.x, slideSecondsRange.y);
        float peak = slideVolume * Mathf.Lerp(0.6f, 1f, k);
        src.volume = 0f; src.pitch = basePitch; src.Play();
        float t = 0f;
        while (t < T)
        {
            t += Time.deltaTime;
            float u = t / T;
            // 立ち上がりは速く、だんだん弱く（勢いが落ちて止まる）。実際にまだ滑っていれば、その速さぶんは保つ
            float env = Mathf.Min(1f, t / 0.03f) * Mathf.Pow(1f - u, 0.7f);
            if (_kb != null)
            {
                float live = _kb.LandingSlideVelocity.magnitude / Mathf.Max(0.5f, speed * 0.45f);
                env = Mathf.Max(env, Mathf.Clamp01(live) * Mathf.Min(1f, t / 0.03f));
            }
            src.volume = peak * env;
            src.pitch = basePitch * Mathf.Lerp(1f, 0.86f, u);   // 遅くなるほど低く
            go.transform.position = transform.position + Vector3.up * 0.15f;
            yield return null;
        }
        Destroy(go);
    }

    IEnumerator CoGear(AudioClip clip, float volume)
    {
        if (clip == null) yield break;
        yield return new WaitForSeconds(gearDelaySeconds);
        CombatOneShotAudio.PlayAtPoint(clip, transform.position + Vector3.up * 0.2f, volume, 0.94f, 1.06f);
    }

    static AudioClip Pick(AudioClip[] a)
    {
        if (a == null || a.Length == 0) return null;
        return a[Random.Range(0, a.Length)];
    }

    void Update()
    {
        if (!skidDust || _skid == null || _kb == null) return;
        Vector3 v = _kb.LandingSlideVelocity;
        float sp = v.magnitude;
        if (sp < 0.6f) { _lastSkidPos = transform.position; return; }
        Vector3 p = transform.position;
        float dist = Vector3.Distance(p, _lastSkidPos);
        int n = Mathf.FloorToInt(dist * skidRatePerMeter);
        if (n <= 0) return;
        Vector3 ground = GroundPoint(p);
        Vector3 back = -v / sp;
        var ep = new ParticleSystem.EmitParams();
        for (int i = 0; i < n; i++)
        {
            float t = (i + 0.5f) / n;
            Vector3 at = Vector3.Lerp(_lastSkidPos, p, t); at.y = ground.y;
            Vector3 side = Vector3.Cross(Vector3.up, back) * Random.Range(-0.35f, 0.35f);
            ep.position = at + side + Vector3.up * 0.08f;
            ep.velocity = (back * Random.Range(0.2f, 0.8f) + side * 1.5f) + Vector3.up * Random.Range(0.4f, 1.0f) + v * 0.35f;
            ep.startSize = Random.Range(0.35f, 0.7f);
            ep.startLifetime = Random.Range(0.6f, 1.1f);
            ep.rotation = Random.Range(0f, 360f);
            ep.startColor = dustColor;
            _skid.Emit(ep, 1);
        }
        _lastSkidPos = p;
    }

    static Vector3 GroundPoint(Vector3 p)
    {
        if (Physics.Raycast(p + Vector3.up * 0.6f, Vector3.down, out RaycastHit hit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point;
        return p;
    }

    // ---------------- 作る ----------------

    void EnsureOverlay()
    {
        if (_canvas != null) return;
        var go = new GameObject("PlayerDownImpactFx_Overlay");
        DontDestroyOnLoad(go);
        _canvas = go.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 31000;

        Shader rs = raysShader != null ? raysShader : Shader.Find("DIMAZE/ImpactRays");
        Shader ivs = invertShader != null ? invertShader : Shader.Find("DIMAZE/ScreenInvert");
        _speedMat = new Material(rs) { name = "SpeedLines" };
        _speedMat.SetFloat(CountId, 160f); _speedMat.SetFloat(DensityId, 0.22f);
        _speedMat.SetFloat(InnerId, 0.62f); _speedMat.SetFloat(InnerJitterId, 0.35f);
        _speedMat.SetFloat(WidthId, 0.35f); _speedMat.SetFloat(TaperId, 0.5f);
        _invertMat = new Material(ivs) { name = "ImpactInvert" };
        _raysMat = new Material(rs) { name = "ImpactRays" };
        _raysMat.SetFloat(CountId, 240f); _raysMat.SetFloat(DensityId, 0.6f);
        _raysMat.SetFloat(InnerId, 0.24f); _raysMat.SetFloat(InnerJitterId, 0.3f);
        _raysMat.SetFloat(WidthId, 0.55f); _raysMat.SetFloat(TaperId, 0.35f);

        _speedImg = MakeImage(go.transform, "SpeedLines", _speedMat);
        _invertImg = MakeImage(go.transform, "Invert", _invertMat);
        _raysImg = MakeImage(go.transform, "Rays", _raysMat);

        var vgo = new GameObject("PlayerDownImpactFx_Volume");
        DontDestroyOnLoad(vgo);
        _volume = vgo.AddComponent<Volume>();
        _volume.isGlobal = true; _volume.priority = 900f; _volume.weight = 0f;
        var prof = ScriptableObject.CreateInstance<VolumeProfile>();
        _colorAdj = prof.Add<ColorAdjustments>(true);
        _colorAdj.saturation.Override(-100f);
        _colorAdj.contrast.Override(impactContrast);
        _colorAdj.postExposure.Override(0.4f);
        _volume.sharedProfile = prof;
    }

    static RawImage MakeImage(Transform parent, string n, Material mat)
    {
        var go = new GameObject(n);
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<RawImage>();
        img.material = mat; img.raycastTarget = false; img.color = Color.white;
        var rt = img.rectTransform; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        img.enabled = false;
        return img;
    }

    void EnsureParticles()
    {
        if (_dust != null) return;
        var root = new GameObject("PlayerDownImpactFx_Particles");
        DontDestroyOnLoad(root);
        _groundPlane = new GameObject("GroundPlane").transform; _groundPlane.SetParent(root.transform, false);

        if (s_dustMat == null)
        {
            s_dustMat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")) { name = "CrashDust" };
            s_dustMat.SetFloat("_Surface", 1f); s_dustMat.SetFloat("_Blend", 0f);
            s_dustMat.SetOverrideTag("RenderType", "Transparent");
            s_dustMat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            s_dustMat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            s_dustMat.SetInt("_ZWrite", 0);
            s_dustMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            s_dustMat.renderQueue = 3050;
            if (smokeTexture != null) s_dustMat.SetTexture("_BaseMap", smokeTexture);
            s_dustMat.SetColor("_BaseColor", Color.white);
        }
        if (s_debrisMat == null)
        {
            s_debrisMat = new Material(Shader.Find("Universal Render Pipeline/Particles/Simple Lit")) { name = "CrashDebris" };
            s_debrisMat.SetColor("_BaseColor", Color.white);
        }

        _dust = MakePS(root.transform, "Dust", s_dustMat, 400);
        {
            var m = _dust.main; m.gravityModifier = 0.05f;
            var lim = _dust.limitVelocityOverLifetime; lim.enabled = true; lim.limit = 0.2f; lim.dampen = 0.08f;
            var sz = _dust.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 2.6f));
            var col = _dust.colorOverLifetime; col.enabled = true; col.color = FadeGradient(0.08f);
            var rot = _dust.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.6f, 0.6f);
        }
        _skid = MakePS(root.transform, "Skid", s_dustMat, 300);
        {
            var m = _skid.main; m.gravityModifier = 0.02f;
            var lim = _skid.limitVelocityOverLifetime; lim.enabled = true; lim.limit = 0.1f; lim.dampen = 0.1f;
            var sz = _skid.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 2f));
            var col = _skid.colorOverLifetime; col.enabled = true; col.color = FadeGradient(0.12f);
        }
        _debris = MakePS(root.transform, "Debris", s_debrisMat, 120);
        {
            var m = _debris.main; m.gravityModifier = 1.3f; m.startSize3D = true; m.startRotation3D = true;
            var r = _debris.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            r.shadowCastingMode = ShadowCastingMode.On;
            var c = _debris.collision; c.enabled = true; c.type = ParticleSystemCollisionType.Planes; c.SetPlane(0, _groundPlane);
            c.bounce = 0.35f; c.dampen = 0.45f; c.lifetimeLoss = 0f; c.radiusScale = 0.5f;
            var col = _debris.colorOverLifetime; col.enabled = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = _debris.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0.75f, 1f, 1f, 0f));
        }
    }

    static Gradient FadeGradient(float inAt)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, inAt), new GradientAlphaKey(0.6f, 0.5f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static ParticleSystem MakePS(Transform parent, string n, Material mat, int max)
    {
        var go = new GameObject(n); go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var m = ps.main; m.loop = true; m.playOnAwake = false; m.simulationSpace = ParticleSystemSimulationSpace.World; m.maxParticles = max;
        var em = ps.emission; em.rateOverTime = 0f;
        var sh = ps.shape; sh.enabled = false;
        var r = ps.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off;
        ps.Play();
        return ps;
    }
}
