using System;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 設定画面に足した行・「画面」タブ・説明欄・確認・既定に戻す（2026-11-14 本人「他のゲームに比べて何が足りないかを分析して、片っ端からクオリティ上げて」）。
/// 行はプレハブの行（感度・言語）を写して作る。値の保存と反映は <see cref="ExtraSettings"/>。
/// </summary>
public sealed partial class SettingsPanelPolish
{
    Transform _rowTplSlider, _rowTplChoice, _holder;
    readonly List<PolishOptionRow> _rows = new List<PolishOptionRow>();
    Transform _videoPanel;
    Button _videoTab;
    TextMeshProUGUI _desc;
    RectTransform _reset;
    TextMeshProUGUI _resetLabel;
    float _flashUntil; string _flash;

    // 解像度・表示モードの確認（他のゲームの「この表示のままにしますか？ 15 秒で元に戻ります」）
    RectTransform _confirm; TextMeshProUGUI _confirmText; Button _confirmKeep, _confirmRevert;
    float _confirmUntil; Vector2Int _prevRes; FullScreenMode _prevMode;
    const float ConfirmSeconds = 15f;


    void BuildExtras()
    {
        var gen = PanelContent("GeneralPanel");
        var aud = PanelContent("AudioPanel");
        if (gen == null) { Warn("一般のタブの中身（GeneralPanel/Scroll View/Viewport/Content）が見つからない"); return; }
        _rowTplSlider = gen.Find("SettingRow_LookSensitivity");
        _rowTplChoice = gen.Find("SettingRow_Language");
        if (_rowTplSlider == null || _rowTplChoice == null) { Warn("写す元の行（SettingRow_LookSensitivity / SettingRow_Language）が見つからない"); return; }
        _holder = new GameObject("PolishTemplates", typeof(RectTransform)).transform;
        _holder.SetParent(transform, false);
        _holder.gameObject.SetActive(false);

        // ── 一般 ──
        AddChoice(gen, "SettingRow_InvertY",
            () => GameStrings.T("カメラの上下反転", "Invert Camera Y", "Inverter câmera (vertical)"),
            () => GameStrings.T("マウス・右スティックの上下を逆にする。", "Flip the vertical direction of the mouse and right stick.", "Inverte a direção vertical do mouse e do analógico direito."),
            OffOn, () => ExtraSettings.InvertLookY ? 1 : 0, i => ExtraSettings.InvertLookY = i == 1);
        AddChoice(gen, "SettingRow_SprintMode",
            () => GameStrings.T("ダッシュ", "Sprint", "Corrida"),
            () => GameStrings.T("押している間だけ走るか、押すたびに走る・歩くを切り替えるか。", "Run while held, or press once to toggle running.", "Correr enquanto segura, ou apertar uma vez para alternar."),
            () => new[] { GameStrings.T("押し続け", "Hold", "Segurar"), GameStrings.T("切り替え", "Toggle", "Alternar") },
            () => (int)GameSettings.CurrentSprintMode, i => GameSettings.SetSprintMode((GameSettings.SprintMode)i));
        AddSlider(gen, "SettingRow_Shake",
            () => GameStrings.T("画面の揺れ", "Screen Shake", "Tremor de tela"),
            () => GameStrings.T("被弾や着地で画面が揺れる強さ。酔いやすい人は下げてください。", "How hard the screen shakes on hits and landings. Lower it if you get motion sick.", "Intensidade do tremor ao levar golpes e aterrissar. Diminua se sentir enjoo."),
            () => ExtraSettings.ShakeScale, v => ExtraSettings.ShakeScale = v, Percent);
        AddSlider(gen, "SettingRow_Vibration",
            () => GameStrings.T("コントローラーの振動", "Controller Vibration", "Vibração do controle"),
            () => GameStrings.T("パッドの振動の強さ。0% で切れる。", "Gamepad rumble strength. 0% turns it off.", "Força da vibração do controle. 0% desliga."),
            () => ExtraSettings.VibrationScale, v => ExtraSettings.VibrationScale = v, v => v <= 0.001f ? GameStrings.T("オフ", "Off", "Desligado") : Percent(v));
        AddChoice(gen, "SettingRow_DamageNumbers",
            () => GameStrings.T("ダメージの数字", "Damage Numbers", "Números de dano"),
            () => GameStrings.T("敵に与えたダメージを数字で出す。", "Show the damage you deal as numbers.", "Mostra o dano causado em números."),
            HideShow, () => ExtraSettings.DamageNumbers ? 1 : 0, i => ExtraSettings.DamageNumbers = i == 1);
        // 「操作のガイド」の行は 2026-11-18 に廃止（チュートリアルは必ず出す。GameSettings.GameplayGuideEnabled 参照）。

        // ── 音 ──
        if (aud != null)
            AddChoice(aud, "SettingRow_MuteBackground",
                () => GameStrings.T("裏にある時は音を消す", "Mute When in Background", "Silenciar em segundo plano"),
                () => GameStrings.T("ほかのウィンドウを見ている間は音を止める。", "Silence the game while another window is focused.", "Silencia o jogo enquanto outra janela está em foco."),
                OffOn, () => ExtraSettings.MuteInBackground ? 1 : 0, i => ExtraSettings.MuteInBackground = i == 1);

        BuildVideoTab();
        BuildDescriptionAndReset();
        BuildConfirm();
    }

