using UnityEngine.InputSystem;
using UnityEngine;

/// <summary>
/// スキル枠1の入力。behaviour ドライバー共通。
/// 割当は Player/Skill1 アクションが正。設定画面のキー変更を効かせるため、
/// V キーの直接判定はアクションが解決できないときの保険としてのみ使う。
/// </summary>
public static class PlayerSkillInputUtility
{
    const string Skill1ActionPath = "Player/Skill1";

    public static bool WasSkill1PressedThisFrame()
    {
        if (SimPressedNow) return true;
        InputAction action = ResolveSkill1Action();
        if (action != null)
            return action.WasPressedThisFrame();

        return Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame;
    }

    public static bool IsSkill1Held()
    {
        if (SimHeldNow) return true;
        InputAction action = ResolveSkill1Action();
        if (action != null)
            return action.IsPressed();

        return Keyboard.current != null && Keyboard.current.vKey.isPressed;
    }

    public static bool WasSkill1ReleasedThisFrame()
    {
        if (SimReleasedNow) return true;
        InputAction action = ResolveSkill1Action();
        if (action != null)
            return action.WasReleasedThisFrame();

        return Keyboard.current != null && Keyboard.current.vKey.wasReleasedThisFrame;
    }

    // ── 確かめる用のボット（ClaudeFloorBot・2026-11-14）が V を押したことにする ──
    // 押したフレームの次のフレームから「押された」、holdSeconds の間「押している」、その次のフレームで「離した」。
    static int s_simPressFrame = -1, s_simReleaseFrame = -1;
    static float s_simHoldUntil = -1f;

    /// <summary>ボット用: 次のフレームで V を押し、holdSeconds 押し続けて離す。</summary>
    public static void SimulatePress(float holdSeconds = 0.1f)
    {
        s_simPressFrame = Time.frameCount + 1;
        s_simHoldUntil = Time.time + Mathf.Max(0.02f, holdSeconds);
        s_simReleaseFrame = -1;
    }

    static bool SimPressedNow => s_simPressFrame == Time.frameCount;
    static bool SimHeldNow
    {
        get
        {
            if (s_simPressFrame < 0 || Time.frameCount < s_simPressFrame) return false;
            if (Time.time < s_simHoldUntil) return true;
            if (s_simReleaseFrame < 0) s_simReleaseFrame = Time.frameCount;   // 押す時間が過ぎた最初のフレームで離す
            return false;
        }
    }
    static bool SimReleasedNow { get { bool _ = SimHeldNow; return s_simReleaseFrame == Time.frameCount; } }

    // ── 長押し連鎖 ────────────────────────────────────
    //
    // V を押しっぱなしにしていると、1つ発動し終わった瞬間に次のスキルが出る。
    // 連鎖の駆動は PlayerSwordQiSkill が持っていて、ここは
    // 「このフレームは押されたのと同じ扱いにしてくれ」という合図を
    // 各ドライバー（SpinCharge / BodyPress）へ渡すためだけの置き場。
    //
    // フレーム番号で持つのは、複数のドライバーが同じフレームに読んでも
    // 同じ答えを返すため。消費式にすると先に読んだ1つだけが勝ってしまう。
    static int s_chainTriggerFrame = -1;

    /// <summary>このフレームの発動を「押された」と同じ扱いにする。</summary>
    public static void ArmChainTriggerThisFrame() => s_chainTriggerFrame = Time.frameCount;

    public static bool IsChainTriggerArmed => s_chainTriggerFrame == Time.frameCount;

    /// <summary>
    /// 押された、または連鎖で発動指示が出ているか。
    ///
    /// 素の <see cref="WasSkill1PressedThisFrame"/> を書き換えないのは、
    /// HUD の空振り演出など「本当に指が押した瞬間」だけを見たい側があるため。
    /// </summary>
    public static bool WasSkill1PressedOrChainedThisFrame() =>
        WasSkill1PressedThisFrame() || IsChainTriggerArmed;

    static InputAction ResolveSkill1Action()
    {
        InputActionAsset asset = InputSystem.actions;
        return asset != null ? asset.FindAction(Skill1ActionPath, false) : null;
    }
}
