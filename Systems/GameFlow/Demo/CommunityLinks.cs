using System;
using UnityEngine;

public static class CommunityLinks
{
	public enum Kind
	{
		Feedback,
		X,
		YouTube,
		Discord,
		News,
		Store
	}

	public const string FeedbackUrl = "https://steamcommunity.com/app/4859690/discussions/1/";

	public const string XUrl = "https://x.com/kei_tate13102";

	public const string YouTubeUrl = "https://www.youtube.com/@tazarosu5656Fissy";

	public const string DiscordUrl = "https://discord.gg/EAUy5mdBek";

	public const string NewsUrl = "https://store.steampowered.com/news/app/4859690/view/705536726029829022";

	public const string StoreUrl = "https://store.steampowered.com/app/4859690/DIMAZE/";

	private const float ClickCooldownSeconds = 1.5f;

	private static float _lastOpenTime = -10f;

	public static bool IsAvailable => true;

	public static string GetUrl(Kind kind)
	{
		return kind switch
		{
			Kind.Feedback => "https://steamcommunity.com/app/4859690/discussions/1/", 
			Kind.X => "https://x.com/kei_tate13102", 
			Kind.YouTube => "https://www.youtube.com/@tazarosu5656Fissy", 
			Kind.Discord => "https://discord.gg/EAUy5mdBek", 
			Kind.News => "https://store.steampowered.com/news/app/4859690/view/705536726029829022", 
			Kind.Store => "https://store.steampowered.com/app/4859690/DIMAZE/", 
			_ => string.Empty, 
		};
	}

	public static bool HasUrl(Kind kind)
	{
		return !string.IsNullOrEmpty(GetUrl(kind));
	}

	public static string GetLabelKey(Kind kind)
	{
		return kind switch
		{
			Kind.Feedback => "community.feedback", 
			Kind.X => "community.x", 
			Kind.YouTube => "community.youtube", 
			Kind.Discord => "community.discord", 
			_ => string.Empty, 
		};
	}

	public static void Open(Kind kind)
	{
		if (IsAvailable && HasUrl(kind) && !(Time.unscaledTime - _lastOpenTime < 1.5f))
		{
			_lastOpenTime = Time.unscaledTime;
			string url = GetUrl(kind);
			if ((url.StartsWith("https://steamcommunity.com/") || url.StartsWith("https://store.steampowered.com/")) && IsLaunchedFromSteam())
			{
				url = "steam://openurl/" + url;
			}
			Debug.Log("[Community] リンクを開きます kind=" + kind.ToString() + " url=" + url);
			Application.OpenURL(url);
		}
	}

	private static bool IsLaunchedFromSteam()
	{
		if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId")))
		{
			return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamGameId"));
		}
		return true;
	}
}
