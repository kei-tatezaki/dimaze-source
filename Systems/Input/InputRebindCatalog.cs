using System.Collections.Generic;
using UnityEngine.InputSystem;

/// <summary>
/// 設定画面のキーコンフィグに並べるアクションの一覧と、既定バインドの記録。
/// 行の並び順はここが正。表示名は GameStrings のキーで持つ。
/// </summary>
public static class InputRebindCatalog
{
    public readonly struct Entry
    {
        /// <summary>"Player/Move" のようなアクションパス。</summary>
        public readonly string ActionPath;

        /// <summary>複合バインドの構成要素名（"up" など）。単独バインドなら null。</summary>
        public readonly string CompositePart;

        /// <summary>GameStrings のキー。</summary>
        public readonly string LabelKey;

        /// <summary>この行が属する見出しの GameStrings キー。</summary>
        public readonly string SectionKey;

        public Entry(string actionPath, string compositePart, string labelKey, string sectionKey)
        {
            ActionPath = actionPath;
            CompositePart = compositePart;
            LabelKey = labelKey;
            SectionKey = sectionKey;
        }
    }

    const string SectionMovement = "controls.section_movement";
    const string SectionCombat = "controls.section_combat";
    const string SectionSkills = "controls.section_skills";
    const string SectionInterface = "controls.section_interface";

    /// <summary>キーマウ／パッド共通の行順。見出しごとにまとまっている必要がある。</summary>
    public static readonly Entry[] Entries =
    {
        new Entry("Player/Move", "up", "controls.move_up", SectionMovement),
        new Entry("Player/Move", "down", "controls.move_down", SectionMovement),
        new Entry("Player/Move", "left", "controls.move_left", SectionMovement),
        new Entry("Player/Move", "right", "controls.move_right", SectionMovement),
        new Entry("Player/Sprint", null, "controls.sprint", SectionMovement),
        new Entry("Player/Crouch", null, "controls.crouch", SectionMovement),

        new Entry("Player/Attack", null, "controls.attack", SectionCombat),
        new Entry("Player/LockOn", null, "controls.lock_on", SectionCombat),
        new Entry("Player/UseItem", null, "controls.use_item", SectionCombat),
        new Entry("Player/Previous", null, "controls.item_slot_prev", SectionCombat),
        new Entry("Player/Next", null, "controls.item_slot_next", SectionCombat),
        new Entry("Player/WeaponSwap", null, "controls.weapon_swap", SectionCombat),
        // 武器投げは廃止。InputAction はアセットに残っているが、キーコンフィグには出さない。

        // スキル 2〜4 は未使用のため一覧から外している。
        // InputAction 自体はアセットに残してあるので、使うようになったらここへ戻すだけでよい。
        new Entry("Player/Skill1", null, "controls.skill1", SectionSkills),
        new Entry("Player/Decoy", null, "controls.drain_hole", SectionSkills),
        new Entry("Player/SkillWheelPrev", null, "controls.skill_prev", SectionSkills),
        new Entry("Player/SkillWheelNext", null, "controls.skill_next", SectionSkills),

        new Entry("Player/Interact", null, "controls.interact", SectionInterface),
        new Entry("Player/OpenInventory", null, "controls.inventory", SectionInterface),
        new Entry("Player/ToggleMap", null, "controls.toggle_map", SectionInterface),
        new Entry("Player/OpenSystemMenu", null, "controls.system_menu", SectionInterface),
    };

    /// <summary>
    /// キーマウでは出さない行。キーマウのアイテムは数字キー（1〜0）で選び、同じ数字をもう一度押すと使う。
    /// 枠送り（LB/RB）と使用（十字右）はパッド専用の操作なので、キーマウの一覧に並べると
    /// 「未割当」や効かないキーが見えてしまう。
    /// </summary>
    public static bool IsHiddenForScheme(string actionPath, string controlScheme)
    {
        if (controlScheme != "Keyboard&Mouse")
            return false;

        return actionPath == "Player/UseItem"
            || actionPath == "Player/Previous"
            || actionPath == "Player/Next";
    }

    /// <summary>
    /// 指定アクション内で、コントロールスキームと複合要素名に一致するバインドの添字。
    /// 見つからなければ -1。
    /// </summary>
    public static int FindBindingIndex(InputAction action, string controlScheme, string compositePart)
    {
        if (action == null)
            return -1;

        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding binding = action.bindings[i];

            // 複合バインドの親（"Dpad" など）自体は割り当て対象にならない。
            if (binding.isComposite)
                continue;

            bool wantsPart = !string.IsNullOrEmpty(compositePart);
            if (wantsPart != binding.isPartOfComposite)
                continue;

            if (wantsPart && !string.Equals(binding.name, compositePart, System.StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.IsNullOrEmpty(controlScheme))
            {
                string groups = binding.groups ?? string.Empty;
                if (!groups.Contains(controlScheme))
                    continue;
            }

            return i;
        }

        return -1;
    }

    /// <summary>
    /// このバインドと同じキーを使っている他の行のラベルキー。無ければ null。
    /// 既定の割当時点で重複しているもの（投げる＝調べる／攻撃 など、意図的な兼用）は
    /// 重複として扱わない。
    /// </summary>
    public static string FindConflictLabelKey(
        InputActionAsset asset, string controlScheme, in Entry self, string selfEffectivePath)
    {
        if (asset == null || string.IsNullOrEmpty(selfEffectivePath))
            return null;

        string selfDefaultPath = ResolveDefaultPath(asset, controlScheme, self);

        for (int i = 0; i < Entries.Length; i++)
        {
            Entry other = Entries[i];
            if (other.ActionPath == self.ActionPath && SamePart(other.CompositePart, self.CompositePart))
                continue;

            InputAction otherAction = asset.FindAction(other.ActionPath, throwIfNotFound: false);
            int otherIndex = FindBindingIndex(otherAction, controlScheme, other.CompositePart);
            if (otherAction == null || otherIndex < 0)
                continue;

            InputBinding otherBinding = otherAction.bindings[otherIndex];
            if (otherBinding.effectivePath != selfEffectivePath)
                continue;

            // 既定から同じキーを共有していた組み合わせは警告しない。
            if (!string.IsNullOrEmpty(selfDefaultPath) && otherBinding.path == selfDefaultPath)
                continue;

            return other.LabelKey;
        }

        return null;
    }

    /// <summary>null と空文字は同じ「複合要素ではない」を意味するものとして比較する。</summary>
    static bool SamePart(string a, string b)
    {
        if (string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b))
            return true;

        return string.Equals(a, b, System.StringComparison.OrdinalIgnoreCase);
    }

    static string ResolveDefaultPath(InputActionAsset asset, string controlScheme, in Entry entry)
    {
        InputAction action = asset.FindAction(entry.ActionPath, throwIfNotFound: false);
        int index = FindBindingIndex(action, controlScheme, entry.CompositePart);
        return action != null && index >= 0 ? action.bindings[index].path : null;
    }

    /// <summary>カタログに載っているアクションの実体を順に返す（重複なし）。</summary>
    public static IEnumerable<InputAction> EnumerateActions(InputActionAsset asset)
    {
        if (asset == null)
            yield break;

        HashSet<string> seen = new HashSet<string>();
        for (int i = 0; i < Entries.Length; i++)
        {
            string path = Entries[i].ActionPath;
            if (!seen.Add(path))
                continue;

            InputAction action = asset.FindAction(path, throwIfNotFound: false);
            if (action != null)
                yield return action;
        }
    }
}
