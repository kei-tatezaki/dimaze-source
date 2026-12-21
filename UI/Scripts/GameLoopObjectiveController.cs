/// <summary>
/// 「なぜ今それができないか」を一時メッセージで出すだけの窓口。
///
/// 以前はここが目標ダイヤマーカー（guild_reception / guild_bed / guild_portal / departure_gate）も
/// 管理していたが、仕様が変わったので 2026-08-31 に marker 系は全削除した。
/// 残しているのは <see cref="FlashBlockReason"/> だけ。装備不可・使用不可・出撃不可・上り不可の
/// 理由表示に 8 ファイル 11 箇所から使われており、チュートリアルとは無関係の通常フィードバック。
/// </summary>
public static class GameLoopObjectiveController
{
    public static void FlashBlockReason(string message)
    {
        if (string.IsNullOrEmpty(message))
            return;

        GameplayGuideDirector.TryShowTransientMessage(message);
    }
}