    /// <summary>プレハブの名前が変わって作れなかった時に黙らない（実行時に作る物は、元が変わると静かに消えるのがいちばん怖い）。</summary>
    void Warn(string what) => Debug.LogWarning("[SettingsPanelPolish] " + what + "。足した設定の行・画面タブは作らなかった（プレハブの名前が変わった？）", this);

    Transform PanelContent(string panel)
    {
        if (!_panels.TryGetValue(panel, out var p) || p == null) return null;
        return p.Find("Scroll View/Viewport/Content");
    }

    // ── 画面タブ ──
    void BuildVideoTab()
    {
        if (!_panels.TryGetValue("AudioPanel", out var audio) || audio == null) return;
        var audioTabT = _tabBar.Find("AudioButton") ?? _tabBar.Find("AudioTabButton");
        if (audioTabT == null || _content.Find("VideoPanel") != null) return;

        var vp = Instantiate(audio.gameObject, _holder);
        vp.name = "VideoPanel";
        var content = vp.transform.Find("Scroll View/Viewport/Content");
        if (content == null) { Destroy(vp); return; }
        for (int i = content.childCount - 1; i >= 0; i--) DestroyImmediate(content.GetChild(i).gameObject);
        vp.transform.SetParent(_content, false);
        vp.SetActive(false);
        _videoPanel = vp.transform;
        _panels["VideoPanel"] = _videoPanel;

        var tab = Instantiate(audioTabT.gameObject, _tabBar);
        tab.name = "VideoTabButton";
        tab.transform.SetAsLastSibling();   // Q/E・LB/RB の順（一般・音量・キーマウス・コントローラー・画面）と見た目の並びをそろえる
        var loc = tab.GetComponentInChildren<LocalizedText>(true);
        if (loc != null) loc.SetKey("settings.video_tab");
        _videoTab = tab.GetComponent<Button>();
        _videoTab.onClick = new Button.ButtonClickedEvent();
        var oldBar = tab.transform.Find("ActiveBar");
        if (oldBar != null) DestroyImmediate(oldBar.gameObject);
        _tabs.Add(_videoTab);
        AddBar(_videoTab);

        AddCycle(content, "SettingRow_DisplayMode",
            () => GameStrings.T("表示モード", "Display Mode", "Modo de exibição"),
            () => GameStrings.T("ボーダーレス: 画面いっぱいの窓（切り替えが速い）。フルスクリーン: 画面を占有。ウィンドウ: 窓で遊ぶ。", "Borderless: a full-screen window (fast to alt-tab). Fullscreen: exclusive. Windowed: play in a window.", "Sem bordas: janela em tela cheia (troca rápida). Tela cheia: exclusiva. Janela: jogar em janela."),
            () => new[] { GameStrings.T("ボーダーレス", "Borderless", "Sem bordas"), GameStrings.T("フルスクリーン", "Fullscreen", "Tela cheia"), GameStrings.T("ウィンドウ", "Windowed", "Janela") },
            () => ExtraSettings.DisplayModeIndex, i => { BeginConfirm(); ExtraSettings.SetDisplayMode(i); });
        AddCycle(content, "SettingRow_Resolution",
            () => GameStrings.T("解像度", "Resolution", "Resolução"),
            () => GameStrings.T("画面の大きさ。変えると、15 秒以内に「このまま」を押さなければ元に戻る。", "Screen size. If you don't press Keep within 15 seconds, it reverts.", "Tamanho da tela. Se você não confirmar em 15 segundos, volta ao anterior."),
            () => { var l = ExtraSettings.Resolutions; var a = new string[l.Count]; for (int i = 0; i < l.Count; i++) a[i] = l[i].x + " × " + l[i].y; return a; },
            () => ExtraSettings.ResolutionIndex, i => { BeginConfirm(); ExtraSettings.SetResolution(i); });
        AddChoice(content, "SettingRow_VSync",
            () => GameStrings.T("垂直同期", "V-Sync", "V-Sync"),
            () => GameStrings.T("画面の横に走る裂け目（ティアリング）を防ぐ。オンにするとフレームレート上限は効かない。", "Prevents screen tearing. When on, the frame rate cap is ignored.", "Evita o tearing da tela. Ligado, o limite de quadros é ignorado."),
            OffOn, () => ExtraSettings.VSync ? 1 : 0, i => ExtraSettings.VSync = i == 1);
        AddChoice(content, "SettingRow_FrameLimit",
            () => GameStrings.T("フレームレート上限", "Frame Rate Cap", "Limite de quadros"),
            () => GameStrings.T("1 秒に描く枚数の上限。下げるとパソコンが静かで涼しくなる。", "Maximum frames drawn per second. Lower it to keep your PC quiet and cool.", "Máximo de quadros por segundo. Diminua para deixar o PC mais silencioso e frio."),
            () => new[] { "30", "60", "120", "144", GameStrings.T("なし", "None", "Nenhum") },
            () => ExtraSettings.FrameLimitIndex, i => ExtraSettings.FrameLimitIndex = i);
        AddSlider(content, "SettingRow_Brightness",
            () => GameStrings.T("明るさ", "Brightness", "Brilho"),
            () => GameStrings.T("暗い所が見えにくい時に上げる。50% が標準。", "Raise it if dark areas are hard to see. 50% is the default.", "Aumente se as áreas escuras estiverem difíceis de ver. 50% é o padrão."),
            () => ExtraSettings.Brightness, v => ExtraSettings.Brightness = v,
            v => Mathf.Abs(v - 0.5f) < 0.01f ? GameStrings.T("50%（標準）", "50% (default)", "50% (padrão)") : Percent(v));

        // SettingsMenuPanel に「ビデオ」の枠がある（中身が無いので飛ばされていた）→ 入れて組み直す
        var mp = GetComponent<SettingsMenuPanel>();
        if (mp != null) mp.RegisterVideoTab(vp, _videoTab);
    }

