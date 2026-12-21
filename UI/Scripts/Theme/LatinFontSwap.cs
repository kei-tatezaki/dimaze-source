using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 英語表示のときだけ、日本語フォントを英字専用のフォントに差し替える（2026-10-16）。
///
/// 日本語フォントに入っている英字は細くておとなしく、英語にすると画面が地味になる。
/// 日本語に戻したら元のフォントに戻す。
///
///   しっぽり明朝（見出し）       → Cinzel Decorative Bold（長い文は Fira Sans Bold）
///   Zen 角ゴシック Medium（本文）→ Fira Sans SemiBold
///   Zen 角ゴシック Bold          → Fira Sans Bold
///   Noto Sans JP                 → Fira Sans SemiBold
///
/// 文字が書き換わった TMP を拾って次の LateUpdate で差し替える（描画中に書体を変えないため）。
/// 言語切り替え・シーン読み込みのときは全部まとめて見直す。
/// マテリアル（縁取り・影など）は、元の設定を写したまま新しい書体のアトラスに付け替える。
/// </summary>
public sealed class LatinFontSwap : MonoBehaviour
{
    const string Dir = "UiTheme/Fonts/";
    const int LongHeadingChars = 34; // これより長い見出しは装飾書体だと読みにくいので太いゴシックへ

    static LatinFontSwap s_instance;

    TMP_FontAsset _display, _body, _bodyBold, _serif;
    readonly Dictionary<string, int> _kindByFontName = new Dictionary<string, int>
    {
        { "ShipporiMinchoB1-Bold SDF", 0 },
        { "ZenKakuGothicNew-Medium SDF", 1 },
        { "NotoSansJP-VariableFont_wght SDF", 1 },
        { "ZenKakuGothicNew-Bold SDF", 2 },
    };

    struct Original
    {
        public TMP_FontAsset Font;
        public Material Material;
    }

    readonly Dictionary<TMP_Text, Original> _originals = new Dictionary<TMP_Text, Original>();
    readonly HashSet<TMP_Text> _pending = new HashSet<TMP_Text>();
    readonly Dictionary<long, Material> _materialCache = new Dictionary<long, Material>();
    readonly List<TMP_Text> _work = new List<TMP_Text>();
    bool _fullPass;
    bool _english;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null)
            return;
        var go = new GameObject("LatinFontSwap");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<LatinFontSwap>();
    }

    void Awake()
    {
        _display = Resources.Load<TMP_FontAsset>(Dir + "CinzelDecorative-Bold SDF");
        _body = Resources.Load<TMP_FontAsset>(Dir + "FiraSans-SemiBold SDF");
        _bodyBold = Resources.Load<TMP_FontAsset>(Dir + "FiraSans-Bold SDF");
        _serif = Resources.Load<TMP_FontAsset>(Dir + "Cinzel-Bold SDF");
        _english = GameStrings.IsLatin;   // 英語・ポルトガル語（ラテン文字）
        _fullPass = true;
    }

    void OnEnable()
    {
        TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
        GameSettings.LanguageChanged += OnLanguageChanged;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
        GameSettings.LanguageChanged -= OnLanguageChanged;
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnTextChanged(Object obj)
    {
        var text = obj as TMP_Text;
        if (text != null && (_english || _originals.ContainsKey(text)))
            _pending.Add(text);
    }

    void OnLanguageChanged(GameLanguage language)
    {
        _english = GameStrings.IsLatinLanguage(language);
        _fullPass = true;
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode) => _fullPass = true;

    void LateUpdate()
    {
        bool english = GameStrings.IsLatin;
        if (english != _english)
        {
            _english = english;
            _fullPass = true;
        }

        if (_fullPass)
        {
            _fullPass = false;
            _pending.Clear();
            var all = FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
                Apply(all[i]);
            // 消えたものの記録は捨てる
            _work.Clear();
            foreach (var kv in _originals)
                if (kv.Key == null) _work.Add(kv.Key);
            for (int i = 0; i < _work.Count; i++)
                _originals.Remove(_work[i]);
            return;
        }

        if (_pending.Count == 0)
            return;
        _work.Clear();
        _work.AddRange(_pending);
        _pending.Clear();
        for (int i = 0; i < _work.Count; i++)
            Apply(_work[i]);
    }

    void Apply(TMP_Text text)
    {
        if (text == null)
            return;

        if (!_english)
        {
            Original o;
            if (_originals.TryGetValue(text, out o))
            {
                _originals.Remove(text);
                if (o.Font != null && text.font != o.Font)
                {
                    text.font = o.Font;
                    if (o.Material != null)
                        text.fontSharedMaterial = o.Material;
                }
            }
            return;
        }

        Original orig;
        bool known = _originals.TryGetValue(text, out orig);
        TMP_FontAsset source = known ? orig.Font : text.font;
        if (source == null)
            return;

        // この文字だけ書体を決め打ち（LatinFontRole）。対応表より先に見る（2026-10-16）。
        // マテリアルは新しい書体の既定のものを使う（写したマテリアルは後から足された文字が化けることがある）。
        LatinFontRole role = text.GetComponent<LatinFontRole>();
        if (role != null && role.role == LatinFontRole.Role.Keep)
            return;
        if (role != null)
        {
            TMP_FontAsset fixedTarget = role.role == LatinFontRole.Role.Display ? _display : _serif;
            if (fixedTarget == null || text.font == fixedTarget)
                return;
            if (!known)
                _originals[text] = new Original { Font = text.font, Material = text.fontSharedMaterial };
            text.font = fixedTarget;
            text.fontSharedMaterial = fixedTarget.material;
            return;
        }

        int kind;
        if (!_kindByFontName.TryGetValue(source.name, out kind))
            return;

        TMP_FontAsset target = kind == 0 ? _display : kind == 2 ? _bodyBold : _body;
        if (kind == 0 && !string.IsNullOrEmpty(text.text) && text.text.Length > LongHeadingChars)
            target = _bodyBold;
        if (target == null || text.font == target)
            return;

        if (!known)
        {
            orig = new Original { Font = text.font, Material = text.fontSharedMaterial };
            _originals[text] = orig;
        }

        Material baseMat = orig.Material;
        text.font = target;
        Material converted = Convert(baseMat, orig.Font, target);
        if (converted != null)
            text.fontSharedMaterial = converted;
    }

    /// <summary>元のマテリアルの設定（縁取り・影・光など）を写したまま、新しい書体のアトラスへ付け替える。</summary>
    Material Convert(Material source, TMP_FontAsset sourceFont, TMP_FontAsset target)
    {
        if (source == null || target == null || target.material == null)
            return null;
        // 元の書体の既定マテリアルなら、新しい書体の既定マテリアルでよい
        if (sourceFont != null && source == sourceFont.material)
            return target.material;

        long key = ((long)source.GetInstanceID() << 32) ^ (uint)target.GetInstanceID();
        Material m;
        if (_materialCache.TryGetValue(key, out m) && m != null)
            return m;

        m = new Material(source) { name = source.name + " (Latin)" };
        Texture atlas = target.atlasTexture;
        if (atlas != null)
        {
            m.SetTexture(ShaderUtilities.ID_MainTex, atlas);
            m.SetFloat(ShaderUtilities.ID_TextureWidth, atlas.width);
            m.SetFloat(ShaderUtilities.ID_TextureHeight, atlas.height);
        }
        m.SetFloat(ShaderUtilities.ID_GradientScale, target.atlasPadding + 1);
        _materialCache[key] = m;
        return m;
    }
}
