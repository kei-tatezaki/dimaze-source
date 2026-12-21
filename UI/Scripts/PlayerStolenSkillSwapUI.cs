using TMPro;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 4枠満杯時のスキル入れ替えUI。Main Canvas に直置きし、
/// <see cref="PlayerSkillRegistry.StolenSkillSwapRequired"/> を購読する。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerStolenSkillSwapUI : MonoBehaviour
{
    const int SlotCount = 4;

    static PlayerStolenSkillSwapUI s_instance;
    static bool s_subscribed;

    [Header("直置き参照")]
    [SerializeField] GameObject panelRoot;
    [SerializeField] TextMeshProUGUI titleLabel;
    [SerializeField] TextMeshProUGUI[] slotLabels = new TextMeshProUGUI[SlotCount];
    [SerializeField] Button[] slotButtons = new Button[SlotCount];
    [SerializeField] Button cancelButton;

    PlayerSkillRegistry _registry;
    PlayerSkillDefinition _pendingSkill;
    bool _isOpen;
    bool _buttonsWired;
    bool _pushedPanelLayer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void SubscribeSwapRequest()
    {
        if (s_subscribed)
            return;

        PlayerSkillRegistry.StolenSkillSwapRequired -= HandleSwapRequired;
        PlayerSkillRegistry.StolenSkillSwapRequired += HandleSwapRequired;
        s_subscribed = true;
    }

    static void HandleSwapRequired(PlayerSkillDefinition pendingSkill)
    {
        // 最小版（2026-11-12）: 時間を止める窓は使わず、ゆっくりにして 2 択だけ出す（窓が見えないまま止まって詰んだため）
        if (SpellEaterMinimalRules.Enabled)
        {
            MinimalSkillSwapPrompt.Show(pendingSkill);
            return;
        }
        FindPlacedInstance()?.Open(pendingSkill);
    }

    static PlayerStolenSkillSwapUI FindPlacedInstance()
    {
        if (s_instance != null)
            return s_instance;

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot != null)
            s_instance = canvasRoot.GetComponentInChildren<PlayerStolenSkillSwapUI>(true);

        if (s_instance == null)
        {
            Debug.LogError(
                "[PlayerStolenSkillSwapUI] Main Canvas に直置きされた PlayerStolenSkillSwapUI が見つかりません。");
        }

        return s_instance;
    }

    void Awake()
    {
        s_instance = this;
        ResolveRefsIfMissing();
        WireButtons();
        if (panelRoot != null)
            panelRoot.SetActive(false);
        else
            gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        // 開いたまま破棄されると SkillSwap レイヤが残り、以後カーソルも入力も戻らなくなる。
        ReleasePanelLayer();

        if (s_instance == this)
            s_instance = null;
    }

    void Update()
    {
        if (!_isOpen)
            return;

        if (WasCancelPressedThisFrame())
            Cancel();
    }

    void ResolveRefsIfMissing()
    {
        if (panelRoot == null)
            panelRoot = gameObject;

        if (titleLabel == null)
        {
            Transform title = transform.Find("Panel/Title");
            if (title != null)
                titleLabel = title.GetComponent<TextMeshProUGUI>();
        }

        if (cancelButton == null)
        {
            Transform cancel = transform.Find("Panel/CancelButton");
            if (cancel != null)
                cancelButton = cancel.GetComponent<Button>();
        }

        for (int i = 0; i < SlotCount; i++)
        {
            if (slotButtons[i] == null)
            {
                Transform slot = transform.Find($"Panel/SlotsRow/Slot{i}Button");
                if (slot != null)
                    slotButtons[i] = slot.GetComponent<Button>();
            }

            if (slotLabels[i] == null && slotButtons[i] != null)
            {
                Transform label = slotButtons[i].transform.Find("Label");
                if (label != null)
                    slotLabels[i] = label.GetComponent<TextMeshProUGUI>();
            }
        }
    }

    void WireButtons()
    {
        if (_buttonsWired)
            return;

        _buttonsWired = true;
        for (int i = 0; i < SlotCount; i++)
        {
            if (slotButtons[i] == null)
                continue;

            int captured = i;
            slotButtons[i].onClick.RemoveAllListeners();
            slotButtons[i].onClick.AddListener(() => OnClickSlot(captured));
        }

        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveAllListeners();
            cancelButton.onClick.AddListener(OnClickCancel);
        }
    }

    void Open(PlayerSkillDefinition pendingSkill)
    {
        if (pendingSkill == null || panelRoot == null)
            return;

        ResolveRefsIfMissing();
        WireButtons();

        _registry = PlayerSkillRegistry.FindPlayerInstance();
        if (_registry == null)
            return;

        PlayerAbsorbState.CancelSlowdownHoldAndRestore();

        // レイヤを積むことで GameplayMenuPause が時間を止め、
        // PlayerInputMapRouter が UI 入力へ切り替え、UiCursorPolicy がカーソルを解放する。
        // ここを通さずに timeScale だけ 0 にすると、カーソルがロックされたまま何も押せなくなる。
        _pushedPanelLayer = UiPanelStack.TryPush(UiPanelStack.Layer.SkillSwap);
        if (!_pushedPanelLayer)
        {
            Debug.LogWarning(
                "[PlayerStolenSkillSwapUI] SkillSwap レイヤを積めませんでした。入れ替えを中止します。");
            _registry.CancelPendingSwap();
            return;
        }

        _pendingSkill = pendingSkill;
        if (titleLabel != null)
            titleLabel.text = string.Format(GameStrings.Get("skillswap.title"), pendingSkill.ResolveDisplayName());

        for (int i = 0; i < SlotCount; i++)
        {
            if (slotLabels[i] == null)
                continue;

            PlayerSkillDefinition current = _registry.GetWheelSkillAt(i);
            slotLabels[i].text = current != null
                ? string.Format(GameStrings.Get("skillswap.slot_filled"),
                                current.ResolveDisplayName(), _registry.GetStockAt(i))
                : GameStrings.Get("skillswap.slot_empty");
        }

        panelRoot.SetActive(true);
        _isOpen = true;
        UiPanelStack.BringPanelToFront(panelRoot);
        UiCursorPolicy.ApplyMenuCursor();
        UiEventSystemUtility.FocusFirstSelectable(panelRoot);
    }

    void OnClickSlot(int slotIndex)
    {
        if (!_isOpen || _registry == null)
            return;

        if (_registry.TryAcceptPendingSwap(slotIndex))
            Close();
    }

    void OnClickCancel() => Cancel();

    void Cancel()
    {
        if (!_isOpen)
            return;

        _registry?.CancelPendingSwap();
        Close();
    }

    void Close()
    {
        _isOpen = false;
        _pendingSkill = null;
        if (panelRoot != null)
            panelRoot.SetActive(false);

        // 時間復帰は GameplayMenuPause 側（Pop で自動的に戻る）。ここで timeScale を触らないこと。
        ReleasePanelLayer();
        UiCursorPolicy.ApplyGameplayCursorIfAllowed();
    }

    void ReleasePanelLayer()
    {
        if (!_pushedPanelLayer)
            return;

        _pushedPanelLayer = false;
        UiPanelStack.ReleaseLayer(UiPanelStack.Layer.SkillSwap);
    }

    static bool WasCancelPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            return true;

        // buttonSouth は EventSystem の Submit と重なる（枠を選んだ瞬間にキャンセルも走る）。
        // キャンセルは buttonEast に寄せる。
        Gamepad gamepad = Gamepad.current;
        if (gamepad != null && gamepad.buttonEast.wasPressedThisFrame)
            return true;
#else
        if (Input.GetKeyDown(KeyCode.Escape))
            return true;
#endif
        return false;
    }
}
