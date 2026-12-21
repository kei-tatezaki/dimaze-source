using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// ロード画面の「いま何を見せてよいか」を決める材料。
///
///   - 次に入る層（セーブの出撃先 depth）。敵の説明は、その敵がまだ出ない層の前には出さない
///   - そのスロットで既に見せたロード画面。「初めて3層目へ行く前にバンジャを必ず見せる」の判定に使う
///
/// 見せた記録はスロットの横に別ファイルで持つ（死んでも消えない。スロット削除で消える）。
/// ガイドの既読ファイル（PlayerSlotGuideProgressStore）とは分ける ―― あちらはガイド側が
/// 自分の持っている一覧で丸ごと書き直すので、相乗りすると消されることがある。
/// </summary>
public static class LoadingTipContext
{
    const string FileSuffix = "_loading_tips_seen.json";

    [Serializable]
    sealed class SeenFile
    {
        public List<string> seenTipNames = new List<string>();
    }

    /// <summary>デバッグの層移動（F1/F2）が「次はこの層」と一度だけ教えるための上書き。-1 = なし。</summary>
    public static int OverrideNextDepthOnce = -1;

    /// <summary>セーブを持たない起動（デバッグ）で見せた記録。Play を抜けると消える。</summary>
    static readonly HashSet<string> s_sessionSeen = new HashSet<string>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        OverrideNextDepthOnce = -1;
        s_sessionSeen.Clear();
    }

    /// <summary>次に入る層（0=1層目）。分からなければ -1。</summary>
    public static int ResolveNextDepth()
    {
        if (OverrideNextDepthOnce >= 0)
        {
            int d = OverrideNextDepthOnce;
            OverrideNextDepthOnce = -1;
            return d;
        }

        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot || session.ActiveSave == null)
            return -1;

        return DungeonRunSaveBridge.GetPendingDepartDepth(session.ActiveSave.run);
    }

    public static bool HasSeen(LoadingTipDefinition tip)
    {
        if (tip == null)
            return true;

        if (!TryGetSlot(out int slot))
            return s_sessionSeen.Contains(tip.name);

        return Read(slot).Contains(tip.name);
    }

    public static void MarkSeen(LoadingTipDefinition tip)
    {
        if (tip == null)
            return;

        if (!TryGetSlot(out int slot))
        {
            s_sessionSeen.Add(tip.name);
            return;
        }

        HashSet<string> seen = Read(slot);
        if (!seen.Add(tip.name))
            return;

        Write(slot, seen);
    }

    /// <summary>スロット削除のときに呼ぶ。見せた記録も消す（新しく始めた人にはもう一度見せる）。</summary>
    public static void DeleteSlot(int slotIndex)
    {
        if (!LocalFileSaveBackend.IsValidSlotIndex(slotIndex))
            return;
        try
        {
            string path = GetFilePath(slotIndex);
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[LoadingTipContext] Delete failed slot=" + slotIndex + ": " + ex.Message);
        }
    }

    static bool TryGetSlot(out int slot)
    {
        GameSessionState session = GameSessionState.Instance;
        slot = session != null && session.HasActiveSlot ? session.ActiveSlotIndex : -1;
        return slot >= 0 && LocalFileSaveBackend.IsValidSlotIndex(slot);
    }

    static string GetFilePath(int slot) =>
        LocalFileSaveBackend.Instance.GetSlotSidecarFilePath(slot, FileSuffix);

    static HashSet<string> Read(int slot)
    {
        var result = new HashSet<string>();
        try
        {
            string path = GetFilePath(slot);
            if (!File.Exists(path))
                return result;

            SeenFile parsed = JsonUtility.FromJson<SeenFile>(File.ReadAllText(path));
            if (parsed?.seenTipNames != null)
            {
                foreach (string name in parsed.seenTipNames)
                {
                    if (!string.IsNullOrEmpty(name))
                        result.Add(name);
                }
            }
        }
        catch (Exception ex)
        {
            // 読めないだけなら「まだ何も見ていない」で続ける。ロード画面で詰ませない。
            Debug.LogWarning("[LoadingTipContext] Read failed slot=" + slot + ": " + ex.Message);
        }

        return result;
    }

    static void Write(int slot, HashSet<string> seen)
    {
        try
        {
            var payload = new SeenFile { seenTipNames = new List<string>(seen) };
            Directory.CreateDirectory(LocalFileSaveBackend.Instance.SaveDirectoryPath);
            File.WriteAllText(GetFilePath(slot), JsonUtility.ToJson(payload, prettyPrint: true));
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[LoadingTipContext] Write failed slot=" + slot + ": " + ex.Message);
        }
    }
}
