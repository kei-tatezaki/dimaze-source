using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 習得スキルの回転ホットバー操作（レガシー）。
/// 入力は <see cref="PlayerSkillHotbarHud"/> が Main Canvas 上で処理する。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-40)]
public sealed class PlayerSkillWheelInput : MonoBehaviour
{
    [SerializeField] PlayerSkillRegistry skillRegistry;

    static PlayerSkillHotbarHud cachedHud;

    void Awake()
    {
        if (skillRegistry == null)
            skillRegistry = GetComponent<PlayerSkillRegistry>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void WarnIfHudMissing()
    {
        // 非アクティブも含めて探す（Main Canvas / HUD が初期非表示でも見つかる）
        if (Object.FindFirstObjectByType<PlayerSkillHotbarHud>(FindObjectsInactive.Include) != null)
            return;

        // Main Canvas 自体がシーンに無い起動段階では警告しない
        if (MainCanvasUtility.Find(includeInactive: true) == null)
            return;

        Debug.LogWarning(
            "[PlayerSkillWheelInput] PlayerSkillHotbarHud が見つかりません。"
            + " Main Canvas Prefab に PlayerSkillHotbarHud があるか確認してください。");
    }

    void Update()
    {
        if (cachedHud == null)
            cachedHud = FindFirstObjectByType<PlayerSkillHotbarHud>(FindObjectsInactive.Include);

        // Main Canvas の PlayerSkillHotbarHud が入力を担当。
        if (cachedHud != null)
            return;

        if (skillRegistry == null)
            skillRegistry = PlayerSkillRegistry.FindPlayerInstance();

        if (!WasCycleNextPressedThisFrame())
            return;

        if (skillRegistry == null || !CanCycle())
            return;

        skillRegistry.CycleWheelNext();
    }

    bool CanCycle()
    {
        if (skillRegistry == null || !skillRegistry.isActiveAndEnabled)
            return false;

        if (!UiCursorPolicy.IsMoveMode)
            return false;

        if (PlayerInputModeState.IsCinematicBlockActive)
            return false;

        if (ItemBoxUI.IsInventoryOpen)
            return false;

        // 入れ替え UI は十字の上下でつぼみを選ぶ → ホイールまで回っていた（2026-11-13 見回り）
        if (MinimalSkillSwapPrompt.IsOpen)
            return false;

        return !PlayerGameplayGates.SkillLocomotionLockActive;
    }

    static bool WasCycleNextPressedThisFrame()
    {
        InputActionAsset asset = InputSystem.actions;
        if (asset != null)
        {
            InputAction action = asset.FindAction("Player/SkillWheelNext", false);
            if (action != null && action.WasPressedThisFrame())
                return true;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.downArrowKey.wasPressedThisFrame)
            return true;

        Gamepad gamepad = Gamepad.current;
        return gamepad != null && gamepad.dpad.down.wasPressedThisFrame;
    }
}
