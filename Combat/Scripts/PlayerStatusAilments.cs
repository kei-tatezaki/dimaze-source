using UnityEngine;

/// <summary>
/// プレイヤー状態異常の共通入口。どこからでも Apply / Remove できる。
/// </summary>
public static class PlayerStatusAilments
{
    public static PlayerStatusAilmentController FindController(GameObject player = null)
    {
        if (player == null)
        {
            player = GameObject.FindGameObjectWithTag("Player");
            if (player == null)
                return null;
        }

        return player.GetComponentOrNull<PlayerStatusAilmentController>()
            ?? player.GetComponentInChildren<PlayerStatusAilmentController>(true);
    }

    public static bool Apply(PlayerStatusAilmentDefinition definition, GameObject player = null, int level = 1)
    {
        PlayerStatusAilmentController controller = FindController(player);
        return controller != null && controller.Apply(definition, level);
    }

    public static bool Apply(PlayerStatusAilmentKind kind, GameObject player = null, int level = 1)
    {
        PlayerStatusAilmentController controller = FindController(player);
        return controller != null && controller.Apply(kind, level);
    }

    public static bool Remove(PlayerStatusAilmentKind kind, GameObject player = null)
    {
        PlayerStatusAilmentController controller = FindController(player);
        return controller != null && controller.Remove(kind);
    }

    public static void ClearAll(GameObject player = null)
    {
        PlayerStatusAilmentController controller = FindController(player);
        controller?.ClearAll();
    }

    public static bool IsActive(PlayerStatusAilmentKind kind, GameObject player = null)
    {
        PlayerStatusAilmentController controller = FindController(player);
        return controller != null && controller.IsActive(kind);
    }

    public static float GetRemainingSeconds(PlayerStatusAilmentKind kind, GameObject player = null)
    {
        PlayerStatusAilmentController controller = FindController(player);
        return controller != null ? controller.GetRemainingSeconds(kind) : 0f;
    }

    public static int GetLevel(PlayerStatusAilmentKind kind, GameObject player = null)
    {
        PlayerStatusAilmentController controller = FindController(player);
        return controller != null ? controller.GetLevel(kind) : 0;
    }
}
