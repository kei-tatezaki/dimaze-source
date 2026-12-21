using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// F1 でゲーム中の UI をまとめて消す / 戻す（撮影・スクリーンショット用）。どのシーンでも、ビルドでも動く。
/// <para>
/// 消すもの：画面の UI キャンバス（HUD・ダメージ数字・調べる表示など）、敵の頭上バー（UI レイヤーをカメラから外す）、頭上の「!」。<br/>
/// 消さないもの：読み込み画面・カーソル・ドレインホールの画面演出・被弾時の画面の縁・ゲームオーバー。<br/>
/// メニュー（ポーズ・持ち物・設定・地図・店など）が開いている間と、プレイヤーがいない画面（タイトルなど）では一時的に全部出す。
/// </para>
/// </summary>
[DefaultExecutionOrder(10000)]
public sealed class GameplayUiHideToggle : MonoBehaviour
{
    public static bool IsHidden { get; private set; }

    /// <summary>F1 を押した結果が変わったとき（true = 消した）。</summary>
    public static event System.Action<bool> HiddenChanged;

    static GameplayUiHideToggle s_instance;

    /// <summary>名前がこれと同じ、またはこれを含むキャンバスは消さない。</summary>
    static readonly string[] KeepCanvasNameParts =
    {
        "SceneLoadOverlayCanvas", "CustomUiCursorCanvas", "DrainHoleAbsorbVignette", "AbsorbOverlayCanvas",
        "DamageEdge", "GameOverCanvas", "Fade", "Transition", "Loading", "FirstSpell_",
        "CinematicBars",   // 演出の黒帯・白い閃光（2026-11-05: 演出中に HUD を隠すと黒帯まで消えていた）
    };

    /// <summary>Main Canvas の中のメニュー。どれかが開いていたら隠すのを止める。</summary>
    static readonly string[] MenuPanelNames =
    {
        "MapOverlay", "BackPackPanel", "MenuPanel", "SettingsPanel", "BikePanel",
        "ShopFloorSelectPanel", "GuildUpgradeShopPanel", "PlayerStolenSkillSwapUI",
    };

    readonly List<Canvas> _hiddenCanvases = new();
    readonly List<Renderer> _hiddenRenderers = new();
    readonly List<Camera> _strippedCameras = new();
    bool _applied;

    GameObject _player;
    float _nextPlayerLookup;
    Transform _mainCanvas;
    readonly List<GameObject> _menuPanels = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        IsHidden = false;
        HiddenChanged = null;
        s_instance = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (s_instance != null)
            return;
        var go = new GameObject(nameof(GameplayUiHideToggle));
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<GameplayUiHideToggle>();
    }

    /// <summary>外から切り替える（デバッグ・撮影スクリプト用）。</summary>
    public static void SetHidden(bool hidden)
    {
        if (IsHidden == hidden)
            return;
        IsHidden = hidden;
        Debug.Log(hidden ? "[UI] F1：UI を消しました（もう一度 F1 で戻す）" : "[UI] F1：UI を戻しました");
        HiddenChanged?.Invoke(hidden);
    }

    void Update()
    {
        if (WasToggleKeyPressed())
            SetHidden(!IsHidden);
    }

    /// <summary>F1。キーボードが複数あっても拾う。新旧どちらの入力でも拾う（どちらか片方だけ届く環境があるため）。</summary>
    static bool WasToggleKeyPressed()
    {
        var devices = InputSystem.devices;
        for (int i = 0; i < devices.Count; i++)
        {
            if (devices[i] is Keyboard k && k.f1Key.wasPressedThisFrame)
                return true;
        }
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.F1))
            return true;
#endif
        return false;
    }

    void LateUpdate()
    {
        bool shouldHide = IsHidden && !ShouldSuspend();
        if (shouldHide)
            Apply();
        else if (_applied)
            Restore();
    }

    void OnDestroy()
    {
        if (_applied)
            Restore();
    }

    // ───────────────────────── いつ止めるか ─────────────────────────

    bool ShouldSuspend()
    {
        if (GameplayMenuPause.IsPaused || GameplayGuidePause.IsPaused || SystemMenuOverlay.IsMenuOpen)
            return true;

        if (_player == null && Time.unscaledTime >= _nextPlayerLookup)
        {
            _nextPlayerLookup = Time.unscaledTime + 0.5f;
            _player = GameObject.FindGameObjectWithTag("Player");
        }
        if (_player == null)
            return true;

        if (_mainCanvas == null)
        {
            _menuPanels.Clear();
            GameObject main = MainCanvasUtility.Find(includeInactive: true);
            if (main != null)
            {
                _mainCanvas = main.transform;
                foreach (string n in MenuPanelNames)
                {
                    Transform t = _mainCanvas.Find(n);
                    if (t != null)
                        _menuPanels.Add(t.gameObject);
                }
            }
        }
        for (int i = 0; i < _menuPanels.Count; i++)
        {
            if (_menuPanels[i] != null && _menuPanels[i].activeInHierarchy)
                return true;
        }
        return false;
    }

    // ───────────────────────── 消す / 戻す ─────────────────────────

    void Apply()
    {
        _applied = true;

        // 画面の UI と、UI レイヤー以外に置かれたワールドの UI
        int uiLayer = LayerMask.NameToLayer("UI");
        foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (c == null || !c.isRootCanvas || !c.enabled || IsKept(c.name))
                continue;
            if (c.renderMode == RenderMode.WorldSpace && c.gameObject.layer == uiLayer)
                continue; // カメラ側で消す
            c.enabled = false;
            if (!_hiddenCanvases.Contains(c))
                _hiddenCanvases.Add(c);
        }

        // 敵の頭上バー（UI レイヤー）は、カメラの描画対象から UI レイヤーを外す
        if (uiLayer >= 0)
        {
            int bit = 1 << uiLayer;
            foreach (Camera cam in Camera.allCameras)
            {
                if (cam == null || (cam.cullingMask & bit) == 0)
                    continue;
                cam.cullingMask &= ~bit;
                if (!_strippedCameras.Contains(cam))
                    _strippedCameras.Add(cam);
            }
        }

        // 頭上の「!」（ただの板ポリ）
        foreach (EnemyNoticeMark mark in FindObjectsByType<EnemyNoticeMark>(FindObjectsSortMode.None))
        {
            foreach (Renderer r in mark.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled)
                    continue;
                r.enabled = false;
                _hiddenRenderers.Add(r);
            }
        }
    }

    void Restore()
    {
        _applied = false;

        for (int i = 0; i < _hiddenCanvases.Count; i++)
        {
            if (_hiddenCanvases[i] != null)
                _hiddenCanvases[i].enabled = true;
        }
        _hiddenCanvases.Clear();

        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer >= 0)
        {
            int bit = 1 << uiLayer;
            for (int i = 0; i < _strippedCameras.Count; i++)
            {
                if (_strippedCameras[i] != null)
                    _strippedCameras[i].cullingMask |= bit;
            }
        }
        _strippedCameras.Clear();

        for (int i = 0; i < _hiddenRenderers.Count; i++)
        {
            if (_hiddenRenderers[i] != null)
                _hiddenRenderers[i].enabled = true;
        }
        _hiddenRenderers.Clear();
    }

    static bool IsKept(string canvasName)
    {
        if (canvasName.StartsWith("Video"))
            return true;
        for (int i = 0; i < KeepCanvasNameParts.Length; i++)
        {
            if (canvasName.Contains(KeepCanvasNameParts[i]))
                return true;
        }
        return false;
    }
}
