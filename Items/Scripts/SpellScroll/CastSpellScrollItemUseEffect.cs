using UnityEngine;

/// <summary>
/// 魔法のスクロールを使う（アイテムの使用効果）。中身は <see cref="SpellScrollDefinition"/> 1 つ（2026-10-07 作り直し）。
///
/// <para>
/// 使った場所に紙を出し、紙の魔法陣から魔法を撃つ。撃つのは紙で、プレイヤーではない ―― 使った直後から自由に動ける。
/// 出す場所・狙い・魔法陣の動き・発動までの時間・何発・終わり方は全部スクロール定義の設定。
/// </para>
/// </summary>
[CreateAssetMenu(fileName = "Effect_SpellScroll", menuName = "Items/Use Effects/Spell Scroll")]
public sealed class CastSpellScrollItemUseEffect : ItemUseEffect
{
    [Tooltip("このスクロールの設定（Items/Spell Scroll Definition）。")]
    [SerializeField] SpellScrollDefinition scroll;

    public SpellScrollDefinition Scroll => scroll;

    public override bool CanExecute(in ItemUseContext context, out string failReason)
    {
        if (context.User == null || scroll == null || scroll.ResolveSpell() == null)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        failReason = null;
        return true;
    }

    public override bool Execute(in ItemUseContext context, out string failReason)
    {
        IScrollSpell spell = scroll != null ? scroll.ResolveSpell() : null;
        if (spell == null || context.User == null)
        {
            failReason = GameStrings.Get("error.cannot_use_item");
            return false;
        }

        SpellScrollCaster.Spawn(scroll, spell, context.User);
        failReason = null;
        return true;
    }

    public override string DescribeForTooltip() =>
        scroll != null && scroll.spell != null
            ? GameStrings.Format("item.effect.spell_scroll", scroll.spell.ResolveDisplayName())
            : null;
}
