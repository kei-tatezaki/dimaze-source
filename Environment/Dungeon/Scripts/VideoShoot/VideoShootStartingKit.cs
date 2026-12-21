using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 撮影ランの最初の持ち物（ドレインホール・復活の結晶）を、1 層に着いたら渡す。
    /// 鉄剣はいつもの <see cref="StartWeaponReserveGrant"/> が背中に入れる（起床で抜く）。
    /// 撮影ランでないときは自分を作らない。
    /// </summary>
    public sealed class VideoShootStartingKit : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            if (!VideoShootRun.Active)
                return;
            var go = new GameObject("__VideoShootStartingKit");
            go.hideFlags = HideFlags.HideInHierarchy;
            go.AddComponent<VideoShootStartingKit>();
            DontDestroyOnLoad(go);
        }

        bool itemsGiven;
        int lastEpoch = int.MinValue;
        float readyAt = -1f;

        void Update()
        {
            if (!VideoShootRun.Active || VideoShootRun.Config == null)
                return;

            // 層に入った直後は、セーブの復元が持ち物を上書きするので少し待つ
            int epoch = DungeonRunController.LayerEntryEpoch;
            if (epoch != lastEpoch)
            {
                lastEpoch = epoch;
                readyAt = Time.unscaledTime + 0.5f;
            }

            if (readyAt < 0f || Time.unscaledTime < readyAt || PlayerInputModeState.IsEntryLoadingBlockActive)
                return;
            if (GameObject.FindGameObjectWithTag("Player") == null)
                return;

            // ドレインホール: 毎回確かめる（プレイヤーの作り直しや死亡で取り消されても戻す）。
            // 拾った演出の無い入れ方なので、ガイド待ちのロックも掛からない
            if (VideoShootRun.Config.grantDrainHole && !DrainHoleGrantState.IsGranted)
            {
                DrainHoleGrantState.RestoreFromSave();
                Debug.Log("[撮影ラン] ドレインホールを持たせた");
            }

            if (itemsGiven)
                return;

            ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
            if (box == null)
                return;

            itemsGiven = true;
            int given = 0;
            foreach (string id in VideoShootRun.Config.startingItemIds)
            {
                if (string.IsNullOrEmpty(id))
                    continue;
                if (box.TryAddItemToInventory(id))
                    given++;
                else
                    Debug.LogWarning("[撮影ラン] 持たせられなかった: " + id);
            }

            box.NotifyInventoryChangedPublic();
            Debug.Log($"[撮影ラン] 最初の持ち物を {given} 個入れた: " + string.Join(", ", VideoShootRun.Config.startingItemIds));
        }
    }
}
