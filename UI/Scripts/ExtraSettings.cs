using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 設定画面に足した項目の保存と反映（2026-11-14 本人「他のゲームに比べて何が足りないかを分析して、片っ端からクオリティ上げて」）。
/// GameSettings（既存）は触らず、ここに足した物だけ置く。キーは "DIMAZE.Set.*"。
///
/// 画面: 表示モード・解像度・垂直同期・フレームレート上限・明るさ
/// 遊び: カメラの上下反転・画面の揺れ・コントローラーの振動・ダメージの数字
/// 音: ウィンドウが裏にある時は音を消す
///
/// 表示モードと解像度は「本人が一度でも選んだ時だけ」起動時に当てる（選んでいなければ Unity の前回の値のまま）。
/// </summary>
public static class ExtraSettings
{
    const string P = "DIMAZE.Set.";

    // ── 画面 ──
    public static readonly FullScreenMode[] DisplayModes = { FullScreenMode.FullScreenWindow, FullScreenMode.ExclusiveFullScreen, FullScreenMode.Windowed };
    public static readonly int[] FrameLimits = { 30, 60, 120, 144, 0 };   // 0 = 制限なし

    public static int DisplayModeIndex
    {
        get { int i = System.Array.IndexOf(DisplayModes, Screen.fullScreenMode); return i < 0 ? 0 : i; }
    }

    public static void SetDisplayMode(int index)
    {
        index = Mathf.Clamp(index, 0, DisplayModes.Length - 1);
        PlayerPrefs.SetInt(P + "DisplayMode", index);
        PlayerPrefs.Save();
        var r = CurrentResolution;
        Screen.SetResolution(r.x, r.y, DisplayModes[index]);
    }

    static List<Vector2Int> s_res;

    /// <summary>選べる解像度（重複を除いた 幅×高さ。小さい順）。</summary>
    public static List<Vector2Int> Resolutions
    {
        get
        {
            if (s_res != null) return s_res;
            s_res = new List<Vector2Int>();
            foreach (var r in Screen.resolutions)
            {
                var v = new Vector2Int(r.width, r.height);
                if (v.x < 1024 || v.y < 576 || s_res.Contains(v)) continue;
                s_res.Add(v);
            }
            if (s_res.Count == 0) s_res.Add(new Vector2Int(Screen.width, Screen.height));
            s_res.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            return s_res;
        }
    }

    public static Vector2Int CurrentResolution
    {
        get
        {
            // ウィンドウの時は窓の大きさ、全画面の時は今の解像度
            return new Vector2Int(Screen.width, Screen.height);
        }
    }

    public static int ResolutionIndex
    {
        get
        {
            var list = Resolutions; var cur = CurrentResolution;
            int best = 0; int bestD = int.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                int d = Mathf.Abs(list[i].x - cur.x) + Mathf.Abs(list[i].y - cur.y);
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }
    }

    public static void SetResolution(int index)
    {
        var list = Resolutions;
        index = Mathf.Clamp(index, 0, list.Count - 1);
        PlayerPrefs.SetInt(P + "ResW", list[index].x);
        PlayerPrefs.SetInt(P + "ResH", list[index].y);
        PlayerPrefs.Save();
        Screen.SetResolution(list[index].x, list[index].y, Screen.fullScreenMode);
    }

    /// <summary>確認で「元に戻す」を選んだ時（保存も前の値に戻す）。</summary>
    public static void RestoreDisplay(Vector2Int res, FullScreenMode mode)
    {
        PlayerPrefs.SetInt(P + "ResW", res.x);
        PlayerPrefs.SetInt(P + "ResH", res.y);
        PlayerPrefs.SetInt(P + "DisplayMode", Mathf.Max(0, System.Array.IndexOf(DisplayModes, mode)));
        PlayerPrefs.Save();
        Screen.SetResolution(res.x, res.y, mode);
    }

    public static bool VSync
    {
        get => PlayerPrefs.GetInt(P + "VSync", 0) != 0;
        set { PlayerPrefs.SetInt(P + "VSync", value ? 1 : 0); PlayerPrefs.Save(); ApplyFrame(); }
    }

    /// <summary>フレームレート上限の選択（<see cref="FrameLimits"/> の添字）。既定は制限なし（今までと同じ）。</summary>
    public static int FrameLimitIndex
    {
        get => Mathf.Clamp(PlayerPrefs.GetInt(P + "FrameLimit", FrameLimits.Length - 1), 0, FrameLimits.Length - 1);
        set { PlayerPrefs.SetInt(P + "FrameLimit", Mathf.Clamp(value, 0, FrameLimits.Length - 1)); PlayerPrefs.Save(); ApplyFrame(); }
    }

    static void ApplyFrame()
    {
        QualitySettings.vSyncCount = VSync ? 1 : 0;
        int f = FrameLimits[FrameLimitIndex];
        Application.targetFrameRate = VSync ? -1 : (f <= 0 ? -1 : f);
    }

