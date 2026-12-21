using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 壁・地形に <see cref="SurfaceType"/>（材質）を付ける作業を楽にするウィンドウ。
/// 選択オブジェクトへの一括付与と、マテリアル名・オブジェクト名からの自動推定を行う。
///
/// メニュー: Tools → RogueAI → 材質(SurfaceType)を割り当て
/// </summary>
public class SurfaceTypeAssignWindow : EditorWindow
{
    SurfaceKind _kindToApply = SurfaceKind.Stone;
    bool _includeChildren = true;
    bool _onlyMissing = true;
    Vector2 _scroll;
    string _lastReport = "";

    [MenuItem("Tools/RogueAI/材質(SurfaceType)を割り当て", false, 201)]
    static void Open()
    {
        var window = GetWindow<SurfaceTypeAssignWindow>(false, "材質の割り当て");
        window.minSize = new Vector2(420f, 320f);
        window.Show();
    }

    void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "壁や地面に SurfaceType を付けると、攻撃が当たったときに材質ごとのエフェクトが出ます。\n"
            + "付いていないものは Default のエフェクトになります。",
            MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("選択オブジェクトへ手動で付ける", EditorStyles.boldLabel);
        _kindToApply = (SurfaceKind)EditorGUILayout.EnumPopup("材質", _kindToApply);
        _includeChildren = EditorGUILayout.Toggle("子オブジェクトも含める", _includeChildren);

