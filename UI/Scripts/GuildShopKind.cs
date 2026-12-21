using UnityEngine;

/// <summary>ショップ区域の種別。通貨とUIが分かれる。</summary>
/// <remarks>
/// 拠点では売却台（225°）と購買棚（315°）を**物理的に別の区域**に分ける。
/// 設計: Docs/Hub_ShopScene_Design.md §4-7
///   タブ切替だと「売る → 強化する → 買う」の順番が消え、拠点が 1 枚のメニューに戻るため。
/// </remarks>
public enum GuildShopKind
{
    /// <summary>永続強化（枠・スタミナ）。</summary>
    Upgrade = 0,
    /// <summary>レガシー。売買タブ切替の旧区域。読み込み時は <see cref="Buy"/> と同じ扱い。</summary>
    Merchandise = 1,
    /// <summary>売却台。持ち帰り品 → walletGold。</summary>
    Sell = 2,
    /// <summary>購買棚。消耗品のみ（武器・防具は置かない）。</summary>
    Buy = 3,
}
