using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 画面左下（バックパックの隣）に「今持っている武器・控えの武器・持ち替えキー」を出す HUD。
///
/// <para>
/// 枠とレア度の塗りは持ち物画面の武器枠と同じ部品（<see cref="EquipmentSlotVisual"/>）で描くので、見た目が揃う。
/// キーは Player/WeaponSwap の実際の割り当てから引く（キーボードは割り当てを全部並べる。既定は Q、パッドは十字左）。
/// 持ち替えた瞬間は大きい枠を弾ませ、間の循環矢印を半回転させる。
/// </para>
/// <para>
/// 子の UI は実行時に組み立てる（プレハブにはこのコンポーネントと参照だけを置く）。
/// </para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class PlayerWeaponSwapHud : MonoBehaviour
{
    const string ActionPath = "Player/WeaponSwap";

    [Header("見た目")]
    [Tooltip("武器枠の絵。持ち物画面の武器枠と同じものを入れる")]
    [SerializeField] Sprite slotFrameSprite;
    [Tooltip("手の武器と控えの間に置く循環矢印")]
    [SerializeField] Sprite cycleSprite;
    [SerializeField] Color cycleColor = new Color(0.90f, 0.76f, 0.46f, 1f);
    [SerializeField, Min(16f)] float mainSize = 96f;
    [SerializeField, Min(16f)] float reserveSize = 62f;
    [SerializeField, Min(8f)] float cycleSize = 40f;
    [SerializeField, Min(8f)] float keycapHeight = 28f;
    [Tooltip("控えの枠の不透明度（手の武器より一段沈める）")]
    [SerializeField, Range(0f, 1f)] float reserveAlpha = 0.78f;

    [Header("持ち替えの演出")]
    [SerializeField, Min(0.01f)] float popSeconds = 0.2f;
    [SerializeField, Range(0f, 0.5f)] float popAmount = 0.18f;
    [SerializeField, Min(0.01f)] float cycleSpinSeconds = 0.3f;

    RectTransform _main;
    RectTransform _reserve;
    RectTransform _cycle;
    RectTransform _keyRow;
    Image _mainFrame;
    Image _reserveFrame;
    CanvasGroup _group;
    Coroutine _popRoutine;
    Coroutine _spinRoutine;
    readonly List<RectTransform> _keyHosts = new();

    void Awake()
    {
        Build();
    }

    void OnEnable()
    {
        ItemBox.EquipmentChanged += Refresh;
        ItemBox.WeaponsSwapped += HandleSwapped;
        GameSettings.InteractionInputDeviceChanged += HandleDeviceChanged;
        InputRebindRow.BindingsChanged += RefreshKeys;
        Refresh();
        RefreshKeys();
    }

    void OnDisable()
    {
        ItemBox.EquipmentChanged -= Refresh;
        ItemBox.WeaponsSwapped -= HandleSwapped;
        GameSettings.InteractionInputDeviceChanged -= HandleDeviceChanged;
        InputRebindRow.BindingsChanged -= RefreshKeys;
    }

    void Start()
    {
        // ItemBox が後から立ち上がる場合に備えてもう一度。
        Refresh();
        RefreshKeys();
    }

    void HandleDeviceChanged(GameSettings.InteractionInputDevice _) => RefreshKeys();

    // ───────────────────────────────────────────────
    //  組み立て
    // ───────────────────────────────────────────────

    void Build()
    {
        if (_main != null)
            return;

        _group = GetComponent<CanvasGroup>();
        if (_group == null)
            _group = gameObject.AddComponent<CanvasGroup>();
        _group.interactable = false;
        _group.blocksRaycasts = false;

        _main = CreateSlot("Main", mainSize, new Vector2(mainSize * 0.5f, mainSize * 0.5f), out _mainFrame);

        float cycleX = mainSize + cycleSize * 0.5f + 2f;
        _cycle = CreateRect("Cycle", new Vector2(cycleSize, cycleSize), new Vector2(cycleX, mainSize * 0.5f));
        var cycleImage = _cycle.gameObject.AddComponent<Image>();
        cycleImage.sprite = cycleSprite;
        cycleImage.color = cycleSprite != null ? cycleColor : Color.clear;
        cycleImage.raycastTarget = false;
        cycleImage.preserveAspect = true;

        float reserveX = cycleX + cycleSize * 0.5f + reserveSize * 0.5f + 2f;
        float reserveY = mainSize - reserveSize * 0.5f;
        _reserve = CreateSlot("Reserve", reserveSize, new Vector2(reserveX, reserveY), out _reserveFrame);
        _reserve.gameObject.AddComponent<CanvasGroup>().alpha = reserveAlpha;

        _keyRow = CreateRect("Keys", Vector2.zero, new Vector2(reserveX, reserveY - reserveSize * 0.5f - keycapHeight * 0.5f - 6f));
    }

    RectTransform CreateRect(string name, Vector2 size, Vector2 center)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.hideFlags = HideFlags.DontSave;
        var rt = (RectTransform)go.transform;
        rt.SetParent(transform, false);
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size;
        rt.anchoredPosition = center;
        return rt;
    }

    RectTransform CreateSlot(string name, float size, Vector2 center, out Image frame)
    {
        RectTransform rt = CreateRect(name, new Vector2(size, size), center);
        rt.gameObject.AddComponent<CanvasRenderer>();
        frame = rt.gameObject.AddComponent<Image>();
        frame.sprite = slotFrameSprite;
        frame.raycastTarget = false;
        return rt;
    }

    // ───────────────────────────────────────────────
    //  表示の更新
    // ───────────────────────────────────────────────

    void Refresh()
    {
        Build();
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        string mainId = box != null ? box.GetEquippedWeaponItemId() : "";
        string reserveId = box != null ? box.GetEquippedReserveWeaponItemId() : "";

        // 武器を 1 本も持っていないうちは出さない（素手の序盤に空枠が並ぶと邪魔）。
        bool visible = !string.IsNullOrEmpty(mainId) || !string.IsNullOrEmpty(reserveId);
        _group.alpha = visible ? 1f : 0f;
        if (!visible || box == null)
            return;

        ApplySlot(_main, _mainFrame, box, mainId, box.GetEquippedWeaponRarity());
        ApplySlot(_reserve, _reserveFrame, box, reserveId, box.GetEquippedReserveWeaponRarity());
    }

    /// <summary>
    /// 画面下のアイテム欄と同じ真鍮の八角形の枠に、レア度の色の輪とアイコンを載せる（2026-10-26）。
    /// 以前は持ち物画面の装備枠と同じ処理（EquipmentSlotVisual）で、灰色や青の四角になっていた。
    /// 空のときは素手の絵を薄く出す。
    /// </summary>
    void ApplySlot(RectTransform slot, Image frame, ItemBox box, string itemId, ItemRarity rarity)
    {
        Sprite icon = !string.IsNullOrEmpty(itemId) ? box.GetItemIconSprite(itemId) : null;
        bool hasIcon = icon != null && icon.texture != null;

        InventorySlotSkin.ApplyFrame(frame, unlocked: true);
        ItemBoxSlotDisplaySync.ApplyRarityFillForItem(slot, box, hasIcon ? itemId : null, rarity);

        Image iconImage = ResolveSlotIcon(slot);
        Sprite empty = slotFrameSprite;
        // 素手の絵は真鍮の拳に揃える（2026-11-16。体力バー横の装備の印・持ち物の控え枠と同じ絵）
        if (EquipmentSlotWeaponReserve.UseBrassBareHandsIcon && (empty == null || empty.name == "hand"))
        {
            if (s_brassBareHands == null) s_brassBareHands = Resources.Load<Sprite>("WeaponHud/BareHands_Icon");
            if (s_brassBareHands != null) empty = s_brassBareHands;
        }
        iconImage.sprite = hasIcon ? icon : empty;
        iconImage.color = hasIcon ? Color.white : new Color(1f, 1f, 1f, 0.32f);
        iconImage.enabled = iconImage.sprite != null;
        iconImage.transform.SetAsLastSibling();
    }

    static Sprite s_brassBareHands;

    static Image ResolveSlotIcon(RectTransform slot)
    {
        Transform t = slot.Find("Icon");
        if (t == null)
        {
            var go = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.hideFlags = HideFlags.DontSave;
            t = go.transform;
            t.SetParent(slot, false);
        }

        var rt = (RectTransform)t;
        rt.anchorMin = new Vector2(0.14f, 0.14f);
        rt.anchorMax = new Vector2(0.86f, 0.86f);
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;

        Image image = t.GetComponent<Image>();
        image.raycastTarget = false;
        image.preserveAspect = true;
        image.material = null;
        return image;
    }

    void RefreshKeys()
    {
        Build();
        if (_keyRow == null)
            return;

        bool pad = ActionGlyph.IsPad;
        List<string> keys = ResolveKeys(pad);

        while (_keyHosts.Count < keys.Count)
            _keyHosts.Add(ActionGlyph.EnsureHost(_keyRow, "Key" + _keyHosts.Count, new Vector2(0.5f, 0.5f), Vector2.zero));

        TMP_FontAsset font = UiTheme.FontNumeric;
        float gap = 4f;
        var widths = new float[keys.Count];
        float total = 0f;
        for (int i = 0; i < keys.Count; i++)
        {
            widths[i] = ActionGlyph.Rebuild(_keyHosts[i], keys[i], pad, keycapHeight, font);
            total += widths[i];
        }
        total += gap * Mathf.Max(0, keys.Count - 1);

        // 並べた幅の中心を控え枠の中心に合わせる。
        float x = -total * 0.5f;
        for (int i = 0; i < _keyHosts.Count; i++)
        {
            bool used = i < keys.Count;
            _keyHosts[i].gameObject.SetActive(used);
            if (!used)
                continue;
            _keyHosts[i].anchoredPosition = new Vector2(x + widths[i] * 0.5f, 0f);
            x += widths[i] + gap;
        }
    }

    /// <summary>
    /// 表示するキー。パッドは 1 個（十字左）、キーボードは割り当てを全部（既定は ← の 1 個）。
    /// キー設定で変えた後もそのまま追従する。
    /// </summary>
    static List<string> ResolveKeys(bool pad)
    {
        var keys = new List<string>();
        if (pad)
        {
            keys.Add(ActionGlyph.ResolveGlyphKey(ActionPath, true, "DpadLeft"));
            return keys;
        }

        InputActionAsset asset = InputSystem.actions;
        InputAction action = asset != null ? asset.FindAction(ActionPath, false) : null;
        if (action != null)
        {
            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding b = action.bindings[i];
                string path = b.effectivePath;
                if (b.isComposite || b.isPartOfComposite || string.IsNullOrEmpty(path))
                    continue;
                if (path.IndexOf("Keyboard", System.StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                string name = KeyboardMouseButtonNames.FromPath(path);
                if (string.IsNullOrEmpty(name))
                {
                    int slash = path.IndexOf('/');
                    string control = slash >= 0 ? path.Substring(slash + 1) : path;
                    name = control.Length == 1 ? control.ToUpperInvariant() : char.ToUpperInvariant(control[0]) + control.Substring(1);
                }

                if (!keys.Contains(name))
                    keys.Add(name);
            }
        }

        if (keys.Count == 0)
            keys.Add(ActionGlyph.ResolveGlyphKey(ActionPath, false, "←"));
        return keys;
    }

    // ───────────────────────────────────────────────
    //  持ち替えの演出
    // ───────────────────────────────────────────────

    void HandleSwapped()
    {
        Refresh();
        if (!isActiveAndEnabled)
            return;

        if (_popRoutine != null)
            StopCoroutine(_popRoutine);
        _popRoutine = StartCoroutine(CoPop(_main));

        if (_spinRoutine != null)
            StopCoroutine(_spinRoutine);
        _spinRoutine = StartCoroutine(CoSpin(_cycle));
    }

    IEnumerator CoPop(RectTransform target)
    {
        float t = 0f;
        while (t < popSeconds)
        {
            // HUD は時間停止（ヒットストップ・メニュー）に関係なく動かす。
            t += Time.unscaledDeltaTime;
            float n = Mathf.Clamp01(t / popSeconds);
            float s = 1f + Mathf.Sin(n * Mathf.PI) * popAmount;
            target.localScale = new Vector3(s, s, 1f);
            yield return null;
        }

        target.localScale = Vector3.one;
        _popRoutine = null;
    }

    IEnumerator CoSpin(RectTransform target)
    {
        float t = 0f;
        float start = target.localEulerAngles.z;
        while (t < cycleSpinSeconds)
        {
            t += Time.unscaledDeltaTime;
            float n = Mathf.Clamp01(t / cycleSpinSeconds);
            float eased = 1f - Mathf.Pow(1f - n, 3f);
            // 時計回りに半回転（矢印は点対称なので半回転で元の絵に戻る）。
            target.localEulerAngles = new Vector3(0f, 0f, start - 180f * eased);
            yield return null;
        }

        target.localEulerAngles = new Vector3(0f, 0f, start - 180f);
        _spinRoutine = null;
    }
}
