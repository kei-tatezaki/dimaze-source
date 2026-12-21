using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// スキル画面の 1 マス（2026-10-08）。ホイールの枠（上の 4 つ）と控えの枠（下の 8 つ）で共用する。
/// 見た目の部品を持ち、押す・選ぶ・ドラッグ・ドロップを <see cref="SkillPanelUI"/> へ渡すだけ。
/// 部品は <c>RogueAI/UI/Build Skill Panel</c> で Prefab に焼いてある。
/// </summary>
[DisallowMultipleComponent]
public sealed class SkillPanelCellUI : MonoBehaviour,
    ISelectHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler, IPointerClickHandler
{
    public enum CellKind
    {
        Wheel,
        Reserve,
        /// <summary>控えの一覧の地（空いた所に落としたとき）。見た目の部品は無い。</summary>
        ReserveArea,
    }

    [Header("種類と番号（Build Skill Panel で設定）")]
    public CellKind kind;
    [Tooltip("ホイールは 0〜3、控えは 0〜。")]
    public int index;

    [Header("部品")]
    public Button button;
    public Image background;
    public Image iconFrame;
    public Image icon;
    [Tooltip("ホイールの I〜IV。")]
    public TMP_Text indexLabel;
    public TMP_Text nameLabel;
    [Tooltip("魔力の技／剣の技（控えの枠だけ）。")]
    public TMP_Text tagLabel;
    public TMP_Text stockValue;
    [Tooltip("使用中の札（ホイールの枠だけ）。")]
    public GameObject activeBadge;
    public TMP_Text activeBadgeLabel;
    public RectTransform activeBadgeGlyphHost;
    [Tooltip("使用中の枠の下に出す真鍮の線。")]
    public Image activeAccent;
    [Tooltip("ドラッグ中、ここに落とせるときに光る縁。")]
    public Image dropHighlight;

    [NonSerialized] public SkillPanelUI owner;

    public event Action<SkillPanelCellUI> Selected;

    public void OnSelect(BaseEventData eventData) => Selected?.Invoke(this);

    public void OnBeginDrag(PointerEventData eventData) => owner?.BeginCellDrag(this, eventData);

    public void OnDrag(PointerEventData eventData) => owner?.UpdateCellDrag(eventData);

    public void OnEndDrag(PointerEventData eventData) => owner?.EndCellDrag(eventData);

    public void OnDrop(PointerEventData eventData) => owner?.DropOnCell(this);

    /// <summary>控えの地（ボタンの無い隙間）を押したとき。マスはボタンの onClick で扱う。</summary>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (kind == CellKind.ReserveArea && eventData != null && eventData.button == PointerEventData.InputButton.Left)
            owner?.HandleAreaClicked();
    }

    public void SetDropHighlight(bool on)
    {
        if (dropHighlight != null && dropHighlight.enabled != on)
            dropHighlight.enabled = on;
    }
}
