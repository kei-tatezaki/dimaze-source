using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// キーコンフィグ用のパネルにアタッチし、表示時に各入力行（InputRebindRow）を初期化する。
/// </summary>
public class SettingsControlsPanelUI : MonoBehaviour, IUiPadFocusProvider
{
    [SerializeField] InputActionAsset inputActionAsset;

    InputRebindRow[] _rows;

    void OnEnable()
    {
        // Editor で未設定でも、実行時の既定アセットへ落として動くようにする。
        InputActionAsset asset = inputActionAsset != null ? inputActionAsset : InputSystem.actions;
        if (asset == null)
        {
            Debug.LogWarning("[SettingsControlsPanelUI] InputActionAsset が解決できません。", this);
            return;
        }

        _rows = GetComponentsInChildren<InputRebindRow>(true);
        foreach (InputRebindRow row in _rows)
            row.Initialize(asset);
    }

    /// <summary>パッドで開いたときは先頭のキーセル。閉じるボタンから始まると行に降りる手が要る。</summary>
    public Selectable GetDefaultFocusSelectable()
    {
        if (_rows == null)
            _rows = GetComponentsInChildren<InputRebindRow>(true);

        for (int i = 0; i < _rows.Length; i++)
        {
            Selectable target = _rows[i] != null ? _rows[i].PadFocusTarget : null;
            if (target != null && target.isActiveAndEnabled && target.IsInteractable())
                return target;
        }

        return null;
    }

#if UNITY_EDITOR
    public void EditorSetAsset(InputActionAsset asset)
    {
        inputActionAsset = asset;
    }
#endif
}
