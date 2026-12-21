using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class SoulSetupWindow : EditorWindow
{
    SoulData targetData;
    
    class PreviewInfo
    {
        public GameObject instance;
        public SoulEquipmentPart partData;
        public Transform targetSocket;
    }
    List<PreviewInfo> activePreviews = new List<PreviewInfo>();

    [MenuItem("Tools/RogueAI/ソウル装備調整ツール (Soul Setup)")]
    public static void ShowWindow()
    {
        GetWindow<SoulSetupWindow>("ソウル装備調整");
    }

    void OnGUI()
    {
        GUILayout.Label("魂（ソウル）の見た目調整ツール", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("ゲームを再生しなくても、エディタ上でソウルの位置・回転・スケールを自由に調整できます。", MessageType.Info);

        targetData = (SoulData)EditorGUILayout.ObjectField("調整する SoulData", targetData, typeof(SoulData), false);

        EditorGUILayout.Space();

        GUI.enabled = targetData != null;

        if (GUILayout.Button("1. プレビューを生成 (シーンに表示)", GUILayout.Height(30)))
        {
            GeneratePreviews();
        }

        EditorGUILayout.Space();

        if (activePreviews.Count > 0)
        {
            EditorGUILayout.HelpBox("シーンビューでプレビューオブジェクトを直接動かして位置を調整し、下のボタンを押して保存してください。", MessageType.Warning);

            GUI.backgroundColor = Color.green;
            if (GUILayout.Button("2. 今の見た目をデータに保存 (Save)", GUILayout.Height(40)))
            {
                SaveTransforms();
            }
            GUI.backgroundColor = Color.white;

            EditorGUILayout.Space();

            GUI.backgroundColor = new Color(1f, 0.6f, 0.6f);
            if (GUILayout.Button("3. プレビューを消去 (Clear)", GUILayout.Height(30)))
            {
                ClearPreviews();
            }
            GUI.backgroundColor = Color.white;
        }
        
        GUI.enabled = true;
    }

    void GeneratePreviews()
    {
        ClearPreviews();

        if (targetData == null) return;

        SoulEquipSocket[] allSockets = FindObjectsOfType<SoulEquipSocket>();
        if (allSockets.Length == 0)
        {
            Debug.LogWarning("[SoulSetup] シーン内に SoulEquipSocket が見つかりません。ヒエラルキーにプレイヤーモデルが配置されているか確認してください。");
            return;
        }

        SpawnParts(targetData.headParts, allSockets, "Head Parts");
        SpawnParts(targetData.chestParts, allSockets, "Chest Parts");
        SpawnParts(targetData.armParts, allSockets, "Arm Parts");
        SpawnParts(targetData.waistParts, allSockets, "Waist Parts");

        Debug.Log($"[SoulSetup] {targetData.name} のプレビュー処理が完了しました。もし何も出ない場合は上記の黄色い警告(Warning)を確認してください。");
    }

    void SpawnParts(SoulEquipmentPart[] parts, SoulEquipSocket[] allSockets, string listName)
    {
        if (parts == null || parts.Length == 0) return;
        
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part == null) continue;

            if (!part.isEnabled)
            {
                Debug.LogWarning($"[SoulSetup] {listName} のパーツ {i} 番目 は「Is Enabled」のチェックが外れているためスキップされました。");
                continue;
            }
            
            if (part.visualPrefab == null)
            {
                Debug.LogWarning($"[SoulSetup] {listName} のパーツ {i} 番目 に「Visual Prefab (キノコのプレハブ)」がセットされていません。");
                continue;
            }

            Transform socket = GetSocket(allSockets, part.targetSocket);
            if (socket == null)
            {
                Debug.LogWarning($"[SoulSetup] {listName} のパーツ {i} 番目 はソケット「{part.targetSocket}」を指定していますが、シーンにその設定の SoulEquipSocket が見つかりません。");
                continue;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(part.visualPrefab, socket);
            // プレビュー用なのでシーン保存時にセーブされないようにする
            instance.hideFlags = HideFlags.DontSave;
            
            instance.transform.localPosition = part.localPositionOffset;
            instance.transform.localRotation = Quaternion.Euler(part.localRotationOffset);
            instance.transform.localScale = part.visualScale;

            // エディタ中なのでWobbleTransformなどは停止している。必要ならここでコンポーネントを破棄・無効化してもよい。

            activePreviews.Add(new PreviewInfo
            {
                instance = instance,
                partData = part,
                targetSocket = socket
            });
        }
    }

    Transform GetSocket(SoulEquipSocket[] sockets, SoulEquipSlot slotType)
    {
        foreach (var s in sockets)
        {
            if (s.slot == slotType) return s.transform;
        }
        return null;
    }

    void SaveTransforms()
    {
        if (targetData == null || activePreviews.Count == 0) return;

        foreach (var preview in activePreviews)
        {
            if (preview.instance == null || preview.partData == null || preview.targetSocket == null) continue;

            preview.partData.localPositionOffset = preview.instance.transform.localPosition;
            preview.partData.localRotationOffset = UnityEditor.TransformUtils.GetInspectorRotation(preview.instance.transform);
            preview.partData.visualScale = preview.instance.transform.localScale;
        }

        EditorUtility.SetDirty(targetData);
        AssetDatabase.SaveAssets();
        Debug.Log($"[SoulSetup] {targetData.name} の位置・回転・スケールを上書き保存しました！");
    }

    void ClearPreviews()
    {
        foreach (var preview in activePreviews)
        {
            if (preview.instance != null)
            {
                DestroyImmediate(preview.instance);
            }
        }
        activePreviews.Clear();
    }

    void OnDestroy()
    {
        ClearPreviews();
    }
}
