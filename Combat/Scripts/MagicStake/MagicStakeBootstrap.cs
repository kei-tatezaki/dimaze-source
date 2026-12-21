using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 魔力の杭の準備（2026-11-09）。シーンが読まれるたびに:
/// ・杭のアイテム（Resources/MagicStake/Item_MagicStake）を ItemBox に登録する（シーンを書き換えずに済むように）
/// ・プレイヤーに「杭を手に持つ見た目」「杭に引かれる」「ジャンプの入力」を付ける
/// </summary>
public static class MagicStakeBootstrap
{
    static ItemData s_item;
    public static ItemData StakeItem => s_item != null ? s_item : (s_item = Resources.Load<ItemData>("MagicStake/Item_MagicStake"));

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Ensure();
    }

    static void OnSceneLoaded(Scene s, LoadSceneMode m) => Ensure();

    public static void Ensure()
    {
        // 最小版（2026-11-12 本人「杭も消そう」）: 部屋の杭・杭を持つ見た目・杭への食いつきを出さない。ジャンプと縁のぼりは残す
        bool stakes = !SpellEaterMinimalRules.NoStakes;
        if (stakes) DungeonMagicStakePlacer.EnsureInstance();
        ItemBox box = ItemBox.ResolveInstance();
        if (box != null && StakeItem != null)
            box.EnsureItemDataRegistered(StakeItem);
        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null)
        {
            if (stakes && p.GetComponent<PlayerHeldStakeVisual>() == null) p.AddComponent<PlayerHeldStakeVisual>();
            if (stakes && p.GetComponent<MagicStakeGrapple>() == null) p.AddComponent<MagicStakeGrapple>();
            if (p.GetComponent<PlayerJumpInput>() == null && p.GetComponent<SimplePlayerController>() != null) p.AddComponent<PlayerJumpInput>();
            if (p.GetComponent<PlayerLedgeMantle>() == null && p.GetComponent<SimplePlayerController>() != null) p.AddComponent<PlayerLedgeMantle>();   // 縁のぼり（2026-11-10）
        }
    }

    /// <summary>最初の杭を渡す（スペルイーターを手に入れたとき。本数は仮）。</summary>
    public static void GrantStarterStakes(int count)
    {
        if (SpellEaterMinimalRules.NoStakes)
            return;
        ItemBox box = ItemBox.ResolveInstance();
        if (box == null || StakeItem == null)
            return;
        box.EnsureItemDataRegistered(StakeItem);
        for (int i = 0; i < count; i++)
            if (!box.TryAddItemToInventory(StakeItem.itemId))
                break;
        ItemBoxUI.instance?.RefreshAllSlotsUI();
    }
}
