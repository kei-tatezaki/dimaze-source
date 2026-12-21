using System;
using UnityEngine;

/// <summary>
/// ドレインホールを「今このランで持っているか」だけを持つ場所。
///
/// <b>なぜコンポーネントの enabled を使わないのか。</b>
/// <see cref="PlayerDrainHoleSkill"/> と同じ GameObject には
/// <c>DrainHoleBoxProbe</c> / <c>DrainHoleUpperBodyAim</c> が乗っていて、
/// どちらも Awake で本体への参照を掴む。コンポーネントごと落とすと
/// その参照解決が壊れる（あるいは解決順に依存する）ので、
/// <b>実体は生かしたまま、口だけ閉じる</b>。
/// 入力・HUD・ガイドの3か所が、ここ一箇所を見て同じ答えを出す。
///
/// <b>リセットの置き場所。</b>既存のランリセットに合わせてある
/// （<c>RunSaveRuntimeBridge.ApplyPlayerLearnedSkills</c> のコメントが基準）:
/// <list type="bullet">
/// <item>プレイヤー実体の作り直し … <see cref="PlayerDrainHoleSkill"/> の Awake</item>
/// <item>死亡時 … <see cref="PlayerSkillRegistry.ResetSkillsOnDeath"/></item>
/// </list>
/// Player は DontDestroyOnLoad なので、層をまたいだだけでは落ちない。
/// つまり「1階で拾ったドレインホールは、そのランの間ずっと持っている」。
/// </summary>
public static class DrainHoleGrantState
{
    static bool s_granted;
    static bool s_orbPlaced;

    /// <summary>拾い終わっているか。</summary>
    public static bool IsGranted => s_granted;

    /// <summary>
    /// 今の層に、実際に拾える球が置かれているか。
    ///
    /// <b>これは詰み防止の口。</b>スタート部屋のレバーはドレインホールを要求するので、
    /// 何かの理由で球が置けなかった層では<b>レバーが永久に引けなくなる</b>
    /// ―― 部屋から一歩も出られないランになる。
    /// 置けなかったことが分かっているときは、要求そのものを取り下げる。
    /// 「拾っていないのに引ける」より「二度と進めない」ほうが遥かに悪い。
    /// </summary>
    public static bool OrbAvailable => s_orbPlaced;

    /// <summary>設置役が Rebuild のたびに、置けたか置けなかったかを報告する。</summary>
    public static void NotifyOrbPlaced(bool placed)
    {
        s_orbPlaced = placed;

        // メイン目標「渦に触れろ」は球と一緒に出し入れする（球が無い層で目標だけ出ると詰む）
        if (placed && !s_granted)
            MainObjectives.BeginDrainHole();
        else if (!placed && !s_granted)
            MainObjectives.EndDrainHole();
    }

    /// <summary>
    /// 拾った瞬間の実時間。まだ拾っていなければ 0。
    ///
    /// <b>実時間で持つ理由。</b>取得の瞬間はヒットストップで <c>Time.timeScale</c> が
    /// 0.04 まで落ちている。通常時間で測ると、止まっている間は時計が進まないので
    /// 「取得から N 秒後」が体感と合わない。
    ///
    /// 操作ガイドがこれを見て、獲得演出に被らないよう間を置いてから出る。
    /// </summary>
    public static float GrantedAtUnscaledTime { get; private set; }

    /// <summary>拾ってから実時間で何秒経ったか。まだ拾っていなければ 0。</summary>
    public static float SecondsSinceGrant =>
        s_granted ? Mathf.Max(0f, Time.unscaledTime - GrantedAtUnscaledTime) : 0f;

    /// <summary>所持状態が変わった。HUD の貼り直しなどに使う。</summary>
    public static event Action Changed;

    /// <summary>スタート部屋のオーブに触れた。</summary>
    public static void Grant()
    {
        if (s_granted)
            return;

        s_granted = true;
        GrantedAtUnscaledTime = Time.unscaledTime;
        Changed?.Invoke();
    }

    /// <summary>
    /// 中断セーブから再開した。拾った演出は無いので <see cref="GrantedAtUnscaledTime"/> は 0 のまま
    /// ―― ガイド待ちのロック（PlayerDrainHoleSkill.IsWaitingForGuide）も掛からない。
    /// </summary>
    public static void RestoreFromSave()
    {
        if (s_granted)
            return;

        s_granted = true;
        GrantedAtUnscaledTime = 0f;
        Changed?.Invoke();
    }

    /// <summary>新しいランが始まった。次のスタート部屋で拾い直す。</summary>
    public static void RevokeForNewRun()
    {
        if (!s_granted)
            return;

        s_granted = false;
        Changed?.Invoke();
    }

    // ドメインリロードを切った Play で前回の値と購読が残らないようにする。
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_granted = false;
        s_orbPlaced = false;
        GrantedAtUnscaledTime = 0f;
        Changed = null;
    }
}
