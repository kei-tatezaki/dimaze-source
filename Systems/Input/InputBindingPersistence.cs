using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// InputActionAsset のバインドオーバーライドを PlayerPrefs で永続化する。
/// 起動時に自動復元し、変更時に即時保存する。
/// </summary>
public static class InputBindingPersistence
{
    const string PrefsKey = "InputBindingOverrides";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void LoadOnBoot()
    {
        Load();
    }

    public static void Save()
    {
        InputActionAsset asset = InputSystem.actions;
        if (asset == null)
            return;

        string json = asset.SaveBindingOverridesAsJson();
        PlayerPrefs.SetString(PrefsKey, json);
        PlayerPrefs.Save();
    }

    public static void Load()
    {
        InputActionAsset asset = InputSystem.actions;
        if (asset == null)
            return;

        if (!PlayerPrefs.HasKey(PrefsKey))
            return;

        string json = PlayerPrefs.GetString(PrefsKey, string.Empty);
        if (string.IsNullOrEmpty(json))
            return;

        asset.LoadBindingOverridesFromJson(json);
    }

    public static void ResetAllToDefault()
    {
        InputActionAsset asset = InputSystem.actions;
        if (asset == null)
            return;

        asset.RemoveAllBindingOverrides();
        PlayerPrefs.DeleteKey(PrefsKey);
        PlayerPrefs.Save();
    }

    public static void ResetAction(InputAction action)
    {
        if (action == null)
            return;

        action.RemoveAllBindingOverrides();
        Save();
    }
}
