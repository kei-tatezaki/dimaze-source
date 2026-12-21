using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class TitleDifficultyPanelUI : MonoBehaviour, IUiPadFocusProvider, IBakedUi
{
	private static readonly Color BackdropColor = new Color(0f, 0f, 0f, 0.93f);

	private static readonly Color EasyAccent = new Color(0.82f, 0.86f, 0.9f, 1f);

	private static readonly Color HardAccent = new Color(0.86f, 0.2f, 0.2f, 1f);

	private static readonly Color CardIdle = new Color(0.055f, 0.055f, 0.065f, 0.96f);

	private static readonly Color BodyText = new Color(0.68f, 0.7f, 0.73f, 1f);

	[SerializeField]
	private GameObject _root;

	[SerializeField]
	private Canvas _canvas;

	[SerializeField]
	private GameObject _choiceRow;

	[SerializeField]
	private GameObject _confirmRoot;

	[SerializeField]
	private Button _easyButton;

	[SerializeField]
	private Button _hardButton;

	[SerializeField]
	private Button _backButton;

	[SerializeField]
	private Button _confirmYesButton;

	[SerializeField]
	private Button _confirmNoButton;

	[SerializeField]
	private Graphic _hardPulseTarget;

	[SerializeField]
	private TMP_FontAsset _font;

	private bool _wired;

	public bool IsOpen
	{
		get
		{
			if (_root != null)
			{
				return _root.activeSelf;
			}
			return false;
		}
	}

	private bool ConfirmVisible
	{
		get
		{
			if (_confirmRoot != null)
			{
				return _confirmRoot.activeSelf;
			}
			return false;
		}
	}

	public event Action<RunDifficulty> DifficultyChosen;

	public event Action Cancelled;

	public static TitleDifficultyPanelUI EnsureExists(Transform owner)
	{
		TitleDifficultyPanelUI existing = UnityEngine.Object.FindFirstObjectByType<TitleDifficultyPanelUI>(FindObjectsInactive.Include);
		if (existing != null)
		{
			return existing;
		}
		TitleDifficultyPanelUI baked = BakedUiPrefab.Spawn<TitleDifficultyPanelUI>(owner);
		if (baked != null)
		{
			return baked;
		}
		GameObject go = new GameObject("TitleDifficultyPanelUI");
		if (owner != null)
		{
			go.transform.SetParent(owner, worldPositionStays: false);
		}
		return go.AddComponent<TitleDifficultyPanelUI>();
	}

	private void Awake()
	{
		BuildIfNeeded();
		WireRuntime();
		_root.SetActive(value: false);
	}

	private void WireRuntime()
	{
		if (!_wired)
		{
			_wired = true;
			_easyButton.onClick.AddListener(OnEasyClicked);
			_hardButton.onClick.AddListener(OnHardClicked);
			_backButton.onClick.AddListener(OnBackClicked);
			_confirmYesButton.onClick.AddListener(OnConfirmYesClicked);
			_confirmNoButton.onClick.AddListener(OnConfirmNoClicked);
		}
	}

	public void OpenPanel()
	{
		BuildIfNeeded();
		ApplyStrings();
		SetConfirmVisible(visible: false);
		_root.SetActive(value: true);
		UiCursorPolicy.ApplyMenuCursor();
	}

	public void ClosePanel()
	{
		if (_root != null)
		{
			_root.SetActive(value: false);
		}
	}

	public IEnumerator CoFadeOutAndClose(float seconds)
	{
		if (!(_root == null) && _root.activeSelf)
		{
			CanvasGroup group = _root.GetComponent<CanvasGroup>();
			if (group == null)
			{
				group = _root.AddComponent<CanvasGroup>();
			}
			group.blocksRaycasts = false;
			float from = group.alpha;
			float t = 0f;
			while (t < seconds && _root != null)
			{
				t += Time.unscaledDeltaTime;
				group.alpha = Mathf.Lerp(from, 0f, (seconds > 0.001f) ? (t / seconds) : 1f);
				yield return null;
			}
			ClosePanel();
			group.alpha = 1f;
			group.blocksRaycasts = true;
		}
	}

	public Selectable GetDefaultFocusSelectable()
	{
		if (ConfirmVisible)
		{
			if (!(_confirmNoButton != null))
			{
				return _confirmYesButton;
			}
			return _confirmNoButton;
		}
		if (!(_easyButton != null))
		{
			return _backButton;
		}
		return _easyButton;
	}

	public bool HandleCancel()
	{
		if (!IsOpen)
		{
			return false;
		}
		if (ConfirmVisible)
		{
			SetConfirmVisible(visible: false);
			return true;
		}
		Cancelled?.Invoke();
		return true;
	}

	private void Update()
	{
		if (IsOpen && !(_hardPulseTarget == null))
		{
			float t = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.1f);
			_hardPulseTarget.color = Color.Lerp(new Color(HardAccent.r, HardAccent.g, HardAccent.b, 0.35f), new Color(HardAccent.r, HardAccent.g, HardAccent.b, 0.95f), t);
		}
	}

	private void OnEasyClicked()
	{
		DifficultyChosen?.Invoke(RunDifficulty.Easy);
	}

	private void OnHardClicked()
	{
		SetConfirmVisible(visible: true);
	}

	private void OnConfirmYesClicked()
	{
		DifficultyChosen?.Invoke(RunDifficulty.Hard);
	}

	private void OnConfirmNoClicked()
	{
		SetConfirmVisible(visible: false);
	}

	private void OnBackClicked()
	{
		Cancelled?.Invoke();
	}

	private void SetConfirmVisible(bool visible)
	{
		if (_confirmRoot != null)
		{
			_confirmRoot.SetActive(visible);
		}
		if (_choiceRow != null)
		{
			SetInteractable(!visible);
		}
	}

	private void SetInteractable(bool value)
	{
		if (_easyButton != null)
		{
			_easyButton.interactable = value;
		}
		if (_hardButton != null)
		{
			_hardButton.interactable = value;
		}
		if (_backButton != null)
		{
			_backButton.interactable = value;
		}
	}

	private void BuildIfNeeded()
	{
		if (!(_root != null))
		{
			BakeLayout();
		}
	}

	public void BakeLayout()
	{
		_font = ResolveJapaneseCapableFont();
		GameObject canvasGo = new GameObject("DifficultyCanvas");
		canvasGo.transform.SetParent(transform, worldPositionStays: false);
		_canvas = canvasGo.AddComponent<Canvas>();
		_canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		_canvas.sortingOrder = 5000;
		canvasGo.AddComponent<GraphicRaycaster>();
		UiCanvasScalerUtility.Apply(canvasGo);
		_root = canvasGo;
		CreateStretchedImage(canvasGo.transform, "Backdrop", BackdropColor).raycastTarget = true;
		GameObject column = new GameObject("Column", typeof(RectTransform));
		column.transform.SetParent(canvasGo.transform, worldPositionStays: false);
		StretchFull(column.GetComponent<RectTransform>());
		VerticalLayoutGroup verticalLayoutGroup = column.AddComponent<VerticalLayoutGroup>();
		verticalLayoutGroup.childAlignment = TextAnchor.MiddleCenter;
		verticalLayoutGroup.spacing = 26f;
		verticalLayoutGroup.padding = new RectOffset(80, 80, 60, 60);
		verticalLayoutGroup.childForceExpandWidth = true;
		verticalLayoutGroup.childForceExpandHeight = false;
		verticalLayoutGroup.childControlWidth = true;
		verticalLayoutGroup.childControlHeight = true;
		CreateLabel(column.transform, "Title", 62f, Color.white, FontStyles.Bold, 90f);
		CreateLabel(column.transform, "Caption", 22f, new Color(0.45f, 0.46f, 0.48f, 1f), FontStyles.Normal, 34f);
		_choiceRow = new GameObject("Choices", typeof(RectTransform));
		_choiceRow.transform.SetParent(column.transform, worldPositionStays: false);
		HorizontalLayoutGroup horizontalLayoutGroup = _choiceRow.AddComponent<HorizontalLayoutGroup>();
		horizontalLayoutGroup.childAlignment = TextAnchor.MiddleCenter;
		horizontalLayoutGroup.spacing = 34f;
		horizontalLayoutGroup.childForceExpandWidth = true;
		horizontalLayoutGroup.childForceExpandHeight = true;
		horizontalLayoutGroup.childControlWidth = true;
		horizontalLayoutGroup.childControlHeight = true;
		LayoutElement layoutElement = _choiceRow.AddComponent<LayoutElement>();
		layoutElement.preferredHeight = 420f;
		layoutElement.flexibleHeight = 0f;
		_easyButton = CreateChoiceCard(_choiceRow.transform, "EasyCard", EasyAccent, out var _);
		_hardButton = CreateChoiceCard(_choiceRow.transform, "HardCard", HardAccent, out _hardPulseTarget);
		_backButton = CreateTextButton(column.transform, "BackButton", 26f);
		BuildConfirmOverlay(canvasGo.transform);
		WireNavigation();
		ApplyStrings();
	}

	private void BuildConfirmOverlay(Transform parent)
	{
		_confirmRoot = new GameObject("Confirm", typeof(RectTransform));
		_confirmRoot.transform.SetParent(parent, worldPositionStays: false);
		StretchFull(_confirmRoot.GetComponent<RectTransform>());
		CreateStretchedImage(_confirmRoot.transform, "ConfirmBackdrop", new Color(0f, 0f, 0f, 0.86f));
		GameObject column = new GameObject("ConfirmColumn", typeof(RectTransform));
		column.transform.SetParent(_confirmRoot.transform, worldPositionStays: false);
		StretchFull(column.GetComponent<RectTransform>());
		VerticalLayoutGroup verticalLayoutGroup = column.AddComponent<VerticalLayoutGroup>();
		verticalLayoutGroup.childAlignment = TextAnchor.MiddleCenter;
		verticalLayoutGroup.spacing = 30f;
		verticalLayoutGroup.padding = new RectOffset(120, 120, 60, 60);
		verticalLayoutGroup.childForceExpandWidth = true;
		verticalLayoutGroup.childForceExpandHeight = false;
		verticalLayoutGroup.childControlWidth = true;
		verticalLayoutGroup.childControlHeight = true;
		CreateLabel(column.transform, "ConfirmText", 40f, HardAccent, FontStyles.Bold, 130f);
		GameObject buttonRow = new GameObject("ConfirmButtons", typeof(RectTransform));
		buttonRow.transform.SetParent(column.transform, worldPositionStays: false);
		HorizontalLayoutGroup horizontalLayoutGroup = buttonRow.AddComponent<HorizontalLayoutGroup>();
		horizontalLayoutGroup.childAlignment = TextAnchor.MiddleCenter;
		horizontalLayoutGroup.spacing = 28f;
		horizontalLayoutGroup.childForceExpandWidth = false;
		horizontalLayoutGroup.childForceExpandHeight = false;
		horizontalLayoutGroup.childControlWidth = true;
		horizontalLayoutGroup.childControlHeight = true;
		buttonRow.AddComponent<LayoutElement>().preferredHeight = 74f;
		_confirmYesButton = CreateTextButton(buttonRow.transform, "ConfirmYes", 28f, 320f);
		_confirmNoButton = CreateTextButton(buttonRow.transform, "ConfirmNo", 28f, 240f);
		_confirmRoot.SetActive(value: false);
	}

	private Button CreateChoiceCard(Transform parent, string name, Color accent, out Graphic accentBar)
	{
		GameObject cardGo = new GameObject(name, typeof(RectTransform));
		cardGo.transform.SetParent(parent, worldPositionStays: false);
		Image bg = cardGo.AddComponent<Image>();
		bg.color = CardIdle;
		Button button = cardGo.AddComponent<Button>();
		button.targetGraphic = bg;
		ColorBlock colors = button.colors;
		colors.normalColor = Color.white;
		colors.highlightedColor = new Color(1.7f, 1.7f, 1.75f, 1f);
		colors.selectedColor = new Color(1.7f, 1.7f, 1.75f, 1f);
		colors.pressedColor = new Color(0.7f, 0.7f, 0.75f, 1f);
		colors.fadeDuration = 0.08f;
		button.colors = colors;
		cardGo.AddComponent<UiGamepadSelectionFeedback>();
		GameObject gameObject = new GameObject("Accent", typeof(RectTransform));
		gameObject.transform.SetParent(cardGo.transform, worldPositionStays: false);
		RectTransform component = gameObject.GetComponent<RectTransform>();
		component.anchorMin = new Vector2(0f, 1f);
		component.anchorMax = new Vector2(1f, 1f);
		component.pivot = new Vector2(0.5f, 1f);
		component.offsetMin = new Vector2(0f, -6f);
		component.offsetMax = new Vector2(0f, 0f);
		Image barImage = gameObject.AddComponent<Image>();
		barImage.color = accent;
		barImage.raycastTarget = false;
		accentBar = barImage;
		GameObject textColumn = new GameObject("Text", typeof(RectTransform));
		textColumn.transform.SetParent(cardGo.transform, worldPositionStays: false);
		StretchFull(textColumn.GetComponent<RectTransform>());
		VerticalLayoutGroup verticalLayoutGroup = textColumn.AddComponent<VerticalLayoutGroup>();
		verticalLayoutGroup.childAlignment = TextAnchor.MiddleCenter;
		verticalLayoutGroup.spacing = 14f;
		verticalLayoutGroup.padding = new RectOffset(36, 36, 44, 40);
		verticalLayoutGroup.childForceExpandWidth = true;
		verticalLayoutGroup.childForceExpandHeight = false;
		verticalLayoutGroup.childControlWidth = true;
		verticalLayoutGroup.childControlHeight = true;
		CreateLabel(textColumn.transform, "Name", 56f, accent, FontStyles.Bold, 76f);
		CreateLabel(textColumn.transform, "SubName", 20f, new Color(0.42f, 0.43f, 0.45f, 1f), FontStyles.Normal, 30f);
		CreateLabel(textColumn.transform, "Desc", 24f, BodyText, FontStyles.Normal, 150f);
		return button;
	}

	private Button CreateTextButton(Transform parent, string name, float fontSize, float preferredWidth = 0f)
	{
		GameObject go = new GameObject(name, typeof(RectTransform));
		go.transform.SetParent(parent, worldPositionStays: false);
		Image bg = go.AddComponent<Image>();
		bg.color = new Color(0.1f, 0.1f, 0.11f, 0.9f);
		Button button = go.AddComponent<Button>();
		button.targetGraphic = bg;
		go.AddComponent<UiGamepadSelectionFeedback>();
		LayoutElement element = go.AddComponent<LayoutElement>();
		element.preferredHeight = 64f;
		if (preferredWidth > 0f)
		{
			element.preferredWidth = preferredWidth;
			element.flexibleWidth = 0f;
		}
		TextMeshProUGUI textMeshProUGUI = CreateLabel(go.transform, "Label", fontSize, Color.white, FontStyles.Normal, 0f);
		StretchFull(textMeshProUGUI.rectTransform);
		textMeshProUGUI.alignment = TextAlignmentOptions.Center;
		return button;
	}

	private TextMeshProUGUI CreateLabel(Transform parent, string name, float fontSize, Color color, FontStyles style, float preferredHeight)
	{
		GameObject go = new GameObject(name, typeof(RectTransform));
		go.transform.SetParent(parent, worldPositionStays: false);
		TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
		if (_font != null)
		{
			text.font = _font;
		}
		text.fontSize = fontSize;
		text.color = color;
		text.fontStyle = style;
		text.alignment = TextAlignmentOptions.Center;
		text.textWrappingMode = TextWrappingModes.Normal;
		text.raycastTarget = false;
		if (preferredHeight > 0f)
		{
			go.AddComponent<LayoutElement>().preferredHeight = preferredHeight;
		}
		return text;
	}

	private static Image CreateStretchedImage(Transform parent, string name, Color color)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform));
		gameObject.transform.SetParent(parent, worldPositionStays: false);
		StretchFull(gameObject.GetComponent<RectTransform>());
		Image image = gameObject.AddComponent<Image>();
		image.color = color;
		return image;
	}

	private static void StretchFull(RectTransform rt)
	{
		rt.anchorMin = Vector2.zero;
		rt.anchorMax = Vector2.one;
		rt.offsetMin = Vector2.zero;
		rt.offsetMax = Vector2.zero;
	}

	private static TMP_FontAsset ResolveJapaneseCapableFont()
	{
		TextMeshProUGUI[] texts = UnityEngine.Object.FindObjectsByType<TextMeshProUGUI>(FindObjectsInactive.Include, FindObjectsSortMode.None);
		for (int i = 0; i < texts.Length; i++)
		{
			if (texts[i] != null && texts[i].font != null)
			{
				return texts[i].font;
			}
		}
		Debug.LogWarning("[TitleDifficultyPanelUI] シーン上に TMP フォントが見つかりませんでした。既定フォントで描画するため日本語が豆腐になる可能性があります。");
		return TMP_Settings.defaultFontAsset;
	}

	private void WireNavigation()
	{
		SetExplicitNavigation(_easyButton, null, right: _hardButton, down: _backButton);
		SetExplicitNavigation(_hardButton, null, left: _easyButton, down: _backButton);
		SetExplicitNavigation(_backButton, _easyButton);
		SetExplicitNavigation(_confirmYesButton, null, null, null, _confirmNoButton);
		SetExplicitNavigation(_confirmNoButton, null, null, _confirmYesButton);
	}

	private static void SetExplicitNavigation(Selectable target, Selectable up = null, Selectable down = null, Selectable left = null, Selectable right = null)
	{
		if (!(target == null))
		{
			Navigation nav = target.navigation;
			nav.mode = Navigation.Mode.Explicit;
			nav.selectOnUp = up;
			nav.selectOnDown = down;
			nav.selectOnLeft = left;
			nav.selectOnRight = right;
			target.navigation = nav;
		}
	}

	private void ApplyStrings()
	{
		SetText("Column/Title", GameStrings.Get("difficulty.title"));
		SetText("Column/Caption", GameStrings.Get("difficulty.caption"));
		SetText("Column/Choices/EasyCard/Text/Name", GameStrings.Get("difficulty.easy.name"));
		SetText("Column/Choices/EasyCard/Text/SubName", GameStrings.Get("difficulty.easy.subname"));
		SetText("Column/Choices/EasyCard/Text/Desc", GameStrings.Get("difficulty.easy.desc"));
		SetText("Column/Choices/HardCard/Text/Name", GameStrings.Get("difficulty.hard.name"));
		SetText("Column/Choices/HardCard/Text/SubName", GameStrings.Get("difficulty.hard.subname"));
		SetText("Column/Choices/HardCard/Text/Desc", GameStrings.Get("difficulty.hard.desc"));
		SetText("Column/BackButton/Label", GameStrings.Get("difficulty.back"));
		SetText("Confirm/ConfirmColumn/ConfirmText", GameStrings.Get("difficulty.confirm_hard"));
		SetText("Confirm/ConfirmColumn/ConfirmButtons/ConfirmYes/Label", GameStrings.Get("difficulty.confirm_play"));
		SetText("Confirm/ConfirmColumn/ConfirmButtons/ConfirmNo/Label", GameStrings.Get("difficulty.confirm_cancel"));
	}

	private void SetText(string path, string value)
	{
		if (_root == null)
		{
			return;
		}
		Transform tf = _root.transform.Find(path);
		if (!(tf == null))
		{
			TextMeshProUGUI text = tf.GetComponent<TextMeshProUGUI>();
			if (text != null)
			{
				text.text = value;
			}
		}
	}
}
