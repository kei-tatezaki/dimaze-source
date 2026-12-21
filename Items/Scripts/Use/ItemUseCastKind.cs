/// <summary>スクロール等の使用時、Player との結合方式。</summary>
public enum ItemUseCastKind
{
    /// <summary>演出 → 効果 → 消費（従来）。</summary>
    Instant = 0,

    /// <summary>消費 → Player 绑定演出 → 効果。帰還・自己強化向け。</summary>
    ChanneledPlayer = 1,

    /// <summary>消費 → ワールド Anchor 演出（Player から切り離し）。攻撃スクロール向け。</summary>
    DetachedWorld = 2,
}
