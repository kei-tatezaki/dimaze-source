using System;
using System.IO;
using UnityEngine;

/// <summary>ゲームオーバー後もスロット単位で残すメタ進行（配布ポイント・インベントリ拡張・スタミナ強化）。</summary>
public static class PlayerSlotMetaProgressStore
{
    const string FileSuffix = "_meta_progress.json";

    [Serializable]
    sealed class MetaProgressFile
    {
        public int clearPoints;
        public int unlockedInventorySlots = GameSlotSaveData.DefaultInventorySlots;
        public int unlockedHotbarSlots = GameSlotSaveData.DefaultHotbarSlots;
        public int staminaMaxUpgradePurchases;
        public int staminaRegenUpgradePurchases;
        public int staminaUpgradePurchases;
    }

    /// <summary>sidecar の読み取り結果。在るのに読めない時は消してはいけない。</summary>
    public enum ReadStatus { Ok, Missing, Unreadable }

    /// <summary>マージして sidecar を消してよいか。読めた時だけ（在るのに読めない時は触らない）。</summary>
    public static bool ShouldMergeAndDelete(ReadStatus status) => status == ReadStatus.Ok;

    public static string GetFilePath(int slotIndex) =>
        LocalFileSaveBackend.Instance.GetSlotSidecarFilePath(slotIndex, FileSuffix);

    public static void Read(
        int slotIndex,
        out int clearPoints,
        out int unlockedInventorySlots,
        out int unlockedHotbarSlots,
        out int staminaMaxUpgradePurchases,
        out int staminaRegenUpgradePurchases)
    {
        Read(slotIndex, out clearPoints, out unlockedInventorySlots, out unlockedHotbarSlots,
            out staminaMaxUpgradePurchases, out staminaRegenUpgradePurchases, out _);
    }

