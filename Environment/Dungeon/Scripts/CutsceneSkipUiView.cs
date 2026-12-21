using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class CutsceneSkipUiView : MonoBehaviour, IBakedUi
{
	public Canvas canvas;

	public CanvasGroup skipGroup;

	public TextMeshProUGUI hintLabel;

	public Image gaugeFill;

	public Image blackout;

	[Tooltip("目覚めの字幕。使うときだけ表示する")]
	public TextMeshProUGUI caption;

	public static CutsceneSkipUiView Create(Transform parent, string objectName)
	{
		CutsceneSkipUiView view = BakedUiPrefab.Spawn<CutsceneSkipUiView>(parent);
		if (view == null)
		{
			GameObject gameObject = new GameObject("CutsceneSkipUiView");
			gameObject.transform.SetParent(parent, worldPositionStays: false);
			view = gameObject.AddComponent<CutsceneSkipUiView>();
			view.BakeLayout();
		}
		view.gameObject.name = objectName;
		if (view.gaugeFill != null && view.gaugeFill.sprite == null)
		{
			view.gaugeFill.sprite = UiSolidSprite.Get();
		}
		return view;
	}

	public void BakeLayout()
	{
		GameObject go = gameObject;
		if (go.GetComponent<RectTransform>() == null)
		{
			go.AddComponent<RectTransform>();
		}
		canvas = go.AddComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = 32750;
		CanvasScaler canvasScaler = go.AddComponent<CanvasScaler>();
		canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		canvasScaler.referenceResolution = new Vector2(1920f, 1080f);
		GameObject groupGo = new GameObject("SkipGroup");
		groupGo.transform.SetParent(go.transform, worldPositionStays: false);
		StretchFull(groupGo.AddComponent<RectTransform>());
		skipGroup = groupGo.AddComponent<CanvasGroup>();
		skipGroup.alpha = 0f;
		skipGroup.interactable = false;
		skipGroup.blocksRaycasts = false;
		GameObject labelGo = new GameObject("Hint");
		labelGo.transform.SetParent(groupGo.transform, worldPositionStays: false);
		hintLabel = labelGo.AddComponent<TextMeshProUGUI>();
		hintLabel.text = "";
		hintLabel.fontSize = 26f;
		hintLabel.alignment = TextAlignmentOptions.Center;
		hintLabel.color = new Color(1f, 1f, 1f, 0.9f);
		RectTransform rectTransform = hintLabel.rectTransform;
		rectTransform.anchorMin = new Vector2(0.5f, 0f);
		rectTransform.anchorMax = new Vector2(0.5f, 0f);
		rectTransform.pivot = new Vector2(0.5f, 0f);
		rectTransform.anchoredPosition = new Vector2(0f, 118f);
		rectTransform.sizeDelta = new Vector2(600f, 40f);
		GameObject barBg = new GameObject("GaugeBg");
		barBg.transform.SetParent(groupGo.transform, worldPositionStays: false);
		Image image = barBg.AddComponent<Image>();
		image.color = new Color(1f, 1f, 1f, 0.18f);
		RectTransform rectTransform2 = image.rectTransform;
		rectTransform2.anchorMin = new Vector2(0.5f, 0f);
		rectTransform2.anchorMax = new Vector2(0.5f, 0f);
		rectTransform2.pivot = new Vector2(0.5f, 0f);
		rectTransform2.anchoredPosition = new Vector2(0f, 96f);
		rectTransform2.sizeDelta = new Vector2(240f, 6f);
		GameObject barFill = new GameObject("GaugeFill");
		barFill.transform.SetParent(barBg.transform, worldPositionStays: false);
		gaugeFill = barFill.AddComponent<Image>();
		gaugeFill.color = new Color(1f, 1f, 1f, 0.92f);
		gaugeFill.type = Image.Type.Filled;
		gaugeFill.fillMethod = Image.FillMethod.Horizontal;
		gaugeFill.fillOrigin = 0;
		gaugeFill.fillAmount = 0f;
		StretchFull(gaugeFill.rectTransform);
		GameObject blackoutGo = new GameObject("Blackout");
		blackoutGo.transform.SetParent(go.transform, worldPositionStays: false);
		blackout = blackoutGo.AddComponent<Image>();
		blackout.color = new Color(0f, 0f, 0f, 0f);
		blackout.raycastTarget = false;
		StretchFull(blackout.rectTransform);
		GameObject captionGo = new GameObject("Caption");
		captionGo.transform.SetParent(go.transform, worldPositionStays: false);
		caption = captionGo.AddComponent<TextMeshProUGUI>();
		caption.text = "";
		caption.fontSize = 44f;
		caption.alignment = TextAlignmentOptions.Center;
		caption.raycastTarget = false;
		caption.color = new Color(1f, 1f, 1f, 0f);
		RectTransform rectTransform3 = caption.rectTransform;
		rectTransform3.anchorMin = new Vector2(0.5f, 0.5f);
		rectTransform3.anchorMax = new Vector2(0.5f, 0.5f);
		rectTransform3.pivot = new Vector2(0.5f, 0.5f);
		rectTransform3.anchoredPosition = Vector2.zero;
		rectTransform3.sizeDelta = new Vector2(1600f, 120f);
		captionGo.SetActive(value: false);
	}

	private static void StretchFull(RectTransform rect)
	{
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = Vector2.zero;
		rect.offsetMax = Vector2.zero;
	}
}
