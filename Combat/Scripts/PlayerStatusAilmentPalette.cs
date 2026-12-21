using UnityEngine;

/// <summary>
/// 状態異常の色を 1 箇所で決める。
///
/// <para>
/// HUD アイコン・画面ふち・HP バーの削れ跡は、どれも「今この状態異常が効いている」を
/// 別の場所で言い直しているだけだ。<b>色がずれた瞬間に、別々のものに見える。</b>
/// 火傷の橙とふちの赤が微妙に違えば、プレイヤーはその 2 つを関連付けるのに
/// 一拍余計に使う。だから色はここにしか置かない。
/// </para>
///
/// <para>
/// 赤は使わない。赤は<b>殴られた</b>の色として既に埋まっている
/// （<see cref="PlayerDamageScreenEdgeFeedback"/>）。継続ダメージに赤を割り当てると、
/// 分けるために作った演出が、分けたかったものと同じ色になる。
/// </para>
/// </summary>
public static class PlayerStatusAilmentPalette
{
    /// <summary>火傷。橙。赤に寄せすぎると被弾フラッシュと混ざるので、黄側に振ってある。</summary>
    public static readonly Color Burn = new(1f, 0.52f, 0.12f, 1f);

    /// <summary>毒。緑。HP バーの高 HP 色（緑）とは明度と彩度で離してある。</summary>
    public static readonly Color Poison = new(0.55f, 0.95f, 0.30f, 1f);

    /// <summary>種別不明のとき。「何かかかっている」だけは見せる。</summary>
    public static readonly Color Unknown = new(0.75f, 0.85f, 0.95f, 1f);

    public static Color Resolve(PlayerStatusAilmentKind kind) => kind switch
    {
        PlayerStatusAilmentKind.Burn => Burn,
        PlayerStatusAilmentKind.Poison => Poison,
        _ => Unknown,
    };

    /// <summary>
    /// 同時に複数かかっているときに、画面ふちなど「1 色しか出せない場所」が使う代表色。
    ///
    /// 混色にしないのは、火傷と毒を混ぜると黄土色になって<b>どちらでもない色</b>が
    /// 出てくるから。プレイヤーに新しい色を覚えさせるより、
    /// 危険なほう（火傷）を出して HUD アイコンで内訳を見てもらうほうが速い。
    /// </summary>
    public static bool TryResolveDominant(PlayerStatusAilmentController controller, out Color color, out PlayerStatusAilmentKind kind)
    {
        color = Unknown;
        kind = default;

        if (controller == null)
            return false;

        if (controller.IsActive(PlayerStatusAilmentKind.Burn))
        {
            kind = PlayerStatusAilmentKind.Burn;
            color = Burn;
            return true;
        }

        if (controller.IsActive(PlayerStatusAilmentKind.Poison))
        {
            kind = PlayerStatusAilmentKind.Poison;
            color = Poison;
            return true;
        }

        return false;
    }
}