        using (new EditorGUI.DisabledScope(Selection.gameObjects.Length == 0))
        {
            if (GUILayout.Button($"選択中の {Selection.gameObjects.Length} 個に適用"))
                ApplyToSelection();
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("シーン内を自動推定して付ける", EditorStyles.boldLabel);
        _onlyMissing = EditorGUILayout.Toggle("未設定のものだけ", _onlyMissing);
        EditorGUILayout.LabelField(
            "マテリアル名・オブジェクト名のキーワードから材質を推測します。",
            EditorStyles.wordWrappedMiniLabel);

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("下見（変更せずに件数だけ出す）"))
                AutoAssignScene(dryRun: true);
            if (GUILayout.Button("実行"))
                AutoAssignScene(dryRun: false);
        }

        EditorGUILayout.Space();
        if (!string.IsNullOrEmpty(_lastReport))
        {
            EditorGUILayout.LabelField("結果", EditorStyles.boldLabel);
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.TextArea(_lastReport, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }
    }

    void ApplyToSelection()
    {
        var targets = new List<GameObject>();
        foreach (GameObject go in Selection.gameObjects)
        {
            if (go == null)
                continue;

            if (_includeChildren)
            {
                foreach (Collider col in go.GetComponentsInChildren<Collider>(true))
                    targets.Add(col.gameObject);
                if (go.GetComponentsInChildren<Collider>(true).Length == 0)
                    targets.Add(go);
            }
            else
            {
                targets.Add(go);
            }
        }

        int added = 0;
        int updated = 0;
        foreach (GameObject go in targets)
        {
            SurfaceType existing = go.GetComponent<SurfaceType>();
            if (existing == null)
            {
                existing = Undo.AddComponent<SurfaceType>(go);
                added++;
            }
            else
            {
                Undo.RecordObject(existing, "Set Surface Kind");
                updated++;
            }

            existing.SetKind(_kindToApply);
            EditorUtility.SetDirty(existing);
        }

        _lastReport = $"{_kindToApply} を割り当てました。新規 {added} 件 / 更新 {updated} 件。";
        Debug.Log("[SurfaceTypeAssign] " + _lastReport);
    }

    void AutoAssignScene(bool dryRun)
    {
        Collider[] colliders = FindObjectsByType<Collider>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        var counts = new Dictionary<SurfaceKind, int>();
        int skipped = 0;
        int unknown = 0;

        foreach (Collider col in colliders)
        {
            if (col == null || col.isTrigger)
                continue;

            GameObject go = col.gameObject;

            // キャラクターは対象外
            if (col.GetComponentInParent<Health>() != null
                || col.GetComponentInParent<BodyPart>() != null
                || col.GetComponentInParent<CharacterController>() != null)
                continue;

            SurfaceType existing = col.GetComponentInParent<SurfaceType>();
            if (existing != null && _onlyMissing)
            {
                skipped++;
                continue;
            }

            if (!TryGuessKind(go, out SurfaceKind kind))
            {
                unknown++;
                continue;
            }

            counts.TryGetValue(kind, out int c);
            counts[kind] = c + 1;

            if (dryRun)
                continue;

            SurfaceType target = go.GetComponent<SurfaceType>();
            if (target == null)
                target = Undo.AddComponent<SurfaceType>(go);
            else
                Undo.RecordObject(target, "Auto Set Surface Kind");

            target.SetKind(kind);
            EditorUtility.SetDirty(target);
        }

        var sb = new StringBuilder();
        sb.AppendLine(dryRun ? "【下見】変更していません。" : "【実行】割り当てました。");
        foreach (KeyValuePair<SurfaceKind, int> pair in counts)
            sb.AppendLine($"  {pair.Key}: {pair.Value} 件");
        sb.AppendLine($"  推測できず（Default 扱いのまま）: {unknown} 件");
        if (_onlyMissing)
            sb.AppendLine($"  すでに設定済みで飛ばした: {skipped} 件");

        _lastReport = sb.ToString();
        Debug.Log("[SurfaceTypeAssign]\n" + _lastReport);
    }

    static readonly (SurfaceKind Kind, string[] Keywords)[] GuessTable =
    {
        (SurfaceKind.Glass, new[] { "glass", "ice", "crystal", "window", "mirror", "ガラス", "氷", "水晶" }),
        (SurfaceKind.Water, new[] { "water", "river", "lake", "pond", "puddle", "sea", "水", "川", "池" }),
        (SurfaceKind.Metal, new[] { "metal", "steel", "iron", "gold", "silver", "bronze", "pipe", "grate", "fence", "chain", "anvil", "金属", "鉄", "鋼" }),
        (SurfaceKind.Wood, new[] { "wood", "plank", "timber", "crate", "barrel", "log", "trunk", "bark", "board", "door", "木", "板", "樽" }),
        (SurfaceKind.Grass, new[] { "grass", "leaf", "leaves", "foliage", "plant", "bush", "shrub", "ivy", "草", "葉" }),
        (SurfaceKind.Sand, new[] { "sand", "desert", "dune", "砂" }),
        (SurfaceKind.Dirt, new[] { "dirt", "mud", "soil", "earth", "gravel", "ground", "terrain", "土", "泥", "地面" }),
        (SurfaceKind.Cloth, new[] { "cloth", "fabric", "curtain", "banner", "flag", "rug", "carpet", "tent", "布", "旗" }),
        (SurfaceKind.Stone, new[] { "stone", "rock", "brick", "concrete", "marble", "granite", "cliff", "wall", "floor", "tile", "ruin", "dungeon", "pillar", "statue", "石", "岩", "壁", "床" }),
    };

    /// <summary>オブジェクト名・マテリアル名から材質を推測する。一括ツールからも使う。</summary>
    public static bool TryGuessKind(GameObject go, out SurfaceKind kind)
    {
        var haystack = new StringBuilder();
        haystack.Append(go.name.ToLowerInvariant()).Append(' ');

        Transform parent = go.transform.parent;
        if (parent != null)
            haystack.Append(parent.name.ToLowerInvariant()).Append(' ');

        var renderer = go.GetComponentOrNull<Renderer>() ?? go.GetComponentInChildren<Renderer>();
        if (renderer != null)
        {
            foreach (Material mat in renderer.sharedMaterials)
            {
                if (mat != null)
                    haystack.Append(mat.name.ToLowerInvariant()).Append(' ');
            }
        }

        if (go.TryGetComponent(out Collider col) && col.sharedMaterial != null)
            haystack.Append(col.sharedMaterial.name.ToLowerInvariant()).Append(' ');

        string text = haystack.ToString();

        // 具体的な材質を優先して当てる（Stone は "wall"/"floor" を拾うので最後）
        foreach ((SurfaceKind candidate, string[] keywords) in GuessTable)
        {
            foreach (string keyword in keywords)
            {
                if (text.Contains(keyword))
                {
                    kind = candidate;
                    return true;
                }
            }
        }

        kind = SurfaceKind.Default;
        return false;
    }
}
