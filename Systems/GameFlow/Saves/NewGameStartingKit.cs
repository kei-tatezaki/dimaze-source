using UnityEngine;

/// <summary>
/// 新規ゲームの初期携行品。
///
/// <para>
/// <see cref="GameSessionState.StartNewGame(int, RunDifficulty, float, SpellEaterSaveData, SpellCodexSaveData, bool)"/> は
/// ItemBox がまだ存在しない時点で走る。そこでセーブへ直接書いた携行品は、
/// 実際にプレイヤーへ渡る前にシーン遷移の保存（空の ItemBox の書き戻し）で消える。
/// 消えた後もダンジョン入場時の控えにだけ残るため、
/// <b>一度も手にしていない鉄の剣が、死んで巻き戻したときに湧く</b>という事故になっていた。
/// </para>
///
/// <para>
/// なので新規ゲームは <see cref="RunSaveData.pendingStartingKit"/> を立てるだけにして、
/// 実物は ItemBox が揃ってから渡す。旗はセーブに乗るので、渡す前に落ちても失われない。
/// </para>
/// </summary>
public static class NewGameStartingKit
{

    /// <summary>
    /// 初期携行品の ItemId。
    ///
    /// <para>
    /// <b>空にしてある理由。</b> 以前はここで鉄の剣を鞄へ入れていたが、
    /// それだと主人公は「目を覚ました瞬間から武装している」ことになり、
    /// 起床演出の丸腰の絵と矛盾する。最初の武器は 1 層の通路に落ちており、
    /// <see cref="DungeonGen.DungeonStartWeaponPlacer"/> が層を作るたびに置く。
    /// </para>
    ///
    /// <para>
    /// 仕組み自体は残してある。「新規ゲームのときだけ鞄に入っていてほしい物」
    /// （携行食・手紙など）を後から足すときは、ここに ItemId を並べればそのまま動く。
    /// </para>
    /// </summary>
    public static readonly string[] ItemIds = System.Array.Empty<string>();

    /// <summary>まだ渡していなければ渡す。</summary>
    /// <returns>実際に渡したら true（呼び出し側は保存すること）。</returns>
    public static bool TryGrant(RunSaveData run, ItemBox box)
    {
        if (run == null || !run.pendingStartingKit || box == null)
            return false;

        // 配る物が 1 つも無いなら旗も降ろさない。ここで降ろすと
        // 「初期携行品を渡しました」という嘘のログと保存が毎回走る。
        if (ItemIds == null || ItemIds.Length == 0)
            return false;

        // 旗は「渡そうとした」時点で降ろす。1 個も入らないほど鞄が満杯という状況で
        // 立てたままにすると、シーンを跨ぐたびに配り直すことになる。
        run.pendingStartingKit = false;

        for (int i = 0; i < ItemIds.Length; i++)
        {
            string itemId = ItemIds[i];
            if (string.IsNullOrEmpty(itemId))
                continue;

            if (!box.TryAddItemToInventory(itemId))
                Debug.LogWarning("[GameFlow] 初期携行品を渡せませんでした（鞄に空きなし）: " + itemId);
        }

        box.EnsureInventorySlotCapacity();
        box.NotifyInventoryChangedPublic();
        Debug.Log("[GameFlow] 初期携行品を渡しました。");
        return true;
    }
}
