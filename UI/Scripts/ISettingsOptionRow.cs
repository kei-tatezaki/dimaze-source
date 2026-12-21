/// <summary>
/// 「選択肢がいくつか横に並んだ設定行」の中身。言語・操作デバイス・ダッシュ方式など。
///
/// <para>
/// これらの行は素の Button を並べて「選択中は色を変える」で状態を出しているので、
/// 外からは<b>どれが選ばれているか読めない</b>。パッドの左右で切り替えるには
/// 行の中身に答えてもらうしかない。
/// </para>
///
/// <para>
/// 選択肢ボタン自体はナビの対象にしない（<see cref="SettingsRowNav"/> が移動単位）。
/// 行の中にもう一段の焦点を作ると、左右が「行内の移動」と「値の変更」の
/// どちらなのか押す側から区別できなくなる。
/// </para>
/// </summary>
public interface ISettingsOptionRow
{
    /// <summary>選択肢の数。2 未満なら左右は何もしない。</summary>
    int OptionCount { get; }

    /// <summary>いま選ばれている選択肢（0 始まり）。</summary>
    int ActiveOptionIndex { get; }

    /// <summary>選択肢を選ぶ。押されたときと同じ経路を通すこと（保存・通知を落とさない）。</summary>
    void SelectOption(int index);
}
