using UnityEngine;

public static class SettingsPanelTheme
{
	public const float DimOverlayAlpha = 0.72f;

	public static readonly Color DimOverlay = new Color(0f, 0f, 0f, 0.72f);

	public static readonly Color DialogBackground = UiTheme.WithAlpha(UiTheme.Ink, 0.96f);

	public static readonly Color TabInactive = UiTheme.TextSub;

	public static readonly Color TabActive = UiTheme.BrassLight;

	public static readonly Color TabHover = UiTheme.TextStrong;

	public static readonly Color CloseButtonText = new Color(0.92f, 0.22f, 0.22f, 1f);

	public static readonly Color TabDivider = UiTheme.WithAlpha(UiTheme.BrassDim, 0.9f);

	public static readonly Color RowLabel = UiTheme.TextBody;

	public static readonly Color RowControlBg = UiTheme.WithAlpha(UiTheme.SurfaceLight, 0.9f);

	public static readonly Color RowControlSelected = UiTheme.BrassDeep;

	public const float DialogMarginLeft = 64f;

	public const float DialogMarginRight = 64f;

	public const float DialogMarginTop = 48f;

	public const float DialogMarginBottom = 48f;

	public const float TabBarHeight = 48f;

	public const float TabDividerHeight = 2f;

	public const float TabBarSpacing = 24f;

	public const float TabBarPaddingH = 24f;

	public const float TabStandardWidth = 200f;

	public const float TabWideWidth = 240f;

	public const float TabMinWidth = 200f;

	public const float BackButtonWidth = 160f;

	public const float TabFontSize = 24f;

	public const float TabLabelPaddingH = 12f;

	public const float RowHeight = 64f;

	public const float RowLabelFontSize = 24f;

	public const float RowControlFontSize = 20f;

	public const float ContentPaddingH = 56f;

	public const float ContentPaddingV = 28f;

	public const float RowSpacing = 16f;

	public const float SegmentSpacing = 8f;

	public const float SegmentButtonWidth = 152f;

	public const float SegmentButtonHeight = 48f;

	public const float SliderHeight = 44f;

	public const float ValueLabelWidth = 176f;

	public static float GetTabWidth(string tabName)
	{
		switch (tabName)
		{
		case "BackButton":
		case "CloseButton":
			return 160f;
		case "GeneralTabButton":
		case "PlayTabButton":
			return 200f;
		case "KeyMouseTabButton":
			return 240f;
		case "ControllerTabButton":
			return 240f;
		case "VideoTabButton":
			return 200f;
		case "AudioButton":
		case "AudioTabButton":
			return 200f;
		default:
			return 200f;
		}
	}

	public static string GetTabStringKey(string tabName)
	{
		switch (tabName)
		{
		case "BackButton":
			return "settings.back";
		case "GeneralTabButton":
		case "PlayTabButton":
			return "settings.general_tab";
		case "KeyMouseTabButton":
			return "settings.tab_keymouse";
		case "ControllerTabButton":
			return "settings.tab_controller";
		case "VideoTabButton":
			return "settings.video_tab";
		case "AudioButton":
		case "AudioTabButton":
			return "settings.audio_tab";
		default:
			return null;
		}
	}
}
