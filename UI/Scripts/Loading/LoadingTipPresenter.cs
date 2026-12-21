using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// ロード画面の中身を差し替える。ライブラリから1枚引いて、
/// 現在の言語（GameSettings.CurrentLanguage）の文言だけを出す。
/// 日英を同時には出さない。
/// </summary>
[DisallowMultipleComponent]
public sealed class LoadingTipPresenter : MonoBehaviour
{
    [Header("データ")]
    [SerializeField] LoadingTipLibrary library;

    [Header("参照")]
    [SerializeField] Image imageTarget;
    [SerializeField] RectTransform captionRoot;
    [SerializeField] TextMeshProUGUI titleText;
    [SerializeField] TextMeshProUGUI bodyText;
    [SerializeField] TMP_FontAsset captionFont;

    [Header("見出しの体裁")]
    [SerializeField] float captionFontSize = 40f;
    [SerializeField] float captionOffsetY = -14f;

    readonly List<TextMeshProUGUI> _captions = new();
    LoadingTipDefinition _current;

    void OnEnable()
    {
        GameSettings.LanguageChanged += HandleLanguageChanged;

        // 実行中は SceneLoadOverlay が表示のたびに ShowRandom を呼ぶ。ここでも引くと最初の表示だけ 2 回引き、
        // 1 回目に出た「必ず見せる」1 枚（例: 3 層目の前のバンジャ）が既読になったまま 2 回目で上書きされて見えなくなる。
        if (_current == null && !Application.isPlaying)
            ShowRandom();
        else
            ApplyLanguage();
    }

    void OnDisable() => GameSettings.LanguageChanged -= HandleLanguageChanged;

    void HandleLanguageChanged(GameLanguage _) => ApplyLanguage();

    /// <summary>
    /// エディタで見た目を確認するための引き直し。
    /// 実行時は SceneLoadOverlay が表示のたびに ShowRandom を呼ぶので、
    /// エディタ表示は「止まった状態のプレビュー」になる。
    /// </summary>
    [ContextMenu("ロード画面をランダムに引き直す")]
    public void PreviewRandomInEditor()
    {
        _current = null;
        ShowRandom();
    }

    /// <summary>ライブラリから1枚引いて表示する。ロード開始時に呼ぶ。</summary>
    public void ShowRandom()
    {
        if (library == null)
            return;

        // 次に入る層。敵の説明は、その敵がまだ出ない層の前には出さない。
        int nextDepth = LoadingTipContext.ResolveNextDepth();

        // タイトルからの読み込みは、まだスロットが有効になっていないので層が分からない（-1）。
        // そのまま絞ると 1 枚も残らず、プレハブの仮表示（見出しだけで本文なし）が出てしまう。
        // 分からないときは 1 層目の前として扱う（まだ会っていない敵の説明は出さない）。
        if (nextDepth < 0)
            nextDepth = 0;

        // 「初めてこの層へ行く前に必ず見せる」物（例: バンジャ → 3層目の前）
        LoadingTipDefinition forced = library.FindForced(nextDepth, LoadingTipContext.HasSeen);
        if (forced != null)
        {
            LoadingTipContext.MarkSeen(forced);
            Apply(forced);
            return;
        }

        LoadingTipDefinition next = library.PickNext(tip => tip.IsEligible(nextDepth));
        if (next == null)
            return;

        LoadingTipContext.MarkSeen(next);
        Apply(next);
    }

    public void Apply(LoadingTipDefinition tip)
    {
        _current = tip;
        if (tip == null)
            return;

        if (imageTarget != null)
        {
            imageTarget.sprite = tip.image;
            imageTarget.enabled = tip.image != null;
            imageTarget.preserveAspect = true;

            RectTransform rt = imageTarget.rectTransform;
            if (tip.imageSize.x > 1f && tip.imageSize.y > 1f)
                rt.sizeDelta = tip.imageSize;
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, tip.imageOffsetY);
        }

