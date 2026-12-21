using System;
using TMPro;
using UnityEngine;

/// <summary>
/// TMP に GameStrings のキーを表示する。言語変更時に自動更新。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TMP_Text))]
public sealed class LocalizedText : MonoBehaviour
{
    [SerializeField] string stringKey;

    TMP_Text _label;

    /// <summary>表示を上書きしている側（ホバー装飾など）へ、更新後の文字列を知らせる。</summary>
    public event Action<LocalizedText> TextRefreshed;

    public string StringKey => stringKey;

    /// <summary>
    /// 現在の言語での文字列。ラベルの現在値ではなくキーから直接引くので、
    /// OnEnable の実行順（親の方が先に走る）に左右されない。
    /// </summary>
    public string ResolveText() =>
        string.IsNullOrEmpty(stringKey) ? null : GameStrings.Get(stringKey);

    void Awake()
    {
        _label = GetComponent<TMP_Text>();
    }

    void OnEnable()
    {
        if (_label == null)
            _label = GetComponent<TMP_Text>();

        GameSettings.LanguageChanged += HandleLanguageChanged;
        RefreshText();
    }

    void OnDisable()
    {
        GameSettings.LanguageChanged -= HandleLanguageChanged;
    }

    public void SetKey(string key)
    {
        stringKey = key;
        RefreshText();
    }

    void HandleLanguageChanged(GameLanguage _) => RefreshText();

    void RefreshText()
    {
        if (_label == null || string.IsNullOrEmpty(stringKey))
            return;

        _label.text = GameStrings.Get(stringKey);
        TmpFit.Width(_label);   // 英語・ポルトガル語の長い言葉が枠からはみ出す時だけ少し小さく（2026-11-15）
        TextRefreshed?.Invoke(this);
    }
}
