using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// スキルのストックへ、<b>好きなスキルを好きな数だけ</b>足すテスト用パネル（IMGUI）。F6 で開閉（F8 は環境音の切り替え、F9 はコンボ表示、F7 はスタミナ無限が使っている）。
///
/// 出るのはエディタと Development Build だけ（製品ビルドには出さない）。
///
/// <b>一覧はスキルのカタログ</b>（<see cref="PlayerSkillDefinitionCatalog"/>。メニュー「DIMAZE/スキル/スキル一覧を更新」で更新する）
/// に入っている全スキル。カタログに無くても、いまメモリにある定義は後ろに並べる
/// （一覧の更新漏れに気づけるように）。
///
/// 足す処理は <see cref="PlayerSkillRegistry.TryAddSkillStock"/> に任せる ―― このパネルは選ぶ画面だけで、
/// 枠の決め方・上限・満杯のときの扱いはレジストリが持つ。盗んだときの入口（TryOfferStolenSkill）と
/// 同じ枠・同じストックを使うので、足したスキルは HUD にもセーブにもそのまま乗る。
///
/// <b>開いている間は、ゲームのスキル入れ替え画面と同じ層（<see cref="UiPanelStack.Layer.SkillSwap"/>）に載る。</b>
/// カーソルが解放され、ゲーム入力が止まり（クリックが攻撃にならない）、ゲームも一時停止し、ESC メニューも割り込まない。
/// カーソルを自前で触ると、ゲームのカーソル管理（UiCursorPolicy）と食い違って元に戻らなくなるので、必ずこの仕組みに乗る。
/// ゲームのカーソル画像は IMGUI の下に隠れるので、パネルの上では自前の十字ポインタを描く。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerSkillStockDebugPanel : MonoBehaviour
{
    const int WindowId = 0x5B17;
    static readonly int[] Presets = { 1, 5, 10, 50, 99 };

    bool _open;
    bool _pushedLayer;
    Rect _window = new Rect(24f, 24f, 600f, 460f);
    Vector2 _scroll;
    string _amountText = "5";
    int _replaceSlot;
    string _message = "";
    bool _messageOk;
    readonly List<PlayerSkillDefinition> _skills = new List<PlayerSkillDefinition>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        // 製品ビルドでは出さない。エディタと Development Build だけ。
        if (!Debug.isDebugBuild)
            return;

        if (FindFirstObjectByType<PlayerSkillStockDebugPanel>() != null)
            return;

        var go = new GameObject("PlayerSkillStockDebugPanel");
        DontDestroyOnLoad(go);
        go.AddComponent<PlayerSkillStockDebugPanel>();
    }

    void Update()
    {
        if (!WasTogglePressed())
            return;

        SetOpen(!_open);
    }

    void SetOpen(bool open)
    {
        if (_open == open)
            return;

        _open = open;
        if (open)
        {
            RefreshSkillList();

            // ゲームの UI パネルと同じ仕組みで、カーソルを解放しゲーム入力を止める。
            _pushedLayer = UiPanelStack.TryPush(UiPanelStack.Layer.SkillSwap);
            UiCursorPolicy.ApplyForCurrentMode();

            _message = _pushedLayer ? "" : "カーソルを解放できませんでした（ほかの画面が優先されています）";
            _messageOk = false;
        }
        else
        {
            ReleaseLayer();
        }
    }

    /// <summary>載せた層を降ろし、カーソルの状態をゲームの現在のモードへ戻す。載せていなければ何もしない。</summary>
    void ReleaseLayer()
    {
        if (!_pushedLayer)
            return;

        _pushedLayer = false;

        // シーン遷移などで層が先に空にされていたら、他の画面の深さを巻き込んで減らさない。
        if (UiPanelStack.IsLayerOpen(UiPanelStack.Layer.SkillSwap))
            UiPanelStack.Pop(UiPanelStack.Layer.SkillSwap);

        UiCursorPolicy.ApplyForCurrentMode();
    }

    void OnDisable()
    {
        _open = false;
        ReleaseLayer();
    }

    static bool WasTogglePressed()
    {
#if ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        return !DebugFunctionKeyGuard.Claimed && keyboard != null && keyboard.f6Key.wasPressedThisFrame;   // 試作の塔の巡回中は使わない（2026-11-10）
#else
        return Input.GetKeyDown(KeyCode.F6);
#endif
    }

    void RefreshSkillList()
    {
        _skills.Clear();
        var seen = new HashSet<string>();

        PlayerSkillDefinitionCatalog catalog =
            Resources.Load<PlayerSkillDefinitionCatalog>(PlayerSkillDefinitionCatalog.ResourcePath);
        if (catalog != null && catalog.skills != null)
        {
            for (int i = 0; i < catalog.skills.Count; i++)
                AddSkill(catalog.skills[i], seen);
        }

        PlayerSkillDefinition[] loaded = Resources.FindObjectsOfTypeAll<PlayerSkillDefinition>();
        for (int i = 0; i < loaded.Length; i++)
            AddSkill(loaded[i], seen);
    }

    void AddSkill(PlayerSkillDefinition skill, HashSet<string> seen)
    {
        if (skill == null || !skill.HasValidId || !seen.Add(skill.skillId))
            return;

        _skills.Add(skill);
    }

    void OnGUI()
    {
        if (!_open)
            return;

        // 画面が大きいほど文字も大きく。IMGUI は既定だと 4K で豆粒になる。
        float scale = Mathf.Max(1f, Screen.height / 900f);
        Matrix4x4 previous = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        _window = GUILayout.Window(WindowId, _window, DrawWindow, "スキルのストック追加（F6 で開閉）");

        // 画面の外へ出して見失わないように。
        _window.x = Mathf.Clamp(_window.x, 0f, Mathf.Max(0f, Screen.width / scale - 120f));
        _window.y = Mathf.Clamp(_window.y, 0f, Mathf.Max(0f, Screen.height / scale - 40f));

        if (Event.current.type == EventType.Repaint)
            DrawPointer(Event.current.mousePosition);

        GUI.matrix = previous;
    }

    /// <summary>
    /// 十字のポインタ。ゲームのカーソル画像は IMGUI の下に描かれて見えなくなるので、自前で描く。
    /// 黒い縁取りの上に白を重ねる（明るい背景でも暗い背景でも見える）。
    /// </summary>
    static void DrawPointer(Vector2 p)
    {
        Texture2D white = Texture2D.whiteTexture;
        Color previous = GUI.color;

        GUI.color = Color.black;
        GUI.DrawTexture(new Rect(p.x - 9f, p.y - 2f, 18f, 4f), white);
        GUI.DrawTexture(new Rect(p.x - 2f, p.y - 9f, 4f, 18f), white);

        GUI.color = Color.white;
        GUI.DrawTexture(new Rect(p.x - 7f, p.y - 1f, 14f, 2f), white);
        GUI.DrawTexture(new Rect(p.x - 1f, p.y - 7f, 2f, 14f), white);

        GUI.color = previous;
    }

    void DrawWindow(int id)
    {
        PlayerSkillRegistry registry = PlayerSkillRegistry.FindPlayerInstance();
        if (registry == null)
        {
            GUILayout.Label("プレイヤーのスキル枠（PlayerSkillRegistry）が見つかりません。プレイ中に開いてください。");
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 22f));
            return;
        }

        // 追加する数
        GUILayout.BeginHorizontal();
        GUILayout.Label("追加する数", GUILayout.Width(72f));
        _amountText = GUILayout.TextField(_amountText, 3, GUILayout.Width(52f));
        for (int i = 0; i < Presets.Length; i++)
        {
            if (GUILayout.Button(Presets[i].ToString(), GUILayout.Width(40f)))
                _amountText = Presets[i].ToString();
        }

        GUILayout.Label("（1 枠の上限 " + PlayerSkillRegistry.MaxStockPerSlot + "）");
        GUILayout.EndHorizontal();
        int amount = ParseAmount();

        // 4 枠の中身。4 つとも埋まっているときの「置き換え先」も、ここで選ぶ。
        GUILayout.Space(4f);
        GUILayout.Label("スキル枠（4 つとも埋まっていて別のスキルを足すときは、選んだ枠を置き換える）");
        GUILayout.BeginHorizontal();
        for (int i = 0; i < 4; i++)
        {
            PlayerSkillDefinition held = registry.GetWheelSkillAt(i);
            string label = held == null
                ? "(空)"
                : NameOf(held) + " ×" + StockText(registry, i);
            if (GUILayout.Toggle(_replaceSlot == i, label, "Button"))
                _replaceSlot = i;
        }

        GUILayout.EndHorizontal();

        // スキル一覧
        GUILayout.Space(4f);
        GUILayout.Label("スキル一覧（" + _skills.Count + " 件）");
        _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.Height(Mathf.Min(_skills.Count * 30f + 8f, 300f)));
        for (int i = 0; i < _skills.Count; i++)
            DrawRow(registry, _skills[i], amount);
        GUILayout.EndScrollView();

        if (!string.IsNullOrEmpty(_message))
        {
            Color previous = GUI.color;
            GUI.color = _messageOk ? new Color(0.6f, 1f, 0.7f) : new Color(1f, 0.6f, 0.55f);
            GUILayout.Label(_message);
            GUI.color = previous;
        }

        GUI.DragWindow(new Rect(0f, 0f, 10000f, 22f));
    }

    void DrawRow(PlayerSkillRegistry registry, PlayerSkillDefinition skill, int amount)
    {
        int slot = registry.FindSlotIndexBySkillId(skill.skillId);
        string held = slot < 0 ? "-" : StockText(registry, slot);

        GUILayout.BeginHorizontal();
        GUILayout.Label(NameOf(skill) + "  (" + skill.skillId + ")", GUILayout.Width(300f));
        GUILayout.Label("所持 " + held, GUILayout.Width(80f));

        if (GUILayout.Button("+" + amount, GUILayout.Width(64f)))
        {
            _messageOk = registry.TryAddSkillStock(skill, amount, _replaceSlot, out string message);
            _message = message;
        }

        if (slot >= 0)
        {
            bool infinite = registry.IsSlotInfinite(slot);
            if (GUILayout.Button(infinite ? "∞ 解除" : "∞ にする", GUILayout.Width(80f)))
            {
                registry.SetSlotInfinite(slot, !infinite);
                _message = NameOf(skill) + (infinite ? " の無限ストックを解除しました" : " を無限ストックにしました");
                _messageOk = true;
            }
        }

        GUILayout.EndHorizontal();
    }

    static string NameOf(PlayerSkillDefinition skill) =>
        string.IsNullOrEmpty(skill.displayName) ? skill.skillId : skill.displayName;

    static string StockText(PlayerSkillRegistry registry, int slot) =>
        registry.IsSlotInfinite(slot) ? "∞" : registry.GetStockAt(slot).ToString();

    int ParseAmount()
    {
        if (!int.TryParse(_amountText, out int value))
            return 1;

        return Mathf.Clamp(value, 1, PlayerSkillRegistry.MaxStockPerSlot);
    }
}
