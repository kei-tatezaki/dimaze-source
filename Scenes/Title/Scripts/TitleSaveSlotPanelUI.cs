using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// タイトル: セーブスロット選択パネル。行 UI は Inspector / シーン上で手置きする。
/// </summary>
[DisallowMultipleComponent]
public sealed class TitleSaveSlotPanelUI : MonoBehaviour, IUiPadFocusProvider
{
    [SerializeField] TitleSaveSlotRowUI[] slotRows;
    [SerializeField] Button closeButton;

    public event System.Action<int, bool> SlotActionRequested;
    public event System.Action<int> SlotDeleteRequested;
    public event System.Action PanelCloseRequested;

    void Awake()
    {
        WireCloseButton();
        WireSlotRows();
        EnsureGamepadSelectionFeedback(closeButton);
    }

    void OnEnable()
    {
        WireSlotRows();
        RefreshRows();
    }

    static void EnsureGamepadSelectionFeedback(Button button)
    {
        if (button == null)
            return;

        if (button.GetComponent<UiGamepadSelectionFeedback>() == null)
            button.gameObject.AddComponent<UiGamepadSelectionFeedback>();
    }

    void WireCloseButton()
    {
        if (closeButton == null)
            return;

        closeButton.onClick.RemoveListener(OnCloseClicked);
        closeButton.onClick.AddListener(OnCloseClicked);
    }

    void WireSlotRows()
    {
        if (slotRows == null)
            return;

        for (int i = 0; i < slotRows.Length; i++)
        {
            TitleSaveSlotRowUI row = slotRows[i];
            if (row == null)
                continue;

            row.SlotClicked -= OnRowClicked;
            row.SlotClicked += OnRowClicked;
            row.DeleteClicked -= OnRowDeleteClicked;
            row.DeleteClicked += OnRowDeleteClicked;
            row.GuideStateChanged -= OnRowGuideStateChanged;
            row.GuideStateChanged += OnRowGuideStateChanged;
        }
    }

    void OnDestroy()
    {
        if (slotRows == null)
            return;

        for (int i = 0; i < slotRows.Length; i++)
        {
            if (slotRows[i] == null)
                continue;

            slotRows[i].SlotClicked -= OnRowClicked;
            slotRows[i].DeleteClicked -= OnRowDeleteClicked;
            slotRows[i].GuideStateChanged -= OnRowGuideStateChanged;
        }
    }

    /// <summary>
    /// ガイドの ON/OFF はグローバル設定なので、1 行で切り替えたら全行の表示を合わせる。
    /// ナビゲーションもリセットボタンの押下可否で変わるので張り直す。
    /// </summary>
    void OnRowGuideStateChanged(int _)
    {
        if (slotRows == null)
            return;

        for (int i = 0; i < slotRows.Length; i++)
            slotRows[i]?.RefreshGuideUi();

        WireGamepadNavigation();
    }

    void OnCloseClicked() => PanelCloseRequested?.Invoke();

    void OnRowClicked(int slotIndex)
    {
        GameSlotSummary summary = GameSlotSaveReader.GetSummary(slotIndex);
        SlotActionRequested?.Invoke(slotIndex, summary.IsEmpty);
    }

    void OnRowDeleteClicked(int slotIndex)
    {
        GameSlotSummary summary = GameSlotSaveReader.GetSummary(slotIndex);
        if (summary.IsEmpty)
            return;

        SlotDeleteRequested?.Invoke(slotIndex);
    }

    public void RefreshRows()
    {
        if (slotRows == null)
        {
            Debug.LogError("[TitleSaveSlotPanelUI] slotRows が未設定です。", this);
            return;
        }

        for (int i = 0; i < slotRows.Length; i++)
        {
            TitleSaveSlotRowUI row = slotRows[i];
            if (row == null)
                continue;

            row.Bind(GameSlotSaveReader.GetSummary(row.SlotIndex));
        }

        WireGamepadNavigation();
    }

    public Selectable GetDefaultFocusSelectable()
    {
        if (slotRows != null)
        {
            for (int i = 0; i < slotRows.Length; i++)
            {
                TitleSaveSlotRowUI row = slotRows[i];
                if (row == null || row.ActionButton == null)
                    continue;

                return row.ActionButton;
            }
        }

        return closeButton;
    }

    void WireGamepadNavigation()
    {
        if (closeButton == null || slotRows == null || slotRows.Length == 0)
            return;

        TitleSaveSlotRowUI row = slotRows[0];
        if (row == null || row.ActionButton == null)
            return;

        // 行の中身を左から順につなぐ: はじめから / 削除 / ガイド ON・OFF / ガイドリセット。
        // 押せないもの（非表示・interactable=false）は飛ばす。飛ばさないと行き止まりになる。
        var chain = new List<Button>(4);
        AppendIfNavigable(chain, row.ActionButton);
        AppendIfNavigable(chain, row.DeleteButton);
        AppendIfNavigable(chain, row.GuideToggleButton);
        AppendIfNavigable(chain, row.GuideResetButton);

        if (chain.Count == 0)
            return;

        for (int i = 0; i < chain.Count; i++)
        {
            Navigation nav = chain[i].navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnLeft = i > 0 ? chain[i - 1] : null;
            nav.selectOnRight = i < chain.Count - 1 ? chain[i + 1] : null;
            nav.selectOnDown = closeButton;
            nav.selectOnUp = null;
            chain[i].navigation = nav;
        }

        Navigation closeNav = closeButton.navigation;
        closeNav.mode = Navigation.Mode.Explicit;
        closeNav.selectOnUp = chain[0];
        closeNav.selectOnDown = null;
        closeNav.selectOnLeft = null;
        closeNav.selectOnRight = null;
        closeButton.navigation = closeNav;
    }

    static void AppendIfNavigable(List<Button> chain, Button button)
    {
        if (button == null || !button.gameObject.activeInHierarchy || !button.interactable)
            return;

        chain.Add(button);
    }
}
