using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 「石板の効果が消えた」の帯の見た目。
/// プレハブ UI/Resources/RuntimeUi/DimglyphLossNoticeView.prefab（位置や色はこれを直接直す。2026-10-13）。
/// いつ出すか・文言は <see cref="DimglyphLossNotice"/>。
///
/// 割れた石板の印は 3 組置いてあり、消えた効果の数だけ出す（色は効果の種類）。
/// 帯の高さは本文の行数に合わせて出すたびに変える（1 行 <see cref="BodyLineHeight"/>）。
/// </summary>
[DisallowMultipleComponent]
public sealed class DimglyphLossNoticeView : MonoBehaviour, IBakedUi
{
    public const int MaxMarks = 3;
    public const float BaseHeight = 86f;
    public const float BodyLineHeight = 40f;

    [System.Serializable]
    public sealed class Mark
    {
        public Image left;
        public Image right;
    }

    public CanvasGroup group;
    public RectTransform panel;
    public TextMeshProUGUI title;
    public TextMeshProUGUI body;
    public Mark[] marks = new Mark[0];

    /// <summary>本文の行数に合わせて帯と本文の高さを決める。</summary>
    public void FitToBody(string bodyText)
    {
        bool hasBody = !string.IsNullOrEmpty(bodyText);
        int lines = hasBody ? bodyText.Split('\n').Length : 0;
        panel.sizeDelta = new Vector2(panel.sizeDelta.x, BaseHeight + lines * BodyLineHeight);
        body.gameObject.SetActive(hasBody);
        body.text = bodyText ?? string.Empty;
        body.rectTransform.sizeDelta = new Vector2(body.rectTransform.sizeDelta.x, lines * BodyLineHeight);
    }

    /// <summary>印を n 組だけ出して色を付ける（右の欠片は少し暗く）。</summary>
    public void SetMark(int index, bool visible, Color color)
    {
        if (index < 0 || index >= marks.Length)
            return;
        marks[index].left.gameObject.SetActive(visible);
        marks[index].right.gameObject.SetActive(visible);
        marks[index].left.color = color;
        marks[index].right.color = color * 0.75f;
    }

    public void BakeLayout()
    {
        GameObject root = gameObject;
        if (root.GetComponent<RectTransform>() == null)
            root.AddComponent<RectTransform>();

        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        group = root.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;

        // 帯（上部中央）。DimglyphLossNotice は最初の子をこれとして揺らす。
        var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(root.transform, false);
        panel = (RectTransform)panelGo.transform;
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 1f);
        panel.pivot = new Vector2(0.5f, 1f);
        panel.anchoredPosition = new Vector2(0f, -150f);
        panel.sizeDelta = new Vector2(900f, BaseHeight + BodyLineHeight);
        Image panelImage = panelGo.GetComponent<Image>();
        panelImage.color = new Color(0.04f, 0.03f, 0.05f, 0.78f);
        panelImage.raycastTarget = false;

        // 割れた石板の印（種類の色の小さな菱形を、割れたように 2 つにずらして並べる）
        marks = new Mark[MaxMarks];
        for (int i = 0; i < MaxMarks; i++)
        {
            float x = -390f + i * 34f;
            marks[i] = new Mark
            {
                left = MakeShard(panel, "Shard" + i + "L", new Vector2(x - 3f, -30f), 12f),
                right = MakeShard(panel, "Shard" + i + "R", new Vector2(x + 4f, -38f), -18f),
            };
        }

        title = MakeText(panel, "Title", "", 34f, new Color(0.93f, 0.42f, 0.36f));
        var tr = title.rectTransform;
        tr.anchorMin = new Vector2(0f, 1f);
        tr.anchorMax = new Vector2(1f, 1f);
        tr.pivot = new Vector2(0.5f, 1f);
        tr.anchoredPosition = new Vector2(0f, -14f);
        tr.sizeDelta = new Vector2(-40f, 50f);

        body = MakeText(panel, "Body", "", 26f, new Color(0.86f, 0.84f, 0.80f));
        var br = body.rectTransform;
        br.anchorMin = new Vector2(0f, 1f);
        br.anchorMax = new Vector2(1f, 1f);
        br.pivot = new Vector2(0.5f, 1f);
        br.anchoredPosition = new Vector2(0f, -66f);
        br.sizeDelta = new Vector2(-40f, BodyLineHeight);
    }

    static Image MakeShard(RectTransform parent, string name, Vector2 pos, float rot)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(14f, 20f);
        rt.localRotation = Quaternion.Euler(0f, 0f, 45f + rot);
        Image image = go.GetComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    static TextMeshProUGUI MakeText(Transform parent, string name, string text, float size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.raycastTarget = false;
        return t;
    }
}
