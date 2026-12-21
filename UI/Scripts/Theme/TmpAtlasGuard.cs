using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// TextMeshPro の「書体とマテリアルのアトラスがずれて文字が崩れる」を根本から防ぐ見張り（2026-10-17）。
/// <para>
/// 起きていたこと（ボスの HP バーで「MAJAK」が「CTVIVAI」のように崩れた。本人 18:10「未鑑定みたいにしてるの？」）:
/// TMP は <c>outlineWidth</c> や <c>fontMaterial</c> に触ると、その時の書体のマテリアルを<b>複製（Instance）</b>して持ち続ける。
/// そのあと書体だけを替えても（LatinFontSwap の英語差し替え・コードでの差し替え・言語切り替え）、
/// 実際に描くマテリアルは古い書体のアトラスのまま残ることがある。文字の位置（UV）は新しい書体、絵は古い書体 → 別の字が出る。
/// <c>fontSharedMaterial</c> を見ると正しく見えるのに、CanvasRenderer が描いているのは古い複製、という見えにくい壊れ方。
/// （エディタで再現: Zen 角ゴ＋縁取り → Cinzel に替える → fontSharedMaterial は Cinzel、描画は Zen のアトラス）
/// </para>
/// <para>
/// 直し方: 文字が書き換わった TMP を拾い、次のフレームで「実際に描いているマテリアル」のアトラスが書体のアトラスと同じか確かめる。
/// ずれていたら、そのマテリアルが自分専用の複製（Instance）ならアトラス・大きさ・余白をその場で正しい書体のものに付け替える（縁取りなどの設定は残る）。
/// 共有のマテリアル（別の書体のもの）なら複製を作って付け替える。シーン読み込み・言語切り替えでは全部見直す。
/// 一度直した文字は、次に書き換わったときにもう一度確かめる（あとから縁取りを変えても戻らない）。
/// </para>
/// </summary>
[DefaultExecutionOrder(10000)] // LatinFontSwap（書体の差し替え）より後
public sealed class TmpAtlasGuard : MonoBehaviour
{
    static TmpAtlasGuard s_instance;

    readonly Dictionary<TMP_Text, int> _pending = new Dictionary<TMP_Text, int>();
    readonly List<TMP_Text> _work = new List<TMP_Text>();
    readonly Dictionary<long, Material> _copies = new Dictionary<long, Material>();
    int _fullPassAtFrame = -1;
    int _logged;
    const int MaxLogs = 40;

