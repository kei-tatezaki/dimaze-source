/// <summary>
/// 攻撃が当たった対象の材質。壁・床・オブジェクトに <see cref="SurfaceType"/> を付けて指定する。
/// 値は保存されるので、既存項目の並び替え・削除はしないこと（末尾に追加する）。
/// </summary>
public enum SurfaceKind
{
    /// <summary>未設定。どの材質にも当てはまらないときの汎用ヒット。</summary>
    Default = 0,
    /// <summary>石・岩・レンガ・コンクリート。硬い火花＋粉塵。</summary>
    Stone = 1,
    /// <summary>木・板・樽・木箱。木片が飛ぶ。</summary>
    Wood = 2,
    /// <summary>金属・鉄格子・鎧。強い火花。</summary>
    Metal = 3,
    /// <summary>土・地面。もったりした土煙。</summary>
    Dirt = 4,
    /// <summary>草・草むら・葉。草片が舞う。</summary>
    Grass = 5,
    /// <summary>砂。細かい砂煙。</summary>
    Sand = 6,
    /// <summary>水たまり・水面。水しぶき。</summary>
    Water = 7,
    /// <summary>布・カーテン・旗。ほこりと繊維。</summary>
    Cloth = 8,
    /// <summary>ガラス・氷・水晶。破片が飛散。</summary>
    Glass = 9,
}