    // ── 説明欄・既定に戻す ──
    void BuildDescriptionAndReset()
    {
        _desc = MakeText("PolishDescription", _dialog, UiTheme.FontBody, 19f, UiTheme.TextBody, TextAlignmentOptions.MidlineLeft);
        var dr = _desc.rectTransform;
        dr.anchorMin = new Vector2(0f, 0f); dr.anchorMax = new Vector2(1f, 0f); dr.pivot = new Vector2(0.5f, 0f);
        dr.offsetMin = new Vector2(56f, 14f); dr.offsetMax = new Vector2(-560f, 14f + FooterH - 20f);
        _desc.enableWordWrapping = true; _desc.overflowMode = TextOverflowModes.Ellipsis;
        _footer.alignment = TextAlignmentOptions.MidlineRight;
        var fr = _footer.rectTransform; fr.offsetMin = new Vector2(-520f + fr.offsetMin.x, fr.offsetMin.y);
        fr.anchorMin = new Vector2(1f, 0f); fr.anchorMax = new Vector2(1f, 0f); fr.pivot = new Vector2(1f, 0f);
        fr.anchoredPosition = new Vector2(-56f, 14f); fr.sizeDelta = new Vector2(520f, FooterH - 20f);

        if (_close == null) return;
        var go = Instantiate(_close.gameObject, _dialog);
        go.name = "PolishResetButton";
        foreach (var c in go.GetComponents<SettingsPanelCloseButtonUI>()) DestroyImmediate(c);
        foreach (var l in go.GetComponentsInChildren<LocalizedText>(true)) DestroyImmediate(l);
        var b = go.GetComponent<Button>();
        b.onClick = new Button.ButtonClickedEvent();
        b.onClick.AddListener(OnResetClicked);
        _reset = go.transform as RectTransform;
        _resetLabel = go.GetComponentInChildren<TextMeshProUGUI>(true);
        if (_resetLabel != null) { _resetLabel.fontSize = 20f; _resetLabel.color = UiTheme.TextSub; }
    }

    void OnResetClicked()
    {
        int tab = ActiveTabName == "GeneralPanel" ? 0 : ActiveTabName == "AudioPanel" ? 1 : ActiveTabName == "VideoPanel" ? 2 : -1;
        if (tab < 0) return;
        ExtraSettings.ResetTab(tab);
        _flash = GameStrings.T("このタブを既定に戻しました（言語・操作・ガイドはそのまま）", "This tab was reset to defaults (language, input and hints unchanged)", "Esta aba voltou ao padrão (idioma, controle e dicas mantidos)");
        _flashUntil = Time.unscaledTime + 3f;
    }