    /// <summary>直した数（確認用）。</summary>
    public static int FixedCount { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null)
            return;
        var go = new GameObject("TmpAtlasGuard");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<TmpAtlasGuard>();
    }

    void OnEnable()
    {
        TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
        GameSettings.LanguageChanged += OnLanguageChanged;
        SceneManager.sceneLoaded += OnSceneLoaded;
        _fullPassAtFrame = Time.frameCount + 1;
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
        if (text != null && !_pending.ContainsKey(text))
            _pending[text] = Time.frameCount;
    }

    // 言語の差し替え（LatinFontSwap）が済んでから見るので、2 フレーム後に全部見直す
    void OnLanguageChanged(GameLanguage language) => _fullPassAtFrame = Time.frameCount + 2;
    void OnSceneLoaded(Scene scene, LoadSceneMode mode) => _fullPassAtFrame = Time.frameCount + 2;

    void LateUpdate()
    {
        int frame = Time.frameCount;
        if (_fullPassAtFrame >= 0 && frame >= _fullPassAtFrame)
        {
            _fullPassAtFrame = -1;
            var all = FindObjectsByType<TMP_Text>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
                Check(all[i]);
        }

        if (_pending.Count == 0)
            return;
        // 描くマテリアルは Canvas の組み直し（LateUpdate の後）で決まるので、書き換わった次のフレームで見る
        _work.Clear();
        foreach (var kv in _pending)
            if (kv.Key == null || frame > kv.Value)
                _work.Add(kv.Key);
        for (int i = 0; i < _work.Count; i++)
        {
            _pending.Remove(_work[i]);
            Check(_work[i]);
        }
    }

    /// <summary>1 つの TMP を確かめて、ずれていたら直す。直したら true。</summary>
    public static bool Check(TMP_Text text)
    {
        if (text == null || !text.isActiveAndEnabled)
            return false;
        TMP_FontAsset font = text.font;
        if (font == null)
            return false;
        Texture atlas = font.atlasTexture;
        if (atlas == null)
            return false;

        bool fixedAny = false;
        // 1) 実際に描いているマテリアル
        Material rendered = RenderedMaterial(text);
        if (rendered != null && NeedsFix(rendered, atlas))
            fixedAny |= FixMaterial(text, rendered, font, true);
        // 2) TMP が覚えているマテリアル（次の組み直しで使われる）
        Material shared = text.fontSharedMaterial;
        if (shared != null && shared != rendered && NeedsFix(shared, atlas))
            fixedAny |= FixMaterial(text, shared, font, false);

        if (fixedAny)
        {
            FixedCount++;
            text.SetAllDirty();
        }
        return fixedAny;
    }

    static System.Reflection.FieldInfo s_fontMaterialField;
    static bool s_fieldLooked;

    /// <summary>
    /// TMP が縁取りなどのために持っている自分専用の複製（m_fontMaterial）。崩れの元はこれが古い書体のまま残ること。
    /// CanvasRenderer の材質は UI のマスク（Stencil）で別物になることがあるので見ない。
    /// </summary>
    static Material RenderedMaterial(TMP_Text text)
    {
        if (!s_fieldLooked)
        {
            s_fieldLooked = true;
            s_fontMaterialField = typeof(TMP_Text).GetField("m_fontMaterial",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        }
        return s_fontMaterialField != null ? s_fontMaterialField.GetValue(text) as Material : null;
    }

    static bool NeedsFix(Material m, Texture atlas)
    {
        if (m == null || !m.HasProperty(ShaderUtilities.ID_MainTex))
            return false;
        Texture t = m.GetTexture(ShaderUtilities.ID_MainTex);
        // アトラスの無いマテリアル（ビットマップ書体の特殊なもの等）は触らない
        if (t == null)
            return false;
        return t != atlas;
    }

    static bool FixMaterial(TMP_Text text, Material m, TMP_FontAsset font, bool rendered)
    {
        bool isOwnInstance = m.name.EndsWith("(Instance)");
        if (isOwnInstance)
        {
            // この文字専用の複製: その場でアトラスを付け替える（縁取りなどはそのまま）
            Retarget(m, font);
            Log(text, m, font, "その場で付け替え");
            return true;
        }
        // 共有のマテリアル: 書体ごとに 1 つ複製を作って付け替える
        if (s_instance == null)
            return false;
        long key = ((long)m.GetInstanceID() << 32) ^ (uint)font.GetInstanceID();
        Material copy;
        if (!s_instance._copies.TryGetValue(key, out copy) || copy == null)
        {
            // 元の書体の既定マテリアルなら、新しい書体の既定マテリアルでよい
            copy = new Material(m) { name = m.name + " (Atlas " + font.name + ")" };
            Retarget(copy, font);
            s_instance._copies[key] = copy;
        }
        text.fontSharedMaterial = copy;
        Log(text, m, font, rendered ? "複製を当てた（描画）" : "複製を当てた");
        return true;
    }

    static void Retarget(Material m, TMP_FontAsset font)
    {
        Texture atlas = font.atlasTexture;
        m.SetTexture(ShaderUtilities.ID_MainTex, atlas);
        m.SetFloat(ShaderUtilities.ID_TextureWidth, atlas.width);
        m.SetFloat(ShaderUtilities.ID_TextureHeight, atlas.height);
        m.SetFloat(ShaderUtilities.ID_GradientScale, font.atlasPadding + 1);
    }

    static void Log(TMP_Text text, Material m, TMP_FontAsset font, string how)
    {
        if (s_instance == null || s_instance._logged >= MaxLogs)
            return;
        s_instance._logged++;
        string path = text.name;
        for (Transform t = text.transform.parent; t != null && path.Length < 160; t = t.parent)
            path = t.name + "/" + path;
        Debug.Log($"[TmpAtlasGuard] 書体とアトラスのずれを直した（{how}）: {path} 書体={font.name} マテリアル={m.name}", text);
    }
}
