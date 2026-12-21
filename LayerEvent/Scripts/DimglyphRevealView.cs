using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ディムグリフ開封画面の見た目（暗幕・見出し・選択肢 3 枚）。
/// プレハブ UI/Resources/RuntimeUi/DimglyphRevealView.prefab（位置や色はこれを直接直す。2026-10-13）。
/// 動き（いつ出すか・選んだ効果の反映・石板の撮影）は <see cref="DimglyphRevealScreen"/>。
///
/// 選択肢は Cards の横並び（HorizontalLayoutGroup）に 3 枚入れてある。
/// 効果が 3 つ未満のときは余ったカードを隠すと、残りが自動で中央に寄る。
/// </summary>
[DisallowMultipleComponent]
public sealed class DimglyphRevealView : MonoBehaviour, IBakedUi
{
    public const int MaxCards = 3;

    [System.Serializable]
    public sealed class Card
    {
        public GameObject root;
        public Button button;
        public TextMeshProUGUI number;
        public RawImage tablet;
        public TextMeshProUGUI name;
        public TextMeshProUGUI upside;
        public TextMeshProUGUI downside;
        public DimglyphRevealCardHover hover;
    }

    public Canvas canvas;
    public TextMeshProUGUI title;
    public TextMeshProUGUI sub;
    public Card[] cards = new Card[0];

    public void BakeLayout()
    {
        GameObject root = gameObject;
        if (root.GetComponent<RectTransform>() == null)
            root.AddComponent<RectTransform>();

        canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32766;   // HUD より上（カーソルだけ上に残す）
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root.AddComponent<GraphicRaycaster>();

        Image dim = MakeImage(root.transform, "Dim", new Color(0f, 0f, 0f, 0.88f));
        Stretch(dim.rectTransform);

        title = MakeText(root.transform, "Title", "", 60f, Color.white, TextAlignmentOptions.Center);
        Anchor(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(1200f, 84f));

        sub = MakeText(root.transform, "Sub", "", 28f, new Color(0.78f, 0.78f, 0.84f), TextAlignmentOptions.Center);
        Anchor(sub.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(1200f, 44f));

        const float cardW = 430f, cardH = 640f, gap = 50f;
        var row = new GameObject("Cards", typeof(RectTransform));
        row.transform.SetParent(root.transform, false);
        var rowRect = (RectTransform)row.transform;
        Anchor(rowRect, new Vector2(0.5f, 0.5f), new Vector2(0f, -30f), new Vector2(cardW * MaxCards + gap * (MaxCards - 1), cardH));
        var rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.childAlignment = TextAnchor.MiddleCenter;
        rowLayout.spacing = gap;
        rowLayout.childControlWidth = false;
        rowLayout.childControlHeight = false;
        rowLayout.childForceExpandWidth = false;
        rowLayout.childForceExpandHeight = false;

        cards = new Card[MaxCards];
        for (int i = 0; i < MaxCards; i++)
        {
            var card = new Card();

            // 当たり判定だけの透明な板。見た目は石板の絵に任せる
            Image hit = MakeImage(row.transform, "Card" + i, new Color(1f, 1f, 1f, 0f));
            hit.rectTransform.sizeDelta = new Vector2(cardW, cardH);
            card.root = hit.gameObject;

            card.number = MakeText(hit.transform, "Num", (i + 1).ToString(), 40f, Color.white, TextAlignmentOptions.Center);
            Anchor(card.number.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(100f, 50f));

            // 石板そのもの（撮った絵を表示のたびに貼る）
            var rawGo = new GameObject("Tablet", typeof(RectTransform));
            rawGo.transform.SetParent(hit.transform, false);
            card.tablet = rawGo.AddComponent<RawImage>();
            card.tablet.raycastTarget = false;
            Anchor(card.tablet.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -56f), new Vector2(300f, 350f));

            card.name = MakeText(hit.transform, "Name", "", 46f, Color.white, TextAlignmentOptions.Center);
            Anchor(card.name.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -418f), new Vector2(cardW - 20f, 62f));

            card.upside = MakeText(hit.transform, "Up", "", 28f, new Color(0.62f, 0.95f, 0.66f), TextAlignmentOptions.Top);
            Anchor(card.upside.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -488f), new Vector2(cardW - 30f, 76f));

            card.downside = MakeText(hit.transform, "Down", "", 28f, new Color(1f, 0.55f, 0.50f), TextAlignmentOptions.Top);
            Anchor(card.downside.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -562f), new Vector2(cardW - 30f, 76f));

            card.button = hit.gameObject.AddComponent<Button>();
            card.button.targetGraphic = hit;
            // 透明の当たり判定板をそのまま使うと、ホバーで灰色の長方形が出てしまう。
            card.button.transition = Selectable.Transition.None;

            card.hover = hit.gameObject.AddComponent<DimglyphRevealCardHover>();
            card.hover.tablet = card.tablet.rectTransform;
            card.hover.label = card.name;
            card.hover.number = card.number;

            cards[i] = card;
        }
    }

    static Image MakeImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        return img;
    }

    static TextMeshProUGUI MakeText(Transform parent, string name, string text, float size, Color color, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.raycastTarget = false;
        return t;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    static void Anchor(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, anchor.y >= 0.99f ? 1f : 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }
}