    // ── 確認 ──
    void BuildConfirm()
    {
        var bg = new GameObject("PolishConfirm", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        bg.transform.SetParent(_dialog, false);
        bg.color = new Color(0.05f, 0.04f, 0.03f, 0.97f);
        _confirm = bg.rectTransform;
        _confirm.anchorMin = _confirm.anchorMax = new Vector2(0.5f, 0.5f);
        _confirm.sizeDelta = new Vector2(720f, 230f);
        var ol = bg.gameObject.AddComponent<Outline>(); ol.effectColor = UiTheme.BrassDim; ol.effectDistance = new Vector2(2f, -2f);
        _confirmText = MakeText("Text", _confirm, UiTheme.FontBody, 24f, UiTheme.TextStrong, TextAlignmentOptions.Center);
        _confirmText.enableWordWrapping = true;
        var tr = _confirmText.rectTransform; tr.anchorMin = new Vector2(0f, 0.4f); tr.anchorMax = new Vector2(1f, 1f); tr.offsetMin = new Vector2(30f, 0f); tr.offsetMax = new Vector2(-30f, -20f);
        var tplBtn = _rowTplChoice.Find("SegmentGroup")?.GetChild(0);
        if (tplBtn == null) return;
        _confirmKeep = MakeButton(tplBtn, _confirm, new Vector2(-130f, -62f), () => EndConfirm(true));
        _confirmRevert = MakeButton(tplBtn, _confirm, new Vector2(130f, -62f), () => EndConfirm(false));
        _confirm.gameObject.SetActive(false);
    }

    Button MakeButton(Transform tpl, Transform parent, Vector2 pos, Action onClick)
    {
        var go = Instantiate(tpl.gameObject, parent);
        foreach (var l in go.GetComponentsInChildren<LocalizedText>(true)) DestroyImmediate(l);
        var rt = go.transform as RectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f); rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(220f, 52f);
        var le = go.GetComponent<LayoutElement>(); if (le != null) le.ignoreLayout = true;
        var b = go.GetComponent<Button>();
        b.onClick = new Button.ButtonClickedEvent();
        b.onClick.AddListener(() => onClick());
        b.transition = Selectable.Transition.None;
        if (b.targetGraphic != null) b.targetGraphic.canvasRenderer.SetColor(Color.white);
        return b;
    }

    void BeginConfirm()
    {
        if (_confirm == null) return;
        if (!_confirm.gameObject.activeSelf) { _prevRes = ExtraSettings.CurrentResolution; _prevMode = Screen.fullScreenMode; }
        _confirmUntil = Time.unscaledTime + ConfirmSeconds;
        _confirm.SetAsLastSibling();
        _confirm.gameObject.SetActive(true);
        if (EventSystem.current != null && _confirmKeep != null) EventSystem.current.SetSelectedGameObject(_confirmKeep.gameObject);
    }

    void EndConfirm(bool keep)
    {
        if (_confirm == null || !_confirm.gameObject.activeSelf) return;
        _confirm.gameObject.SetActive(false);
        if (!keep) ExtraSettings.RestoreDisplay(_prevRes, _prevMode);
    }

    // ── 毎フレーム ──
    string ActiveTabName
    {
        get
        {
            foreach (var kv in _panels) if (kv.Value != null && kv.Value.gameObject.activeSelf) return kv.Key;
            return "";
        }
    }

    void TickExtras()
    {
        string active = ActiveTabName;

        // 確認の数え
        if (_confirm != null && _confirm.gameObject.activeSelf)
        {
            float left = _confirmUntil - Time.unscaledTime;
            if (left <= 0f) EndConfirm(false);
            else
            {
                _confirmText.text = GameStrings.T("この表示のままにしますか？\n<size=80%><color=#BAAD9C>{0} 秒で元に戻ります</color></size>",
                    "Keep these display settings?\n<size=80%><color=#BAAD9C>Reverting in {0} s</color></size>",
                    "Manter estas configurações de tela?\n<size=80%><color=#BAAD9C>Voltando em {0} s</color></size>").Replace("{0}", Mathf.CeilToInt(left).ToString());
                SetButtonLook(_confirmKeep, GameStrings.T("このまま", "Keep", "Manter"), true);
                SetButtonLook(_confirmRevert, GameStrings.T("元に戻す", "Revert", "Desfazer"), false);
            }
        }

        // キーボードの Q / E でタブ（パッドの LB / RB と同じ。キーを替えている最中は動かさない）
        var kb = Keyboard.current;
        if (kb != null && (kb.qKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame) && !InputRebindRow.AnyListening && (_confirm == null || !_confirm.gameObject.activeSelf))
        {
            var mp = GetComponent<SettingsMenuPanel>();
            if (mp != null) { if (kb.qKey.wasPressedThisFrame) mp.ShowPreviousTab(); else mp.ShowNextTab(); }
        }

        // 既定に戻す（一般・音量・画面だけ。キー設定のタブには元からある）
        bool canReset = active == "GeneralPanel" || active == "AudioPanel" || active == "VideoPanel";
        if (_reset != null)
        {
            _reset.gameObject.SetActive(canReset);
            _reset.anchorMin = _reset.anchorMax = new Vector2(1f, 1f); _reset.pivot = new Vector2(1f, 0.5f);
            _reset.anchoredPosition = new Vector2(-40f - 160f - 14f, -HeaderH * 0.5f - 4f); _reset.sizeDelta = new Vector2(190f, 48f);
            var ri = _reset.GetComponent<Image>(); if (ri != null) ri.color = UiTheme.WithAlpha(UiTheme.SurfaceLight, 0.35f);
            if (_resetLabel != null) { _resetLabel.text = GameStrings.T("既定に戻す", "Reset Tab", "Restaurar aba"); _resetLabel.color = Hovered(_reset.GetComponent<Button>()) ? UiTheme.TextStrong : UiTheme.TextSub; }
        }

        // 説明欄: マウスが乗っている行 → パッドで選んでいる行
        if (_desc != null)
        {
            string d = Time.unscaledTime < _flashUntil ? "<color=#73E673>" + _flash + "</color>" : DescribeHovered();
            _desc.text = d;
        }
    }

