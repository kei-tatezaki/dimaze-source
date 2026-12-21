using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// プレイ／オーディオなどの実行時設定。プレイヤー制御などから参照する。
/// PlayerPrefs で永続化し、起動時にマスター音量を適用する。
/// </summary>
public static class GameSettings
{
    const string PrefsSprintMode = "GameSettings.SprintMode";
    const string PrefsMasterVolume = "GameSettings.MasterVolume";
    const string PrefsBgmVolume = "GameSettings.BgmVolume";
    const string PrefsSfxVolume = "GameSettings.SfxVolume";
    const string PrefsLookSensitivity = "GameSettings.LookSensitivity";
    const string PrefsMinimapZoom = "GameSettings.MinimapZoom";
    const string PrefsCastStanceCamera = "GameSettings.CastStanceCameraStrength";
    const string PrefsGameplayGuide = "GameSettings.GameplayGuide";
    const string PrefsGameplayGuideLegacy = "GameSettings.TgsTutorial";
    const string PrefsAllowEnemyChase = "GameSettings.AllowEnemyChaseAgainstPlayer";
    const string PrefsInteractionInputDevice = "GameSettings.InteractionInputDevice";
    const string PrefsLanguage = "GameSettings.Language";
    const string PrefsGameplayCameraMode = "GameSettings.GameplayCameraMode";
    /// <summary>enum 並び替え後も壊れないよう名前で保存する。</summary>
    const string PrefsGameplayCameraModeName = "GameSettings.GameplayCameraMode.Name";

    /// <summary>設定はタイトル専用にする場合 true（システムメニューから開けなくなる）。</summary>
    public static readonly bool SettingsOnlyOnTitle = false;

    public enum SprintMode
    {
        Hold = 0,
        Toggle = 1,
    }

    public enum InteractionInputDevice
    {
        Keyboard = 0,
        Gamepad = 1,
    }

    /// <summary>プレイ中のカメラ構図。ThirdPersonFollowCamera が参照する。</summary>
    public enum GameplayCameraMode
    {
        /// <summary>背後三人称（エルデンリング寄り）。</summary>
        BehindThirdPerson = 0,
        /// <summary>斜め上から見下ろす（現行ダンジョン俯瞰）。</summary>
        TopDown = 1,
    }

    static bool loaded;
    static SprintMode sprintMode;
    static InteractionInputDevice interactionInputDevice;
    static float masterVolume = DefaultMasterVolume;
    static float bgmVolume = DefaultBgmVolume;
    static float sfxVolume = DefaultSfxVolume;
    static float lookSensitivity = 1f;
    static float minimapZoom = 1f;
    static float castStanceCameraStrength = 1f;

    /// <summary>初期値。うるさすぎないよう BGM / SFX は控えめから始める。</summary>
    public const float DefaultMasterVolume = 0.8f;
    public const float DefaultBgmVolume = 0.6f;
    public const float DefaultSfxVolume = 0.7f;
    // ゲーム内チュートリアルは廃止済み。旧 PlayerPrefs が ON でも再有効化しない。
    static bool gameplayGuideEnabled;
    // 初回起動は英語。日本語を選んだ人だけ PlayerPrefs に残る。
    static GameLanguage language = GameLanguage.English;
    static GameplayCameraMode gameplayCameraMode = GameplayCameraMode.BehindThirdPerson;

    public const float LookSensitivityMin = 0.25f;
    public const float LookSensitivityMax = 2f;

    /// <summary>ミニマップの拡大率。1 = 標準（半径 56m）。大きいほど部屋が大きく描かれ、映る範囲は狭くなる。</summary>
    public const float MinimapZoomMin = 0.6f;
    public const float MinimapZoomMax = 2f;

    /// <summary>
    /// ON のときだけ敵がプレイヤーへ追跡する（直進・Nav・旧系 AI の接近など）。
    /// チュートリアル整備中は既定 OFF。再開するときは true にする。
    /// </summary>
    public static bool AllowEnemyChaseAgainstPlayer { get; set; }

    /// <summary>SetSprintMode で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<SprintMode> SprintModeChanged;

    /// <summary>SetInteractionInputDevice で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<InteractionInputDevice> InteractionInputDeviceChanged;

    /// <summary>SetMasterVolume で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<float> MasterVolumeChanged;

    /// <summary>SetBgmVolume で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<float> BgmVolumeChanged;

    /// <summary>SetSfxVolume で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<float> SfxVolumeChanged;

    /// <summary>SetLookSensitivity で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<float> LookSensitivityChanged;

    /// <summary>SetMinimapZoom で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<float> MinimapZoomChanged;