    /// <summary>status で「読めた / 無い / 在るのに読めない」を返す版。</summary>
    public static void Read(
        int slotIndex,
        out int clearPoints,
        out int unlockedInventorySlots,
        out int unlockedHotbarSlots,
        out int staminaMaxUpgradePurchases,
        out int staminaRegenUpgradePurchases,
        out ReadStatus status)
    {
        status = ReadStatus.Missing;
        clearPoints = 0;
        unlockedInventorySlots = GameSlotSaveData.DefaultInventorySlots;
        unlockedHotbarSlots = GameSlotSaveData.DefaultHotbarSlots;
        staminaMaxUpgradePurchases = 0;
        staminaRegenUpgradePurchases = 0;
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return;

        string path = GetFilePath(slotIndex);
        if (!File.Exists(path))
            return;

        try
        {
            status = ReadStatus.Unreadable;   // 最後まで読めて初めて Ok にする
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return;

            MetaProgressFile parsed = JsonUtility.FromJson<MetaProgressFile>(json);
            if (parsed == null)
                return;

            clearPoints = Mathf.Max(0, parsed.clearPoints);
            unlockedInventorySlots = NormalizeBackpackSlots(parsed.unlockedInventorySlots);
            unlockedHotbarSlots = NormalizeHotbarSlots(parsed.unlockedHotbarSlots);
            MigrateLegacyStaminaPurchases(
                parsed.staminaUpgradePurchases,
                ref parsed.staminaMaxUpgradePurchases,
                ref parsed.staminaRegenUpgradePurchases);
            staminaMaxUpgradePurchases = Mathf.Max(0, parsed.staminaMaxUpgradePurchases);
            staminaRegenUpgradePurchases = Mathf.Max(0, parsed.staminaRegenUpgradePurchases);
            status = ReadStatus.Ok;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PlayerSlotMetaProgressStore] Read failed slot=" + slotIndex + ": " + ex.Message);
        }
    }

    public static void Write(
        int slotIndex,
        int clearPoints,
        int unlockedInventorySlots,
        int unlockedHotbarSlots,
        int staminaMaxUpgradePurchases,
        int staminaRegenUpgradePurchases)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return;

        int normalizedBackpack = NormalizeBackpackSlots(unlockedInventorySlots);
        int normalizedHotbar = NormalizeHotbarSlots(unlockedHotbarSlots);
        int normalizedMax = Mathf.Max(0, staminaMaxUpgradePurchases);
        int normalizedRegen = Mathf.Max(0, staminaRegenUpgradePurchases);
        if (clearPoints <= 0
            && normalizedBackpack <= GameSlotSaveData.DefaultInventorySlots
            && normalizedHotbar <= GameSlotSaveData.DefaultHotbarSlots
            && normalizedMax <= 0
            && normalizedRegen <= 0)
        {
            Delete(slotIndex);
            return;
        }

        try
        {
            Directory.CreateDirectory(LocalFileSaveBackend.Instance.SaveDirectoryPath);
            var payload = new MetaProgressFile
            {
                clearPoints = Mathf.Max(0, clearPoints),
                unlockedInventorySlots = normalizedBackpack,
                unlockedHotbarSlots = normalizedHotbar,
                staminaMaxUpgradePurchases = normalizedMax,
                staminaRegenUpgradePurchases = normalizedRegen,
            };
            string finalPath = GetFilePath(slotIndex);
            string tmpPath = finalPath + ".tmp";
            string json = JsonUtility.ToJson(payload, prettyPrint: true);
            try
            {
                // tmp へ書いて fsync → 差し替え（途中で落ちても本体は無傷）
                using (var stream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(true);
                }
                if (File.Exists(finalPath))
                    File.Replace(tmpPath, finalPath, null, true);
                else
                    File.Move(tmpPath, finalPath);
            }
            catch (Exception)
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch (Exception) { }
                throw;   // 外の catch でログ
            }
        }
        catch (Exception ex)
        {
            Debug.LogError("[PlayerSlotMetaProgressStore] Write failed slot=" + slotIndex + ": " + ex.Message);
        }
    }

    public static void Delete(int slotIndex)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return;

        string path = GetFilePath(slotIndex);
        if (!File.Exists(path))
            return;

        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            Debug.LogError("[PlayerSlotMetaProgressStore] Delete failed slot=" + slotIndex + ": " + ex.Message);
        }
    }

    /// <summary>旧 Game Over sidecar が残っていれば main save に max マージして削除する。</summary>
    public static bool MergeIntoSaveAndDeleteSidecar(GameSlotSaveData save)
    {
        if (save == null || !LocalFileSaveBackend.IsValidSlotIndex(save.slotIndex))
            return false;

        string path = GetFilePath(save.slotIndex);
        if (!File.Exists(path))
            return false;

        Read(
            save.slotIndex,
            out int sideClearPoints,
            out int sideBackpack,
            out int sideHotbar,
            out int sideStaminaMax,
            out int sideStaminaRegen,
            out ReadStatus sideStatus);
        if (!ShouldMergeAndDelete(sideStatus))
        {
            // 在るのに読めない sidecar は消さない（進行が失われる）。.corrupt へ退避して知らせる
            if (sideStatus == ReadStatus.Unreadable)
                QuarantineUnreadable(save.slotIndex, path);
            return false;
        }
        save.clearPoints = Mathf.Max(save.clearPoints, sideClearPoints);
        save.unlockedInventorySlots = Mathf.Max(
            NormalizeBackpackSlots(save.unlockedInventorySlots),
            NormalizeBackpackSlots(sideBackpack));
        save.unlockedHotbarSlots = Mathf.Max(
            NormalizeHotbarSlots(save.unlockedHotbarSlots),
            NormalizeHotbarSlots(sideHotbar));
        save.staminaMaxUpgradePurchases = Mathf.Max(save.staminaMaxUpgradePurchases, sideStaminaMax);
        save.staminaRegenUpgradePurchases = Mathf.Max(save.staminaRegenUpgradePurchases, sideStaminaRegen);
        Delete(save.slotIndex);
        return true;
    }

    static void QuarantineUnreadable(int slotIndex, string path)
    {
        try
        {
            string corrupt = path + ".corrupt";
            if (File.Exists(corrupt)) File.Delete(corrupt);
            File.Move(path, corrupt);
            Debug.LogError("[PlayerSlotMetaProgressStore] slot=" + slotIndex
                + " のメタ進行ファイルが読めないため .corrupt へ退避しました（マージも削除もしていません）。");
        }
        catch (Exception ex)
        {
            Debug.LogError("[PlayerSlotMetaProgressStore] slot=" + slotIndex + " の退避に失敗: " + ex.Message);
        }
    }

    static void MigrateLegacyStaminaPurchases(int legacyPurchases, ref int maxPurchases, ref int regenPurchases)
    {
        if (maxPurchases > 0 || regenPurchases > 0)
            return;

        if (legacyPurchases <= 0)
            return;

        maxPurchases = legacyPurchases;
        regenPurchases = legacyPurchases;
    }

    static int NormalizeBackpackSlots(int value) =>
        Mathf.Clamp(
            value < GameSlotSaveData.DefaultInventorySlots ? GameSlotSaveData.DefaultInventorySlots : value,
            GameSlotSaveData.DefaultInventorySlots,
            GameSlotSaveData.MaxInventorySlots);

    static int NormalizeHotbarSlots(int value) =>
        Mathf.Clamp(
            value < GameSlotSaveData.DefaultHotbarSlots ? GameSlotSaveData.DefaultHotbarSlots : value,
            GameSlotSaveData.DefaultHotbarSlots,
            GameSlotSaveData.MaxHotbarSlots);
}
