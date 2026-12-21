using UnityEngine;

/// <summary>
/// 敵・ハザードの表示名。死亡リザルトの死因表示などで使う。
/// 攻撃コライダーやプロジェクタイルではなく、キャラクターのルートに付けること。
/// </summary>
[DisallowMultipleComponent]
public class CombatDisplayName : MonoBehaviour
{
    [Tooltip("GameStrings のキー。設定されていればこちらを優先する。")]
    [SerializeField] string displayNameKey;

    [Tooltip("GameStrings キー未設定 / 未登録のときに使う直書きの名前。")]
    [SerializeField] string fallbackName;

    /// <summary>GameStrings のキー（無ければ null）。言語を切り替えても名前が変わるよう、図鑑はキーで覚える。</summary>
    public string DisplayNameKey => string.IsNullOrWhiteSpace(displayNameKey) ? null : displayNameKey;

    string runtimeOverrideName;

    /// <summary>実行時に表示名を差し替える（強化版ボスなど）。null か空で解除。</summary>
    public void OverrideName(string name) => runtimeOverrideName = name;

    public string Resolve()
    {
        if (!string.IsNullOrWhiteSpace(runtimeOverrideName))
            return runtimeOverrideName;

        if (!string.IsNullOrWhiteSpace(displayNameKey)
            && GameStrings.TryGet(displayNameKey, out string localized))
        {
            return localized;
        }

        if (!string.IsNullOrWhiteSpace(fallbackName))
            return fallbackName;

        return CleanObjectName(gameObject.name);
    }

    /// <summary>
    /// 与えられた Transform から親を辿って表示名を解決する。
    /// ダメージ元は攻撃コライダーや弾であることが多いため、必ず親方向を探索する。
    /// </summary>
    public static string ResolveFrom(Transform source)
    {
        if (source == null)
            return null;

        CombatDisplayName tagged = source.GetComponentInParent<CombatDisplayName>();
        if (tagged != null)
            return tagged.Resolve();

        // 未付与のプレハブ向けフォールバック。GameObject 名から推測する。
        Transform root = ResolveCharacterRoot(source);
        if (root == null)
            return null;

#if UNITY_EDITOR
        Debug.LogWarning(
            "[CombatDisplayName] 表示名が未設定です。GameObject 名で代用します: " + root.name
            + "（このキャラクターのルートに CombatDisplayName を付けてください）",
            root);
#endif

        return CleanObjectName(root.name);
    }

    /// <summary>EnemyController を持つ階層をキャラクターのルートとみなす。無ければ最上位の Transform。</summary>
    static Transform ResolveCharacterRoot(Transform source)
    {
        EnemyController enemy = source.GetComponentInParent<EnemyController>();
        if (enemy != null)
            return enemy.transform;

        Health health = source.GetComponentInParent<Health>();
        if (health != null)
            return health.transform;

        return source.root;
    }

    /// <summary>"Slime(Clone) (1)" → "Slime" 程度に整える。</summary>
    public static string CleanObjectName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
            return null;

        string cleaned = rawName.Replace("(Clone)", string.Empty);

        int parenthesis = cleaned.LastIndexOf('(');
        if (parenthesis > 0)
            cleaned = cleaned.Substring(0, parenthesis);

        cleaned = cleaned.Trim();
        return string.IsNullOrEmpty(cleaned) ? null : cleaned;
    }
}
