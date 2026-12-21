using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// パッド操作でパネルを開いたとき、最初にどこへ焦点を置くかをパネル自身に答えさせる。
///
/// <para>
/// これまでは <c>GetDefaultFocusSelectable()</c> という**名前の一致**だけで繋がっていた。
/// 呼ぶ側が具体型を書いていたので、あとから足したパネルは誰にも拾われず、
/// 「パッドで開いたが何も選ばれていない」＝操作不能という穴が increments で増えていた。
/// 型で約束しておけば、実装した時点で自動的に拾われる。
/// </para>
/// </summary>
public interface IUiPadFocusProvider
{
    /// <summary>パッドで開いた直後に選ばせたい Selectable。無ければ null（先頭を自動で探す）。</summary>
    Selectable GetDefaultFocusSelectable();
}

/// <summary>
/// パネルのパッド対応をひとまとめにする入口。開くときに <see cref="FocusPanel"/> を呼べば足りる。
/// </summary>
public static class UiPadFocus
{
    /// <summary>
    /// パネルをパッドの焦点にする。キーマウのときは選択を解除する（枠が残ると押した物が二つに見える）。
    /// </summary>
    /// <param name="panelRoot">パネルのルート。null なら fallback だけを使う。</param>
    /// <param name="fallback">パネルが答えを持たないときに選ぶ Selectable。</param>
    public static void FocusPanel(GameObject panelRoot, Selectable fallback = null)
    {
        Selectable target = ResolveFocus(panelRoot) ?? fallback;
        UiInputMode.FocusOrClear(null, target);
    }

    /// <summary>パネルが自分で答えた焦点。答えが無ければ配下の最初の押せる Selectable。</summary>
    public static Selectable ResolveFocus(GameObject panelRoot)
    {
        if (panelRoot == null)
            return null;

        var providers = panelRoot.GetComponentsInChildren<IUiPadFocusProvider>(true);
        for (int i = 0; i < providers.Length; i++)
        {
            Selectable answer = providers[i]?.GetDefaultFocusSelectable();
            if (IsUsable(answer))
                return answer;
        }

        return FindFirstSelectable(panelRoot);
    }

    public static Selectable FindFirstSelectable(GameObject root)
    {
        if (root == null)
            return null;

        Selectable[] selectables = root.GetComponentsInChildren<Selectable>(true);
        for (int i = 0; i < selectables.Length; i++)
        {
            if (IsUsable(selectables[i]))
                return selectables[i];
        }

        return null;
    }

    static bool IsUsable(Selectable selectable) =>
        selectable != null && selectable.isActiveAndEnabled && selectable.IsInteractable();

    /// <summary>
    /// 実行時に組んだボタンへ「今ここ」の枠を付ける。
    /// 枠が無いと、パッドでは選ばれている物が画面のどこにも出ない。
    /// </summary>
    public static void EnsureSelectionFeedback(GameObject root)
    {
        if (root == null)
            return;

        Selectable[] selectables = root.GetComponentsInChildren<Selectable>(true);
        for (int i = 0; i < selectables.Length; i++)
        {
            Selectable selectable = selectables[i];
            if (selectable == null)
                continue;

            if (selectable.GetComponent<UiGamepadSelectionFeedback>() == null)
                selectable.gameObject.AddComponent<UiGamepadSelectionFeedback>();
        }
    }

    /// <summary>
    /// 縦一列のパネル用。上下を明示で繋ぎ、端は止める（回り込ませない）。
    /// 自動ナビは近い物を幾何で拾うので、列の外の閉じるボタンへ飛ぶことがある。
    /// </summary>
    public static void WireVerticalChain(Selectable head, params Selectable[] chain)
    {
        if (chain == null || chain.Length == 0)
            return;

        Selectable previous = head;
        for (int i = 0; i < chain.Length; i++)
        {
            Selectable current = chain[i];
            if (current == null)
                continue;

            Selectable next = null;
            for (int j = i + 1; j < chain.Length; j++)
            {
                if (chain[j] != null)
                {
                    next = chain[j];
                    break;
                }
            }

            Navigation nav = current.navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnUp = previous;
            nav.selectOnDown = next;
            current.navigation = nav;

            if (previous != null)
            {
                Navigation prevNav = previous.navigation;
                if (prevNav.mode == Navigation.Mode.Explicit)
                {
                    prevNav.selectOnDown = current;
                    previous.navigation = prevNav;
                }
            }

            previous = current;
        }
    }

    /// <summary>横一列のパネル用（個数の小窓など）。左右を明示で繋ぐ。</summary>
    public static void WireHorizontalChain(params Selectable[] chain)
    {
        if (chain == null)
            return;

        for (int i = 0; i < chain.Length; i++)
        {
            Selectable current = chain[i];
            if (current == null)
                continue;

            Selectable left = null;
            for (int j = i - 1; j >= 0; j--)
            {
                if (chain[j] != null)
                {
                    left = chain[j];
                    break;
                }
            }

            Selectable right = null;
            for (int j = i + 1; j < chain.Length; j++)
            {
                if (chain[j] != null)
                {
                    right = chain[j];
                    break;
                }
            }

            Navigation nav = current.navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnLeft = left;
            nav.selectOnRight = right;
            current.navigation = nav;
        }
    }

    /// <summary>
    /// 選択が「生きている」か。null・非表示・押せない物を選んだままだと、
    /// パッドのナビが一切効かず、画面の上では何も選べなくなる。
    /// </summary>
    public static bool IsSelectionUsable(GameObject selected)
    {
        if (selected == null || !selected.activeInHierarchy)
            return false;

        Selectable selectable = selected.GetComponent<Selectable>();
        return selectable == null || (selectable.isActiveAndEnabled && selectable.IsInteractable());
    }

    /// <summary>
    /// パッドの焦点が失われたフレームを数え、<paramref name="graceFrames"/> 続いたら true を返す。
    ///
    /// <para>
    /// 焦点は色々な理由で黙って消える。Unity は選択中のボタンを <c>interactable = false</c> にすると
    /// 選択を外すし、Destroy 予定のボタンや閉じた小窓のボタンを選んだまま残ることもある。
    /// 開いているパネルが毎フレームこれを見て、消えていたら自分の既定へ焦点を戻す。
    /// 数フレーム待つのは、開いた直後に 1 フレーム遅れて焦点を置くパネル（右クリックメニュー等）と
    /// 取り合わないため。
    /// </para>
    /// </summary>
    public static bool TickFocusLost(ref int lostFrames, int graceFrames = 3)
    {
        EventSystem es = EventSystem.current;
        if (!UiInputMode.IsSelectionMode || es == null)
        {
            lostFrames = 0;
            return false;
        }

        if (IsSelectionUsable(es.currentSelectedGameObject))
        {
            lostFrames = 0;
            return false;
        }

        lostFrames++;
        if (lostFrames < graceFrames)
            return false;

        lostFrames = 0;
        return true;
    }

    /// <summary>いま選ばれている物。パッド以外では null 扱いにして、キーマウの動きを変えない。</summary>
    public static GameObject CurrentSelection =>
        UiInputMode.IsSelectionMode && EventSystem.current != null
            ? EventSystem.current.currentSelectedGameObject
            : null;
}
