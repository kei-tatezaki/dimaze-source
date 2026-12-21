/// <summary>
/// セーブバックエンド抽象。GL-1 はローカル JSON のみ。GL-8 で Steam Cloud 実装を追加。
/// </summary>
public interface ISaveBackend
{
    bool TryLoadSlot(int slotIndex, out GameSlotSaveData data);

    /// <summary>節目の保存。OS のライトキャッシュまで flush する（既定）。</summary>
    bool TrySaveSlot(GameSlotSaveData data);

    /// <summary>
    /// <paramref name="durable"/> が false のとき、OS への強制 flush を省く。
    ///
    /// 定期オートセーブ用。flush は数十 ms のヒッチになり得るので、探索中に
    /// 何度も走らせる保存では省く。OS のキャッシュには載るのでプロセスが落ちても内容は残り、
    /// 失われるのは電源断のときだけ。取り返しのつかない節目（シーン遷移・終了）は必ず true。
    /// </summary>
    bool TrySaveSlot(GameSlotSaveData data, bool durable);
    bool TryDeleteSlot(int slotIndex);
    bool SlotExists(int slotIndex);

    /// <summary>
    /// 直近の TryLoadSlot の結果。false が返ったとき、それが「空きスロット」なのか
    /// 「破損」なのかを UI 側が判断するために使う。
    /// </summary>
    SaveLoadOutcome LastLoadOutcome { get; }
}
