using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class GuildShopSellQuantityPopup : MonoBehaviour, IBakedUi
{
	private const string BrassHex = "#D3A85C";

	private const string SubHex = "#B9AE9C";

	private static readonly Color PanelColor = new Color(0.09f, 0.08f, 0.07f, 0.97f);

	private static readonly Color BorderColor = new Color(0.83f, 0.66f, 0.36f, 0.85f);

	private static readonly Color StepButtonColor = new Color(0.2f, 0.18f, 0.15f, 1f);

	private static readonly Color ConfirmButtonColor = new Color(0.55f, 0.42f, 0.2f, 1f);

	private static readonly Color CancelButtonColor = new Color(0.22f, 0.21f, 0.2f, 1f);

	private const float PanelWidth = 340f;

	private const float PanelHeight = 240f;

	private const float SideMargin = 12f;

	private const float TitleTop = 12f;

	private const float TitleHeight = 30f;

	private const float StockTop = 44f;

	private const float StockHeight = 22f;

	private const float QuantityHeight = 64f;

	private const float QuantityTop = 70f;

	private const float StepButtonTop = 74f;

	private const float TotalTop = 140f;

	private const float TotalHeight = 24f;

	private const float HintTop = 166f;

	private const float HintHeight = 18f;

	private const float BottomButtonHeight = 40f;

	private const float BottomMargin = 12f;

	private static GuildShopSellQuantityPopup s_instance;

	[SerializeField]
	private TMP_Text titleLabel;

	[SerializeField]
	private TMP_Text stockLabel;

	[SerializeField]
	private TMP_Text quantityLabel;

	[SerializeField]
	private TMP_Text totalLabel;

	[SerializeField]
	private TMP_Text hintLabel;

	[SerializeField]
	private Button minusButton;

	[SerializeField]
	private Button plusButton;

	[SerializeField]
	private Button allButton;

	[SerializeField]
	private Button confirmButton;

	[SerializeField]
	private Button cancelButton;

	[SerializeField]
	[HideInInspector]
	private bool _built;

	private bool _wired;

	private int stackCount = 1;

	private int unitPrice;

	private int quantity = 1;

	private Action<int> onConfirm;

	private Action onCancel;

	private bool suppressedInventoryClose;

	private bool previousPreventClose;

	public static bool IsOpen
	{
		get
		{
			if (s_instance != null)
			{
				return s_instance.gameObject.activeSelf;
			}
			return false;
		}
	}

	public static void Open(RectTransform dockParent, float topOffset, string itemName, int stackCount, int initialQuantity, int unitPrice, Action<int> onConfirm, Action onCancel)
	{
		if (!(dockParent == null))
		{
			EnsureInstance(dockParent).Show(topOffset, itemName, stackCount, initialQuantity, unitPrice, onConfirm, onCancel);
		}
	}

	public static void CloseIfOpen()
	{
		if (s_instance != null)
		{
			s_instance.Hide(invokeCancel: false);
		}
	}

	private static GuildShopSellQuantityPopup EnsureInstance(RectTransform parent)
	{
		if (s_instance != null && s_instance.transform.parent == parent)
		{
			return s_instance;
		}
		if (s_instance != null)
		{
			s_instance.RestoreInventoryClose();
			UnityEngine.Object.Destroy(s_instance.gameObject);
		}
		s_instance = BakedUiPrefab.Spawn<GuildShopSellQuantityPopup>(parent);
		if (s_instance == null)
		{
			GameObject gameObject = new GameObject("GuildShopSellQuantityPopup", typeof(RectTransform), typeof(GuildShopSellQuantityPopup));
			((RectTransform)gameObject.transform).SetParent(parent, worldPositionStays: false);
			s_instance = gameObject.GetComponent<GuildShopSellQuantityPopup>();
			s_instance.BakeLayout();
			s_instance.WireRuntime();
		}
		s_instance.gameObject.SetActive(value: false);
		return s_instance;
	}

	private void Awake()
	{
		if (!_built)
		{
			return;
		}
		Image[] componentsInChildren = GetComponentsInChildren<Image>(includeInactive: true);
		foreach (Image image in componentsInChildren)
		{
			if (image.sprite == null)
			{
				image.sprite = UiSolidSprite.Get();
			}
		}
		WireRuntime();
	}

	private void WireRuntime()
	{
		if (!_wired)
		{
			_wired = true;
			minusButton.onClick.AddListener(() =>
			{
				Step(-ResolveStepSize());
			});
			plusButton.onClick.AddListener(() =>
			{
				Step(ResolveStepSize());
			});
			allButton.onClick.AddListener(() =>
			{
				SetQuantity(stackCount);
			});
			confirmButton.onClick.AddListener(Confirm);
			cancelButton.onClick.AddListener(() =>
			{
				Hide(invokeCancel: true);
			});
		}
	}

	private void OnDisable()
	{
		RestoreInventoryClose();
	}

	private void OnDestroy()
	{
		RestoreInventoryClose();
		if (s_instance == this)
		{
			s_instance = null;
		}
	}

	private void SuppressInventoryClose()
	{
		if (!suppressedInventoryClose)
		{
			previousPreventClose = ItemBoxUI.PreventClose;
			ItemBoxUI.PreventClose = true;
			suppressedInventoryClose = true;
		}
	}

	private void RestoreInventoryClose()
	{
		if (suppressedInventoryClose)
		{
			ItemBoxUI.PreventClose = previousPreventClose;
			suppressedInventoryClose = false;
		}
	}

	public void BakeLayout()
	{
		if (!(transform is RectTransform))
		{
			gameObject.AddComponent<RectTransform>();
		}
		RectTransform rect = (RectTransform)transform;
		rect.sizeDelta = new Vector2(340f, 240f);
		Vector2 anchorMin = (rect.anchorMax = new Vector2(0.5f, 0.5f));
		rect.anchorMin = anchorMin;
		rect.pivot = new Vector2(0.5f, 0.5f);
		CreateImage(rect, "Background", PanelColor).raycastTarget = true;
		Image image = CreateImage(rect, "Border", BorderColor);
		image.raycastTarget = false;
		RectTransform rectTransform = (RectTransform)image.transform;
		rectTransform.offsetMin = new Vector2(-2f, -2f);
		rectTransform.offsetMax = new Vector2(2f, 2f);
		image.transform.SetAsFirstSibling();
		titleLabel = CreateLabel(rect, "Title", 22f, TextAlignmentOptions.Center);
		SetAnchored(titleLabel.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(-24f, 30f));
		titleLabel.enableAutoSizing = true;
		titleLabel.fontSizeMin = 13f;
		titleLabel.fontSizeMax = 22f;
		titleLabel.textWrappingMode = TextWrappingModes.NoWrap;
		titleLabel.overflowMode = TextOverflowModes.Ellipsis;
		stockLabel = CreateLabel(rect, "Stock", 15f, TextAlignmentOptions.Center);
		SetAnchored(stockLabel.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -44f), new Vector2(-24f, 22f));
		minusButton = CreateButton(rect, "Minus", "−", StepButtonColor, 32f);
		SetAnchored(minusButton.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-108f, -74f), new Vector2(56f, 56f));
		plusButton = CreateButton(rect, "Plus", "＋", StepButtonColor, 32f);
		SetAnchored(plusButton.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(108f, -74f), new Vector2(56f, 56f));
		quantityLabel = CreateLabel(rect, "Quantity", 44f, TextAlignmentOptions.Center);
		SetAnchored(quantityLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(140f, 64f));
		totalLabel = CreateLabel(rect, "Total", 18f, TextAlignmentOptions.Center);
		SetAnchored(totalLabel.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -140f), new Vector2(-24f, 24f));
		hintLabel = CreateLabel(rect, "Hint", 12f, TextAlignmentOptions.Center);
		SetAnchored(hintLabel.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -166f), new Vector2(-24f, 18f));
		allButton = CreateButton(rect, "All", GameStrings.Get("economy.sell_quantity_all"), StepButtonColor, 16f);
		SetAnchored(allButton.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(12f, 12f), new Vector2(76f, 40f));
		cancelButton = CreateButton(rect, "Cancel", GameStrings.Get("economy.sell_cancel"), CancelButtonColor, 16f);
		SetAnchored(cancelButton.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(96f, 12f), new Vector2(96f, 40f));
		confirmButton = CreateButton(rect, "Confirm", GameStrings.Get("economy.sell_quantity_confirm"), ConfirmButtonColor, 18f);
		SetAnchored(confirmButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-12f, 12f), new Vector2(120f, 40f));
		WirePadNavigation();
		ApplyTheme();
		_built = true;
	}

	private void ApplyTheme()
	{
		Transform bg = transform.Find("Background");
		if (bg != null)
		{
			UiThemeStyler.StylePanel(bg.GetComponent<Image>(), 0.98f);
		}
		Transform border = transform.Find("Border");
		if (border != null)
		{
			border.GetComponent<Image>().enabled = false;
		}
		if (UiTheme.FontHeading != null)
		{
			titleLabel.font = UiTheme.FontHeading;
		}
		titleLabel.color = UiTheme.BrassLight;
		UiThemeStyler.StyleBody(stockLabel, UiTheme.TextSub);
		UiThemeStyler.StyleBody(totalLabel, UiTheme.TextSub);
		UiThemeStyler.StyleBody(hintLabel, UiTheme.TextSub);
		if (UiTheme.FontNumeric != null)
		{
			quantityLabel.font = UiTheme.FontNumeric;
		}
		UiThemeStyler.StyleButton(minusButton, UiThemeButton.Variant.Normal, 30f);
		UiThemeStyler.StyleButton(plusButton, UiThemeButton.Variant.Normal, 30f);
		UiThemeStyler.StyleButton(allButton, UiThemeButton.Variant.Normal, 16f);
		UiThemeStyler.StyleButton(cancelButton, UiThemeButton.Variant.Quiet, 16f);
		UiThemeStyler.StyleButton(confirmButton, UiThemeButton.Variant.Accent, 18f);
	}

	private void WirePadNavigation()
	{
		UiPadFocus.WireHorizontalChain(minusButton, plusButton);
		UiPadFocus.WireHorizontalChain(allButton, cancelButton, confirmButton);
		SetDown(minusButton, allButton);
		SetDown(plusButton, confirmButton);
		SetUp(allButton, minusButton);
		SetUp(cancelButton, minusButton);
		SetUp(confirmButton, plusButton);
		UiPadFocus.EnsureSelectionFeedback(gameObject);
	}

	private static void SetDown(Selectable from, Selectable to)
	{
		if (!(from == null))
		{
			Navigation nav = from.navigation;
			nav.mode = Navigation.Mode.Explicit;
			nav.selectOnDown = to;
			from.navigation = nav;
		}
	}

	private static void SetUp(Selectable from, Selectable to)
	{
		if (!(from == null))
		{
			Navigation nav = from.navigation;
			nav.mode = Navigation.Mode.Explicit;
			nav.selectOnUp = to;
			from.navigation = nav;
		}
	}

	private void Show(float topOffset, string itemName, int stack, int initialQuantity, int price, Action<int> confirmed, Action cancelled)
	{
		stackCount = Mathf.Max(1, stack);
		unitPrice = Mathf.Max(0, price);
		onConfirm = confirmed;
		onCancel = cancelled;
		gameObject.SetActive(value: true);
		transform.SetAsLastSibling();
		SuppressInventoryClose();
		titleLabel.text = (string.IsNullOrEmpty(itemName) ? GameStrings.Get("economy.sell_quantity_title") : itemName);
		stockLabel.text = "<color=#B9AE9C>" + GameStrings.Format("economy.sell_quantity_of", stackCount) + "</color>";
		string hint = (InputDevicePreference.UsesGamepadInput() ? GameStrings.Format("economy.sell_quantity_hint_pad", GamepadButtonNames.ForControl("leftShoulder"), GamepadButtonNames.ForControl("rightShoulder"), GamepadButtonNames.ForControl("leftTrigger"), GamepadButtonNames.ForControl("rightTrigger"), GamepadButtonNames.ForControl("buttonNorth")) : GameStrings.Get("economy.sell_quantity_hint"));
		hintLabel.text = "<color=#B9AE9C>" + hint + "</color>";
		allButton.GetComponentInChildren<TMP_Text>(includeInactive: true).text = GameStrings.Get("economy.sell_quantity_all");
		cancelButton.GetComponentInChildren<TMP_Text>(includeInactive: true).text = GameStrings.Get("economy.sell_cancel");
		confirmButton.GetComponentInChildren<TMP_Text>(includeInactive: true).text = GameStrings.Get("economy.sell_quantity_confirm");
		Dock(topOffset);
		SetQuantity((initialQuantity <= 0) ? stackCount : initialQuantity);
		UiInputMode.FocusOrClear(null, confirmButton);
	}

	private void Dock(float topOffset)
	{
		RectTransform rectTransform = (RectTransform)transform;
		Vector2 anchorMin = (rectTransform.anchorMax = new Vector2(0.5f, 1f));
		rectTransform.anchorMin = anchorMin;
		rectTransform.pivot = new Vector2(0.5f, 1f);
		float width = 340f;
		if (rectTransform.parent is RectTransform { rect: { width: >1f } } parent)
		{
			width = Mathf.Min(340f, parent.rect.width - 24f);
		}
		rectTransform.sizeDelta = new Vector2(width, 240f);
		rectTransform.anchoredPosition = new Vector2(0f, 0f - topOffset);
	}

	private void Update()
	{
		if (!gameObject.activeSelf)
		{
			return;
		}
		Keyboard keyboard = Keyboard.current;
		if (keyboard != null)
		{
			if (keyboard.escapeKey.wasPressedThisFrame)
			{
				Hide(invokeCancel: true);
				return;
			}
			if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)
			{
				Confirm();
				return;
			}
			int step = ResolveStepSize();
			if (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.upArrowKey.wasPressedThisFrame)
			{
				Step(step);
			}
			else if (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame)
			{
				Step(-step);
			}
		}
		Mouse mouse = Mouse.current;
		if (mouse != null)
		{
			float scroll = mouse.scroll.ReadValue().y;
			if (Mathf.Abs(scroll) > 0.01f)
			{
				Step((scroll > 0f) ? ResolveStepSize() : (-ResolveStepSize()));
			}
		}
		PollGamepad();
	}

	private void PollGamepad()
	{
		if (!InputDevicePreference.UsesGamepadInput())
		{
			return;
		}
		InputAction cancel = ProjectInputActions.UiCancel;
		if (cancel != null && cancel.WasPerformedThisFrame())
		{
			Hide(invokeCancel: true);
			return;
		}
		Gamepad pad = Gamepad.current;
		if (pad != null)
		{
			if (pad.buttonNorth.wasPressedThisFrame)
			{
				SetQuantity(stackCount);
			}
			else if (pad.leftShoulder.wasPressedThisFrame)
			{
				Step(-1);
			}
			else if (pad.rightShoulder.wasPressedThisFrame)
			{
				Step(1);
			}
			else if (pad.leftTrigger.wasPressedThisFrame)
			{
				Step(-10);
			}
			else if (pad.rightTrigger.wasPressedThisFrame)
			{
				Step(10);
			}
		}
	}

	private static int ResolveStepSize()
	{
		Keyboard keyboard = Keyboard.current;
		if (keyboard == null || (!keyboard.leftShiftKey.isPressed && !keyboard.rightShiftKey.isPressed))
		{
			return 1;
		}
		return 10;
	}

	private void Step(int delta)
	{
		SetQuantity(quantity + delta);
	}

	private void SetQuantity(int value)
	{
		quantity = Mathf.Clamp(value, 1, stackCount);
		quantityLabel.text = "<color=#D3A85C>" + quantity + "</color>";
		totalLabel.text = "<color=#B9AE9C>" + GameStrings.Format("economy.sell_quantity_unit_price", GameStrings.FormatExactGold(unitPrice)) + "</color>   <color=#D3A85C>" + GameStrings.FormatExactGold(unitPrice * quantity) + " G</color>";
		minusButton.interactable = quantity > 1;
		plusButton.interactable = quantity < stackCount;
		allButton.interactable = quantity < stackCount;
	}

	private void Confirm()
	{
		Action<int> action = onConfirm;
		int value = quantity;
		Hide(invokeCancel: false);
		action?.Invoke(value);
	}

	private void Hide(bool invokeCancel)
	{
		if (gameObject.activeSelf)
		{
			Action cancelled = onCancel;
			onConfirm = null;
			onCancel = null;
			RestoreInventoryClose();
			gameObject.SetActive(value: false);
			if (invokeCancel)
			{
				cancelled?.Invoke();
			}
		}
	}

	private static void SetAnchored(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPosition, Vector2 size)
	{
		rect.anchorMin = anchorMin;
		rect.anchorMax = anchorMax;
		rect.pivot = pivot;
		rect.sizeDelta = size;
		rect.anchoredPosition = anchoredPosition;
	}

	private static Image CreateImage(RectTransform parent, string name, Color color)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
		RectTransform rectTransform = (RectTransform)gameObject.transform;
		rectTransform.SetParent(parent, worldPositionStays: false);
		rectTransform.anchorMin = Vector2.zero;
		rectTransform.anchorMax = Vector2.one;
		rectTransform.offsetMin = Vector2.zero;
		rectTransform.offsetMax = Vector2.zero;
		Image component = gameObject.GetComponent<Image>();
		component.sprite = UiSolidSprite.Get();
		component.color = color;
		return component;
	}

	private static TMP_Text CreateLabel(RectTransform parent, string name, float fontSize, TextAlignmentOptions alignment)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
		((RectTransform)gameObject.transform).SetParent(parent, worldPositionStays: false);
		TextMeshProUGUI component = gameObject.GetComponent<TextMeshProUGUI>();
		component.fontSize = fontSize;
		component.alignment = alignment;
		component.color = Color.white;
		component.raycastTarget = false;
		component.richText = true;
		return component;
	}

	private static Button CreateButton(RectTransform parent, string name, string text, Color color, float fontSize)
	{
		GameObject gameObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
		RectTransform rect = (RectTransform)gameObject.transform;
		rect.SetParent(parent, worldPositionStays: false);
		Image image = gameObject.GetComponent<Image>();
		image.sprite = UiSolidSprite.Get();
		image.color = color;
		TMP_Text tMP_Text = CreateLabel(rect, "Label", fontSize, TextAlignmentOptions.Center);
		SetAnchored(tMP_Text.rectTransform, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
		tMP_Text.rectTransform.offsetMin = Vector2.zero;
		tMP_Text.rectTransform.offsetMax = Vector2.zero;
		tMP_Text.text = text;
		Button component = gameObject.GetComponent<Button>();
		component.targetGraphic = image;
		return component;
	}
}
