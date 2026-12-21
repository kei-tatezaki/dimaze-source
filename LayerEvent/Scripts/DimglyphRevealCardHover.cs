using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// ディムグリフ開封画面の選択肢に乗せた（パッドなら選んだ）ときの反応。
/// 石碑を少し持ち上げて、文字を色で起こす。マウスのホバーと EventSystem の選択を同じ見た目にそろえている。
/// 2026-10-13: プレハブに入れるため DimglyphRevealScreen の入れ子クラスから外に出した。
/// </summary>
public sealed class DimglyphRevealCardHover : MonoBehaviour,
    IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler, IUiHoverVisualOwner
{
    public RectTransform tablet;
    public TextMeshProUGUI label;
    public TextMeshProUGUI number;

    Color accent = Color.white;
    float target = 1f;
    float current = 1f;
    bool hovered;
    bool selected;

    /// <summary>表示のたびに色（危険＝赤、報酬＝金）を入れ直す。</summary>
    public void Setup(Color accentColor)
    {
        accent = accentColor;
        hovered = false;
        selected = false;
        target = 1f;
        current = 1f;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        bool wasLit = hovered || selected;
        hovered = true;
        if (!wasLit)
            PlayHover();
        Refresh();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        hovered = false;
        Refresh();
    }

    public void OnSelect(BaseEventData eventData)
    {
        bool wasLit = hovered || selected;
        selected = true;
        if (!wasLit)
            PlayHover();
        Refresh();
    }

    public void OnDeselect(BaseEventData eventData)
    {
        selected = false;
        Refresh();
    }

    /// <summary>乗った瞬間だけ鳴らす。マウスとパッドで二重に鳴らさない。</summary>
    static void PlayHover()
    {
        DimglyphAudioBank bank = DimglyphAudioBank.Load();
        if (bank != null)
            DimglyphAudioBank.Play(bank.cardHover, bank.hoverVolume);
    }

    void Refresh()
    {
        target = hovered || selected ? 1.08f : 1f;
    }

    void Update()
    {
        current = Mathf.Lerp(current, target, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
        if (tablet != null)
            tablet.localScale = new Vector3(current, current, 1f);

        float t = Mathf.InverseLerp(1f, 1.08f, current);
        if (label != null)
            label.color = Color.Lerp(Color.white, accent, t);
        if (number != null)
            number.color = Color.Lerp(accent, Color.white, t);
    }
}
