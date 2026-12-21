using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Unity標準の Toggle を使って、設定の単一選択（ラジオボタン）を管理するラッパーコンポーネント。
/// </summary>
[DisallowMultipleComponent]
public sealed class SettingsToggleGroupUI : MonoBehaviour
{
    [Tooltip("選択肢となる Toggle を順に登録します")]
    [SerializeField] Toggle[] toggles;

    public event Action<int> SelectionChanged;

    void OnEnable()
    {
        if (toggles == null) return;
        for (int i = 0; i < toggles.Length; i++)
        {
            int index = i;
            toggles[i].onValueChanged.RemoveListener(isOn => OnToggleValueChanged(index, isOn));
            toggles[i].onValueChanged.AddListener(isOn => OnToggleValueChanged(index, isOn));
        }
    }

    void OnDisable()
    {
        if (toggles == null) return;
        for (int i = 0; i < toggles.Length; i++)
        {
            toggles[i].onValueChanged.RemoveAllListeners();
        }
    }

    public void SetSelectedIndex(int index, bool notify = true)
    {
        if (toggles == null || index < 0 || index >= toggles.Length) return;

        for (int i = 0; i < toggles.Length; i++)
        {
            if (notify)
            {
                toggles[i].isOn = (i == index);
            }
            else
            {
                toggles[i].SetIsOnWithoutNotify(i == index);
            }
        }
    }

    void OnToggleValueChanged(int index, bool isOn)
    {
        if (isOn)
        {
            SelectionChanged?.Invoke(index);
        }
    }

    public void SelectNext()
    {
        if (toggles == null || toggles.Length == 0) return;
        int current = GetSelectedIndex();
        if (current < toggles.Length - 1)
            SetSelectedIndex(current + 1);
    }

    public void SelectPrevious()
    {
        if (toggles == null || toggles.Length == 0) return;
        int current = GetSelectedIndex();
        if (current > 0)
            SetSelectedIndex(current - 1);
    }

    public int GetSelectedIndex()
    {
        if (toggles == null) return -1;
        for (int i = 0; i < toggles.Length; i++)
        {
            if (toggles[i].isOn) return i;
        }
        return -1;
    }

#if UNITY_EDITOR
    public void EditorSetToggles(Toggle[] newToggles) => toggles = newToggles;
#endif
}