    static void SetButtonLook(Button b, string text, bool primary)
    {
        if (b == null) return;
        var img = b.targetGraphic as Image;
        bool hot = Hovered(b);
        if (img != null) img.color = primary ? (hot ? UiTheme.BrassLight : UiTheme.Brass) : (hot ? new Color(0.3f, 0.26f, 0.22f, 1f) : UiTheme.SurfaceLight);
        var t = b.GetComponentInChildren<TMP_Text>(true);
        if (t != null) { t.text = text; t.color = primary ? UiTheme.TextOnBrass : UiTheme.TextBody; }
    }

    string DescribeHovered()
    {
        Transform row = null;
        var m = Mouse.current;
        if (m != null)
        {
            var pos = m.position.ReadValue();
            foreach (var kv in _panels)
            {
                if (kv.Value == null || !kv.Value.gameObject.activeSelf) continue;
                var content = kv.Value.Find("Scroll View/Viewport/Content");
                if (content == null) continue;
                foreach (Transform r in content)
                {
                    if (!r.gameObject.activeInHierarchy || !r.name.StartsWith("SettingRow")) continue;
                    if (RectTransformUtility.RectangleContainsScreenPoint((RectTransform)r, pos, null)) { row = r; break; }
                }
            }
        }
        if (row == null && EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null)
        {
            var t = EventSystem.current.currentSelectedGameObject.transform;
            while (t != null && !t.name.StartsWith("SettingRow")) t = t.parent;
            row = t;
        }
        if (row == null) return "";
        var pr = row.GetComponent<PolishOptionRow>();
        if (pr != null) return pr.Description != null ? pr.Description() : "";
        return DescribeBuiltIn(row.name);
    }

    static string DescribeBuiltIn(string row)
    {
        switch (row)
        {
            case "SettingRow_LookSensitivity": return GameStrings.T("カメラを回す速さ（マウス・右スティック）。", "How fast the camera turns (mouse and right stick).", "Velocidade com que a câmera gira (mouse e analógico direito).");
            case "SettingRow_MinimapZoom": return GameStrings.T("右上の地図の拡大。大きいほど近くが細かく見える。", "Zoom of the map in the top right. Higher shows the area around you in more detail.", "Zoom do mapa no canto superior direito. Maior mostra os arredores com mais detalhe.");
            case "SettingRow_Language": return GameStrings.T("表示する言語。すぐ切り替わる。", "Display language. Changes immediately.", "Idioma exibido. Muda na hora.");
            case "SettingRow_Interaction": return GameStrings.T("画面に出すボタンの絵をキーボード用にするか、パッド用にするか。", "Whether on-screen button prompts show keyboard or gamepad buttons.", "Se os botões na tela mostram teclado ou controle.");
            case "SettingRow_MasterVolume": return GameStrings.T("全体の音量。", "Overall volume.", "Volume geral.");
            case "SettingRow_BgmVolume": return GameStrings.T("音楽の音量。", "Music volume.", "Volume da música.");
            case "SettingRow_SfxVolume": return GameStrings.T("効果音の音量（攻撃・足音・魔法など）。", "Sound effects volume (attacks, footsteps, magic).", "Volume dos efeitos sonoros (ataques, passos, magia).");
        }
        if (row.StartsWith("SettingRow_")) return GameStrings.T("押して、割り当てたいキー（ボタン）を押す。", "Select it, then press the key (button) you want to assign.", "Selecione e pressione a tecla (botão) que deseja atribuir.");
        return "";
    }

