using UnityEditor;
using UnityEngine;

/// <summary>
/// Player プレハブに DIM DECOY 一式（スキル本体・カメラパンチ・命中フラッシュ）が
/// 付いていなければ自動で付ける。
///
/// プレハブ YAML を外部から直接書き換えると、Unity が開いたままの場合に
/// メモリ上の内容で上書きされて消える。エディタ側から AssetDatabase 経由で
/// 追加すれば確実に載る。
///
/// コンパイル直後（ドメインリロード時）に1回だけ走る。既に付いていれば何もしない。
/// 手動でやり直したいときは メニュー DIMAZE/DIM Decoy/Player に Decoy スキルを付ける から。
/// 用が済んだらこのファイルごと消してよい。
/// </summary>
[InitializeOnLoad]
static class PlayerDimDecoySkillInstaller
{
    const string PlayerPrefabPath =
        "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";

    // 追加するコンポーネントを増やしたらこの版数を上げる。
    // SessionState はエディタを開いている間ずっと残るため、版数を変えないと
    // 「既に走った」と判断されて新しいコンポーネントが載らない。
    const string RanKey = "DIMAZE.DimDecoySkillInstaller.Ran.v3";

    static PlayerDimDecoySkillInstaller()
    {
        // ドメインリロードのたびに走らせない（セッション中1回だけ）。
        if (SessionState.GetBool(RanKey, false))
            return;

        SessionState.SetBool(RanKey, true);
        EditorApplication.delayCall += () => Install(false);
    }

    [MenuItem("DIMAZE/DIM Decoy/Player に Decoy 一式を付ける")]
    static void InstallFromMenu() => Install(true);

    static void Install(bool verbose)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (prefab == null)
        {
            if (verbose)
                Debug.LogError($"[DimDecoySkillInstaller] Player プレハブが見つからない: {PlayerPrefabPath}");
            return;
        }

        bool needsNet = prefab.GetComponent<PlayerDrainHoleSkill>() == null;
        bool needsSkill = prefab.GetComponent<PlayerDimDecoySkill>() == null;
        bool needsPunch = prefab.GetComponent<DimDecoyImpactCameraPunch>() == null;
        bool needsFlash = prefab.GetComponent<DimDecoyImpactFlash>() == null;

        if (!needsNet && !needsSkill && !needsPunch && !needsFlash)
        {
            if (verbose)
                Debug.Log("[DimDecoySkillInstaller] すでに全部付いている。何もしない。");
            return;
        }

        // プレハブは必ず LoadPrefabContents 経由で編集する（インスタンス汚染を避ける）。
        GameObject contents = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        try
        {
            var added = new System.Collections.Generic.List<string>();

            // 現行の R は ドレインホール（手元から前方へ押し出す網）。
            // 囮（PlayerDimDecoySkill）はコードごと残すが、入力が競合するので
            // PlayerDrainHoleSkill が Awake で無効化する。敵が増えて囮を別枠のスキルとして
            // 復活させるときは、Net 側の Disable Decoy Skill On Awake を OFF にする。
            if (contents.GetComponent<PlayerDrainHoleSkill>() == null)
            {
                contents.AddComponent<PlayerDrainHoleSkill>();
                added.Add(nameof(PlayerDrainHoleSkill));
            }

            if (contents.GetComponent<PlayerDimDecoySkill>() == null)
            {
                contents.AddComponent<PlayerDimDecoySkill>();
                added.Add(nameof(PlayerDimDecoySkill));
            }

            // 命中時のカメラパンチ。付いていないと命中が「静かに起きる」ままになる。
            if (contents.GetComponent<DimDecoyImpactCameraPunch>() == null)
            {
                contents.AddComponent<DimDecoyImpactCameraPunch>();
                added.Add(nameof(DimDecoyImpactCameraPunch));
            }

            // 命中時の全画面フラッシュ。Canvas は実行時に自前で作るので事前準備は要らない。
            if (contents.GetComponent<DimDecoyImpactFlash>() == null)
            {
                contents.AddComponent<DimDecoyImpactFlash>();
                added.Add(nameof(DimDecoyImpactFlash));
            }

            if (added.Count == 0)
                return;

            PrefabUtility.SaveAsPrefabAsset(contents, PlayerPrefabPath);
            Debug.Log(
                "[DimDecoySkillInstaller] Player に追加した: " + string.Join(", ", added) +
                "。R キー（パッド R2）で ドレインホール を展開できる。");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }
}
