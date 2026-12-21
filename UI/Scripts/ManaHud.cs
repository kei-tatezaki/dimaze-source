using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 魔力の表示（2026-10-16 魔力制）。設計: design/魔力とスキル_再設計.md §3.3
///
/// ・ふだん: ドレインホールのボタン（DrainHoleHub）の周りにリング。0〜上限で約 270°。
///   黒い区切り＝選んでいる技の 1 回ぶん。先端に真鍮の栓。超えた分は外側の赤い輪（1 周＝上限ぶん）。
/// ・吸った瞬間: キャラの頭上に大きなリングが一瞬出て「+15」→ 光の粒が右下のリングへ飛ぶ。
/// ・あふれそう（90%〜）: 栓にヒビ、先から魔力が漏れる。頭上のリングが点滅。
/// ・あふれた: 外の赤い輪、ヒビが広がる、赤（血）が混じる、「危険」、画面の縁が赤い、心音。
/// ・大幅に超えた（140%〜）: 輪全体にヒビ、あちこちから噴き出す。心音が速い。
/// ・上限の下に戻った: ヒビが消えて、ホッとする音。
/// </summary>
public class ManaHud : MonoBehaviour
{
    // ---------------------------------------------------------------- 起動
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (FindFirstObjectByType<ManaHud>() != null)
            return;
        var go = new GameObject("[ManaHud]");
        DontDestroyOnLoad(go);
        // DontSave を付けると、エディタで再生を止めても消えずに残り続ける。付けない。
        go.AddComponent<ManaHud>();
    }

    static readonly Color ManaColor = new Color(0.35f, 0.80f, 1f, 1f);
    static readonly Color ManaCore = new Color(0.88f, 0.97f, 1f, 1f);
    static readonly Color OverColor = new Color(1f, 0.22f, 0.22f, 1f);
    static readonly Color BloodColor = new Color(0.66f, 0.06f, 0.10f, 1f);
    static readonly Color TrackColor = new Color(0.05f, 0.04f, 0.07f, 0.88f);
    static readonly Color OverTrackColor = new Color(0.22f, 0.04f, 0.06f, 0.75f);

    const float ArcDegrees = 270f;
    const float StartScreenAngle = 225f; // 7 時半（左下）から時計回り

    RingView _corner;
    RingView _center;
    RectTransform _hub;
    RectTransform _overlayRoot;
    RectTransform _centerRoot;
    CanvasGroup _centerGroup;
    TMP_Text _gainLabel;
    TMP_Text _dangerLabel;
    TMP_Text _overHintLabel;
    // 魔力暴走に入った瞬間（2026-10-25）。ここから数秒「魔力暴走！」を大きく出して、何が起きたかを見せる。
    float _overOnsetAt = -99f;
    const float OverOnsetSeconds = 1.6f;
    const float OverHintSeconds = 4f;
    Image _vignette;
    Image _dangerGlow;
    Canvas _canvas;
    float _nextFind;

    float _centerShowUntil;

    // ---- 上限が増えた演出（2026-11-18。スペルイーターのレベルで上限が増える）----
    const float CapAnimSeconds = 0.6f;       // 弧の割合が縮む
    const float CapGlowRiseSeconds = 0.15f;  // 増えた分の光が点く
    const float CapGlowFadeSeconds = 1.6f;   // 光がトラックの色へ溶ける
    const float CapBounceSeconds = 0.35f;
    const float CapLabelSeconds = 1.5f;
    const float CapLabelBaseY = 200f, CapLabelRise = 34f;
    static readonly Color CapUpColor = new Color(0.85f, 0.55f, 1f, 1f);
    float _capAnimT = -1f, _capAnimFrom, _capAnimShown;   // 弧の補間（-1 で演出なし）
    float _capGlowT = -1f, _capGlowFrom;                   // 増えた分の光（弧の何割目から端まで）
    float _capBounceT = -1f, _capBounceScale = 1f;
    float _capLabelT = -1f, _capLabelDelta;
    TMP_Text _capLabel;

    [Tooltip("2026-10-18 本人: 上限近く（90%〜）では頭上の大きなリングを出さない。上限を超えて暴走してから出す。\nON で元の動き（上限近くで点滅して出る）に戻る。")]
    [SerializeField] bool showCenterWhenNearFull;
    float _gainLabelUntil;
    float _gainAmount;
    float _cornerPunch;
    float _centerPunch;
    bool _wasNear;
    bool _wasOver;
    float _leakAccumCorner;
    float _leakAccumCenter;
    float _shardAccum;
    float _pourAccum;
    float _pouringUntil;
    readonly List<PourFlyer> _pourFlyers = new List<PourFlyer>();

    class PourFlyer
    {
        public Image img;
        public Image glow;
        public RingView ring;
        public float angle, t, duration, seed, size;
        public Color color;
    }

    readonly List<LeakDot> _dots = new List<LeakDot>();
    readonly List<Flyer> _flyers = new List<Flyer>();

    AudioSource _sfx;
    AudioSource _loop;
    AudioSource _absorbSrc;
    // 続けて吸うと半音ずつ上がる（連鎖の気持ちよさ。1.5 秒あくと戻る）
    int _absorbChain;
    float _absorbChainUntil;
    AudioClip _absorbClip, _nearClip, _dangerClip, _loopClip, _maxLoopClip, _reliefClip;

    static Sprite s_ring, s_dot, s_line, s_vignette;

#if UNITY_EDITOR
    // 輪や点の絵（HideAndDontSave）は、エディタで再生を止めても消えない。再生を始めるたびに
    // 作り直すので、止めるたびに 1 回ぶん（約 30MB）ずつ溜まり、1 日で数 GB になっていた（2026-10-26）。
    // 再生を止めるときに、作ったものを全部消す。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void HookEditorCleanup()
    {
        UnityEditor.EditorApplication.playModeStateChanged -= OnEditorPlayModeChanged;
        UnityEditor.EditorApplication.playModeStateChanged += OnEditorPlayModeChanged;
    }

    static void OnEditorPlayModeChanged(UnityEditor.PlayModeStateChange change)
    {
        if (change != UnityEditor.PlayModeStateChange.ExitingPlayMode)
            return;
        UnityEditor.EditorApplication.playModeStateChanged -= OnEditorPlayModeChanged;
        var all = new List<Sprite> { s_ring, s_dot, s_line, s_vignette, s_shard };
        all.AddRange(s_rings.Values);
        all.AddRange(s_softRings.Values);
        foreach (Sprite sp in all)
        {
            if (sp == null)
                continue;
            if (sp.texture != null)
                DestroyImmediate(sp.texture);
            DestroyImmediate(sp);
        }

        s_ring = s_dot = s_line = s_vignette = s_shard = null;
        s_rings.Clear();
        s_softRings.Clear();
    }