    /// <summary>明るさ 0〜1（0.5 = 標準）。露出 -1〜+1 段に当てる。</summary>
    public static float Brightness
    {
        get => Mathf.Clamp01(PlayerPrefs.GetFloat(P + "Brightness", 0.5f));
        set { PlayerPrefs.SetFloat(P + "Brightness", Mathf.Clamp01(value)); ApplyBrightness(); }
    }

    static Volume s_brightVolume;
    static ColorAdjustments s_colorAdj;

    static void ApplyBrightness()
    {
        float ev = (Brightness - 0.5f) * 2f;
        if (Mathf.Abs(ev) < 0.01f && s_brightVolume == null) return;
        if (s_brightVolume == null)
        {
            var go = new GameObject("[ExtraSettings Brightness]");
            Object.DontDestroyOnLoad(go);
            s_brightVolume = go.AddComponent<Volume>();
            s_brightVolume.isGlobal = true;
            s_brightVolume.priority = 1000f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.DontSave;
            s_colorAdj = profile.Add<ColorAdjustments>(false);
            s_colorAdj.postExposure.overrideState = true;
            s_brightVolume.sharedProfile = profile;
        }
        s_colorAdj.postExposure.value = ev;
        s_brightVolume.weight = 1f;
    }

    // ── 遊び ──
    public static bool InvertLookY
    {
        get => PlayerPrefs.GetInt(P + "InvertY", 0) != 0;
        set { PlayerPrefs.SetInt(P + "InvertY", value ? 1 : 0); PlayerPrefs.Save(); }
    }

    /// <summary>画面の揺れ 0〜1（1 = 今まで通り）。<see cref="GameplayCameraShake"/> が掛ける。</summary>
    public static float ShakeScale
    {
        get => Mathf.Clamp01(PlayerPrefs.GetFloat(P + "Shake", 1f));
        set { PlayerPrefs.SetFloat(P + "Shake", Mathf.Clamp01(value)); }
    }

    /// <summary>コントローラーの振動 0〜1（0 = 切る）。<see cref="GamepadHaptics"/> が掛ける。</summary>
    public static float VibrationScale
    {
        get => Mathf.Clamp01(PlayerPrefs.GetFloat(P + "Vibration", 1f));
        set { PlayerPrefs.SetFloat(P + "Vibration", Mathf.Clamp01(value)); }
    }

    public static bool DamageNumbers
    {
        get => PlayerPrefs.GetInt(P + "DamageNumbers", 1) != 0;
        set { PlayerPrefs.SetInt(P + "DamageNumbers", value ? 1 : 0); PlayerPrefs.Save(); }
    }

    // ── 音 ──
    public static bool MuteInBackground
    {
        get => PlayerPrefs.GetInt(P + "MuteBg", 0) != 0;
        set { PlayerPrefs.SetInt(P + "MuteBg", value ? 1 : 0); PlayerPrefs.Save(); Runner.ApplyFocus(Application.isFocused); }
    }

    /// <summary>このタブの値を既定に戻す（0 一般・1 音・2 画面）。言語・操作・ガイドは戻さない。</summary>
    public static void ResetTab(int tab)
    {
        if (tab == 0)
        {
            // ResetLookSensitivityToDefault はエディタ専用（UNITY_EDITOR の中）なので、ビルドでは使えない
            GameSettings.SetLookSensitivity(1f);
            GameSettings.SetMinimapZoom(1f);
            InvertLookY = false; ShakeScale = 1f; VibrationScale = 1f; DamageNumbers = true;
            GameSettings.SetSprintMode(GameSettings.SprintMode.Hold);
        }
        else if (tab == 1)
        {
            MuteInBackground = false;
        }
        else if (tab == 2)
        {
            VSync = false; FrameLimitIndex = FrameLimits.Length - 1; Brightness = 0.5f;
        }
        PlayerPrefs.Save();
    }

    // ── 起動時に当てる ──
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        ApplyFrame();
        ApplyBrightness();
#if !UNITY_EDITOR
        if (PlayerPrefs.HasKey(P + "ResW") || PlayerPrefs.HasKey(P + "DisplayMode"))
        {
            int w = PlayerPrefs.GetInt(P + "ResW", Screen.width), h = PlayerPrefs.GetInt(P + "ResH", Screen.height);
            int m = Mathf.Clamp(PlayerPrefs.GetInt(P + "DisplayMode", DisplayModeIndex), 0, DisplayModes.Length - 1);
            Screen.SetResolution(w, h, DisplayModes[m]);
        }
#endif
        if (Runner.Instance == null)
        {
            var go = new GameObject("[ExtraSettings]");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<Runner>();
        }
    }

    /// <summary>ウィンドウが裏に回った・戻った時の消音。</summary>
    sealed class Runner : MonoBehaviour
    {
        public static Runner Instance;
        void Awake() => Instance = this;
        void OnApplicationFocus(bool focus) => ApplyFocus(focus);

        public static void ApplyFocus(bool focus)
        {
            AudioListener.volume = (!focus && MuteInBackground) ? 0f : GameSettings.MasterVolume;
        }
    }
}