    // ── 行を作る ──
    static string[] OffOn() => new[] { GameStrings.T("オフ", "Off", "Desligado"), GameStrings.T("オン", "On", "Ligado") };
    static string[] HideShow() => new[] { GameStrings.T("出さない", "Hide", "Ocultar"), GameStrings.T("出す", "Show", "Mostrar") };
    static string Percent(float v) => Mathf.RoundToInt(v * 100f) + "%";

    GameObject CloneRow(Transform tpl, Transform parent, string name)
    {
        var go = Instantiate(tpl.gameObject, _holder);   // 隠した入れ物の中で写す（行の部品の Awake が走らないように）
        go.name = name;
        foreach (var c in go.GetComponents<MonoBehaviour>())
        {
            if (c is GameSettingsSliderUI || c is LanguageSettingsUI || c is InteractionDeviceSettingsUI || c is SprintModeSettingsUI)
                DestroyImmediate(c);
        }
        foreach (var l in go.GetComponentsInChildren<LocalizedText>(true)) DestroyImmediate(l);
        go.transform.SetParent(parent, false);
        go.transform.SetAsLastSibling();
        return go;
    }

    void AddChoice(Transform parent, string name, Func<string> label, Func<string> desc, Func<string[]> options, Func<int> get, Action<int> set)
        => AddOptionRow(parent, name, label, desc, options, get, set, false);

    void AddCycle(Transform parent, string name, Func<string> label, Func<string> desc, Func<string[]> options, Func<int> get, Action<int> set)
        => AddOptionRow(parent, name, label, desc, options, get, set, true);

    void AddOptionRow(Transform parent, string name, Func<string> label, Func<string> desc, Func<string[]> options, Func<int> get, Action<int> set, bool cycle)
    {
        if (parent == null || parent.Find(name) != null) return;
        var go = CloneRow(_rowTplChoice, parent, name);
        var group = go.transform.Find("SegmentGroup");
        if (group == null) return;
        var tpl = group.GetChild(0);
        for (int i = group.childCount - 1; i >= 1; i--) DestroyImmediate(group.GetChild(i).gameObject);
        var row = go.AddComponent<PolishOptionRow>();
        row.Setup(label, desc, go.transform.Find("Label")?.GetComponent<TMP_Text>());
        row.SetupOptions(group, tpl, options, get, set, cycle);
        _rows.Add(row);
    }

    void AddSlider(Transform parent, string name, Func<string> label, Func<string> desc, Func<float> get, Action<float> set, Func<float, string> fmt)
    {
        if (parent == null || parent.Find(name) != null) return;
        var go = CloneRow(_rowTplSlider, parent, name);
        var slider = go.GetComponentInChildren<Slider>(true);
        var labelT = go.transform.Find(_rowTplSlider.GetChild(0).name)?.GetComponent<TMP_Text>();
        var value = go.transform.Find("ValueLabel")?.GetComponent<TMP_Text>();
        var row = go.AddComponent<PolishOptionRow>();
        row.Setup(label, desc, labelT);
        row.SetupSlider(slider, value, get, set, fmt);
        _rows.Add(row);
    }
}

