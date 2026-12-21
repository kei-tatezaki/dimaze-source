/// <summary>
/// 足が地に着いたことを受け取る音響リグ。
///
/// <para>
/// アニメーションイベントで刺す方法もあるが、それは FBX の再インポートを伴ううえ、
/// ブレンドツリー（歩き／走りの中間）ではクリップごとにイベントを打つ必要がある。
/// 実際に足が下りた瞬間を実測して鳴らすほうが、速度が変わっても勝手に追従する。
/// </para>
/// </summary>
public interface IFootstepAudio
{
    /// <summary>
    /// 足が着いた。
    /// </summary>
    /// <param name="strength01">
    /// 0＝そっと置いた 1＝踏み抜いた。移動の速さから決まる。
    /// リグ側はこれを見て足音と踏みつけを撃ち分ける。
    /// </param>
    void PlayFootstep(float strength01);
}
