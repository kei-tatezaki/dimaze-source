using System;
using UnityEngine;

/// <summary>
/// 体験版から本編のストアページ（ウィッシュリスト）へ飛ばす共通部品。
/// 死亡画面・タイトル・ポーズメニュー・体験版クリア画面の 4 か所から呼ぶ。
///
/// <para>
/// <b>出すかどうかの判定はここ一か所</b>（<see cref="IsAvailable"/>）。各画面はシンボルを直接見ない。
///   体験版 (Steam) … DIMAZE_DEMO                 → 出す
///   TGS 版 (展示)  … DIMAZE_DEMO + DIMAZE_TGS    → 出さない（外部誘導不可・筐体に Steam が無い）
///   製品版         … なし                        → 出さない
/// </para>
///
/// <para>
/// 開き方: Steamworks の SDK は入れていないので、ゲーム内オーバーレイは使えない。
///   Steam から起動されている（環境変数 SteamAppId / SteamGameId がある）→ <c>steam://store/4859690</c>
///     Steam クライアントのストアが開く。ブラウザと違ってログイン済みなので、そのままウィッシュリストに入れられる。
///   それ以外（エディタ・exe 直接起動）→ ブラウザで https のストアページ。
/// 開くのは<b>本編</b>（4859690）。体験版（5197610）のページではない。
/// </para>
/// </summary>
public static class WishlistPrompt
{
    /// <summary>本編の App ID。体験版（5197610）と間違えないこと。</summary>
    public const uint FullGameAppId = 4859690;

    public const string StoreUrl = "https://store.steampowered.com/app/4859690/DIMAZE/";
    const string SteamClientStoreUri = "steam://store/4859690";

    /// <summary>どの画面から押されたか。ログと将来の計測用。</summary>
    public const string PlacementDeath = "death";
    public const string PlacementTitle = "title";
    public const string PlacementPause = "pause";
    public const string PlacementClear = "clear";

    /// <summary>GameStrings のキー。</summary>
    public const string ButtonLabelKey = "wishlist.button";
    public const string DeathSubKey = "wishlist.sub.death";

    /// <summary>パッドの連打で Steam のストアを何枚も開かないための間隔（実時間）。</summary>
    const float ReopenCooldownSeconds = 1.5f;

    static float _lastOpenRealtime = -999f;

    /// <summary>この構成でウィッシュリストのボタンを出すか。体験版 (Steam) だけ true。</summary>
    // const にしないのは、呼び出し側で「到達しないコード」警告を出さないため。
    public static bool IsAvailable =>
#if DIMAZE_DEMO && !DIMAZE_TGS
        true;
#else
        false;
#endif

    /// <summary>ボタンを表示したとき（計測を足すならここに繋ぐ）。引数は placement。</summary>
    public static event Action<string> Shown;

    /// <summary>ボタンが押されたとき（計測を足すならここに繋ぐ）。引数は placement。</summary>
    public static event Action<string> Clicked;

    public static string ButtonLabel => GameStrings.Get(ButtonLabelKey);

    /// <summary>画面にボタンを出したことを知らせる。表示しない構成では何もしない。</summary>
    public static void NotifyShown(string placement)
    {
        if (!IsAvailable)
            return;

        Shown?.Invoke(placement);
    }

    /// <summary>本編のストアページを開く。表示しない構成で呼ばれても何もしない。</summary>
    public static void Open(string placement)
    {
        if (!IsAvailable)
            return;

        float now = Time.realtimeSinceStartup;
        if (now - _lastOpenRealtime < ReopenCooldownSeconds)
            return;
        _lastOpenRealtime = now;

        bool viaSteamClient = IsLaunchedFromSteam();
        string target = viaSteamClient ? SteamClientStoreUri : StoreUrl;

        Debug.Log($"[Wishlist] ストアを開きます placement={placement} steam={viaSteamClient} → {target}");
        Clicked?.Invoke(placement);

        Application.OpenURL(target);
    }

    /// <summary>
    /// Steam クライアントから起動されたか。Steam は起動したゲームに SteamAppId / SteamGameId を渡す。
    /// エディタでは常に false（ブラウザで確認できるように）。
    /// </summary>
    static bool IsLaunchedFromSteam()
    {
#if UNITY_EDITOR
        return false;
#else
        try
        {
            return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId"))
                || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamGameId"));
        }
        catch (Exception)
        {
            return false;
        }
#endif
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        _lastOpenRealtime = -999f;
        Shown = null;
        Clicked = null;
    }
}