public sealed partial class SettingsPanelPolish
{
    /// <summary>
    /// 自動で作った物の点検（設定画面を開いた状態で呼ぶ）。実行時に写して作る仕組みは、元のプレハブが変わると黙って壊れるので、
    /// 「タブが全部切り替わる・足した行が全部効く・3 言語で字がはみ出さない」を数で確かめる。
    /// 表示モード・解像度・言語・ガイドは触らない（画面が変わる／本人の設定を変える）。
    /// </summary>
    public static string SelfCheck()
    {
        var sb = new System.Text.StringBuilder();
        int fail = 0;
        void Check(bool ok, string what) { sb.AppendLine((ok ? "OK  " : "NG  ") + what); if (!ok) fail++; }

        var pol = FindFirstObjectByType<SettingsPanelPolish>();
        var mp = pol != null ? pol.GetComponent<SettingsMenuPanel>() : null;
        Check(pol != null && pol._built, "設定画面が開いていて、整え終わっている");
        if (pol == null || !pol._built || mp == null) return sb.ToString();

        // タブ
        var shows = new (string panel, System.Action show)[] { ("GeneralPanel", mp.ShowGeneralPanel), ("AudioPanel", mp.ShowAudioPanel), ("KeyMousePanel", mp.ShowKeyMousePanel), ("ControllerPanel", mp.ShowControllerPanel), ("VideoPanel", mp.ShowVideoPanel) };
        foreach (var (panel, show) in shows)
        {
            show();
            Check(pol.ActiveTabName == panel, "タブ「" + panel + "」に切り替わる（今 " + pol.ActiveTabName + "）");
        }
        Check(pol._tabs.Count == 5, "タブが 5 つ（" + pol._tabs.Count + "）");
        mp.ShowGeneralPanel();

        // 足した行が効く（選択肢を全部押して、値が付いてくるか。終わったら戻す）
        var skip = new HashSet<string> { "SettingRow_DisplayMode", "SettingRow_Resolution", "SettingRow_Guide" };
        foreach (var r in pol._rows)
        {
            if (r == null || skip.Contains(r.name)) continue;
            if (r.IsSlider)
            {
                float before = r.GetValue();
                r.SetValueForTest(0.3f);
                bool ok = Mathf.Abs(r.GetValue() - 0.3f) < 0.01f;
                r.SetValueForTest(before);
                Check(ok && Mathf.Abs(r.GetValue() - before) < 0.01f, r.name + ": つまみが値に効いて、戻せる");
            }
            else
            {
                int before = r.ActiveOptionIndex; bool ok = true;
                for (int i = 0; i < r.OptionCount; i++) { r.SelectOption(i); if (r.ActiveOptionIndex != i) ok = false; }
                r.SelectOption(before);
                Check(ok && r.ActiveOptionIndex == before, r.name + ": " + r.OptionCount + " 択が全部効いて、戻せる");
            }
        }

        // 3 言語で字がはみ出さない・説明が空でない
        var lang0 = GameSettings.CurrentLanguage;
        foreach (var lang in new[] { GameLanguage.Japanese, GameLanguage.English, GameLanguage.Portuguese })
        {
            GameSettings.SetLanguage(lang);
            int over = 0, emptyDesc = 0; var overNames = new List<string>();
            foreach (var r in pol._rows)
            {
                if (r == null) continue;
                r.ForceRefresh();
                if (string.IsNullOrEmpty(r.Description?.Invoke())) emptyDesc++;
                foreach (var t in r.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (!t.gameObject.activeInHierarchy && t.transform.parent != null && !t.transform.parent.gameObject.activeInHierarchy) { }
                    float need = t.GetPreferredValues(t.text).x, have = t.rectTransform.rect.width;
                    if (have > 1f && need > have + 2f && !t.enableAutoSizing) { over++; overNames.Add(r.name + "/" + t.name + "「" + t.text + "」" + Mathf.RoundToInt(need) + ">" + Mathf.RoundToInt(have)); }
                }
            }
            Check(over == 0, lang + ": 足した行の字がはみ出さない" + (over > 0 ? "（" + string.Join("、", overNames) + "）" : ""));
            Check(emptyDesc == 0, lang + ": 説明が全部ある（空 " + emptyDesc + "）");
            var pt = pol.transform.GetComponentsInChildren<Button>(true);
            foreach (var b in pt) if (b.name == "PortugueseButton") Check(b.GetComponentInChildren<TMP_Text>(true).text == "Português (BR)", lang + ": ポルトガル語のボタンの字（" + b.GetComponentInChildren<TMP_Text>(true).text + "）");
        }
        GameSettings.SetLanguage(lang0);
        sb.Insert(0, "[設定画面の点検] 失敗 " + fail + " 件\n");
        return sb.ToString();
    }
}

/// <summary>設定画面に足した 1 行（選ぶ・回す・つまみ）。パッドの左右は <see cref="SettingsRowNav"/> から来る。</summary>
public sealed class PolishOptionRow : MonoBehaviour, ISettingsOptionRow
{
    Func<string> _label; public Func<string> Description; TMP_Text _labelText;
    // 選ぶ・回す
    Func<string[]> _options; Func<int> _get; Action<int> _set; bool _cycle;
    readonly List<Button> _buttons = new List<Button>();
    TMP_Text _cycleText;
    // つまみ
    Slider _slider; TMP_Text _value; Func<float> _getF; Action<float> _setF; Func<float, string> _fmt;

    public bool IsSlider => _slider != null;
    public float GetValue() => _getF != null ? _getF() : 0f;
    public void SetValueForTest(float v) { if (_slider != null) _slider.value = v; }
    public void ForceRefresh() => LateUpdate();

    public void Setup(Func<string> label, Func<string> desc, TMP_Text labelText) { _label = label; Description = desc; _labelText = labelText; }

