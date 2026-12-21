using UnityEngine;



/// <summary>セーブ上のスタミナ購入回数を <see cref="PlayerLocomotionStamina"/> へ反映する。</summary>

public static class StaminaUpgradeRuntime

{

    public static StaminaUpgradeCatalog ResolveCatalog()

    {

        GuildUpgradeShopPanelUI shop = GuildUpgradeShopPanelUI.Instance;

        if (shop != null)

        {

            StaminaUpgradeCatalog fromShop = shop.FindStaminaUpgradeCatalog("stamina");

            if (fromShop != null)

                return fromShop;

        }



        GuildUpgradeStaminaPageUI page = Object.FindFirstObjectByType<GuildUpgradeStaminaPageUI>(FindObjectsInactive.Include);

        return page != null ? page.Catalog : null;

    }



    public static void ApplyFromActiveSave()

    {

        GameSessionState session = GameSessionState.Instance;

        if (session == null || !session.HasActiveSlot)

            return;



        GameSlotSaveData save = session.ActiveSave;

        save.MigrateLegacyStaminaPurchases();

        ApplyPurchases(save.staminaMaxUpgradePurchases, save.staminaRegenUpgradePurchases, ResolveCatalog());

    }



    public static void ApplyPurchases(int maxPurchases, int regenPurchases, StaminaUpgradeCatalog catalog)

    {

        PlayerLocomotionStamina stamina = PlayerLocomotionStamina.FindPlayerInstance();

        if (stamina == null)

            return;



        if (catalog == null)

        {

            stamina.ApplyMetaUpgrades(0f, 0f);

            return;

        }



        catalog.ComputeBonuses(maxPurchases, regenPurchases, out float maxBonus, out float regenBonus);

        stamina.ApplyMetaUpgrades(maxBonus, regenBonus);

    }

}

