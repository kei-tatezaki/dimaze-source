using System;
using System.Collections;
using UnityEngine;

public enum TitleCameraState { Idle, Approaching, Approached, Diving, Done }

/// <summary>
/// タイトル背景カメラの状態機械。
///
/// Idle       … 上下ボブ + マウス追従の微パララックス
/// Approach   … Play 押下。塔へ寄る。キャンセル可能。**FOV は動かさない**
/// Dive       … 再生ボタン押下。入口へ突入して暗転。キャンセル不可
///
/// FOV を Approach で動かさないのは、ロゴをカメラの子にしているため。
/// FOV を変えるとロゴの見かけの大きさが変わってしまう。
/// FOV を動かす Dive の時点ではロゴは既にフェードアウト済みなので問題にならない。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public class TitleCameraRig : MonoBehaviour
{
    [Header("参照")]
    [Tooltip("塔の入口アーチに置いた空 Transform。Dive の到達目標。")]
    [SerializeField] Transform entranceAnchor;
    [SerializeField] TitleBackdropController backdrop;
    [SerializeField] TitleLogoView logo;
    [Tooltip("Dive 開始時に一緒に消す UI。SaveSlotPanel の CanvasGroup。")]
    [SerializeField] CanvasGroup uiToFadeOnDive;

    [Header("Idle")]
    [SerializeField] float bobAmplitude = 0.12f;
    [SerializeField] float bobPeriodSeconds = 8f;
    [SerializeField] float mouseParallax = 0.30f;
    [SerializeField] float mouseFollowLerp = 3f;
    [Tooltip("パッド操作時はマウス追従が効かないので、代わりにボブを強める倍率。")]
    [SerializeField] float gamepadBobBoost = 1.5f;

    [Header("Approach")]
    [SerializeField] float approachDuration = 0.90f;
    [Tooltip("寄る量。ローカル +Z が前方。")]
    [SerializeField] Vector3 approachOffset = new Vector3(0f, 0.5f, 2.8f);
    [Tooltip("スロットパネルを出す時刻(秒)。")]
    [SerializeField] float panelCueTime = 0.45f;
    [SerializeField] float cancelDuration = 0.60f;

    [Header("Dive")]
    [SerializeField] float diveUiFadeDuration = 0.20f;
    [SerializeField] float diveAnticipationDuration = 0.25f;
    [Tooltip("溜めで引く量(ローカル -Z)。")]
    [SerializeField] float diveAnticipationPull = 0.6f;
    [SerializeField] float diveDuration = 1.30f;
    [Tooltip("入口アンカーの手前どこで止めるか。")]
    [SerializeField] float diveStopDistance = 1.2f;
    [SerializeField] float diveEndFov = 34f;
    [SerializeField] float diveRollDegrees = -2.5f;
    [SerializeField] float diveShakeAmplitude = 0.02f;
    [SerializeField] float diveShakeFrequency = 18f;
    [Tooltip("Dive 開始からこの秒数はキー入力でのスキップを受け付けない。"
             + "開始のクリック（Enter / 決定ボタン）と同じフレームで anyKeyDown が立ち、演出を丸ごと飛ばして即暗転していた。")]
    [SerializeField, Min(0f)] float diveSkipGraceSeconds = 0.6f;

    [Header("暗転")]
    [Tooltip("入口の奥の色。純黒に直接落とすと『画面が消えた』に見えるので一度ここへ溶かす。")]
    [SerializeField] Color entranceInnerColor = new Color32(0x1A, 0x08, 0x12, 0xFF);
    [SerializeField] float fadeStartTime = 0.95f;   // Dive 本体の開始からの相対時刻
    [SerializeField] float fadeToInnerDuration = 0.25f;
    [SerializeField] float fadeToBlackDuration = 0.20f;
    [Tooltip("暗転板。未設定なら実行時に自動生成する。")]
    [SerializeField] SpriteRenderer fadeOverlay;

    [Header("SE")]
    [Tooltip("Dive 開始(スロットの再生ボタン押下)で鳴らす音。")]
    [SerializeField] AudioClip diveSfx;
    [SerializeField, Range(0f, 1f)] float diveSfxVolume = 0.8f;

    /// <summary>Dive が始まった瞬間。BGM のフェードアウトなどに使う。</summary>
    public event Action DiveStarted;

    public TitleCameraState State { get; private set; } = TitleCameraState.Idle;

    Camera _cam;
    Vector3 _idlePos;
    float _baseFov;
    Vector2 _mouseOffset;
    Vector3 _approachExtra;      // Approach / Dive による追加移動
    float _rollDeg;
    Vector3 _shake;
    Coroutine _routine;
    bool _skipRequested;

    void Awake()
    {
        _cam = GetComponent<Camera>();
        _idlePos = transform.localPosition;
        _baseFov = _cam.fieldOfView;

        if (entranceAnchor == null)
            Debug.LogError("[TitleCameraRig] Entrance Anchor が未設定です。Dive できません。", this);
        if (backdrop == null)
            Debug.LogWarning("[TitleCameraRig] Backdrop Controller が未設定です。減光と発光の追い込みが効きません。", this);

        EnsureFadeOverlay();
        SetFade(0f, entranceInnerColor);
    }

    void EnsureFadeOverlay()
    {
        if (fadeOverlay != null) return;

        var go = new GameObject("FadeOverlay");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, 0.4f);

        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        tex.SetPixel(0, 0, Color.white);
        tex.Apply();
        var spr = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);

        fadeOverlay = go.AddComponent<SpriteRenderer>();
        fadeOverlay.sprite = spr;
        fadeOverlay.sortingOrder = 32000;
    }

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;

        // --- マウス追従 ---
        Vector2 target = Vector2.zero;
        bool pointer = Input.mousePresent;
        if (pointer && Screen.width > 0 && Screen.height > 0)
        {
            Vector3 mp = Input.mousePosition;
            target = new Vector2(mp.x / Screen.width - 0.5f, mp.y / Screen.height - 0.5f) * 2f;
        }
        _mouseOffset = Vector2.Lerp(_mouseOffset, target, 1f - Mathf.Exp(-mouseFollowLerp * dt));

        // --- 上下ボブ。Approach 後は振幅半減 ---
        float bobScale = (State == TitleCameraState.Approaching || State == TitleCameraState.Approached) ? 0.5f : 1f;
        if (!pointer) bobScale *= gamepadBobBoost;
        float bob = bobPeriodSeconds > 0.05f
            ? Mathf.Sin(Time.unscaledTime / bobPeriodSeconds * Mathf.PI * 2f) * bobAmplitude * bobScale
            : 0f;

        Vector3 idleSway = new Vector3(_mouseOffset.x * mouseParallax, _mouseOffset.y * mouseParallax + bob, 0f);
        if (State == TitleCameraState.Diving || State == TitleCameraState.Done)
            idleSway = Vector3.zero;

        transform.localPosition = _idlePos + idleSway + _approachExtra + _shake;
        transform.localRotation = Quaternion.Euler(0f, 0f, _rollDeg);

        // 塔と地面は画面に貼り付けたままにしたいので、揺れた分だけレイヤー側も動かす。
        // Approach / Dive の寄り (_approachExtra) は渡さない。寄りは効かせたいため。
        backdrop?.ApplyCameraSway(idleSway);

        FitFadeOverlay();
    }

    void FitFadeOverlay()
    {
        if (fadeOverlay == null || _cam == null) return;
        float d = fadeOverlay.transform.localPosition.z;
        if (d <= 0.01f) return;
        float h = 2f * d * Mathf.Tan(_cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float w = h * Mathf.Max(0.1f, _cam.aspect);
        fadeOverlay.transform.localScale = new Vector3(w * 1.25f, h * 1.25f, 1f);
    }

    void SetFade(float alpha, Color color)
    {
        if (fadeOverlay == null) return;
        color.a = Mathf.Clamp01(alpha);
        fadeOverlay.color = color;
    }

    /// <summary>
    /// シーンロードを跨いで鳴り続ける SE を再生する。
    ///
    /// Dive はクリックから約 1.75 秒でシーンロードに入るが、突入音はそれより長い。
    /// TitleScene 上の AudioSource で鳴らすとロードの瞬間にブツッと切れるので、
    /// DontDestroyOnLoad の使い捨てオブジェクトに逃がして余韻を残す。
    /// </summary>
    static void PlayDetachedSfx(AudioClip clip, float volume)
    {
        if (clip == null)
            return;

        var go = new GameObject("TitleDiveSfx");
        DontDestroyOnLoad(go);

        var src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsSfx(src);
        src.clip = clip;
        src.volume = Mathf.Clamp01(volume);
        src.spatialBlend = 0f;
        src.loop = false;
        src.ignoreListenerPause = true;
        src.Play();

        Destroy(go, clip.length + 0.25f);
    }

    /// <summary>演出の 1 フレームの進み。カクついたフレームで溜めや上昇が丸ごと飛ばないよう上限を付ける。</summary>
    static float StepDt => Mathf.Min(Time.unscaledDeltaTime, 0.1f);

    static float EaseOutCubic(float t) { t = 1f - Mathf.Clamp01(t); return 1f - t * t * t; }
    static float EaseInCubic(float t)  { t = Mathf.Clamp01(t); return t * t * t; }

    // ------------------------------------------------------------------
    // Approach
    // ------------------------------------------------------------------

    /// <summary>Play 押下。塔へ寄る。<paramref name="onPanelCue"/> は途中(既定 0.45s)で呼ばれる。</summary>
    public void EnterApproach(Action onPanelCue = null)
    {
        if (State == TitleCameraState.Diving || State == TitleCameraState.Done)
            return;

        StopRoutine();
        _routine = StartCoroutine(ApproachRoutine(onPanelCue));
    }

    IEnumerator ApproachRoutine(Action onPanelCue)
    {
        State = TitleCameraState.Approaching;
        Vector3 from = _approachExtra;
        float t = 0f;
        bool cued = false;

        while (t < approachDuration)
        {
            t += StepDt;
            float k = EaseOutCubic(t / approachDuration);
            _approachExtra = Vector3.LerpUnclamped(from, approachOffset, k);
            backdrop?.SetApproach01(k);

            if (!cued && t >= panelCueTime)
            {
                cued = true;
                onPanelCue?.Invoke();
            }
            yield return null;
        }

        if (!cued) onPanelCue?.Invoke();
        _approachExtra = approachOffset;
        backdrop?.SetApproach01(1f);
        State = TitleCameraState.Approached;
        _routine = null;
    }

    /// <summary>スロットパネルを閉じた。Idle へ戻す。</summary>
    public void CancelApproach()
    {
        if (State == TitleCameraState.Diving || State == TitleCameraState.Done)
            return;

        StopRoutine();
        _routine = StartCoroutine(CancelRoutine());
    }

    IEnumerator CancelRoutine()
    {
        State = TitleCameraState.Approaching;
        Vector3 from = _approachExtra;
        float t = 0f;
        while (t < cancelDuration)
        {
            t += StepDt;
            float k = EaseOutCubic(t / cancelDuration);
            _approachExtra = Vector3.LerpUnclamped(from, Vector3.zero, k);
            backdrop?.SetApproach01(1f - k);
            yield return null;
        }
        _approachExtra = Vector3.zero;
        backdrop?.SetApproach01(0f);
        State = TitleCameraState.Idle;
        _routine = null;
    }

    // ------------------------------------------------------------------
    // Dive
    // ------------------------------------------------------------------

    /// <summary>再生ボタン押下。UI を消し、入口へ突入して暗転する。キャンセル不可。</summary>
    public void PlayDive(Action onFadedOut)
    {
        if (State == TitleCameraState.Diving || State == TitleCameraState.Done)
            return;

        StopRoutine();
        _routine = StartCoroutine(DiveRoutine(onFadedOut));
    }

    IEnumerator DiveRoutine(Action onFadedOut)
    {
        State = TitleCameraState.Diving;
        _skipRequested = false;
        _diveStartedAt = Time.unscaledTime;
        _diveStartFrame = Time.frameCount;
        DiveStarted?.Invoke();
        PlayDetachedSfx(diveSfx, diveSfxVolume);

        if (entranceAnchor == null)
        {
            Debug.LogError("[TitleCameraRig] Entrance Anchor が未設定のため、暗転だけ行います。", this);
            yield return FadeOutRoutine();
            State = TitleCameraState.Done;
            _routine = null;
            onFadedOut?.Invoke();
            yield break;
        }

        // --- UI とロゴを消す ---
        float t = 0f;
        while (t < diveUiFadeDuration)
        {
            t += StepDt;
            float a = 1f - Mathf.Clamp01(t / diveUiFadeDuration);
            logo?.SetAlpha(a);
            if (uiToFadeOnDive != null) uiToFadeOnDive.alpha = a;
            yield return null;
        }
        logo?.SetAlpha(0f);
        if (uiToFadeOnDive != null)
        {
            uiToFadeOnDive.alpha = 0f;
            uiToFadeOnDive.blocksRaycasts = false;
        }

        // --- 溜め(アンティシペーション)---
        Vector3 approached = _approachExtra;
        Vector3 pulled = approached - new Vector3(0f, 0f, diveAnticipationPull);
        t = 0f;
        while (t < diveAnticipationDuration && !_skipRequested)
        {
            t += StepDt;
            _approachExtra = Vector3.Lerp(approached, pulled, EaseOutCubic(t / diveAnticipationDuration));
            yield return null;
        }

        // --- 突入 ---
        Vector3 startLocal = transform.localPosition;
        Vector3 anchorLocal = transform.parent != null
            ? transform.parent.InverseTransformPoint(entranceAnchor.position)
            : entranceAnchor.position;
        Vector3 dir = anchorLocal - startLocal;
        Vector3 endLocal = anchorLocal - dir.normalized * diveStopDistance;
        Vector3 endExtra = _approachExtra + (endLocal - startLocal);

        Vector3 fromExtra = _approachExtra;
        bool faded = false;
        Coroutine fadeCo = null;
        t = 0f;

        while (t < diveDuration)
        {
            if (_skipRequested && !faded) { t = Mathf.Max(t, fadeStartTime); }
            t += StepDt;
            float k = EaseInCubic(t / diveDuration);

            _approachExtra = Vector3.LerpUnclamped(fromExtra, endExtra, k);
            _cam.fieldOfView = Mathf.Lerp(_baseFov, diveEndFov, k);
            _rollDeg = Mathf.Lerp(0f, diveRollDegrees, k);

            float sh = diveShakeAmplitude * k;
            _shake = new Vector3(
                Mathf.Sin(t * diveShakeFrequency * Mathf.PI * 2f) * sh,
                Mathf.Cos(t * diveShakeFrequency * 1.37f * Mathf.PI * 2f) * sh, 0f);

            backdrop?.SetDiveEnergy01(Mathf.Clamp01((t - 0.10f) / 0.80f));

            if (!faded && t >= fadeStartTime)
            {
                faded = true;
                fadeCo = StartCoroutine(FadeOutRoutine());
            }
            yield return null;
        }

        _shake = Vector3.zero;
        if (fadeCo != null) yield return fadeCo;
        else yield return FadeOutRoutine();

        State = TitleCameraState.Done;
        _routine = null;
        onFadedOut?.Invoke();
    }

    IEnumerator FadeOutRoutine()
    {
        // 入口の奥の色へ溶かす
        float t = 0f;
        while (t < fadeToInnerDuration)
        {
            t += StepDt;
            SetFade(Mathf.Clamp01(t / fadeToInnerDuration), entranceInnerColor);
            yield return null;
        }
        SetFade(1f, entranceInnerColor);

        // そこから完全な黒へ
        t = 0f;
        while (t < fadeToBlackDuration)
        {
            t += StepDt;
            SetFade(1f, Color.Lerp(entranceInnerColor, Color.black, Mathf.Clamp01(t / fadeToBlackDuration)));
            yield return null;
        }
        SetFade(1f, Color.black);
    }

    float _diveStartedAt;
    int _diveStartFrame = -1;

    void Update()
    {
        if (State != TitleCameraState.Diving || _skipRequested)
            return;

        // 開始の押下そのものをスキップと取り違えない。
        if (Time.frameCount <= _diveStartFrame || Time.unscaledTime - _diveStartedAt < diveSkipGraceSeconds)
            return;

        if (Input.anyKeyDown)
            _skipRequested = true;
    }

    /// <summary>演出を飛ばして即暗転。ゲームオーバーからの自動 New Game 用。</summary>
    public void SkipToBlack()
    {
        StopRoutine();
        logo?.SetAlpha(0f);
        if (uiToFadeOnDive != null) uiToFadeOnDive.alpha = 0f;
        SetFade(1f, Color.black);
        State = TitleCameraState.Done;
    }

    void StopRoutine()
    {
        if (_routine != null) StopCoroutine(_routine);
        _routine = null;
    }
}
