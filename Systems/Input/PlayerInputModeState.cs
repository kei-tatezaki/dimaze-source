using System;
using UnityEngine;

/// <summary>
/// プレイヤー入力の有効/無効を UI モードで一元管理する。
/// Inventory / SystemMenu / Dialogue 中は Gameplay 操作（移動・カメラ・攻撃等の新規入力）を止める。
/// Inventory / SystemMenu 中は GameplayMenuPause により時間も停止する。
/// </summary>
public static class PlayerInputModeState
{
    public enum Mode
    {
        Gameplay = 0,
        Inventory = 1,
        Dialogue = 2,
        SystemMenu = 3,
        /// <summary>ギルド納品パネル。移動のみ許可（視点操作・戦闘入力は不可）。</summary>
        GuildSettlement = 4,
    }

    static bool entryLoadingBlock;
    static bool cinematicBlock;
    static bool gameplayGuideBlock;

    public static Mode Current => UiPanelStack.GetInputMode();

    public static bool IsGameplayGuideLocked => gameplayGuideBlock;

    public static bool IsCinematicBlockActive => cinematicBlock;

    /// <summary>タイトルからの開始直後など、ロード明けで操作を止めている間。</summary>
    public static bool IsEntryLoadingBlockActive => entryLoadingBlock;

    public static bool IsGameplay =>
        Current == Mode.Gameplay && !entryLoadingBlock && !cinematicBlock && !gameplayGuideBlock;

    public static bool AllowsWorldInteraction =>
        UiPanelStack.AllowsWorldInteraction && !entryLoadingBlock && !gameplayGuideBlock;
    public static bool AllowsCameraLook => IsGameplay;
    public static bool AllowsCharacterMove => IsGameplay || Current == Mode.GuildSettlement;
    public static bool AllowsCombatInput => IsGameplay;

    public static event Action<Mode> ModeChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Initialize()
    {
        UiPanelStack.Changed -= OnPanelStackChanged;
        UiPanelStack.Changed += OnPanelStackChanged;
        ForceClearAllBlocks();
    }

    /// <summary>
    /// 演出 / ロード / ガイドの入力ブロックを全部剥がし、UI パネルスタックも畳む。
    ///
    /// <para>
    /// このクラスは static なので、値はシーンをまたいでも消えない。エディタでは
    /// 再生のたびにドメインリロードが走って初期化されるため気付きにくいが、
    /// ビルドではプロセスが生きている限り前のプレイの状態が残り続ける。
    /// 演出の途中でタイトルへ戻る経路（体験版エンド・ゲームオーバー・ESC メニュー）では
    /// ブロックを false に戻す側のコードが走らないまま次のプレイへ持ち越され、
    /// 2 回目の開始直後にプレイヤーだけ動けなくなる。タイトルで必ずここを通すこと。
    /// </para>
    /// </summary>
    public static void ForceClearAllBlocks()
    {
        entryLoadingBlock = false;
        cinematicBlock = false;
        gameplayGuideBlock = false;

        // パネルスタックを畳むと Changed 経由で GameplayMenuPause も解除され、
        // 残っていた timeScale = 0 が戻る。
        UiPanelStack.ForceClearAll();
        NotifyChanged();
    }

    /// <summary>ゲーム案内演出中は移動・視点・バックパック等を止める（ESC メニューは別扱い）。</summary>
    public static void SetGameplayGuideBlock(bool block)
    {
        if (gameplayGuideBlock == block)
            return;

        gameplayGuideBlock = block;
        NotifyChanged();
    }

    /// <summary>納品・ポータルなどの演出カメラ中は Gameplay 入力を止める。</summary>
    public static void SetCinematicBlock(bool block)
    {
        if (cinematicBlock == block)
            return;

        cinematicBlock = block;
        NotifyChanged();
    }

    /// <summary>タイトルからレッスン開始直後など、Gameplay 中でも操作を一時停止する。</summary>
    public static void SetEntryLoadingBlock(bool block)
    {
        if (entryLoadingBlock == block)
            return;

        entryLoadingBlock = block;
        NotifyChanged();
    }

    public static void SetInventoryOpen(bool open)
    {
        if (open)
            UiPanelStack.TryPush(UiPanelStack.Layer.Inventory);
        else
            UiPanelStack.Pop(UiPanelStack.Layer.Inventory);
    }

    public static void SetDialogueOpen(bool open)
    {
        if (open)
            UiPanelStack.TryPush(UiPanelStack.Layer.Dialogue);
        else
            UiPanelStack.Pop(UiPanelStack.Layer.Dialogue);
    }

    public static void SetSystemMenuOpen(bool open)
    {
        if (open)
            UiPanelStack.TryPush(UiPanelStack.Layer.SystemMenu);
        else
            UiPanelStack.Pop(UiPanelStack.Layer.SystemMenu);
    }

    static void OnPanelStackChanged() => NotifyChanged();

    static void NotifyChanged()
    {
        ModeChanged?.Invoke(Current);
    }
}