#endif

    void Awake()
    {
        _sfx = gameObject.AddComponent<AudioSource>();
        _sfx.playOnAwake = false;
        _sfx.spatialBlend = 0f;
        _loop = gameObject.AddComponent<AudioSource>();
        _loop.playOnAwake = false;
        _loop.loop = true;
        _loop.spatialBlend = 0f;
        _loop.volume = 0f;
        _absorbSrc = gameObject.AddComponent<AudioSource>();
        _absorbSrc.playOnAwake = false;
        _absorbSrc.spatialBlend = 0f;
        // 設定の効果音音量に従わせる
        GameSfx.Route(_sfx, GameSfxBus.Sfx);
        GameSfx.Route(_loop, GameSfxBus.Sfx);
        GameSfx.Route(_absorbSrc, GameSfxBus.Sfx);
        _absorbClip = Resources.Load<AudioClip>("Mana/SFX_Mana_Absorb");
        _nearClip = Resources.Load<AudioClip>("Mana/SFX_Mana_NearCrack");
        _dangerClip = Resources.Load<AudioClip>("Mana/SFX_Mana_DangerEnter");
        _loopClip = Resources.Load<AudioClip>("Mana/SFX_Mana_OverflowLoop");
        _maxLoopClip = Resources.Load<AudioClip>("Mana/SFX_Mana_OverflowMaxLoop");
        _reliefClip = Resources.Load<AudioClip>("Mana/SFX_Mana_Relief");
        PlayerMana.Changed += OnManaChanged;
        PlayerMana.CapIncreased += OnCapIncreased;
        SceneManager.sceneLoaded += (s, m) => _nextFind = 0f;
    }

    void OnDestroy()
    {
        PlayerMana.Changed -= OnManaChanged;
        PlayerMana.CapIncreased -= OnCapIncreased;
    }

    // ---------------------------------------------------------------- 見つける・作る
    bool EnsureBuilt()
    {
        if (_hub != null && _corner != null && _corner.Root != null)
            return true;
        if (Time.unscaledTime < _nextFind)
            return false;
        _nextFind = Time.unscaledTime + 0.5f;

        _hub = FindHub();
        if (_hub == null)
            return false;
        _canvas = _hub.GetComponentInParent<Canvas>();
        if (_canvas == null)
            return false;
        _canvas = _canvas.rootCanvas;

        _corner = new RingView(_hub, "ManaRing", 150f, 22f, numberSize: 36f, numberOffset: -126f, numberX: -30f);
        // 「上限 +n」（リングのすぐ上。普段は空）
        _capLabel = NewLabel("CapUp", _corner.Root, UiTheme.FontNumeric, 32f);
        _capLabel.rectTransform.anchoredPosition = new Vector2(0f, CapLabelBaseY);
        _capLabel.color = CapUpColor;
        _capLabel.text = "";

        var overlay = new GameObject("ManaOverlay", typeof(RectTransform));
        _overlayRoot = (RectTransform)overlay.transform;
        _overlayRoot.SetParent(_canvas.transform, false);
        Stretch(_overlayRoot);
        _overlayRoot.SetAsLastSibling();

        // 画面の縁の赤は HUD の後ろ（キャンバスのいちばん奥）。前に置くと右下のリングや数字まで赤く濁る。
        _vignette = NewImage("ManaVignette", _canvas.transform, Vignette());
        Stretch(_vignette.rectTransform);
        _vignette.transform.SetAsFirstSibling();
        _vignette.color = new Color(1f, 0.1f, 0.12f, 0f);

        var c = new GameObject("ManaCenter", typeof(RectTransform), typeof(CanvasGroup));
        _centerRoot = (RectTransform)c.transform;
        _centerRoot.SetParent(_overlayRoot, false);
        _centerRoot.anchorMin = _centerRoot.anchorMax = new Vector2(0.5f, 0.5f);
        _centerRoot.sizeDelta = new Vector2(10f, 10f);
        _centerGroup = c.GetComponent<CanvasGroup>();
        _centerGroup.alpha = 0f;
        _centerGroup.blocksRaycasts = false;
        _centerGroup.interactable = false;
        _center = new RingView(_centerRoot, "ManaRingBig", 112f, 24f, numberSize: 58f, numberOffset: -98f);

        // 「+15」はリングの真ん中（輪の中は空いている）
        _gainLabel = NewLabel("Gain", _centerRoot, UiTheme.FontNumeric, 56f);
        _gainLabel.rectTransform.anchoredPosition = new Vector2(0f, 168f);
        // 「危険 / DANGER」はリングの上。後ろに赤い光を敷く
        _dangerGlow = NewImage("DangerGlow", _centerRoot, Dot());
        _dangerGlow.rectTransform.sizeDelta = new Vector2(360f, 130f);
        _dangerGlow.rectTransform.anchoredPosition = new Vector2(0f, 236f);
        _dangerGlow.color = new Color(1f, 0.08f, 0.08f, 0f);
        _dangerLabel = NewLabel("Danger", _centerRoot, UiTheme.FontHeading, 64f);
        _dangerLabel.rectTransform.anchoredPosition = new Vector2(0f, 236f);
        _dangerLabel.color = new Color(1f, 0.93f, 0.9f, 1f);
        _dangerLabel.outlineColor = new Color32(150, 0, 0, 255);
        _dangerLabel.outlineWidth = 0.3f;
        _dangerLabel.text = "";
        // 魔力暴走の説明（入った直後だけ）。リングの下
        _overHintLabel = NewLabel("OverHint", _centerRoot, UiTheme.FontHeading, 30f);
        _overHintLabel.rectTransform.sizeDelta = new Vector2(760f, 44f);
        _overHintLabel.rectTransform.anchoredPosition = new Vector2(0f, -172f);
        _overHintLabel.color = new Color(1f, 0.85f, 0.82f, 1f);
        _overHintLabel.outlineColor = new Color32(90, 0, 0, 255);
        _overHintLabel.text = "";
        _gainLabel.text = "";
        return true;
    }

    static RectTransform FindHub()
    {
        var hud = FindFirstObjectByType<PlayerSkillHotbarHud>();
        if (hud == null)
            return null;
        Transform t = hud.transform.Find("DrainHoleHub");
        return t as RectTransform;
    }

    // ---------------------------------------------------------------- 毎フレーム
    void LateUpdate()
    {
        if (!EnsureBuilt())
            return;
        FlushPendingGain();

        float dt = Time.unscaledDeltaTime;
        float now = Time.unscaledTime;
        bool granted = DrainHoleGrantState.IsGranted;
        float mana = PlayerMana.Current;
        float cap = PlayerMana.Cap;
        bool near = granted && PlayerMana.IsNearOverflow;
        bool over = granted && PlayerMana.IsOverflowing;
        float overRatio = PlayerMana.Overflow / Mathf.Max(1f, cap);   // 0..0.5
        int stage = !near ? 0 : !over ? 1 : overRatio < 0.4f ? 2 : 3;

        // 選んでいる技の 1 回ぶん（区切り線）
        int unit = 25;
        PlayerSkillRegistry reg = PlayerSkillRegistry.FindPlayerInstance();
        PlayerSkillDefinition selected = reg != null ? reg.GetSelectedWheelSkill() : null;
        if (selected != null)
            unit = selected.ManaUnit;

        _corner.Root.gameObject.SetActive(granted);
        _cornerPunch = Mathf.MoveTowards(_cornerPunch, 0f, dt * 3f);
        _centerPunch = Mathf.MoveTowards(_centerPunch, 0f, dt * 3f);
        TickCapFx(dt, granted, cap, out float arcCap);
        _corner.Root.localScale = Vector3.one * ((1f + 0.12f * Ease(_cornerPunch)) * _capBounceScale);
        _corner.Apply(mana, cap, unit, stage, now, arcCap);

        // 演出中（鍵を映すカメラ・会話など）は真ん中と画面の縁を出さない。カメラがキャラを映していないので位置も合わない。
        bool cinematic = PlayerInputModeState.IsCinematicBlockActive || KeyRevealShot.IsPlaying
            || FirstSpellLearnCinematic.IsPlaying; // 初めて魔法を覚える演出の間は頭上のリングを出さない（吸い込まれる魔法陣に重なる）
        if (_overlayRoot.gameObject.activeSelf == cinematic)
        {
            _overlayRoot.gameObject.SetActive(!cinematic);
            _vignette.gameObject.SetActive(!cinematic);
        }
        if (cinematic)
        {
            _loop.volume = 0f;
            _wasNear = near;
            _wasOver = over;
            return;
        }

        // ---- 魔力暴走に入った瞬間（2026-10-25）----
        // 以前は「危険」が出るだけで、何が起きたか気づかれにくかった。入った瞬間だけ大きく見せる。
        if (over && !_wasOver)
        {
            _overOnsetAt = now;
            _centerPunch = 1f;
            _cornerPunch = 1f;
            GameplayCameraShake.Impulse(0.22f, 0.4f, 22f, 1.2f);
        }
        float onsetT = now - _overOnsetAt;
        bool onset = over && onsetT >= 0f && onsetT < OverOnsetSeconds;

        // ---- 真ん中 ----
        bool showTransient = now < _centerShowUntil;
        float targetAlpha = 0f;
        if (granted)
        {
            if (over) targetAlpha = 1f;
            else if (near && showCenterWhenNearFull) targetAlpha = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(now * 5f));
            if (showTransient) targetAlpha = Mathf.Max(targetAlpha, 1f);
        }
        float fadeSpeed = targetAlpha > _centerGroup.alpha ? 10f : 3f;
        _centerGroup.alpha = Mathf.MoveTowards(_centerGroup.alpha, targetAlpha, dt * fadeSpeed);
        bool centerVisible = _centerGroup.alpha > 0.01f;
        if (centerVisible)
        {
            PlaceCenterAbovePlayer();
            _centerRoot.localScale = Vector3.one * (1f + 0.18f * Ease(_centerPunch) + (over ? 0.04f * Mathf.Sin(now * (6f + 8f * overRatio)) : 0f));
            _center.Apply(mana, cap, unit, stage, now);
        }
        _gainLabel.text = now < _gainLabelUntil ? "+" + Mathf.RoundToInt(_gainAmount) : "";
        _gainLabel.color = new Color(0.65f, 0.92f, 1f, Mathf.Clamp01((_gainLabelUntil - now) / 0.25f));
        ApplyDangerFont();
        _dangerLabel.text = !over ? "" : onset ? GameStrings.Get("mana.overload") : GameStrings.Get("mana.danger");
        _dangerLabel.alpha = !over ? 0f : onset ? 1f : 0.75f + 0.25f * Mathf.Sin(now * 9f);
        // 入った瞬間は大きく叩きつけて、0.3 秒で普段の大きさへ
        float pop = onset ? 1f - Ease(Mathf.Clamp01(onsetT / 0.3f)) : 0f;
        _dangerLabel.rectTransform.localScale = Vector3.one * (1f + 0.9f * pop);
        _dangerGlow.rectTransform.localScale = Vector3.one * (1f + 1.2f * pop);
        _dangerGlow.color = new Color(1f, 0.08f, 0.08f, !over ? 0f : onset ? 0.85f : 0.55f + 0.25f * Mathf.Sin(now * 9f));

        // 何が起きているか・どうすればいいかを、入った直後だけ添える
        float hintT = over ? onsetT : 99f;
        float hintAlpha = hintT < 0f || hintT > OverHintSeconds ? 0f
            : Mathf.Clamp01(hintT / 0.2f) * Mathf.Clamp01((OverHintSeconds - hintT) / 0.6f);
        _overHintLabel.text = hintAlpha > 0f ? GameStrings.Get("mana.overload_hint") : "";
        _overHintLabel.alpha = hintAlpha;

        // ---- 画面の縁 ----
        float vig = !over ? 0f : 0.35f + 0.65f * Mathf.Clamp01(overRatio / 0.5f);
        vig *= 0.75f + 0.25f * Mathf.Sin(now * (5f + 6f * overRatio));
        // 入った瞬間は画面の縁を一度強く光らせる
        float flash = onset ? 1f - Mathf.Clamp01(onsetT / OverOnsetSeconds) : 0f;
        float vigTarget = Mathf.Max(vig * 0.6f, flash * 0.95f);
        Color vc = _vignette.color;
        vc.a = Mathf.MoveTowards(vc.a, vigTarget, dt * (flash > 0f ? 8f : 2.5f));
        _vignette.color = vc;

        // ---- 漏れ（粒）----
        if (stage > 0)
        {
            float rate = stage == 1 ? 10f : stage == 2 ? 26f : 64f;
            _leakAccumCorner += rate * dt;
            while (_leakAccumCorner >= 1f)
            {
                _leakAccumCorner -= 1f;
                SpawnLeak(_corner, stage, 1f);
            }
            if (stage >= 3)
            {
                // 輪そのものが割れて、真鍮と魔力の破片が飛ぶ
                _shardAccum += 14f * dt;
                while (_shardAccum >= 1f)
                {
                    _shardAccum -= 1f;
                    SpawnShard(_corner, 1f);
                    if (centerVisible) SpawnShard(_center, 1.25f);
                }
            }
            if (centerVisible)
            {
                _leakAccumCenter += rate * dt;
                while (_leakAccumCenter >= 1f)
                {
                    _leakAccumCenter -= 1f;
                    SpawnLeak(_center, stage, 1.25f);
                }
            }
        }
        TickDots(dt);
        TickFlyers(dt);
        TickPour(dt, now, centerVisible);

        // ---- 音 ----
        if (near && !_wasNear && !over)
            Play(_nearClip, 0.2f);
        if (over && !_wasOver)
            Play(_dangerClip, 0.2f);
        if (!over && _wasOver)
            Play(_reliefClip, 0.3f);
        _wasNear = near;
        _wasOver = over;
        TickLoop(over, overRatio, dt);
    }

    void TickLoop(bool over, float overRatio, float dt)
    {
        AudioClip want = !over ? null : overRatio >= 0.4f ? _maxLoopClip : _loopClip;
        if (want != null && _loop.clip != want)
        {
            _loop.clip = want;
            _loop.Play();
        }
        float target = over ? 0.12f + 0.08f * Mathf.Clamp01(overRatio / 0.5f) : 0f;   // 音割れ対策で半分に（2026-11-17）
        _loop.volume = Mathf.MoveTowards(_loop.volume, target, dt * 2f);
        if (!over && _loop.volume <= 0.001f && _loop.isPlaying)
        {
            _loop.Stop();
            _loop.clip = null;
        }
    }

    void PlayAbsorb(bool circle)
    {
        if (_absorbClip == null || _absorbSrc == null)
            return;
        float now = Time.unscaledTime;
        _absorbChain = now < _absorbChainUntil ? Mathf.Min(_absorbChain + 1, 7) : 0;
        _absorbChainUntil = now + 1.5f;
        // 長調の音階で上がる（0,2,4,5,7,9,11,12 半音）。魔法陣はひとつ低く太く。
        int[] steps = { 0, 2, 4, 5, 7, 9, 11, 12 };
        float semis = steps[_absorbChain] + (circle ? -3f : 0f);
        _absorbSrc.pitch = Mathf.Pow(2f, semis / 12f) * Random.Range(0.99f, 1.01f);
        _absorbSrc.PlayOneShot(_absorbClip, (circle ? 0.2f : 0.17f) * AbsorbFeel.VolumeScale);   // 妖精は小さく（2026-11-12）
    }

    /// <summary>魔力ポーション: 吸ったときの音を低く 1 回だけ（音階は上げない）。</summary>
    void PlayPotionChime()
    {
        if (_absorbClip == null || _absorbSrc == null)
            return;
        _absorbSrc.pitch = Mathf.Pow(2f, -3f / 12f);
        _absorbSrc.PlayOneShot(_absorbClip, 0.2f);
    }

    void Play(AudioClip clip, float volume)
    {
        if (clip != null)
            _sfx.PlayOneShot(clip, volume);
    }

    void PlaceCenterAbovePlayer()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        Camera cam = Camera.main;
        if (player == null || cam == null)
            return;
        Vector3 world = player.transform.position + Vector3.up * 1.9f;   // 頭
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z < 0f)
            return;
        Camera uiCam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_overlayRoot, sp, uiCam, out Vector2 local))
        {
            local.y += 200f;   // 頭のすぐ上に輪の中心
            Vector2 half = _overlayRoot.rect.size * 0.5f;
            local.x = Mathf.Clamp(local.x, -half.x + 180f, half.x - 180f);
            local.y = Mathf.Clamp(local.y, -half.y + 200f, half.y - 260f);
            _centerRoot.anchoredPosition = local;
        }
    }

    /// <summary>
    /// 「危険／DANGER」の字。英語のときは Cinzel Decorative を直接当てる。
    /// LatinFontSwap に任せると、動的アトラスに新しい字を足したときに材質の写しが古いアトラスを指したままになり、字が化けた。
    /// （2026-10-17 追記: 本当の原因は「縁取り（outlineWidth）で作られたマテリアルの複製が、書体を替えても古いアトラスのまま残る」こと。
    ///  ここでもまだ起きていたので、TmpAtlasGuard が全部の TMP で見張って直す）
    /// </summary>
    void ApplyDangerFont()
    {
        bool english = GameStrings.IsLatin;   // ポルトガル語も同じ書体
        if (english == _dangerEnglish && _dangerLabel.font != null)
            return;
        _dangerEnglish = english;
        TMP_FontAsset f = english ? Resources.Load<TMP_FontAsset>("UiTheme/Fonts/CinzelDecorative-Bold SDF") : UiTheme.FontHeading;
        if (f == null)
            f = UiTheme.FontHeading;
        _dangerLabel.font = f;
        _dangerLabel.fontSharedMaterial = f.material;
        _dangerLabel.fontSize = english ? 58f : 64f;
        _dangerLabel.characterSpacing = english ? 6f : 0f;
    }

    bool _dangerEnglish;

    // ---------------------------------------------------------------- 上限が増えた
    void OnCapIncreased(float oldCap, float newCap)
    {
        if (!DrainHoleGrantState.IsGranted)
            return;   // リングが出ていない時は捨てる
        PlayCapUp(oldCap, newCap);
    }

    /// <summary>確認用。右下のリングで「上限が増えた」演出だけ流す（リングが出ている時だけ見える）。</summary>
    public static void DebugPlayCapUp(float oldCap, float newCap)
    {
        ManaHud hud = FindFirstObjectByType<ManaHud>();
        if (hud != null)
            hud.PlayCapUp(oldCap, newCap);
    }

    void PlayCapUp(float oldCap, float newCap)
    {
        if (newCap <= oldCap || oldCap <= 0f)
            return;
        if (!EnsureBuilt() || _corner == null || _capLabel == null)
            return;
        // 演出中にもう一度増えたら、今の補間値から続ける
        _capAnimFrom = _capAnimT >= 0f ? _capAnimShown : oldCap;
        _capAnimShown = _capAnimFrom;
        _capAnimT = 0f;
        _capGlowFrom = Mathf.Clamp01(oldCap / newCap);
        _capGlowT = 0f;
        _capBounceT = 0f;
        _capLabelDelta = _capLabelT >= 0f ? _capLabelDelta + (newCap - oldCap) : newCap - oldCap;
        _capLabelT = 0f;
        _capLabel.text = GameStrings.T("上限 +", "Max +", "Máx +") + Mathf.RoundToInt(_capLabelDelta);
    }

    void ClearCapFx()
    {
        _capAnimT = -1f;
        _capGlowT = -1f;
        _capBounceT = -1f;
        _capBounceScale = 1f;
        _capLabelT = -1f;
        if (_corner != null) _corner.SetCapGlow(1f, Color.clear);
        if (_capLabel != null) { _capLabel.text = ""; _capLabel.alpha = 0f; }
    }

    /// <summary>上限の演出を進める。arcCap は弧の割合に使う上限（演出が無ければ -1）。</summary>
    void TickCapFx(float dt, bool granted, float trueCap, out float arcCap)
    {
        arcCap = -1f;
        if (_corner == null) return;
        dt = Mathf.Min(dt, 0.05f);   // 重いフレームと重なっても演出を飛ばさない
        if (!granted)
        {
            if (_capAnimT >= 0f || _capGlowT >= 0f || _capBounceT >= 0f || _capLabelT >= 0f) ClearCapFx();
            return;
        }
        // 弧の割合: 古い上限での割合 → 新しい上限での割合へ縮む
        if (_capAnimT >= 0f)
        {
            _capAnimT += dt;
            float k = Mathf.Clamp01(_capAnimT / CapAnimSeconds);
            _capAnimShown = Mathf.Lerp(_capAnimFrom, trueCap, Ease(k));
            if (k >= 1f) _capAnimT = -1f;   // 終わったら本当の上限に戻る（arcCap = -1）
            else arcCap = _capAnimShown;
        }
        // リング全体の弾み
        _capBounceScale = 1f;
        if (_capBounceT >= 0f)
        {
            _capBounceT += dt;
            float k = _capBounceT / CapBounceSeconds;
            if (k >= 1f) _capBounceT = -1f;
            else _capBounceScale = 1f + 0.12f * Mathf.Sin(k * Mathf.PI);
        }
        // 増えた分の金の光（端から。0.15 秒で点いて 1.2 秒でトラックの色へ溶ける）
        if (_capGlowT >= 0f)
        {
            _capGlowT += dt;
            Color c;
            if (_capGlowT < CapGlowRiseSeconds)
            {
                c = CapUpColor;
                c.a = 0.95f * (_capGlowT / CapGlowRiseSeconds);
            }
            else
            {
                float k = (_capGlowT - CapGlowRiseSeconds) / CapGlowFadeSeconds;
                if (k >= 1f)
                {
                    _capGlowT = -1f;
                    c = Color.clear;
                }
                else
                {
                    Color gold = CapUpColor; gold.a = 0.95f;
                    c = Color.Lerp(gold, TrackColor, Ease(k));
                    c.a *= 1f - Ease(Mathf.Clamp01((k - 0.6f) / 0.4f));
                }
            }
            _corner.SetCapGlow(_capGlowFrom, c);
        }
        // 「上限 +n」
        if (_capLabelT >= 0f && _capLabel != null)
        {
            _capLabelT += dt;
            float k = _capLabelT / CapLabelSeconds;
            if (k >= 1f)
            {
                _capLabelT = -1f;
                _capLabel.text = "";
                _capLabel.alpha = 0f;
            }
            else
            {
                float up = 1f - (1f - k) * (1f - k);
                _capLabel.rectTransform.anchoredPosition = new Vector2(0f, CapLabelBaseY + CapLabelRise * up);
                _capLabel.alpha = k < 0.1f ? k / 0.1f : k < 0.6f ? 1f : 1f - (k - 0.6f) / 0.4f;   // 出る → 読める間は濃いまま → 消える
            }
        }
    }

    // ---------------------------------------------------------------- 魔力が変わった
    void OnManaChanged(float delta, PlayerMana.Reason reason)
    {
        // 長押しで注いでいる: リングの青い中身から、手元へ魔力が流れ出る（吸ったときの逆）
        if (reason == PlayerMana.Reason.Pour)
        {
            _pourAccum += -delta;
            _pouringUntil = Time.unscaledTime + 0.15f;
            return;   // 出すときは右下のリングだけ（頭上には出さない・14:28）
        }
        bool potion = reason == PlayerMana.Reason.Potion;   // 2026-10-18 魔力ポーション
        if (delta <= 0f || (reason != PlayerMana.Reason.Absorb && reason != PlayerMana.Reason.AbsorbCircle && !potion))
            return;
        if (!EnsureBuilt())
            return;
        // 吸ったときは、粒が渦に入りきってから頭上のリングを出す（2026-10-21）。
        // すぐ出すと、吸い込まれている場所にリングが重なって、吸えているところが見えなかった
        if (!potion && AbsorbShowDelaySeconds > 0f)
        {
            if (_pendingAt < 0f) _pendingAt = Time.unscaledTime + AbsorbShowDelaySeconds;
            _pendingDelta += delta;
            _pendingCircle |= reason == PlayerMana.Reason.AbsorbCircle;
            return;
        }
        ShowGain(delta, reason);
    }

    /// <summary>吸ったとき、頭上のリング・「+n」・音を出すまでの待ち（実時間）。0 で前のまま（すぐ出す）。</summary>
    public static float AbsorbShowDelaySeconds = 0.6f;
    float _pendingAt = -1f;
    float _pendingDelta;
    bool _pendingCircle;

    void FlushPendingGain()
    {
        if (_pendingAt < 0f || Time.unscaledTime < _pendingAt)
            return;
        float d = _pendingDelta;
        PlayerMana.Reason r = _pendingCircle ? PlayerMana.Reason.AbsorbCircle : PlayerMana.Reason.Absorb;
        _pendingAt = -1f;
        _pendingDelta = 0f;
        _pendingCircle = false;
        ShowGain(d, r);
    }

    void ShowGain(float delta, PlayerMana.Reason reason)
    {
        bool potion = reason == PlayerMana.Reason.Potion;
        float now = Time.unscaledTime;
        _centerShowUntil = now + 1.0f;
        _gainAmount = now < _gainLabelUntil ? _gainAmount + delta : delta;
        _gainLabelUntil = now + 0.9f;
        _centerPunch = 1f;
        if (potion)
            PlayPotionChime();
        else
            PlayAbsorb(reason == PlayerMana.Reason.AbsorbCircle);
        // 0.35 秒後に右下へ飛ばす（真ん中で膨らんだのを見せてから）
        int n = reason == PlayerMana.Reason.AbsorbCircle || potion ? 16 : 9;
        for (int i = 0; i < n; i++)
            _flyers.Add(new Flyer { delay = 0.3f + i * 0.02f, duration = 0.42f + Random.value * 0.12f, seed = Random.value });
    }

    // ---------------------------------------------------------------- 粒
    struct LeakDot
    {
        public float spin;
        public float grav;
        public Image img;
        public Vector2 vel;
        public float life, maxLife;
        public Color color;
    }

    class Flyer
    {
        public float delay, duration, t, seed;
        public Image img;
        public Vector2 from, to;
        public bool started;
    }

    void SpawnLeak(RingView ring, int stage, float scale)
    {
        if (_dots.Count > 320)
            return;
        float angle;
        if (stage >= 3 && Random.value < 0.75f)
            angle = StartScreenAngle - ArcDegrees * Random.value;
        else
            angle = StartScreenAngle - ArcDegrees * Mathf.Clamp01(PlayerMana.Current / PlayerMana.Cap);
        Vector2 dir = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
        Vector2 local = ring.LocalPoint(angle);
        Vector3 world = ring.Root.TransformPoint(local);
        Vector2 pos = _overlayRoot.InverseTransformPoint(world);

        Image img = NewImage("Leak", _overlayRoot, Dot());
        float size = Random.Range(8f, 16f) * scale;
        img.rectTransform.sizeDelta = new Vector2(size, size);
        img.rectTransform.anchoredPosition = pos;
        img.raycastTarget = false;
        bool blood = stage >= 2 && Random.value < 0.45f;
        float pick = Random.value;
        Color col = blood ? (Random.value < 0.5f ? BloodColor : OverColor) : (pick < 0.55f ? ManaColor : pick < 0.85f ? ManaCore : Color.white);
        img.color = col;
        // 噴き出す: 外向きに強く。大幅に超えたら勢いを倍
        float speed = Random.Range(60f, 150f) * scale * (stage >= 3 ? 1.9f : stage == 2 ? 1.3f : 1f);
        Vector2 v = dir * speed + new Vector2(Random.Range(-30f, 30f), Random.Range(40f, 110f));
        _dots.Add(new LeakDot { img = img, vel = v, life = 0f, maxLife = Random.Range(0.45f, 1.0f), color = col, grav = 160f });
    }

    /// <summary>輪の破片（真鍮・魔力の欠片）。三角形がくるくる回りながら外へ飛んで落ちる。</summary>
    void SpawnShard(RingView ring, float scale)
    {
        if (_dots.Count > 320)
            return;
        float angle = StartScreenAngle - ArcDegrees * Random.value;
        Vector2 dir = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
        Vector3 world = ring.Root.TransformPoint(ring.LocalPoint(angle));
        Vector2 pos = _overlayRoot.InverseTransformPoint(world);
        Image img = NewImage("Shard", _overlayRoot, Shard());
        float s = Random.Range(9f, 18f) * scale;
        img.rectTransform.sizeDelta = new Vector2(s, s * Random.Range(0.6f, 1.2f));
        img.rectTransform.anchoredPosition = pos;
        img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
        float pick = Random.value;
        Color col = pick < 0.5f ? new Color(0.95f, 0.78f, 0.45f, 1f) : pick < 0.8f ? new Color(0.75f, 0.92f, 1f, 1f) : OverColor;
        img.color = col;
        Vector2 v = dir * Random.Range(140f, 300f) * scale + new Vector2(0f, Random.Range(40f, 140f));
        _dots.Add(new LeakDot { img = img, vel = v, life = 0f, maxLife = Random.Range(0.6f, 1.0f), color = col, grav = 520f, spin = Random.Range(-720f, 720f) });
    }

    void TickDots(float dt)
    {
        for (int i = _dots.Count - 1; i >= 0; i--)
        {
            LeakDot d = _dots[i];
            d.life += dt;
            if (d.img == null || d.life >= d.maxLife)
            {
                if (d.img != null) Destroy(d.img.gameObject);
                _dots.RemoveAt(i);
                continue;
            }
            d.vel += new Vector2(0f, -(d.grav > 0f ? d.grav : 60f)) * dt;   // 垂れる・落ちる
            d.img.rectTransform.anchoredPosition += d.vel * dt;
            if (d.spin != 0f)
                d.img.rectTransform.localRotation *= Quaternion.Euler(0f, 0f, d.spin * dt);
            Color c = d.color;
            c.a = 1f - d.life / d.maxLife;
            d.img.color = c;
            _dots[i] = d;
        }
    }

    void TickFlyers(float dt)
    {
        for (int i = _flyers.Count - 1; i >= 0; i--)
        {
            Flyer f = _flyers[i];
            if (f.delay > 0f)
            {
                f.delay -= dt;
                continue;
            }
            if (!f.started)
            {
                f.started = true;
                f.from = _overlayRoot.InverseTransformPoint(_centerRoot.TransformPoint(Random.insideUnitCircle * 60f));
                f.to = _overlayRoot.InverseTransformPoint(_corner.Root.position);
                f.img = NewImage("Flyer", _overlayRoot, Dot());
                float s = Random.Range(10f, 18f);
                f.img.rectTransform.sizeDelta = new Vector2(s, s);
                f.img.color = Random.value < 0.6f ? ManaColor : ManaCore;
            }
            f.t += dt / f.duration;
            float t = Mathf.Clamp01(f.t);
            Vector2 mid = (f.from + f.to) * 0.5f + new Vector2(0f, 140f + 80f * f.seed);
            float e = t * t * (3f - 2f * t);
            Vector2 p = Vector2.Lerp(Vector2.Lerp(f.from, mid, e), Vector2.Lerp(mid, f.to, e), e);
            if (f.img != null)
            {
                f.img.rectTransform.anchoredPosition = p;
                f.img.rectTransform.localScale = Vector3.one * (1f - 0.5f * t);
            }
            if (t >= 1f)
            {
                if (f.img != null) Destroy(f.img.gameObject);
                _flyers.RemoveAt(i);
                _cornerPunch = 1f;
            }
        }
    }

    // ---------------------------------------------------------------- 注ぐ（長押し）
    /// <summary>手元（撃つ魔法が育っている所）の画面上の位置。</summary>
    bool TryHandLocal(out Vector2 local)
    {
        local = Vector2.zero;
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        Camera cam = Camera.main;
        if (player == null || cam == null)
            return false;
        Vector3 world = PlayerMana.PourTarget.HasValue && Time.unscaledTime - PlayerMana.PourTargetTime < 2f
            ? PlayerMana.PourTarget.Value
            : player.transform.position + Vector3.up * 1.55f + player.transform.forward * 0.55f;
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z < 0f)
            return false;
        Camera uiCam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(_overlayRoot, sp, uiCam, out local);
    }

    void TickPour(float dt, float now, bool centerVisible)
    {
        bool pouring = now < _pouringUntil;
        _corner.Pouring = pouring;
        if (_center != null)
            _center.Pouring = false;

        // 注いだ量に比例して粒を出す（魔力 0.6 ごとに 1 粒、1 フレーム最大 14 粒）
        int spawn = 0;
        while (_pourAccum >= 0.6f && spawn < 14 && _pourFlyers.Count < 260)
        {
            _pourAccum -= 0.6f;
            spawn++;
            SpawnPourFlyer(_corner);
        }
        if (!pouring)
            _pourAccum = 0f;

        bool haveHand = TryHandLocal(out Vector2 hand);
        for (int i = _pourFlyers.Count - 1; i >= 0; i--)
        {
            PourFlyer f = _pourFlyers[i];
            f.t += dt / f.duration;
            if (f.img == null || f.t >= 1f || !haveHand)
            {
                if (f.img != null) Destroy(f.img.gameObject);
                if (f.glow != null) Destroy(f.glow.gameObject);
                _pourFlyers.RemoveAt(i);
                continue;
            }
            // 出発点はリングの上（リングが震えても付いていく）
            Vector2 from = _overlayRoot.InverseTransformPoint(f.ring.Root.TransformPoint(f.ring.LocalPoint(f.angle)));
            float t = f.t;
            float e = t * t;   // 出だしはゆっくり、手元へ吸い込まれるように加速
            Vector2 dirOut = (from - (Vector2)_overlayRoot.InverseTransformPoint(f.ring.Root.position)).normalized;
            Vector2 mid = Vector2.Lerp(from, hand, 0.35f) + dirOut * (60f + 60f * f.seed) + new Vector2(0f, 40f);
            Vector2 p = Vector2.Lerp(Vector2.Lerp(from, mid, e), Vector2.Lerp(mid, hand, e), e);
            // 進む向きに伸ばした光の筋にする（速いほど長い）
            Vector2 vel = p - f.img.rectTransform.anchoredPosition;
            f.img.rectTransform.anchoredPosition = p;
            float s = f.size * (t < 0.12f ? t / 0.12f : 1f - 0.45f * (t - 0.12f));
            float len = s + Mathf.Clamp(vel.magnitude * 1.6f, 0f, 70f);
            f.img.rectTransform.sizeDelta = new Vector2(len, s * 0.7f);
            if (vel.sqrMagnitude > 0.01f)
                f.img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(vel.y, vel.x) * Mathf.Rad2Deg);
            Color c = f.color;
            c.a = t > 0.85f ? (1f - t) / 0.15f : 1f;
            f.img.color = c;
            if (f.glow != null)
            {
                f.glow.rectTransform.anchoredPosition = p;
                f.glow.rectTransform.sizeDelta = new Vector2(len * 1.6f + 16f, s * 2.4f);
                f.glow.rectTransform.localRotation = f.img.rectTransform.localRotation;
                f.glow.color = new Color(ManaColor.r, ManaColor.g, ManaColor.b, 0.35f * c.a);
            }
        }
    }

    void SpawnPourFlyer(RingView ring)
    {
        if (ring == null || ring.Root == null || !ring.Root.gameObject.activeInHierarchy)
            return;
        // 青い中身のどこからでも出る（端の近くほど多く）
        float frac = Mathf.Clamp01(PlayerMana.Current / PlayerMana.Cap);
        float u = Mathf.Pow(Random.value, 0.6f);
        float angle = StartScreenAngle - ArcDegrees * frac * u;
        // 3 粒に 1 粒は青いにじみを後ろに付ける（光の流れに見えるように）
        Image glow = Random.value < 0.35f ? NewImage("PourGlow", _overlayRoot, Dot()) : null;
        if (glow != null) glow.color = Color.clear;
        Image img = NewImage("Pour", _overlayRoot, Dot());
        img.raycastTarget = false;
        float pick = Random.value;
        var f = new PourFlyer
        {
            img = img,
            glow = glow,
            ring = ring,
            angle = angle,
            t = 0f,
            duration = Random.Range(0.28f, 0.45f),
            seed = Random.value,
            size = Random.Range(12f, 22f) * (ring == _center ? 1.2f : 1f),
            color = pick < 0.55f ? ManaColor : pick < 0.9f ? ManaCore : Color.white,
        };
        img.rectTransform.anchoredPosition = _overlayRoot.InverseTransformPoint(ring.Root.TransformPoint(ring.LocalPoint(angle)));
        img.rectTransform.sizeDelta = Vector2.zero;
        _pourFlyers.Add(f);
    }

    static float Ease(float x) => x * x * (3f - 2f * x);

    // ---------------------------------------------------------------- リング 1 つ
    class RingView
    {
        public RectTransform Root;
        /// <summary>長押しで注いでいる間 true。青い中身が脈打って、流れ出しているのが分かる。</summary>
        public bool Pouring;
        readonly float _radius;
        readonly float _width;
        readonly Image _track, _overTrack, _fill, _fillCore, _overFill, _stopper, _rimOuter, _rimInner;
        readonly Image _capGlow;   // 上限が増えた分の光（端の弧。普段は空）
        readonly Image _redHalo;
        readonly List<Image> _glowBeads = new List<Image>();
        readonly List<Image> _overBeads = new List<Image>();
        const float BeadStep = 5f;   // 度
        readonly TMP_Text _number;
        readonly List<Image> _ticks = new List<Image>();
        readonly List<RectTransform> _cracks = new List<RectTransform>();
        int _tickUnit = -1;
        float _tickCap = -1f;
        int _crackSeed;

        public RingView(Transform parent, string name, float radius, float width, float numberSize, float numberOffset, float numberX = 0f)
        {
            _radius = radius;
            _width = width;
            var go = new GameObject(name, typeof(RectTransform));
            Root = (RectTransform)go.transform;
            Root.SetParent(parent, false);
            Root.anchorMin = Root.anchorMax = new Vector2(0.5f, 0.5f);
            Root.sizeDelta = Vector2.zero;
            Root.anchoredPosition = Vector2.zero;

            // 前の案（ラフ画像）に寄せる: 太い輪・青い光のにじみ・真鍮の縁 2 本・あふれたら赤い後光
            _redHalo = NewImage("RedHalo", Root, Dot());
            _redHalo.rectTransform.sizeDelta = Vector2.one * (radius + width * 3.2f) * 2f;
            _redHalo.color = new Color(1f, 0.12f, 0.12f, 0f);
            // 光のにじみは丸いぼかしを弧に沿って並べる（塗りつぶしの切り口が直線にならず、先が自然に細る）
            BuildBeads(_glowBeads, "Glow", radius, width * 3.0f);
            BuildBeads(_overBeads, "OverGlow", radius + width * 1.5f, width * 2.4f);
            _rimOuter = Arc("RimOuterDeep", radius + width * 0.78f, 4.5f, UiTheme.BrassDeep, 1f);
            Arc("RimOuter", radius + width * 0.66f, 2.6f, UiTheme.Brass, 1f);
            _track = Arc("Track", radius, width, TrackColor, 1f);
            _overTrack = Arc("OverTrack", radius + width * 1.5f, width * 0.78f, OverTrackColor, 1f);
            _overFill = Arc("OverFill", radius + width * 1.5f, width * 0.62f, OverColor, 0f);
            _capGlow = Arc("CapGlow", radius, width, Color.clear, 0f);   // 中身（青）の下・トラックの上
            _fill = Arc("Fill", radius, width * 0.8f, ManaColor, 0f);
            _fillCore = Arc("FillCore", radius + width * 0.12f, width * 0.2f, new Color(ManaCore.r, ManaCore.g, ManaCore.b, 0.55f), 0f);
            _rimInner = Arc("RimInner", radius - width * 0.62f, 2f, UiTheme.Brass, 1f);

            _stopper = NewImage("Stopper", Root, Dot());
            _stopper.rectTransform.sizeDelta = new Vector2(width * 1.5f, width * 1.5f);
            _stopper.rectTransform.anchoredPosition = LocalPoint(StartScreenAngle - ArcDegrees);
            _stopper.color = UiTheme.Brass;

            // 数字の後ろに黒いにじみ（ラフの太い黒縁の代わり。赤い後光の上でも読めるように）
            Image numBack = NewImage("NumberBack", Root, Dot());
            numBack.rectTransform.sizeDelta = new Vector2(numberSize * 2.6f, numberSize * 1.5f);
            numBack.rectTransform.anchoredPosition = new Vector2(numberX, numberOffset);
            numBack.color = new Color(0f, 0f, 0f, 0.6f);
            _number = NewLabel("Number", Root, UiTheme.FontNumeric, numberSize);
            _number.fontStyle = FontStyles.Bold;
            _number.rectTransform.anchoredPosition = new Vector2(numberX, numberOffset);
        }

        Image Arc(string n, float r, float w, Color c, float fill)
        {
            Image img = NewImage(n, Root, RingSprite());
            float size = (r + w * 0.5f) * 2f;
            img.rectTransform.sizeDelta = new Vector2(size, size);
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Radial360;
            img.fillOrigin = (int)Image.Origin360.Bottom;
            img.fillClockwise = true;
            img.fillAmount = fill * ArcDegrees / 360f;
            img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -45f);
            img.color = c;
            // 輪の太さは、スプライトの内径比で出す（RingSprite は外径 1 / 内径 0.82）。太さを変えるため縦横を合わせて拡大する。
            float inner = (r - w * 0.5f) / (r + w * 0.5f);
            img.material = null;
            img.pixelsPerUnitMultiplier = 1f;
            img.sprite = RingSpriteFor(inner);
            return img;
        }

        void BuildBeads(List<Image> list, string n, float r, float size)
        {
            int count = Mathf.CeilToInt(ArcDegrees / BeadStep) + 1;
            for (int i = 0; i < count; i++)
            {
                float ang = StartScreenAngle - i * BeadStep;
                Image b = NewImage(n, Root, Dot());
                b.rectTransform.sizeDelta = new Vector2(size, size);
                b.rectTransform.anchoredPosition = new Vector2(Mathf.Cos(ang * Mathf.Deg2Rad), Mathf.Sin(ang * Mathf.Deg2Rad)) * r;
                b.color = Color.clear;
                list.Add(b);
            }
        }

        static void ApplyBeads(List<Image> list, float frac, Color c)
        {
            float lit = frac * ArcDegrees / BeadStep;   // 何個目まで光るか
            for (int i = 0; i < list.Count; i++)
            {
                // 0 のときは最初の粒も消す（+0.5 の丸めで、空でも輪の根元に赤い点が残っていた。2026-10-26）
                float a = frac <= 0.0005f ? 0f : Mathf.Clamp01(lit - i + 0.5f);
                // 先端 3 個は少しずつ薄く（光が細って消える）
                float tail = Mathf.Clamp01((lit - i) / 3f);
                Color k = c;
                k.a *= a * Mathf.Lerp(0.35f, 1f, tail);
                list[i].color = k;
            }
        }

        /// <summary>ぼかした輪（光のにじみ）。r が中心、spread が幅。</summary>
        Image SoftArc(string n, float r, float spread, Color c)
        {
            float outer = r + spread;
            Image img = NewImage(n, Root, SoftRingFor(r / outer));
            img.rectTransform.sizeDelta = new Vector2(outer * 2f, outer * 2f);
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Radial360;
            img.fillOrigin = (int)Image.Origin360.Bottom;
            img.fillClockwise = true;
            img.fillAmount = 0f;
            img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -45f);
            img.color = c;
            return img;
        }

        /// <summary>弧の fromFrac（0..1）から端までを色 c で光らせる。透明か fromFrac が 1 以上なら消す。</summary>
        public void SetCapGlow(float fromFrac, Color c)
        {
            if (c.a <= 0.001f || fromFrac >= 0.999f)
            {
                _capGlow.fillAmount = 0f;
                _capGlow.color = Color.clear;
                return;
            }
            fromFrac = Mathf.Clamp01(fromFrac);
            _capGlow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -45f - fromFrac * ArcDegrees);
            _capGlow.fillAmount = (1f - fromFrac) * ArcDegrees / 360f;
            _capGlow.color = c;
        }

        public Vector2 LocalPoint(float screenAngleDeg)
        {
            float a = screenAngleDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * _radius;
        }

        /// <summary>arcCap: 弧の割合・区切りに使う上限（上限が増える演出の間だけ。0 以下なら cap を使う）。</summary>
        public void Apply(float mana, float cap, int unit, int stage, float now, float arcCap = -1f)
        {
            float fc = arcCap > 0f ? arcCap : cap;
            float frac = Mathf.Clamp01(mana / Mathf.Max(1f, fc));
            float over = Mathf.Clamp01((mana - cap) / Mathf.Max(1f, cap));
            float arc = ArcDegrees / 360f;
            _fill.fillAmount = frac * arc;
            _fillCore.fillAmount = frac * arc;
            bool isOver = over > 0.0001f;
            ApplyBeads(_glowBeads, frac, isOver ? new Color(1f, 0.35f, 0.35f, 0.16f)
                : new Color(ManaColor.r, ManaColor.g, ManaColor.b, stage == 1 ? 0.16f + 0.08f * Mathf.Sin(now * 6f) : 0.14f));
            _overFill.fillAmount = over * arc;
            ApplyBeads(_overBeads, isOver ? over : 0f, new Color(1f, 0.15f, 0.15f, 0.22f));
            _overTrack.enabled = isOver;
            _overFill.enabled = isOver;
            _redHalo.color = new Color(1f, 0.12f, 0.12f, isOver ? (0.18f + 0.35f * over) * (0.8f + 0.2f * Mathf.Sin(now * 7f)) : 0f);
            // 大幅に超えたら輪が震える（割れそう）
            float shake = stage >= 3 ? 3.5f : stage == 2 ? 1.2f : 0f;
            Root.anchoredPosition = shake > 0f ? new Vector2(Random.Range(-shake, shake), Random.Range(-shake, shake)) : Vector2.zero;
            _overFill.color = Color.Lerp(OverColor, new Color(1f, 0.6f, 0.5f, 1f), 0.3f + 0.3f * Mathf.Sin(now * 10f));

            Color fillColor = isOver ? Color.Lerp(ManaColor, ManaCore, 0.35f) : ManaColor;
            if (stage == 1)
                fillColor = Color.Lerp(ManaColor, ManaCore, 0.25f + 0.25f * Mathf.Sin(now * 6f));
            if (Pouring)
            {
                // 流れ出している: 中身が速く明滅し、芯が白く光る
                float pulse = 0.5f + 0.5f * Mathf.Sin(now * 28f);
                fillColor = Color.Lerp(fillColor, ManaCore, 0.25f + 0.35f * pulse);
                _fillCore.color = new Color(1f, 1f, 1f, 0.6f + 0.4f * pulse);
            }
            else
            {
                _fillCore.color = new Color(ManaCore.r, ManaCore.g, ManaCore.b, 0.55f);
            }
            _fill.color = fillColor;

            _stopper.color = stage == 0 ? UiTheme.Brass : Color.Lerp(UiTheme.Brass, OverColor, stage >= 2 ? 0.7f : 0.35f);

            int shown = Mathf.FloorToInt(mana + 0.001f);
            _number.text = shown.ToString();
            // ラフと同じ: あふれたら赤い数字に太い黒縁。あふれそうは明るい橙。
            _number.color = isOver ? new Color(1f, 0.3f, 0.27f, 1f) : stage == 1 ? new Color(1f, 0.82f, 0.45f, 1f) : UiTheme.TextStrong;
            float ow = isOver ? 0.45f : 0.35f;
            if (!Mathf.Approximately(_number.outlineWidth, ow))
                _number.outlineWidth = ow;
            _number.rectTransform.localScale = Vector3.one * (stage >= 3 ? 1.08f + 0.08f * Mathf.Sin(now * 14f) : 1f);

            RebuildTicks(unit, arcCap > 0f ? Mathf.Round(fc) : fc);   // 演出中は区切りの作り直しを整数刻みに抑える
            UpdateCracks(stage);
        }

        void RebuildTicks(int unit, float cap)
        {
            if (unit == _tickUnit && Mathf.Approximately(cap, _tickCap))
                return;
            _tickUnit = unit;
            _tickCap = cap;
            foreach (Image t in _ticks)
                if (t != null) Destroy(t.gameObject);
            _ticks.Clear();
            int count = Mathf.FloorToInt((cap - 0.001f) / Mathf.Max(1, unit));
            if (count > 30)
                return;   // 区切りが細かすぎる技は線を引かない
            for (int k = 1; k <= count; k++)
            {
                float ang = StartScreenAngle - ArcDegrees * (k * unit / cap);
                Image t = NewImage("Tick", Root, Line());
                t.rectTransform.sizeDelta = new Vector2(_width * 1.2f, 3.4f);
                t.rectTransform.anchoredPosition = LocalPoint(ang);
                t.rectTransform.localRotation = Quaternion.Euler(0f, 0f, ang);
                t.color = new Color(0f, 0f, 0f, 0.85f);
                _ticks.Add(t);
            }
            _stopper.transform.SetAsLastSibling();
        }

        void UpdateCracks(int stage)
        {
            // ヒビの本数: あふれそう 3 → あふれた 9 → 大幅に超えた 26（輪の全体に走る）
            int want = stage == 0 ? 0 : stage == 1 ? 3 : stage == 2 ? 9 : 26;
            if (want == _cracks.Count)
                return;
            if (want < _cracks.Count)
            {
                for (int i = _cracks.Count - 1; i >= want; i--)
                {
                    if (_cracks[i] != null) Destroy(_cracks[i].gameObject);
                    _cracks.RemoveAt(i);
                }
                return;
            }
            var rng = new System.Random(1234 + _crackSeed++);
            while (_cracks.Count < want)
            {
                int i = _cracks.Count;
                // 先（栓）から広がる。数が増えるほど後ろへ。大幅に超えたら輪の全体。
                float spread = i < 3 ? 0.07f : i < 9 ? 0.32f : 1f;
                float ang = StartScreenAngle - ArcDegrees + ArcDegrees * spread * (float)rng.NextDouble();
                var group = new GameObject("Crack", typeof(RectTransform));
                var grt = (RectTransform)group.transform;
                grt.SetParent(Root, false);
                grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.5f);
                // 輪を横切るギザギザの線（3〜4 節）。内側の縁から外側の縁の少し外まで。
                float r0 = _radius - _width * (0.7f + 0.3f * (float)rng.NextDouble());
                float r1 = _radius + _width * (0.8f + (i >= 9 ? 0.9f : 0.4f) * (float)rng.NextDouble());
                int seg = 3 + rng.Next(2);
                Vector2 prev = Polar(ang, r0);
                for (int k = 1; k <= seg; k++)
                {
                    float f = k / (float)seg;
                    float a = ang + (float)(rng.NextDouble() * 2.0 - 1.0) * 5f;
                    Vector2 next = Polar(a, Mathf.Lerp(r0, r1, f));
                    Segment(grt, prev, next, 9f, new Color(1f, 0.2f, 0.15f, 0.55f));
                    Segment(grt, prev, next, 3f, new Color(1f, 0.97f, 0.94f, 1f));
                    // 枝分かれ
                    if (k == 2 && rng.NextDouble() < 0.6)
                    {
                        float ba = a + (rng.NextDouble() < 0.5 ? -1f : 1f) * (6f + 6f * (float)rng.NextDouble());
                        Vector2 b = Polar(ba, Mathf.Lerp(r0, r1, f) + _width * 0.5f);
                        Segment(grt, next, b, 6f, new Color(1f, 0.2f, 0.15f, 0.45f));
                        Segment(grt, next, b, 2f, new Color(1f, 0.97f, 0.94f, 0.9f));
                    }
                    prev = next;
                }
                _cracks.Add(grt);
            }
            _stopper.transform.SetAsLastSibling();
        }

        Vector2 Polar(float deg, float r)
        {
            float a = deg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
        }

        static void Segment(Transform parent, Vector2 a, Vector2 b, float thick, Color c)
        {
            Image img = NewImage("Seg", parent, Line());
            Vector2 d = b - a;
            img.rectTransform.sizeDelta = new Vector2(d.magnitude + thick * 0.5f, thick);
            img.rectTransform.anchoredPosition = (a + b) * 0.5f;
            img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            img.color = c;
        }
    }

    // ---------------------------------------------------------------- 部品
    static Image NewImage(string name, Transform parent, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        var rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        return img;
    }

    static TMP_Text NewLabel(string name, Transform parent, TMP_FontAsset font, float size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.fontSize = size;
        t.alignment = TextAlignmentOptions.Center;
        t.enableWordWrapping = false;
        t.raycastTarget = false;
        t.outlineWidth = 0.3f;
        t.outlineColor = new Color32(0, 0, 0, 255);
        var rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(400f, size * 1.4f);
        return t;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    static readonly Dictionary<int, Sprite> s_rings = new Dictionary<int, Sprite>();

    static Sprite RingSprite() => RingSpriteFor(0.8f);

    /// <summary>外径 1・内径 inner の輪（端は滑らか）。inner は 0.01 刻みで使い回す。</summary>
    static Sprite RingSpriteFor(float inner)
    {
        int key = Mathf.RoundToInt(Mathf.Clamp(inner, 0f, 0.99f) * 100f);
        if (s_rings.TryGetValue(key, out Sprite s) && s != null)
            return s;
        const int size = 512;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[size * size];
        float half = size * 0.5f;
        float ro = half - 1.5f;
        float ri = ro * key / 100f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x + 0.5f - half) * (x + 0.5f - half) + (y + 0.5f - half) * (y + 0.5f - half));
                float a = Mathf.Clamp01(ro - d + 0.5f) * Mathf.Clamp01(d - ri + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        s.hideFlags = HideFlags.HideAndDontSave;
        s_rings[key] = s;
        return s;
    }

    static readonly Dictionary<int, Sprite> s_softRings = new Dictionary<int, Sprite>();

    /// <summary>半径 mid（外径 1 に対する比）を山にした、ぼかした輪。</summary>
    static Sprite SoftRingFor(float mid)
    {
        int key = Mathf.RoundToInt(Mathf.Clamp(mid, 0.05f, 0.95f) * 100f);
        if (s_softRings.TryGetValue(key, out Sprite s) && s != null)
            return s;
        const int size = 256;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[size * size];
        float half = size * 0.5f;
        float rm = half * key / 100f;
        float sigma = (half - rm) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x + 0.5f - half) * (x + 0.5f - half) + (y + 0.5f - half) * (y + 0.5f - half));
                float z = (d - rm) / Mathf.Max(1f, sigma);
                float a = Mathf.Exp(-z * z) * Mathf.Clamp01((half - d) / 4f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        s.hideFlags = HideFlags.HideAndDontSave;
        s_softRings[key] = s;
        return s;
    }

    static Sprite Dot()
    {
        if (s_dot != null) return s_dot;
        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(16f, 16f)) / 16f;
                float a = Mathf.Clamp01(1f - d);
                a = Mathf.Pow(a, 0.6f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        s_dot = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        return s_dot;
    }

    static Sprite s_shard;

    static Sprite Shard()
    {
        if (s_shard != null) return s_shard;
        const int size = 32;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[size * size];
        Vector2 a = new Vector2(3, 4), b = new Vector2(29, 9), c = new Vector2(12, 29);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float d1 = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
                float d2 = (c.x - b.x) * (p.y - b.y) - (c.y - b.y) * (p.x - b.x);
                float d3 = (a.x - c.x) * (p.y - c.y) - (a.y - c.y) * (p.x - c.x);
                bool inside = (d1 >= 0 && d2 >= 0 && d3 >= 0) || (d1 <= 0 && d2 <= 0 && d3 <= 0);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(inside ? 255 : 0));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        s_shard = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        return s_shard;
    }

    static Sprite Line()
    {
        if (s_line != null) return s_line;
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[16];
        for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
        tex.SetPixels32(px);
        tex.Apply(false, true);
        s_line = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
        return s_line;
    }

    static Sprite Vignette()
    {
        if (s_vignette != null) return s_vignette;
        const int w = 256, h = 144;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w * 2f - 1f, v = (y + 0.5f) / h * 2f - 1f;
                float d = Mathf.Max(Mathf.Abs(u), Mathf.Abs(v)) * 0.6f + Mathf.Sqrt(u * u + v * v) * 0.4f;
                float a = Mathf.Clamp01((d - 0.84f) / 0.22f);
                a = a * a;
                px[y * w + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        s_vignette = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
        return s_vignette;
    }
}