    /// <summary>SetLanguage で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<GameLanguage> LanguageChanged;

    /// <summary>SetGameplayCameraMode で値が変わったとき（同一値への設定では発火しない）。</summary>
    public static event Action<GameplayCameraMode> GameplayCameraModeChanged;

    /// <summary>
    /// ゲーム内ガイド（依頼説明・納金・ショップ・就寝など）の ON/OFF。
    /// タイトル画面の「チュートリアル」レッスン（<c>TutorialScene</c>）とは別物。
    /// </summary>
    public static event Action<bool> GameplayGuideEnabledChanged;

    /// <summary>後方互換。新規コードは <see cref="GameplayGuideEnabledChanged"/> を使う。</summary>
    public static event Action<bool> TgsTutorialEnabledChanged
    {
        add => GameplayGuideEnabledChanged += value;
        remove => GameplayGuideEnabledChanged -= value;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        EnsureLoaded();

        // パッド接続あり → Gamepad / なし → Keyboard（キーマウ）
        AutoDetectInputDevice();
        InputSystem.onDeviceChange += OnDeviceChange;
        LogConnectedInputDevices();
    }

    /// <summary>
    /// 起動時に接続中の入力デバイスを Player.log へ出す。
    /// PC によって「触っていないのにキャラが左前へ歩く」事例があり、
    /// 有力な原因は Input System が汎用 Joystick と認識した HID 機器（ハンコン・アケコン・一部の周辺機器ドライバ等）の
    /// 未入力スティックが (-1, +1)＝左上に張り付くこと。Joystick 系バインドは削除済みだが、
    /// 別の PC で再発したときに何が刺さっているかをログから追えるようにしておく。
    /// </summary>
    static void LogConnectedInputDevices()
    {
        var devices = InputSystem.devices;
        var sb = new System.Text.StringBuilder("[GameSettings] Input devices:");
        for (int i = 0; i < devices.Count; i++)
        {
            InputDevice device = devices[i];
            if (device == null)
                continue;
            sb.Append("\n  - ").Append(device.layout)
                .Append(" / ").Append(device.displayName)
                .Append(" / ").Append(device.description.interfaceName);
        }

        Debug.Log(sb.ToString());
    }

    /// <summary>
    /// 接続中のパッド有無だけで操作デバイスを決める。
    /// パッドが1つも無ければキーマウへ戻す。
    /// </summary>
    static void AutoDetectInputDevice()
    {
        if (HasConnectedGamepad())
            SetInteractionInputDevice(InteractionInputDevice.Gamepad);
        else
            SetInteractionInputDevice(InteractionInputDevice.Keyboard);
    }

    static bool HasConnectedGamepad()
    {
        var gamepads = Gamepad.all;
        for (int i = 0; i < gamepads.Count; i++)
        {
            Gamepad pad = gamepads[i];
            if (pad != null && pad.added)
                return true;
        }

        return false;
    }

    static void OnDeviceChange(InputDevice device, InputDeviceChange change)
    {
        if (device is not Gamepad)
            return;

        if (change == InputDeviceChange.Added
            || change == InputDeviceChange.Reconnected
            || change == InputDeviceChange.Removed
            || change == InputDeviceChange.Disconnected)
        {
            AutoDetectInputDevice();
        }
    }