        RebuildCaptions(tip);
        ApplyLanguage();
    }

    /// <summary>画像に添える見出しを作り直す。枚数が変わっても破綻しないよう毎回作る。</summary>
    void RebuildCaptions(LoadingTipDefinition tip)
    {
        if (captionRoot == null)
            return;

        for (int i = _captions.Count - 1; i >= 0; i--)
        {
            if (_captions[i] == null) continue;
            if (Application.isPlaying) Destroy(_captions[i].gameObject);
            else DestroyImmediate(_captions[i].gameObject);
        }
        _captions.Clear();

        // エディタの「引き直し」で作った見出しがプレハブ／シーンに保存されて残っていることがある。
        // 一覧に無いので上では消えず、見出しの要らない図（敵の説明など）にもレア度の名前が重なって出ていた。
        for (int i = captionRoot.childCount - 1; i >= 0; i--)
        {
            Transform child = captionRoot.GetChild(i);
            if (!child.name.StartsWith("Caption_"))
                continue;
            // Destroy はフレームの終わりまで残るので、先に外して見えなくする。
            child.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(child.gameObject);
            else DestroyImmediate(child.gameObject);
        }

        if (tip.captions == null)
            return;

        float width = captionRoot.sizeDelta.x;
        for (int i = 0; i < tip.captions.Length; i++)
        {
            var go = new GameObject("Caption_" + i, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(captionRoot, false);

            var tmp = go.GetComponent<TextMeshProUGUI>();
            if (captionFont != null) tmp.font = captionFont;
            tmp.fontSize = captionFontSize;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Top;
            tmp.raycastTarget = false;

            Color c = tip.captions[i].color;
            tmp.color = c.a <= 0.01f ? Color.white : c;

            var rt = tmp.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 1f);
            // 画像の左端 0 〜 右端 1 を、中心原点のローカル座標へ変換する
            rt.anchoredPosition = new Vector2((tip.captions[i].normalizedX - 0.5f) * width, captionOffsetY);
            rt.sizeDelta = new Vector2(width / Mathf.Max(1, tip.captions.Length), captionFontSize * 1.5f);

            _captions.Add(tmp);
        }
    }

    /// <summary>現在の言語の文言だけを流し込む。</summary>
    void ApplyLanguage()
    {
        if (_current == null)
            return;

        bool english = GameStrings.IsLatin;
        // ポルトガル語はアセットに欄が無いので辞書（tip.<アセット名>.title / .body）から。無ければ英語
        bool pt = GameSettings.CurrentLanguage == GameLanguage.Portuguese;
        string ptTitle = null, ptBody = null;
        if (pt)
        {
            GameStrings.TryGet("tip." + _current.name + ".title", out ptTitle);
            GameStrings.TryGet("tip." + _current.name + ".body", out ptBody);
        }

        if (titleText != null) titleText.text = pt && !string.IsNullOrEmpty(ptTitle) && ptTitle != "tip." + _current.name + ".title" ? ptTitle : _current.ResolveTitle(english);
        if (bodyText != null) bodyText.text = pt && !string.IsNullOrEmpty(ptBody) && ptBody != "tip." + _current.name + ".body" ? ptBody : _current.ResolveBody(english);
        // 英語・ポルトガル語の本文が枠の下で切れていた（武器のレア度の説明など。2026-11-15）
        TmpFit.Width(titleText);
        TmpFit.Box(bodyText);

        if (_current.captions == null)
            return;

        for (int i = 0; i < _captions.Count && i < _current.captions.Length; i++)
        {
            if (_captions[i] == null) continue;
            var cap = _current.captions[i];
            string capText = english
                ? (string.IsNullOrEmpty(cap.english) ? cap.japanese : cap.english)
                : cap.japanese;
            if (pt && !string.IsNullOrEmpty(cap.english) && GameStrings.TryGet("tip.caption." + cap.english, out string ptCap))
                capText = ptCap;
            _captions[i].text = capText;
        }
    }
}
