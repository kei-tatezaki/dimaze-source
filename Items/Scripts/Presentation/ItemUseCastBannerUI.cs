using TMPro;
using UnityEngine;

public static class ItemUseCastBannerUI
{
	private static GameObject root;

	private static CanvasGroup canvasGroup;

	private static TMP_Text labelText;

	public static bool IsVisible
	{
		get
		{
			if (root != null && root.activeSelf && canvasGroup != null)
			{
				return canvasGroup.alpha > 0.01f;
			}
			return false;
		}
	}

	public static void Show(string message)
	{
		EnsureUi();
		if (!(root == null))
		{
			root.SetActive(value: true);
			if (canvasGroup != null)
			{
				canvasGroup.alpha = 1f;
				canvasGroup.blocksRaycasts = false;
				canvasGroup.interactable = false;
			}
			if (labelText != null)
			{
				labelText.text = message ?? string.Empty;
			}
		}
	}

	public static void Hide()
	{
		if (canvasGroup != null)
		{
			canvasGroup.alpha = 0f;
		}
		if (root != null)
		{
			root.SetActive(value: false);
		}
	}

	private static void EnsureUi()
	{
		if (!(root != null))
		{
			ItemUseCastBannerView view = BakedUiPrefab.Spawn<ItemUseCastBannerView>(null);
			if (view == null)
			{
				view = new GameObject("ItemUseCastBannerView", typeof(RectTransform)).AddComponent<ItemUseCastBannerView>();
				view.BakeLayout();
			}
			root = view.gameObject;
			root.name = "ItemUseCastBannerUI";
			Object.DontDestroyOnLoad(root);
			canvasGroup = view.canvasGroup;
			labelText = view.label;
			root.SetActive(value: false);
		}
	}
}
