using UnityEngine;

/// <summary>Upgrade ショップ内の各カテゴリ詳細ページ。Main Canvas 上に手置きする。</summary>
public abstract class GuildUpgradePageBase : MonoBehaviour, IUiPadFocusProvider
{
    [SerializeField] string upgradeId = "pouch";

    GuildUpgradeShopPanelUI _owner;

    public string PageUpgradeId => upgradeId;

    public void BindOwner(GuildUpgradeShopPanelUI owner)
    {
        _owner = owner;
    }

    protected GuildUpgradeShopPanelUI Owner => _owner;
    protected string UpgradeId => upgradeId;

    public virtual bool CanShow() => !string.IsNullOrEmpty(upgradeId);

    public virtual void OnPageOpened() => RefreshPage();

    public virtual void OnPageClosed() { }

    public abstract void RefreshPage();

    /// <summary>パッド初期フォーカス用。最初の操作可能な Selectable。</summary>
    public virtual UnityEngine.UI.Selectable GetDefaultFocusSelectable()
    {
        UnityEngine.UI.Selectable[] selectables = GetComponentsInChildren<UnityEngine.UI.Selectable>(true);
        for (int i = 0; i < selectables.Length; i++)
        {
            UnityEngine.UI.Selectable selectable = selectables[i];
            if (selectable == null || !selectable.isActiveAndEnabled || !selectable.interactable)
                continue;
            return selectable;
        }

        return null;
    }

    protected void NotifyShopRefresh() => _owner?.RefreshWalletAndPages();
}
