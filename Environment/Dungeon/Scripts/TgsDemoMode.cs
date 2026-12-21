using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// TGS2026 ブース用デモの層プラン。設計: Docs/TGS2026_DemoBuild_Design.md
///
/// 層は 1層目 → 3層目 → 5層目（depth 0 → 2 → 4）だけを使う。depth 1 / 3 は生成しない。
/// 拠点（ShopScene）を経由するのは層1の直後だけで、層3→層5は直行する。
///
/// 有効化は DungeonRunController の tgsDemoMode（Inspector）から Awake で流し込む。
/// ここを直接書き換えないこと。製品版では必ず OFF。
/// </summary>
public static class TgsDemoMode
{
    /// <summary>DungeonRunController.Awake から流し込まれる。</summary>
    public static bool Enabled;

    /// <summary>
    /// 固定編成表（<see cref="TgsFixedSpawnTable"/>）を使うか。
    /// TGSモードだけでなく、体験版の層1固定編成でも立てる。DungeonRunController.Awake から流し込まれる。
    /// </summary>
    public static bool UseFixedSpawnTable;

    /// <summary>
    /// 見張り（BeholderWatcherAI）を鍵持ちに優先するか。
    /// 体験版の層1で「奪わないと鍵が取れない」を保証するために立てる。
    /// </summary>
    public static bool PreferWatcherKeyholder;

    /// <summary>使う depth。1層目=0 / 3層目=2 / 5層目(ボス層)=4。</summary>
    public static readonly int[] Plan = { 0, 2, 4 };

    /// <summary>拠点を経由する層。層1の直後だけ通す。</summary>
    public const int ShopAfterDepth = 0;

    // Domain Reload 無効でも Play のたびに必ず落ちるようにする。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState()
    {
        Enabled = false;
        UseFixedSpawnTable = false;
        PreferWatcherKeyholder = false;
    }

    public static bool ShouldEnterShopAfter(int depth) => depth == ShopAfterDepth;

    /// <summary>depth をプラン上の値へ切り上げる。プランを超えていたらそのまま返す。</summary>
    public static int SnapDepth(int depth)
    {
        for (int i = 0; i < Plan.Length; i++)
        {
            if (Plan[i] >= depth)
                return Plan[i];
        }
        return depth;
    }

    /// <summary>次に行くべき depth。最終層ならそのまま返す。</summary>
    public static int NextDepth(int fromDepth)
    {
        for (int i = 0; i < Plan.Length; i++)
        {
            if (Plan[i] > fromDepth)
                return Plan[i];
        }
        return fromDepth;
    }

    public static bool IsLastDepth(int depth) => depth >= Plan[Plan.Length - 1];

    // ---------------------------------------------------------------- TGSボーナス

    /// <summary>
    /// ブース用の初期所持金。層1が2部屋しかなく稼ぎが薄いので、
    /// 拠点での買い物が必ず発生するように固定で配る。
    /// </summary>
    public const float StartingGold = 1000f;

    // ---------------------------------------------------------------- 演出中のUI

    /// <summary>
    /// 画面を占有する演出のあいだ、ゲーム中の UI を伏せる。
    /// ScreenSpaceOverlay の Canvas はカメラより必ず手前に描かれるので、
    /// 演出カメラを立てても HUD だけが残って浮いて見える。
    /// ロード表示と暗幕は畳む側なので触らない。
    /// </summary>
    public static List<Canvas> HideGameplayUi()
    {
        var hidden = new List<Canvas>();
        Canvas[] all = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            Canvas c = all[i];
            if (c == null || !c.enabled || !c.isRootCanvas)
                continue;
            if (c.renderMode != RenderMode.ScreenSpaceOverlay)
                continue;
            if (c.GetComponentInParent<SceneLoadOverlay>() != null)
                continue;
            if (c.name.Contains("SceneTransitionFadeCanvas"))
                continue;

            c.enabled = false;
            hidden.Add(c);
        }

        return hidden;
    }

    /// <summary>伏せた UI を元に戻す。</summary>
    public static void RestoreGameplayUi(List<Canvas> hidden)
    {
        if (hidden == null)
            return;

        for (int i = 0; i < hidden.Count; i++)
        {
            if (hidden[i] != null)
                hidden[i].enabled = true;
        }

        hidden.Clear();
    }

    // ---------------------------------------------------------------- 鍵持ち

    /// <summary>
    /// 鍵持ちに昇格させたい敵の名前。ブースでは鍵持ちがブレると
    /// 「誰を倒せば進めるのか」が客ごとに変わってしまうので固定する。
    /// ゴロツキ主は倒さず抜けられる設計なので、鍵は持たせない。
    /// </summary>
    public const string KeyholderNameHint = "ゴロツキ";

    /// <summary>
    /// 見張り（Beholder_Watcher）も鍵持ちに優先する。
    /// 層1部屋2は見張り1体だけなので元から見張りが持つ。
    /// 層3部屋2（業火のウィザード＋見張り×2）は、指定しないと部屋の中心に近い敵＝業火のウィザードが持ちうるので、見張りに寄せる。
    /// 見張りが2体いるときは部屋の中心に近いほう。
    /// （2026-09-15 自分: 層3は氷結→業火の順に変更、部屋2の鍵は見張り。以前は氷結のウィザードが鍵持ち）
    /// </summary>
    public static bool IsPreferredKeyholder(GameObject go)
    {
        if ((!Enabled && !PreferWatcherKeyholder) || go == null)
            return false;

        string n = go.name;
        if (Enabled && n.StartsWith(KeyholderNameHint) && !n.Contains("主"))
            return true;

        return go.GetComponentInChildren<BeholderWatcherAI>(true) != null;
    }

    /// <summary>層1に入るたびに所持金を <see cref="StartingGold"/> へ揃える。</summary>
    public static void GrantStartingGold()
    {
        // 層1に入り直した＝新しい客の走り。リザルトに出す「稼いだゴールド」もここで 0 に戻す。
        // 初期所持金は下で walletGold に直接書くので、稼ぎには数えられない。
        TgsRunRecord.ResetRun();

        GameSessionState session = GameSessionState.Instance;
        if (session == null || !session.HasActiveSlot)
            return;

        session.ActiveSave.walletGold = StartingGold;
        Debug.Log($"[TGSデモ] 初期所持金を {StartingGold:0} G に揃えました。");
    }
}
