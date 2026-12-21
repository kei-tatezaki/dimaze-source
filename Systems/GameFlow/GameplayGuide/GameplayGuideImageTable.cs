using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Video;

/// <summary>
/// チュートリアルガイド 1 枚ごとの説明画像テーブル。beatId → Sprite。
///
/// <see cref="GameplayGuideDirector"/> は <see cref="GameplayGuideDirector.EnsureExists"/> から
/// 実行時に new GameObject で生えることがある。そのため Inspector 参照で画像を持たせると
/// 経路によっては null になる。Resources から引くこのテーブルなら、どの経路で生えても同じ絵が出る。
///
/// 既定アセットは Resources 直下の <c>GameplayGuideImageTable_Default</c>。
/// 差し替えたいときは <see cref="SetTable"/>（<see cref="InputGlyphTable"/> と同じ流儀）。
/// </summary>
[CreateAssetMenu(fileName = "GameplayGuideImageTable", menuName = "RogueAI/UI/Gameplay Guide Image Table")]
public sealed class GameplayGuideImageTable : ScriptableObject
{
    [Serializable]
    public struct Entry
    {
        [Tooltip("GameplayGuideBeatIds の値（例: interact, attack, drain_hole, keyholder, lock_on）")]
        public string beatId;

        [Tooltip("説明画像。未設定なら枠だけ出る（レイアウトは崩れない）")]
        public Sprite image;

        [Tooltip("パッド操作時に差し替える画像。未設定なら image をそのまま使う")]
        public Sprite padImage;

        [Tooltip("説明動画。設定すると image より優先してループ再生する（音声は鳴らさない）")]
        public VideoClip video;

        [Tooltip("パッド操作時に差し替える動画。未設定なら video をそのまま使う")]
        public VideoClip padVideo;
    }

    [SerializeField] Entry[] entries;

    const string DefaultResourcePath = "GameplayGuideImageTable_Default";

    static GameplayGuideImageTable tableOverride;
    static GameplayGuideImageTable cachedDefaultTable;

    Dictionary<string, Entry> lookup;

    public static GameplayGuideImageTable ActiveTable =>
        tableOverride != null ? tableOverride : EnsureDefaultTable();

    public static void SetTable(GameplayGuideImageTable table) => tableOverride = table;

    public static GameplayGuideImageTable EnsureDefaultTable()
    {
        if (tableOverride != null)
            return tableOverride;

        if (cachedDefaultTable != null)
            return cachedDefaultTable;

        cachedDefaultTable = Resources.Load<GameplayGuideImageTable>(DefaultResourcePath);
        return cachedDefaultTable;
    }

    /// <summary>
    /// beatId に対応する画像。テーブルが無い／未登録／Sprite 未設定なら null。
    /// null は「枠だけ出す」の意味で、呼び出し側で分岐する必要はない。
    /// </summary>
    public static Sprite Resolve(string beatId, bool pad = false)
    {
        GameplayGuideImageTable table = ActiveTable;
        return table != null ? table.Lookup(beatId, pad) : null;
    }

    public Sprite Lookup(string beatId, bool pad = false)
    {
        if (string.IsNullOrWhiteSpace(beatId))
            return null;

        EnsureLookupBuilt();
        if (!lookup.TryGetValue(beatId.Trim(), out Entry entry))
            return null;

        if (pad && entry.padImage != null)
            return entry.padImage;

        return entry.image;
    }

    /// <summary>
    /// beatId に対応する動画。テーブルが無い／未登録／VideoClip 未設定なら null。
    /// null は「動画は無いので静止画で出す」の意味。
    /// </summary>
    public static VideoClip ResolveVideo(string beatId, bool pad = false)
    {
        GameplayGuideImageTable table = ActiveTable;
        return table != null ? table.LookupVideo(beatId, pad) : null;
    }

    public VideoClip LookupVideo(string beatId, bool pad = false)
    {
        if (string.IsNullOrWhiteSpace(beatId))
            return null;

        EnsureLookupBuilt();
        if (!lookup.TryGetValue(beatId.Trim(), out Entry entry))
            return null;

        if (pad && entry.padVideo != null)
            return entry.padVideo;

        return entry.video;
    }

    void EnsureLookupBuilt()
    {
        if (lookup != null)
            return;

        lookup = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        if (entries == null)
            return;

        for (int i = 0; i < entries.Length; i++)
        {
            Entry entry = entries[i];
            if (string.IsNullOrWhiteSpace(entry.beatId))
                continue;

            lookup[entry.beatId.Trim()] = entry;
        }
    }

    void OnEnable() => lookup = null;
}