    public void SetupOptions(Transform group, Transform tpl, Func<string[]> options, Func<int> get, Action<int> set, bool cycle)
    {
        _options = options; _get = get; _set = set; _cycle = cycle;
        var gle = group.GetComponent<LayoutElement>();
        var hl = group.GetComponent<HorizontalLayoutGroup>();
        if (hl != null) { hl.childControlWidth = true; hl.childForceExpandWidth = false; }
        if (cycle)
        {
            // ◀ 値 ▶（選択肢が多い・字が長い物）
            var prev = Make(group, tpl, "Prev", 56f, () => Step(-1));
            var mid = Make(group, tpl, "Value", 300f, () => Step(1));
            var next = Make(group, tpl, "Next", 56f, () => Step(1));
            _cycleText = mid.GetComponentInChildren<TMP_Text>(true);
            prev.GetComponentInChildren<TMP_Text>(true).text = "◀";
            next.GetComponentInChildren<TMP_Text>(true).text = "▶";
            if (gle != null) gle.preferredWidth = 56f + 300f + 56f + 16f;
        }
        else
        {
            int n = options().Length;
            for (int i = 0; i < n; i++) { int k = i; Make(group, tpl, "Option" + i, n >= 5 ? 112f : 152f, () => Select(k)); }
            if (gle != null) gle.preferredWidth = n * (n >= 5 ? 112f : 152f) + (n - 1) * 8f;
        }
        DestroyImmediate(tpl.gameObject);
    }

    Button Make(Transform group, Transform tpl, string name, float width, Action onClick)
    {
        var go = Instantiate(tpl.gameObject, group);
        go.name = name;
        var le = go.GetComponentOrNull<LayoutElement>() ?? go.AddComponent<LayoutElement>();
        le.preferredWidth = width; le.minWidth = width; le.flexibleWidth = 0f;
        var rt = (RectTransform)go.transform; rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);
        var b = go.GetComponent<Button>();
        b.onClick = new Button.ButtonClickedEvent();
        b.onClick.AddListener(() => onClick());
        b.transition = Selectable.Transition.None;
        b.navigation = new Navigation { mode = Navigation.Mode.None };
        if (b.targetGraphic != null) b.targetGraphic.canvasRenderer.SetColor(Color.white);
        _buttons.Add(b);
        return b;
    }

    public void SetupSlider(Slider slider, TMP_Text value, Func<float> get, Action<float> set, Func<float, string> fmt)
    {
        _slider = slider; _value = value; _getF = get; _setF = set; _fmt = fmt;
        if (_slider == null) return;
        _slider.onValueChanged = new Slider.SliderEvent();
        _slider.minValue = 0f; _slider.maxValue = 1f; _slider.wholeNumbers = false;
        _slider.SetValueWithoutNotify(get());
        _slider.onValueChanged.AddListener(v => _setF(v));
    }

    // 選択肢の字は言語が変わった時だけ作り直す（毎フレーム配列を作っていた）
    string[] _optCache; GameLanguage _optLang = (GameLanguage)(-1);
    string[] Options()
    {
        if (_optCache == null || _optLang != GameSettings.CurrentLanguage) { _optCache = _options(); _optLang = GameSettings.CurrentLanguage; }
        return _optCache;
    }

    void Select(int i) { _set(i); }
    void Step(int d) { int n = Options().Length; if (n == 0) return; _set(((_get() + d) % n + n) % n); }

    // パッドの左右（SettingsRowNav）。つまみの行は SettingsRowNav がつまみを直に動かすので 0
    public int OptionCount => _slider != null ? 0 : (_options != null ? Options().Length : 0);
    public int ActiveOptionIndex => _get != null ? _get() : 0;
    public void SelectOption(int index) { if (_set != null) _set(Mathf.Clamp(index, 0, OptionCount - 1)); }

    void LateUpdate()
    {
        if (_labelText != null && _label != null) _labelText.text = _label();
        if (_slider != null)
        {
            float v = _getF();
            if (Mathf.Abs(_slider.value - v) > 0.0005f) _slider.SetValueWithoutNotify(v);
            if (_value != null) _value.text = _fmt != null ? _fmt(v) : Mathf.RoundToInt(v * 100f) + "%";
            return;
        }
        if (_options == null) return;
        var opts = Options(); int cur = _get();
        if (_cycle)
        {
            if (_cycleText != null) _cycleText.text = cur >= 0 && cur < opts.Length ? opts[cur] : "";
            foreach (var b in _buttons) Paint(b, false);
            return;
        }
        for (int i = 0; i < _buttons.Count; i++)
        {
            var t = _buttons[i].GetComponentInChildren<TMP_Text>(true);
            if (t != null && i < opts.Length) t.text = opts[i];
            Paint(_buttons[i], i == cur);
        }
    }

    static void Paint(Button b, bool on)
    {
        var img = b.targetGraphic as Image;
        if (img != null) img.color = on ? UiTheme.Brass : UiTheme.SurfaceLight;
        var t = b.GetComponentInChildren<TMP_Text>(true);
        if (t != null) t.color = on ? UiTheme.TextOnBrass : UiTheme.TextBody;
    }
}
