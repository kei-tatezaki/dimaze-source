using UnityEngine;



namespace DungeonGen

{

    /// <summary>ダンジョンフロアクリア（上りゲート／帰還ゲート通過）時の共通処理。</summary>

    public static class DungeonFloorClearService

    {

        /// <summary>
        /// 上りゲート／階段を使えるか。鍵持ちを倒していない層では通さない。
        ///
        /// 物理的な封鎖は <see cref="DungeonKeyDoor"/> が階段部屋の開口で行うが、
        /// 扉をすり抜けた場合や扉が置けなかった場合の最終ガードとしてここでも判定する。
        /// <see cref="FloorKeyState"/> はランタイムのみでセーブに書かないので、
        /// この判定でセーブ形式が変わることは無い。
        /// </summary>
        public static bool CanOpenAscendGate(out string blockReason)

        {

            if (FloorKeyState.IsLayerLocked && !FloorKeyState.HasKey)

            {

                blockReason = GameStrings.Get("gate.need_key");

                return false;

            }

            return CanOpenShopGate(out blockReason);

        }



        public static bool CanOpenShopGate(out string blockReason)

        {

            blockReason = null;

            return true;

        }



        public static bool TryCompleteFloorClear(GameSlotSaveData save, out string blockReason)

        {

            blockReason = null;

            if (save == null)

            {

                blockReason = GameStrings.Get("error.no_session");

                return false;

            }



            // 床の拾い残しはここで回収しない（意図的）。
            //
            // 以前は CollectAllDroppedItems() で全部インベントリへ押し込んでいたが、
            // WorldDroppedItem.ItemPickedUp* が一斉に飛ぶため、取得SEと
            // ItemPickupFeedUI の通知（寿命3.2秒）がフェード＋シーンロードを跨いで
            // 生き残り、ショップ到着直後に「勝手にアイテムを拾っている」ように見えていた。
            // 拾い残しはダンジョンシーンのアンロードと一緒に失われる仕様とする。

            save.totalRunsCleared++;

            return true;

        }



    }

}


