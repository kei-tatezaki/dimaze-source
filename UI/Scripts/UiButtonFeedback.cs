using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>UI ボタンクリック時に SE を鳴らす。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public class UiButtonClickSound : MonoBehaviour
{
    [SerializeField] AudioClip clickClip;
    [SerializeField, Range(0f, 1f)] float volume = 0.75f;
    [SerializeField] AudioSource audioSource;

    Button _button;
    bool _wired;

    void Awake() => TryWire();

    void OnDestroy()
    {
        if (_button != null)
            _button.onClick.RemoveListener(PlayClick);
    }

    public void Configure(AudioClip clip, float volume01)
    {
        if (clip != null)
            clickClip = clip;
        volume = Mathf.Clamp01(volume01);
        TryWire();
    }

    void TryWire()
    {
        if (_wired || clickClip == null)
            return;

        _button = GetComponent<Button>();
        if (_button == null)
            return;

        _button.onClick.AddListener(PlayClick);
        _wired = true;
    }

    void PlayClick()
    {
        if (clickClip == null)
            return;

        EnsureAudioSource();

        // 押したボタンがそのまま閉じる（メニューを閉じる・画面を切り替える）と、
        // 同じクリックの中でボタンごと AudioSource が無効になり
        // "Can not play a disabled audio source" になる。その場合は使い捨ての音源で鳴らす。
        if (audioSource != null && audioSource.isActiveAndEnabled)
        {
            audioSource.PlayOneShot(clickClip, volume);
            return;
        }

        PlayDetached(clickClip, volume);
    }

    static void PlayDetached(AudioClip clip, float volume01)
    {
        var go = new GameObject("UiClickSfx (detached)");
        var src = go.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsUi(src);
        src.playOnAwake = false;
        src.spatialBlend = 0f;
        src.ignoreListenerPause = true;
        src.PlayOneShot(clip, volume01);
        // Destroy の遅延は timeScale に従う（ポーズ中は止まる）ので、実時間で片付ける
        go.AddComponent<CombatOneShotAudioAutoRelease>().Arm(clip.length + 0.1f);
    }

    void EnsureAudioSource()
    {
        // インスペクタ割り当てや既存コンポーネントも、出力先が空なら UI として流す。
        // ミキサーを経由しない音は音量設定にもダッキングにも従わない。
        if (audioSource != null)
        {
            GameAudioRouter.RouteAsUiIfUnset(audioSource);
            return;
        }

        audioSource = GetComponent<AudioSource>();
        if (audioSource != null)
        {
            GameAudioRouter.RouteAsUiIfUnset(audioSource);
            return;
        }

        audioSource = gameObject.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsUi(audioSource);
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;
    }
}

/// <summary>UI ボタンにポインタが乗った瞬間に短い SE を鳴らす。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class UiButtonHoverSound : MonoBehaviour, IPointerEnterHandler
{
    static float _lastPlayUnscaledTime = -999f;

    [SerializeField] AudioClip hoverClip;
    [SerializeField, Range(0f, 1f)] float volume = 0.35f;
    [SerializeField, Min(0f)] float minIntervalSeconds = 0.06f;
    [SerializeField] AudioSource audioSource;

    Button _button;

    void Awake() => _button = GetComponent<Button>();

    public void Configure(AudioClip clip, float volume01, float minInterval = 0.06f)
    {
        if (clip != null)
            hoverClip = clip;
        volume = Mathf.Clamp01(volume01);
        minIntervalSeconds = Mathf.Max(0f, minInterval);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (_button == null || !_button.IsInteractable() || hoverClip == null)
            return;

        float now = Time.unscaledTime;
        if (now - _lastPlayUnscaledTime < minIntervalSeconds)
            return;

        _lastPlayUnscaledTime = now;
        EnsureAudioSource();
        audioSource.PlayOneShot(hoverClip, volume);
    }

    void EnsureAudioSource()
    {
        // インスペクタ割り当てや既存コンポーネントも、出力先が空なら UI として流す。
        // ミキサーを経由しない音は音量設定にもダッキングにも従わない。
        if (audioSource != null)
        {
            GameAudioRouter.RouteAsUiIfUnset(audioSource);
            return;
        }

        audioSource = GetComponent<AudioSource>();
        if (audioSource != null)
        {
            GameAudioRouter.RouteAsUiIfUnset(audioSource);
            return;
        }

        audioSource = gameObject.AddComponent<AudioSource>();
        GameAudioRouter.RouteAsUi(audioSource);
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;
    }
}

/// <summary>UI ボタン押下時に短く縮んで戻る。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Button))]
public sealed class UiButtonClickPunch : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
{
    [SerializeField, Range(0.5f, 1f)] float pressScale = 0.92f;
    [SerializeField, Min(0.01f)] float durationSeconds = 0.08f;

    RectTransform _rect;
    Button _button;
    Coroutine _routine;
    Vector3 _scaleAtPress;

    void Awake()
    {
        _button = GetComponent<Button>();
        _rect = transform as RectTransform;
        if (_rect != null)
            _scaleAtPress = _rect.localScale;
    }

    public void Configure(float pressScaleMultiplier, float duration)
    {
        pressScale = Mathf.Clamp(pressScaleMultiplier, 0.5f, 1f);
        durationSeconds = Mathf.Max(0.01f, duration);
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!IsInteractable() || _rect == null)
            return;

        _scaleAtPress = _rect.localScale;
        RestartTween(_scaleAtPress * pressScale);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (_rect == null)
            return;

        RestartTween(_scaleAtPress);
    }

    bool IsInteractable() => _button != null && _button.IsInteractable();

    void RestartTween(Vector3 targetScale)
    {
        if (_routine != null)
            StopCoroutine(_routine);

        _routine = StartCoroutine(TweenScaleRoutine(targetScale));
    }

    IEnumerator TweenScaleRoutine(Vector3 targetScale)
    {
        Vector3 startScale = _rect.localScale;
        float duration = durationSeconds;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;
            _rect.localScale = Vector3.Lerp(startScale, targetScale, t);
            yield return null;
        }

        _rect.localScale = targetScale;
        _routine = null;
    }
}
