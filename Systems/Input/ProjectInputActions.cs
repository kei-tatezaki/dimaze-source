using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// InputSystem_Actions（Project Settings のデフォルトアセット）へのアクセスを集約する。
/// </summary>
public static class ProjectInputActions
{
    static InputActionAsset asset;
    static InputActionMap playerMap;
    static InputActionMap uiMap;

    public static InputActionMap PlayerMap
    {
        get
        {
            EnsureCached();
            return playerMap;
        }
    }

    public static InputActionMap UiMap
    {
        get
        {
            EnsureCached();
            return uiMap;
        }
    }

    public static InputAction Move => FindPlayer("Move");
    public static InputAction Look => FindPlayer("Look");
    public static InputAction Attack => FindPlayer("Attack");
    public static InputAction Interact => FindPlayer("Interact");
    /// <summary>敵方向への視点リセット。押した瞬間に一度だけ向き直る（旧ロックオン）。</summary>
    public static InputAction LockOn => FindPlayer("LockOn");
    public static InputAction Sprint => FindPlayer("Sprint");
    public static InputAction Crouch => FindPlayer("Crouch");
    /// <summary>スライディング（2026-11-11）。Keyboard=左Ctrl / Gamepad=右スティック押し込み。走っている間に押すと滑る。</summary>
    public static InputAction Slide => FindPlayer("Slide");
    public static InputAction Skill1 => FindPlayer("Skill1");
    public static InputAction Skill2 => FindPlayer("Skill2");
    public static InputAction Skill3 => FindPlayer("Skill3");
    public static InputAction Skill4 => FindPlayer("Skill4");
    public static InputAction OpenInventory => FindPlayer("OpenInventory");
    public static InputAction OpenSystemMenu => FindPlayer("OpenSystemMenu");
    /// <summary>ドレインホール（旧 DIM DECOY 枠）。Gamepad=RT / Keyboard=R。</summary>
    public static InputAction Decoy => FindPlayer("Decoy");
    public static InputAction ToggleMap => FindPlayer("ToggleMap");

    /// <summary>アイテム使用。Gamepad=RB / Keyboard=C。</summary>
    public static InputAction UseItem => FindPlayer("UseItem");
    /// <summary>アイテム枠を左へ。Gamepad=十字左 / Keyboard=1。</summary>
    public static InputAction ItemSlotPrev => FindPlayer("Previous");
    /// <summary>アイテム枠を右へ。Gamepad=十字右 / Keyboard=2。</summary>
    public static InputAction ItemSlotNext => FindPlayer("Next");
    /// <summary>スキルを前へ。Gamepad=十字上 / Keyboard=↑。</summary>
    public static InputAction SkillWheelPrev => FindPlayer("SkillWheelPrev");
    /// <summary>スキルを次へ。Gamepad=十字下 / Keyboard=↓。</summary>
    public static InputAction SkillWheelNext => FindPlayer("SkillWheelNext");
    /// <summary>武器の持ち替え（手 ⇔ 控え）。Gamepad=十字左 / Keyboard=Q。</summary>
    public static InputAction WeaponSwap => FindPlayer("WeaponSwap");

    public static InputAction UiNavigate => FindUi("Navigate");
    public static InputAction UiSubmit => FindUi("Submit");
    public static InputAction UiCancel => FindUi("Cancel");
    public static InputAction UiPoint => FindUi("Point");
    public static InputAction UiClick => FindUi("Click");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetCache()
    {
        asset = null;
        playerMap = null;
        uiMap = null;
    }

    static void EnsureCached()
    {
        if (playerMap != null && uiMap != null)
            return;

        asset = InputSystem.actions;
        if (asset == null)
            return;

        playerMap = asset.FindActionMap("Player", throwIfNotFound: false);
        uiMap = asset.FindActionMap("UI", throwIfNotFound: false);
    }

    static InputAction FindPlayer(string actionName)
    {
        EnsureCached();
        return playerMap != null ? playerMap.FindAction(actionName, throwIfNotFound: false) : null;
    }

    static InputAction FindUi(string actionName)
    {
        EnsureCached();
        return uiMap != null ? uiMap.FindAction(actionName, throwIfNotFound: false) : null;
    }

    public static void SetPlayerMapEnabled(bool enabled)
    {
        if (PlayerMap == null)
            return;

        if (enabled)
            PlayerMap.Enable();
        else
            PlayerMap.Disable();
    }

    public static void SetUiMapEnabled(bool enabled)
    {
        if (UiMap == null)
            return;

        if (enabled)
            UiMap.Enable();
        else
            UiMap.Disable();
    }

    public static bool WasPressedThisFrame(InputAction action)
    {
        return action != null && action.WasPressedThisFrame();
    }

    public static bool IsPressed(InputAction action)
    {
        return action != null && action.IsPressed();
    }
}
