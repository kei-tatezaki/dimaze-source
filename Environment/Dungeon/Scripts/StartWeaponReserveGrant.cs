using UnityEngine;

/// <summary>
/// 1層の最初の武器（鉄の剣）を、床ではなく<b>背中（控えの武器の枠）</b>に持たせる（2026-10-12 自分の指示）。
/// 起床演出のあと、1 秒操作できない間に背中から抜いて、抜き終わったら操作開始（<see cref="DungeonWakeUpSequence"/>）。
///
/// <para>
/// <b>手・控え・鞄のどこにも武器が無いときだけ</b>入れる。毎回この確認をするので、
/// 1層で死んで入場時に巻き戻ったときも丸腰にならず、ギルドから出直したときに 2 本目が増えることもない。
/// 以前の床置き（<see cref="DungeonGen.DungeonStartWeaponPlacer"/>）は DungeonRunController から呼ばなくなった。
/// </para>
///
/// <para>
/// 起床演出が流れない入り方（死亡からのやり直し等）のために、1層に入ってから数秒は自分でも見張って入れる。
/// シーンへの配置は不要。
/// </para>
/// </summary>
public sealed class StartWeaponReserveGrant : MonoBehaviour
{
    public const string StartWeaponItemId = DungeonGen.DungeonStartWeaponPlacer.StartWeaponItemId;
    const int GrantDepth = 0;
    const float WatchSecondsAfterEntry = 10f;

    /// <summary>武器がどこにも無ければ鉄の剣を控えに入れる。入れたら true。</summary>
    public static bool EnsureInReserve()
    {
        // 最小版（2026-11-12 本人「剣はデータに配られるから、その処理を消して」）: 剣を配らない
        if (SpellEaterMinimalRules.NoStartingWeapon)
            return false;
        ItemBox box = ItemBox.instance != null ? ItemBox.instance : ItemBox.ResolveInstance();
        if (box == null)
            return false;

        if (!string.IsNullOrEmpty(box.GetEquippedWeaponItemId())
            || !string.IsNullOrEmpty(box.GetEquippedReserveWeaponItemId()))
            return false;

        for (int i = 0; i < box.InventorySlotCount; i++)
        {
            string id = WeaponRaritySlotCodec.ResolveItemId(box.GetInventoryItemId(i));
            if (string.IsNullOrEmpty(id))
                continue;
            ItemData data = box.GetItemData(id);
            if (data != null && data.IsWeapon)
                return false;
        }

        // <b>手を通さずに</b>控えへ入れる。TryAddWeaponToInventory は「手が空いていれば手へ」自動で装備し、
        // 手の武器が変わると攻撃クリップの差し替えで Animator が初期状態へ戻る（起床の倒れた姿勢が消えて立ったまま始まる）。
        // だから鞄の空き枠へ raw を直接置き、そこから控えへ装備する。
        // レア度は床に置いていたときと同じく固定（1層目の最初の 1 本で物差しを崩さない）。
        int slot = -1;
        int limit = Mathf.Min(box.InventorySlotCount, box.GetUnlockedInventorySlotCount());
        for (int i = 0; i < limit; i++)
        {
            if (string.IsNullOrEmpty(box.GetInventoryItemId(i)))
            {
                slot = i;
                break;
            }
        }
        if (slot < 0)
        {
            Debug.LogWarning("[StartWeapon] 鞄に空きが無いので鉄の剣を持たせられませんでした。");
            return false;
        }

        box.SetInventoryItemId(slot,
            WeaponRaritySlotCodec.Encode(StartWeaponItemId, ItemRarity.Common, WeaponRarityRules.NeutralRoll));
        box.NotifyInventoryChangedPublic();
        bool equipped = box.TryAutoEquipReserveWeaponIfEmpty(StartWeaponItemId);
        Debug.Log("[StartWeapon] 最初の武器を背中（控え）に持たせた: " + StartWeaponItemId + (equipped ? "" : "（控えに入れられず鞄のまま）"));
        return true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var go = new GameObject("__StartWeaponReserveGrant");
        go.hideFlags = HideFlags.HideInHierarchy;
        go.AddComponent<StartWeaponReserveGrant>();
        DontDestroyOnLoad(go);
    }

    int lastEpoch = int.MinValue;
    float watchUntil = -1f;

    void Update()
    {
        int epoch = DungeonRunController.LayerEntryEpoch;
        if (epoch != lastEpoch)
        {
            lastEpoch = epoch;
            watchUntil = DungeonRunController.LastEnteredDepth == GrantDepth
                ? Time.unscaledTime + WatchSecondsAfterEntry
                : -1f;
        }

        if (watchUntil < 0f || Time.unscaledTime > watchUntil)
            return;

        // 読み込み中・セーブ復元前に入れると、復元で上書きされるだけなので待つ。
        if (PlayerInputModeState.IsEntryLoadingBlockActive)
            return;

        // 起床演出の最中は触らない。武器が変わると Animator が初期状態へ戻り、倒れた姿勢が消える。
        // 演出が流れるときは、演出側が姿勢を作る前に自分で入れる。
        if (DungeonWakeUpSequence.IsPlaying || PlayerInputModeState.IsCinematicBlockActive)
            return;

        if (EnsureInReserve())
            watchUntil = -1f;
    }
}
