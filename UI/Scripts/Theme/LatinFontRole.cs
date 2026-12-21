using UnityEngine;

/// <summary>
/// 英語表示のときの書体を、この文字だけ決め打ちにする（2026-10-16）。
/// <see cref="LatinFontSwap"/> が、元の書体からの自動の対応表より先にこれを見る。
/// 日本語表示のときは何もしない（prefab に入っている書体のまま）。
///
///   Display … Cinzel Decorative Bold（大きな見出し）
///   Serif   … Cinzel Bold（ラベル・数字・ボタン・短い文）
///
/// 長い文でも Fira Sans へ逃がさない。画面の書体をそろえたいとき（死亡画面など）に付ける。
/// </summary>
[DisallowMultipleComponent]
public sealed class LatinFontRole : MonoBehaviour
{
    public enum Role
    {
        Display = 0,
        Serif = 1,
        /// <summary>英語でも書体を替えない（日本語の書体のまま英字を出す）。2026-10-27 ドレインの合図で Fira が崩れたため。</summary>
        Keep = 2,
    }

    public Role role = Role.Serif;
}
