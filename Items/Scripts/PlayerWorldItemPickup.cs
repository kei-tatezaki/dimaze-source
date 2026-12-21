using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 近くの <see cref="IWorldInteractable"/> を集め、画面左下リストで選択して E / Interact で実行する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(50)]
public class PlayerInteractionController : MonoBehaviour
{
    [FormerlySerializedAs("pickupSearchRadius")]
    [SerializeField, Min(0.3f)] float searchRadius = 2.5f;
    [SerializeField] bool allowScrollWheel = true;
    [Tooltip("空のまま推奨。Play 時に Main Canvas の InteractionListUI を自動検索する（Player と Canvas は別 Prefab のため Inspector 割当は Scene mismatch になる）")]
    [SerializeField] InteractionListUI listUi;

    readonly List<IWorldInteractable> candidates = new();

    int selectedIndex;
    IWorldInteractableSubMenu activeSubMenu;
    int subSelectedIndex;

    void Awake()
    {
        EnsureListUiBound(logWarnings: false);
    }

    void Start()
    {
        EnsureListUiBound(logWarnings: true);
    }

    public void EnsureListUiBound(bool logWarnings = true)
    {
        if (listUi == null)
            listUi = InteractionListUI.Instance;

        if (listUi == null)
        {
            if (logWarnings)
                Debug.LogWarning("[PlayerInteractionController] InteractionListUI が未設定です。Main Canvas に UI を配置して Inspector で割り当ててください。", this);
            return;
        }

        if (logWarnings && !listUi.IsConfigured)
            Debug.LogWarning("[PlayerInteractionController] InteractionListUI の Row Slots が未設定です。Hierarchy で行 UI を作って割り当ててください。", this);
    }

    void Update()
    {
        if (!CanUseInteraction())
        {
            ClearSubMenu();
            InteractableAffordance.SetFocused(null);
            listUi?.SetVisible(false);
            return;
        }

        if (activeSubMenu != null && !activeSubMenu.IsAvailable(transform))
            ClearSubMenu();

        if (activeSubMenu != null)
        {
            HandleSubMenuInput();
            if (activeSubMenu != null)
            {
                PointUiAt(activeSubMenu);
                listUi?.RefreshSubMenu(activeSubMenu, subSelectedIndex);
                return;
            }
        }

        CollectCandidates();
        if (candidates.Count == 0)
        {
            selectedIndex = 0;
            InteractableAffordance.SetFocused(null);
            listUi?.SetVisible(false);
            return;
        }

        // 2026-11-18 廃止（カードを 1 枚に）: 「E で調べる」のカードはもう出さない。

        ClampSelectedIndex();
        HandleSelectionInput();

        if (InteractionInputHelper.WasInteractPressedThisFrame())
        {
            IWorldInteractable selected = candidates[selectedIndex];
            if (selected is IWorldInteractableSubMenu subMenu && subMenu.SubActionCount > 0)
            {
                activeSubMenu = subMenu;
                subSelectedIndex = 0;
            }
            else if (selected != null && selected.TryExecute(transform))
            {
                selectedIndex = 0;
                // 実行した手応えとしてリストを右へ流して消す
                listUi?.PlayUseDismiss();
                return;
            }
        }

        PointUiAt(candidates[selectedIndex]);
        listUi?.Refresh(candidates, selectedIndex);
    }

    /// <summary>
    /// 今えらんでいる物を「触れる」の見せ方（ふちの線）に伝え、一覧をその物のすぐ上へ出す。
    /// 見せ方（<see cref="InteractableAffordance"/>）が付いていない物は、今までの場所に出す。
    /// </summary>
    void PointUiAt(IWorldInteractable target)
    {
        InteractableAffordance.SetFocused(target);
        if (listUi == null)
            return;
        if (InteractableAffordance.TryGet(target, out InteractableAffordance affordance))
            listUi.SetFollowTarget(affordance.PromptWorldPosition);
        else
            listUi.ClearFollowTarget();
    }

    void HandleSubMenuInput()
    {
        int count = activeSubMenu.SubActionCount;
        if (count <= 0)
        {
            ClearSubMenu();
            return;
        }

        if (subSelectedIndex < 0)
            subSelectedIndex = 0;
        else if (subSelectedIndex >= count)
            subSelectedIndex = count - 1;

        int delta = InteractionInputHelper.ReadListSelectionDelta(allowScrollWheel);
        if (delta != 0 && count > 1)
            subSelectedIndex = WrapIndex(subSelectedIndex + delta, count);

        if (InteractionInputHelper.WasInteractPressedThisFrame())
        {
            if (activeSubMenu.IsSubActionBack(subSelectedIndex))
            {
                ClearSubMenu();
                return;
            }

            if (activeSubMenu.TryExecuteSubAction(transform, subSelectedIndex))
            {
                selectedIndex = 0;
                listUi?.PlayUseDismiss();
            }

            ClearSubMenu();
        }
    }

    void ClearSubMenu()
    {
        activeSubMenu = null;
        subSelectedIndex = 0;
    }

    public void ClearActiveSubMenu()
    {
        ClearSubMenu();
        listUi?.SetVisible(false);
    }

    bool CanUseInteraction() => PlayerInputModeState.AllowsWorldInteraction;

    void CollectCandidates()
    {
        candidates.Clear();
        float maxSqr = searchRadius * searchRadius;

        IReadOnlyList<IWorldInteractable> all = WorldInteractableRegistry.All;
        for (int i = 0; i < all.Count; i++)
        {
            IWorldInteractable target = all[i];
            if (target == null)
                continue;

            if (!target.IsAvailable(transform))
                continue;

            if (target.GetDistanceSqr(transform) > maxSqr)
                continue;

            candidates.Add(target);
        }

        candidates.Sort(CompareCandidates);
    }

    int CompareCandidates(IWorldInteractable a, IWorldInteractable b)
    {
        float da = a.GetDistanceSqr(transform);
        float db = b.GetDistanceSqr(transform);
        return da.CompareTo(db);
    }

    void HandleSelectionInput()
    {
        if (candidates.Count <= 1)
        {
            selectedIndex = 0;
            return;
        }

        int delta = InteractionInputHelper.ReadListSelectionDelta(allowScrollWheel);
        if (delta == 0)
            return;

        selectedIndex = WrapIndex(selectedIndex + delta, candidates.Count);
    }

    void ClampSelectedIndex()
    {
        if (selectedIndex < 0)
            selectedIndex = 0;
        else if (selectedIndex >= candidates.Count)
            selectedIndex = candidates.Count - 1;
    }

    static int WrapIndex(int value, int count)
    {
        if (count <= 0)
            return 0;

        value %= count;
        if (value < 0)
            value += count;

        return value;
    }
}
