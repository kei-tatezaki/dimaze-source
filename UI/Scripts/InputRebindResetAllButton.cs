using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// キーコンフィグの「すべて既定に戻す」ボタン。
/// 押すと全バインドのオーバーライドを消し、全行の表示を取り直す。
/// </summary>
[RequireComponent(typeof(Button))]
public class InputRebindResetAllButton : MonoBehaviour
{
    Button _button;

    void Awake() => _button = GetComponent<Button>();

    void OnEnable()
    {
        if (_button == null)
            _button = GetComponent<Button>();

        _button.onClick.RemoveListener(ResetAll);
        _button.onClick.AddListener(ResetAll);
    }

    void OnDisable()
    {
        if (_button != null)
            _button.onClick.RemoveListener(ResetAll);
    }

    void ResetAll()
    {
        InputBindingPersistence.ResetAllToDefault();
        InputRebindRow.NotifyBindingsChanged();
    }
}