    static void EnsureLoaded()
    {
        if (loaded)
            return;
        loaded = true;
        int sprintRaw = PlayerPrefs.GetInt(PrefsSprintMode, (int)SprintMode.Hold);
        // 0=Hold 以外のゴミ値からは長押しへ戻す（ずっと切り替えになるのを防ぐ）
        if (sprintRaw != (int)SprintMode.Hold && sprintRaw != (int)SprintMode.Toggle)
            sprintRaw = (int)SprintMode.Hold;
        sprintMode = (SprintMode)sprintRaw;
        int interactionRaw = PlayerPrefs.GetInt(PrefsInteractionInputDevice, (int)InteractionInputDevice.Keyboard);
        if (interactionRaw != (int)InteractionInputDevice.Keyboard && interactionRaw != (int)InteractionInputDevice.Gamepad)
            interactionRaw = (int)InteractionInputDevice.Keyboard;
        interactionInputDevice = (InteractionInputDevice)interactionRaw;
        masterVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefsMasterVolume, DefaultMasterVolume));
        bgmVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefsBgmVolume, DefaultBgmVolume));
        sfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefsSfxVolume, DefaultSfxVolume));
        // 1.0（100%）を標準とする。保存済みの明示値は起動時に書き換えない。
        lookSensitivity = PlayerPrefs.GetFloat(PrefsLookSensitivity, 1f);
        lookSensitivity = Mathf.Clamp(lookSensitivity, LookSensitivityMin, LookSensitivityMax);
        minimapZoom = Mathf.Clamp(PlayerPrefs.GetFloat(PrefsMinimapZoom, 1f), MinimapZoomMin, MinimapZoomMax);
        castStanceCameraStrength = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefsCastStanceCamera, 1f));
        // ゲーム内ガイドは常に ON。旧 PlayerPrefs キーは読まない（2026-11-18 本人の決定）。
        gameplayGuideEnabled = true;
        // 未設定のまま false だと TwinTap 追従・Nav 追跡・旧 EnemyAI がすべて止まる。既定は ON（0 を保存したときだけ OFF）。
        AllowEnemyChaseAgainstPlayer = PlayerPrefs.GetInt(PrefsAllowEnemyChase, 1) != 0;
        // 2026-11-18 夜: 初回起動（保存キーなし）だけ OS の言語に合わせる。保存済みの選択は上書きしない。
        int languageRaw = PlayerPrefs.GetInt(PrefsLanguage, (int)ResolveDefaultLanguage(Application.systemLanguage));
        language = languageRaw == (int)GameLanguage.Japanese ? GameLanguage.Japanese
            : languageRaw == (int)GameLanguage.Portuguese ? GameLanguage.Portuguese
            : GameLanguage.English;
        LoadGameplayCameraMode();
        ClearLegacyTutorialSkipPersistence();
        ApplyMasterVolume();
        ApplyBgmVolume();
        ApplySfxVolume();
    }

    /// <summary>初回起動の既定言語。日本語・ポルトガル語の OS はそのまま、それ以外は英語（2026-11-18 夜）。</summary>
    public static GameLanguage ResolveDefaultLanguage(SystemLanguage system)
    {
        switch (system)
        {
            case SystemLanguage.Japanese: return GameLanguage.Japanese;
            case SystemLanguage.Portuguese: return GameLanguage.Portuguese;
            default: return GameLanguage.English;
        }
    }

    static void LoadGameplayCameraMode()
    {
        // 俯瞰カメラは廃止し、背面三人称だけを使う。
        // 過去に TopDown を保存したままの環境が居るので、読み込み時に必ず上書きして戻す。
        gameplayCameraMode = GameplayCameraMode.BehindThirdPerson;
        PersistGameplayCameraMode();
    }

    static void PersistGameplayCameraMode()
    {
        PlayerPrefs.SetInt(PrefsGameplayCameraMode, (int)gameplayCameraMode);
        PlayerPrefs.SetString(
            PrefsGameplayCameraModeName,
            gameplayCameraMode == GameplayCameraMode.TopDown ? "TopDown" : "BehindThirdPerson");
        PlayerPrefs.Save();
    }

    /// <summary>旧バージョンの教學スキップ PlayerPrefs を削除する（保存は行わない）。</summary>
    public static void ClearLegacyTutorialSkipPersistence()
    {
        const string legacyKey = "GameSettings.TutorialSceneTeachingSkipped";
        if (!PlayerPrefs.HasKey(legacyKey))
            return;

        PlayerPrefs.DeleteKey(legacyKey);
        PlayerPrefs.Save();
    }

    /// <summary>敵のプレイヤー追従を許可するか。PlayerPrefs に保存する。</summary>
    public static void SetAllowEnemyChaseAgainstPlayer(bool allow)
    {
        EnsureLoaded();
        AllowEnemyChaseAgainstPlayer = allow;
        PlayerPrefs.SetInt(PrefsAllowEnemyChase, allow ? 1 : 0);
        PlayerPrefs.Save();
        EnemyChasePolicy.SetAllowAgainstPlayer(allow);
    }

    /// <summary>ゲーム内ガイド OFF 時（熟練プレイ／展示向け）。</summary>
    public static bool IsExperiencedPlayMode
    {
        get
        {
            EnsureLoaded();
            return !gameplayGuideEnabled;
        }
    }

    /// <summary>後方互換。</summary>
    public static bool IsTgsDebugPlayMode => IsExperiencedPlayMode;

    // チュートリアルは必ず出す（2026-11-18 本人の決定）。OFF にする手段は無い。
    // 自動テストで止めたいときは GameplayGuideDirector.DebugSuppressAll（エディタ／開発ビルドのみ）。
    public static bool GameplayGuideEnabled => true;

    /// <summary>後方互換。</summary>
    public static bool TgsTutorialEnabled => GameplayGuideEnabled;

    public static void SetGameplayGuideEnabled(bool enabled)
    {
        // 何もしない（常に ON。PlayerPrefs にも書かない）。呼び出し元の互換のためだけに残してある。
    }

    /// <summary>後方互換。</summary>
    public static void SetTgsTutorialEnabled(bool enabled) => SetGameplayGuideEnabled(enabled);

    public static SprintMode CurrentSprintMode
    {
        get
        {
            EnsureLoaded();
            return sprintMode;
        }
    }

    public static void SetSprintMode(SprintMode mode)
    {
        EnsureLoaded();
        if (sprintMode == mode)
            return;
        sprintMode = mode;
        PlayerPrefs.SetInt(PrefsSprintMode, (int)mode);
        PlayerPrefs.Save();
        SprintModeChanged?.Invoke(mode);
    }

    public static InteractionInputDevice CurrentInteractionInputDevice
    {
        get
        {
            EnsureLoaded();
            return interactionInputDevice;
        }
    }

    public static string GetInteractionKeyHint()
    {
        // キー設定で割り当てを変えたときに表示だけ古くならないよう、キーマウもパッドも「調べる」の実際の割り当てから引く。
        // パッドは、つないでいるパッドの刻印で出す（Xbox=B / PS=○）。
        bool pad = CurrentInteractionInputDevice == InteractionInputDevice.Gamepad;
        string glyphKey = ActionGlyph.ResolveGlyphKey("Player/Interact", pad, pad ? "B" : "E");
        return InputGlyphVisuals.ResolveDisplayText(glyphKey, pad);
    }

    public static void SetInteractionInputDevice(InteractionInputDevice device)
    {
        EnsureLoaded();
        if (interactionInputDevice == device)
            return;
        interactionInputDevice = device;
        PlayerPrefs.SetInt(PrefsInteractionInputDevice, (int)device);
        PlayerPrefs.Save();
        InteractionInputDeviceChanged?.Invoke(device);
    }

    /// <summary>
    /// キーマウ／パッドの区別はそのままで、パッドの表記（Xbox / PS）だけ変わったときに呼ぶ。
    /// 表示側は <see cref="InteractionInputDeviceChanged"/> で作り直しているので、同じ通知を流す。
    /// キーマウ表示中はパッドの刻印が画面に無いので流さない（パッドへ切り替わるときに流れる）。
    /// </summary>
    public static void NotifyInputGlyphsChanged()
    {
        EnsureLoaded();
        if (interactionInputDevice != InteractionInputDevice.Gamepad)
            return;

        InteractionInputDeviceChanged?.Invoke(interactionInputDevice);
    }

    public static float MasterVolume
    {
        get
        {
            EnsureLoaded();
            return masterVolume;
        }
    }

    public static void SetMasterVolume(float value01)
    {
        EnsureLoaded();
        float clamped = Mathf.Clamp01(value01);
        if (Mathf.Approximately(masterVolume, clamped))
            return;
        masterVolume = clamped;
        PlayerPrefs.SetFloat(PrefsMasterVolume, masterVolume);
        PlayerPrefs.Save();
        ApplyMasterVolume();
        MasterVolumeChanged?.Invoke(masterVolume);
    }

    /// <summary>BGM 音量（0〜1）。AudioMixer の BgmVol に dB で反映される。</summary>
    public static float BgmVolume
    {
        get
        {
            EnsureLoaded();
            return bgmVolume;
        }
    }

    public static void SetBgmVolume(float value01)
    {
        EnsureLoaded();
        float clamped = Mathf.Clamp01(value01);
        if (Mathf.Approximately(bgmVolume, clamped))
            return;
        bgmVolume = clamped;
        PlayerPrefs.SetFloat(PrefsBgmVolume, bgmVolume);
        PlayerPrefs.Save();
        ApplyBgmVolume();
        BgmVolumeChanged?.Invoke(bgmVolume);
    }

    /// <summary>効果音（SFX）音量（0〜1）。AudioMixer の SfxVol に dB で反映される。</summary>
    public static float SfxVolume
    {
        get
        {
            EnsureLoaded();
            return sfxVolume;
        }
    }

    public static void SetSfxVolume(float value01)
    {
        EnsureLoaded();
        float clamped = Mathf.Clamp01(value01);
        if (Mathf.Approximately(sfxVolume, clamped))
            return;
        sfxVolume = clamped;
        PlayerPrefs.SetFloat(PrefsSfxVolume, sfxVolume);
        PlayerPrefs.Save();
        ApplySfxVolume();
        SfxVolumeChanged?.Invoke(sfxVolume);
    }

    public static GameLanguage CurrentLanguage
    {
        get
        {
            EnsureLoaded();
            return language;
        }
    }

    public static void SetLanguage(GameLanguage value)
    {
        EnsureLoaded();
        if (language == value)
            return;

        language = value;
        PlayerPrefs.SetInt(PrefsLanguage, (int)value);
        PlayerPrefs.Save();
        LanguageChanged?.Invoke(value);
    }

    public static GameplayCameraMode CurrentGameplayCameraMode
    {
        get
        {
            EnsureLoaded();
            return gameplayCameraMode;
        }
    }

    /// <summary>
    /// 構図切替は廃止したので受け付けない。背面三人称で固定。
    /// enum と API を残してあるのは ThirdPersonFollowCamera 側の分岐を一度に消さないため。
    /// </summary>
    public static void SetGameplayCameraMode(GameplayCameraMode mode)
    {
        EnsureLoaded();
    }

    public static float LookSensitivity
    {
        get
        {
            EnsureLoaded();
            return lookSensitivity;
        }
    }

    public static void SetLookSensitivity(float multiplier)
    {
        EnsureLoaded();
        float clamped = Mathf.Clamp(multiplier, LookSensitivityMin, LookSensitivityMax);
        if (Mathf.Approximately(lookSensitivity, clamped))
            return;
        lookSensitivity = clamped;
        PlayerPrefs.SetFloat(PrefsLookSensitivity, lookSensitivity);
        PlayerPrefs.Save();
        LookSensitivityChanged?.Invoke(lookSensitivity);
    }

    public static float MinimapZoom
    {
        get
        {
            EnsureLoaded();
            return minimapZoom;
        }
    }

    public static void SetMinimapZoom(float zoom)
    {
        EnsureLoaded();
        float clamped = Mathf.Clamp(zoom, MinimapZoomMin, MinimapZoomMax);
        if (Mathf.Approximately(minimapZoom, clamped))
            return;
        minimapZoom = clamped;
        PlayerPrefs.SetFloat(PrefsMinimapZoom, minimapZoom);
        PlayerPrefs.Save();
        MinimapZoomChanged?.Invoke(minimapZoom);
    }

    /// <summary>
    /// 魔法を撃ったときの構えカメラ（右肩越しへ寄る）の強さ。0〜1、0 で寄らない。
    /// 酔いやすい人が弱められるように置いてある（<see cref="SpellCastStanceCamera"/>）。
    /// </summary>
    public static float CastStanceCameraStrength
    {
        get
        {
            EnsureLoaded();
            return castStanceCameraStrength;
        }
    }

    public static event Action<float> CastStanceCameraStrengthChanged;

    public static void SetCastStanceCameraStrength(float strength01)
    {
        EnsureLoaded();
        float clamped = Mathf.Clamp01(strength01);
        if (Mathf.Approximately(castStanceCameraStrength, clamped))
            return;
        castStanceCameraStrength = clamped;
        PlayerPrefs.SetFloat(PrefsCastStanceCamera, castStanceCameraStrength);
        PlayerPrefs.Save();
        CastStanceCameraStrengthChanged?.Invoke(castStanceCameraStrength);
    }

    /// <summary>
    /// マスターは AudioListener 側で掛ける。ミキサー未経由の AudioSource にも確実に効くため。
    /// BGM / SFX だけを AudioMixer のグループで下げる。
    /// </summary>
    static void ApplyMasterVolume()
    {
        AudioListener.volume = masterVolume;
    }

    static void ApplyBgmVolume() => GameAudioMixerService.SetVolume01(GameAudioMixerService.BgmParam, bgmVolume);

    // 絞られない SFX バスも同じスライダー配下。設定画面から見れば SFX は 1 つでいい。
    static void ApplySfxVolume()
    {
        GameAudioMixerService.SetVolume01(GameAudioMixerService.SfxParam, sfxVolume);
        GameAudioMixerService.SetVolume01(GameAudioMixerService.SfxNoDuckParam, sfxVolume);
    }

#if UNITY_EDITOR
    // Menu item to reset look sensitivity to the standard 100%.
    [UnityEditor.MenuItem("RogueAI/Settings/Reset Look Sensitivity to Default")] 
    public static void ResetLookSensitivityToDefault()
    {
        // 保存値を消して標準値へ戻す。
        PlayerPrefs.DeleteKey(PrefsLookSensitivity);
        SetLookSensitivity(1f);
        UnityEditor.EditorUtility.DisplayDialog("Reset Look Sensitivity", "Look sensitivity has been reset to the default 100%.", "OK");
    }
#endif
}
