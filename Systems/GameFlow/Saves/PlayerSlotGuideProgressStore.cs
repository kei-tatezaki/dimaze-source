using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// スロット単位の「ゲームプレイガイド（チュートリアル）をどこまで見たか」。
///
/// メタ進行 (<see cref="PlayerSlotMetaProgressStore"/>) とは別ファイルにしてある。
/// 理由は寿命が違うから ―― メタ進行は死亡ワイプで消えるが、こちらは
/// <b>死んでも消えない</b>。一度説明を読んだ人に、死んだからといって
/// 同じ説明をもう一度見せる意味はない。
///
/// 消えるのは次の 2 つだけ:
///   1. タイトルのスロット削除ボタン（＝プレイヤーが明示的に全消しした）
///   2. タイトルのガイドリセットボタン（＝展示で次の来場者に見せ直す）
/// </summary>
public static class PlayerSlotGuideProgressStore
{
    const string FileSuffix = "_guide_progress.json";

    [Serializable]
    sealed class GuideProgressFile
    {
        public List<string> seenBeatIds = new List<string>();
    }

    public static string GetFilePath(int slotIndex) =>
        LocalFileSaveBackend.Instance.GetSlotSidecarFilePath(slotIndex, FileSuffix);

    /// <summary>スロットの既視ビート ID を読む。無ければ空集合。</summary>
    public static HashSet<string> Read(int slotIndex)
    {
        var result = new HashSet<string>();
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return result;

        string path = GetFilePath(slotIndex);
        if (!File.Exists(path))
            return result;

        try
        {
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
                return result;

            GuideProgressFile parsed = JsonUtility.FromJson<GuideProgressFile>(json);
            if (parsed?.seenBeatIds == null)
                return result;

            for (int i = 0; i < parsed.seenBeatIds.Count; i++)
            {
                string id = parsed.seenBeatIds[i];
                if (!string.IsNullOrEmpty(id))
                    result.Add(id);
            }
        }
        catch (Exception ex)
        {
            // 読めないだけなら「まだ何も見ていない」で続行する。ここで詰ませない。
            Debug.LogWarning("[PlayerSlotGuideProgressStore] Read failed slot=" + slotIndex + ": " + ex.Message);
        }

        return result;
    }

    public static void Write(int slotIndex, IEnumerable<string> seenBeatIds)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return;

        var payload = new GuideProgressFile();
        if (seenBeatIds != null)
        {
            foreach (string id in seenBeatIds)
            {
                if (!string.IsNullOrEmpty(id) && !payload.seenBeatIds.Contains(id))
                    payload.seenBeatIds.Add(id);
            }
        }

        if (payload.seenBeatIds.Count == 0)
        {
            Delete(slotIndex);
            return;
        }

        try
        {
            Directory.CreateDirectory(LocalFileSaveBackend.Instance.SaveDirectoryPath);
            File.WriteAllText(GetFilePath(slotIndex), JsonUtility.ToJson(payload, prettyPrint: true));
        }
        catch (Exception ex)
        {
            Debug.LogError("[PlayerSlotGuideProgressStore] Write failed slot=" + slotIndex + ": " + ex.Message);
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
            Debug.LogError("[PlayerSlotGuideProgressStore] Delete failed slot=" + slotIndex + ": " + ex.Message);
        }
    }

    /// <summary>タイトル画面の進捗表示用。セーブをロードせずに数だけ数える。</summary>
    public static int CountSeen(int slotIndex) => Read(slotIndex).Count;

    /// <summary>そのスロットでガイドを一通り見終えているか（＝チュートリアル済み判定）。</summary>
    public static bool HasCompletedAll(int slotIndex)
    {
        HashSet<string> seen = Read(slotIndex);
        string[] all = GameplayGuideBeatIds.All;
        for (int i = 0; i < all.Length; i++)
        {
            if (!seen.Contains(all[i]))
                return false;
        }

        return all.Length > 0;
    }
}
