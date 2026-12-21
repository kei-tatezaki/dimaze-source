using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// ゲームオーバーで Run セーブが消えても、習得スキルだけスロット単位で残す sidecar。
/// </summary>
public static class PlayerSlotLearnedSkillsStore
{
    const string FileSuffix = "_learned_skills.json";

    [Serializable]
    sealed class LearnedSkillsFile
    {
        public List<string> skillIds = new List<string>();
    }

    public static string GetFilePath(int slotIndex) =>
        LocalFileSaveBackend.Instance.GetSlotSidecarFilePath(slotIndex, FileSuffix);

    public static List<string> Read(int slotIndex)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return new List<string>();

        string path = GetFilePath(slotIndex);
        if (!File.Exists(path))
            return new List<string>();

        try
        {
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return new List<string>();

            LearnedSkillsFile parsed = JsonUtility.FromJson<LearnedSkillsFile>(json);
            if (parsed?.skillIds == null || parsed.skillIds.Count == 0)
                return new List<string>();

            return CloneUnique(parsed.skillIds);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PlayerSlotLearnedSkillsStore] Read failed slot=" + slotIndex + ": " + ex.Message);
            return new List<string>();
        }
    }

    public static void Write(int slotIndex, IReadOnlyList<string> skillIds)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return;

        List<string> unique = CloneUnique(skillIds);
        if (unique.Count == 0)
        {
            Delete(slotIndex);
            return;
        }

        try
        {
            Directory.CreateDirectory(LocalFileSaveBackend.Instance.SaveDirectoryPath);
            var payload = new LearnedSkillsFile { skillIds = unique };
            File.WriteAllText(GetFilePath(slotIndex), JsonUtility.ToJson(payload, prettyPrint: true));
        }
        catch (Exception ex)
        {
            Debug.LogError("[PlayerSlotLearnedSkillsStore] Write failed slot=" + slotIndex + ": " + ex.Message);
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
            Debug.LogError("[PlayerSlotLearnedSkillsStore] Delete failed slot=" + slotIndex + ": " + ex.Message);
        }
    }

    public static List<string> MergeUnique(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var merged = new List<string>();
        AppendUnique(merged, a);
        AppendUnique(merged, b);
        return merged;
    }

    static List<string> CloneUnique(IReadOnlyList<string> source)
    {
        var clone = new List<string>();
        AppendUnique(clone, source);
        return clone;
    }

    static void AppendUnique(List<string> dest, IReadOnlyList<string> source)
    {
        if (dest == null || source == null)
            return;

        for (int i = 0; i < source.Count; i++)
        {
            string id = source[i];
            if (string.IsNullOrEmpty(id) || dest.Contains(id))
                continue;

            dest.Add(id);
        }
    }
}
