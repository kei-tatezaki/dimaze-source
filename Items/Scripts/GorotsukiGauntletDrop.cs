using UnityEngine;

/// <summary>
/// ゴロツキの籠手を、倒したゴロツキから落とす（2026-11-13 本人「ごろつきのこてを作ろう」）。
///
/// <para>
/// 最小版は素手のダメージが 0。籠手を手に入れると殴りで戦える（3 段攻撃を 3 回で普通のゴロツキが倒れる）。
/// 落とし方: <b>籠手をまだ持っていなければ、最初に倒したゴロツキは必ず落とす</b>。あとのゴロツキは <see cref="DropChance"/>（10%）。
/// もう持っている（装備中・背負い・手持ち）なら落とさない。地面に落ちたまま拾っていない籠手があるうちも落とさない。
/// </para>
/// 設計: design/ゴロツキの隙_ナックル_最初の部屋_入れ替えUI_1112.md §2
/// </summary>
public static class GorotsukiGauntletDrop
{
    public const string ItemId = "gorotsuki_gauntlet";
    public static float DropChance = 0.1f;
    public static bool Enabled = true;

    static bool s_firstDone;          // 最初の 1 つを落とした（プレイの間だけ覚える）
    static float s_lastDropTime = -999f;
    static readonly System.Collections.Generic.HashSet<int> s_guaranteed = new System.Collections.Generic.HashSet<int>();   // 最初の部屋で印を付けたゴロツキ

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_firstDone = false; s_lastDropTime = -999f; s_guaranteed.Clear(); }

    /// <summary>新しいラン（死亡・やり直し）: 「最初の 1 つは必ず」をもう一度効かせる（前はエディタを止めるまで残った・2026-11-13 見回り）。</summary>
    public static void ResetForRun() { s_firstDone = false; s_guaranteed.Clear(); }

    /// <summary>このゴロツキは（籠手をまだ持っていなければ）必ず落とす。最初の部屋の閉じ込め（FirstRoomLockdown）から呼ぶ。</summary>
    public static void GuaranteeFor(Transform gorotsuki)
    {
        if (gorotsuki != null) s_guaranteed.Add(KeyOf(gorotsuki));
    }

    /// <summary>ゴロツキ 1 体を表す番号（体力の付いた物）。部屋の親（DungeonRun）を使うと全員が同じ番号になる。</summary>
    static int KeyOf(Transform t)
    {
        Health h = t.GetComponentInParent<Health>();
        return h != null ? h.gameObject.GetInstanceID() : t.gameObject.GetInstanceID();
    }

    /// <summary>ゴロツキが倒れたとき（GorotsukiShellPlates から呼ぶ）。</summary>
    public static void OnGorotsukiDied(Transform source)
    {
        if (!Enabled || !SpellEaterMinimalRules.Enabled || source == null) return;
        if (PlayerOwns()) return;
        if (LyingOnFloor()) return;
        bool marked = s_guaranteed.Remove(KeyOf(source));
        bool guaranteed = !s_firstDone || marked;
        if (!guaranteed && Random.value >= DropChance) return;
        if (WorldDropPrefabResolver.ResolveByItemId(ItemId) == null) return;   // まだ道具が作られていない（ビルダー未実行）
        s_firstDone = true;
        s_lastDropTime = Time.time;
        var entry = new LootBurstDropSpawner.DropEntry { itemId = ItemId, count = 1, spawnChance = 1f, useFixedRarity = true, rarity = ItemRarity.Common, rarityRoll = 50 };
        LootBurstDropSpawner.SpawnBurst(source, new[] { entry }, LootBurstDropSpawner.Settings.Default);
        Debug.Log($"[GorotsukiGauntlet] {source.name} が籠手を落とした（{(marked ? "最初の部屋" : guaranteed ? "最初の 1 つ" : "10%")}）");
    }

    /// <summary>装備・背負い・手持ちのどこかに籠手があるか。</summary>
    public static bool PlayerOwns()
    {
        ItemBox box = ItemBox.ResolveInstance();
        if (box == null) return false;
        for (int i = 0; i < 8; i++) if (box.GetEquippedItemId(i) == ItemId) return true;
        for (int i = 0; i < box.InventorySlotCount; i++) if (box.GetInventoryItemId(i) == ItemId) return true;
        for (int i = 0; i < box.HotbarSlotCount; i++) if (box.GetHotbarItemId(i) == ItemId) return true;
        return false;
    }

    static bool LyingOnFloor()
    {
        foreach (var d in Object.FindObjectsByType<WorldDroppedItem>(FindObjectsSortMode.None))
            if (d != null && d.ItemId == ItemId) return true;
        return false;
    }
}
