using System;
using TMPro;
using UnityEngine;

/// <summary>
/// 「+N」チップ1枚の演出。出現 → 滞留 → ウォレットHUDへ飛翔 の3フェーズ。
/// インスタンスは破棄せず CoinGainChipSpawner のプールへ戻す。
/// </summary>
public sealed class CoinGainChip : MonoBehaviour
{
    enum Phase
    {
        PopIn,
        Hold,
        Fly,
        Done
    }

    const float PopInDuration = 0.15f;
    const float PopOvershoot = 1.15f;
    const float PopStartScale = 0.3f;
    const float FlyDuration = 0.35f;
    const float FlyEndScale = 0.55f;
    const float HoldDriftPixels = 26f;

    RectTransform _rect;
    CanvasGroup _group;
    TextMeshProUGUI _label;
    Action<CoinGainChip> _release;
    Func<Vector2> _targetProvider;

    Phase _phase;
    float _phaseElapsed;
    float _holdDuration;
    int _amount;
    Vector2 _anchor;
    Vector2 _flyStart;
    Vector2 _flyControl;
    float _mergePunch;

    public bool IsMergeable => _phase == Phase.PopIn || _phase == Phase.Hold;
    public int Amount => _amount;

    public void Initialize(TMP_FontAsset font, float fontSize, Color color)
    {
        _rect = (RectTransform)transform;
        _rect.anchorMin = new Vector2(0.5f, 0.5f);
        _rect.anchorMax = new Vector2(0.5f, 0.5f);
        _rect.pivot = new Vector2(0.5f, 0.5f);
        _rect.sizeDelta = new Vector2(190f, 64f);

        _group = GetComponent<CanvasGroup>();
        if (_group == null)
            _group = gameObject.AddComponent<CanvasGroup>();
        _group.interactable = false;
        _group.blocksRaycasts = false;

        _label = GetComponent<TextMeshProUGUI>();
        if (_label == null)
            _label = gameObject.AddComponent<TextMeshProUGUI>();

        if (font != null)
            _label.font = font;
        _label.fontSize = fontSize;
        _label.fontStyle = FontStyles.Normal; // Cinzel Bold を使うので疑似太字は重ねない
        _label.alignment = TextAlignmentOptions.Center;
        _label.color = color;
        _label.raycastTarget = false;
        _label.textWrappingMode = TextWrappingModes.NoWrap;

        gameObject.SetActive(false);
    }

    public void Play(int amount, Vector2 anchoredPosition, Func<Vector2> targetProvider, Action<CoinGainChip> release)
    {
        _amount = Mathf.Max(1, amount);
        _anchor = anchoredPosition;
        _targetProvider = targetProvider;
        _release = release;

        _phase = Phase.PopIn;
        _phaseElapsed = 0f;
        _holdDuration = UnityEngine.Random.Range(0.2f, 0.5f);
        _mergePunch = 0f;

        _rect.anchoredPosition = _anchor;
        _rect.localScale = Vector3.one * PopStartScale;
        _group.alpha = 0f;

        RefreshText();
        gameObject.SetActive(true);
    }

    /// <summary>同時表示上限を超えた分をこのチップへ合算する（数字が育つ）。</summary>
    public void AddAmount(int extra)
    {
        if (extra <= 0)
            return;

        _amount += extra;
        _mergePunch = 1f;
        RefreshText();
    }

    void RefreshText()
    {
        // 増分は「量として眺める数字」。大量取得で桁が伸びても読めるよう k / M に圧縮する。
        if (_label != null)
            _label.text = "+" + GameStrings.FormatCompactGold(_amount);
    }

    void Update()
    {
        if (_phase == Phase.Done)
            return;

        float dt = Time.unscaledDeltaTime;
        _phaseElapsed += dt;

        if (_mergePunch > 0f)
            _mergePunch = Mathf.Max(0f, _mergePunch - dt / 0.12f);

        switch (_phase)
        {
            case Phase.PopIn:
                TickPopIn();
                break;
            case Phase.Hold:
                TickHold();
                break;
            case Phase.Fly:
                TickFly();
                break;
        }
    }

    void TickPopIn()
    {
        float t = Mathf.Clamp01(_phaseElapsed / PopInDuration);
        _group.alpha = Mathf.Clamp01(t * 2.5f);

        // 0.3 → 1.15 → 1.0 のオーバーシュート。
        float scale = t < 0.6f
            ? Mathf.Lerp(PopStartScale, PopOvershoot, t / 0.6f)
            : Mathf.Lerp(PopOvershoot, 1f, (t - 0.6f) / 0.4f);
        ApplyScale(scale);

        if (t < 1f)
            return;

        _phase = Phase.Hold;
        _phaseElapsed = 0f;
    }

    void TickHold()
    {
        float t = Mathf.Clamp01(_phaseElapsed / Mathf.Max(0.05f, _holdDuration));
        _group.alpha = 1f;
        _rect.anchoredPosition = _anchor + new Vector2(0f, HoldDriftPixels * t);
        ApplyScale(1f);

        if (t < 1f)
            return;

        BeginFly();
    }

    void BeginFly()
    {
        _phase = Phase.Fly;
        _phaseElapsed = 0f;
        _flyStart = _rect.anchoredPosition;

        Vector2 target = ResolveTarget();
        Vector2 mid = (_flyStart + target) * 0.5f;
        // 進行方向の左手側へ膨らませて、直線ではなく弧を描かせる。
        Vector2 dir = target - _flyStart;
        Vector2 normal = new Vector2(-dir.y, dir.x).normalized;
        _flyControl = mid + normal * (dir.magnitude * 0.22f) + Vector2.up * 40f;
    }

    void TickFly()
    {
        float t = Mathf.Clamp01(_phaseElapsed / FlyDuration);
        float eased = t * t; // ease-in（手前はゆっくり、HUD手前で加速）

        Vector2 target = ResolveTarget();
        Vector2 a = Vector2.Lerp(_flyStart, _flyControl, eased);
        Vector2 b = Vector2.Lerp(_flyControl, target, eased);
        _rect.anchoredPosition = Vector2.Lerp(a, b, eased);

        ApplyScale(Mathf.Lerp(1f, FlyEndScale, eased));
        _group.alpha = t > 0.8f ? Mathf.Lerp(1f, 0.4f, (t - 0.8f) / 0.2f) : 1f;

        if (t < 1f)
            return;

        Finish();
    }

    void Finish()
    {
        _phase = Phase.Done;
        PlayerWalletGoldHud.ReceiveGain(_amount);
        _amount = 0;
        gameObject.SetActive(false);
        _release?.Invoke(this);
    }

    void ApplyScale(float baseScale)
    {
        float punch = 1f + Mathf.Sin(_mergePunch * Mathf.PI) * 0.35f;
        _rect.localScale = Vector3.one * (baseScale * punch);
    }

    Vector2 ResolveTarget()
    {
        if (_targetProvider == null)
            return Vector2.zero;
        return _targetProvider();
    }
}
