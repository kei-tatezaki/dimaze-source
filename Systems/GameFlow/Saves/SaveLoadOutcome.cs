/// <summary>
/// セーブスロット読み込みの結果。
/// bool だけだと「空きスロット」と「破損」が区別できず、
/// プレイヤーにはデータが消えたようにしか見えないため、状態を明示する。
/// </summary>
public enum SaveLoadOutcome
{
    /// <summary>ファイルが無い、または中身が空スロット。正常な新規状態。</summary>
    Empty = 0,

    /// <summary>正常に読み込めた。</summary>
    Success = 1,

    /// <summary>本体が読めず、バックアップ (.bak) から復旧した。進行が少し巻き戻る可能性がある。</summary>
    RecoveredFromBackup = 2,

    /// <summary>本体もバックアップも読めない。データは失われている。</summary>
    Corrupted = 3,

    /// <summary>
    /// 現行より新しい schemaVersion。読み書きすると新バージョンで増えたデータが黙って消えるため、
    /// あえて触らない。（ベータブランチから安定版へ戻したケースなど）
    /// </summary>
    FutureVersion = 4,
}
