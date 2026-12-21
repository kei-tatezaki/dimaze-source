using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// キーコンフィグの行を並べ直して、体裁をそろえる。
///
/// <para>
/// 行はカタログに追加した順で末尾に足されるので、あとから増えた行（ドレインホール・
/// スキル送り）が「インターフェース」の下に取り残されていた。さらに、古い行だけが
/// <see cref="SettingsPanelLayout"/> の整形を受けていたため、**キーのセルが行の途中に
/// あるものと右端にあるものが混ざっていた。**
/// </para>
///
/// <para>
/// ここでやること:
/// 1) 見出しと行を <see cref="InputRebindCatalog"/> の順に並べ直す
/// 2) 行の高さ・ラベル幅・セル寸法をそろえる（<see cref="SettingsPanelTheme"/> の値）
/// 3) 並べ直したあとの位置で、縞模様の背景を付け直す
/// </para>
/// </summary>
public static class SettingsPanelControlsTidySetup
{
    const string MainCanvasPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";
    const string SettingsPanelPrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/SettingsPanel.prefab";

    const float CellWidth = SettingsPanelTheme.SegmentButtonWidth;
    const float CellHeight = SettingsPanelTheme.SegmentButtonHeight;

    static readonly Color RowEven = new Color(1f, 1f, 1f, 0.028f);
    static readonly Color RowOdd = new Color(1f, 1f, 1f, 0.065f);

    [MenuItem("RogueAI/UI/Tidy Controls Rows (Main Canvas + SettingsPanel)", false, 26)]
    public static void TidyAll()
    {
        int touched = 0;
        touched += TidyPrefab(MainCanvasPrefabPath);
        touched += TidyPrefab(SettingsPanelPrefabPath);
        Debug.Log($"[SettingsPanelControlsTidySetup] 並べ直した行: {touched}");
    }

    static int TidyPrefab(string prefabPath)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        if (root == null)
            return 0;

        int touched = 0;
        try
        {
            touched += TidyPanel(FindDeep(root.transform, "KeyMousePanel"));
            touched += TidyPanel(FindDeep(root.transform, "ControllerPanel"));

            if (touched > 0)
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        return touched;
    }

    static int TidyPanel(Transform panel)
    {
        if (panel == null)
            return 0;

        Transform content = FindDeep(panel, "Content");
        if (content == null)
            return 0;

        int order = 0;
        string currentSection = null;
        int rowIndexInSection = 0;

        foreach (InputRebindCatalog.Entry entry in InputRebindCatalog.Entries)
        {
            string suffix = string.IsNullOrEmpty(entry.CompositePart) ? string.Empty : "_" + entry.CompositePart;
            string actionName = entry.ActionPath.Substring(entry.ActionPath.IndexOf('/') + 1);
            Transform row = content.Find("SettingRow_" + actionName + suffix);
            if (row == null)
                continue;

            if (entry.SectionKey != currentSection)
            {
                currentSection = entry.SectionKey;
                rowIndexInSection = 0;

                string headerName = "SectionHeader_" + currentSection.Replace("controls.section_", string.Empty);
                Transform header = content.Find(headerName);
                if (header != null)
                    header.SetSiblingIndex(order++);
            }

            row.SetSiblingIndex(order++);
            ApplyRowStyle(row, rowIndexInSection++);
        }

        EditorUtility.SetDirty(panel.gameObject);
        return order;
    }

    /// <summary>行の寸法をそろえる。ラベルは固定幅、キーのセルはラベルのすぐ右。</summary>
    static void ApplyRowStyle(Transform row, int rowIndexInSection)
    {
        if (row is not RectTransform rowRt)
            return;

        rowRt.sizeDelta = new Vector2(rowRt.sizeDelta.x, SettingsPanelTheme.RowHeight);

        Image background = row.GetComponent<Image>();
        if (background != null)
            background.color = rowIndexInSection % 2 == 0 ? RowEven : RowOdd;

        HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();
        if (layout != null)
        {
            layout.spacing = 16f;
            layout.padding = new RectOffset(20, 20, 0, 0);
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = true;
        }

        LayoutElement rowElement = row.GetComponentOrNull<LayoutElement>() ?? row.gameObject.AddComponent<LayoutElement>();
        rowElement.minHeight = SettingsPanelTheme.RowHeight;
        rowElement.preferredHeight = SettingsPanelTheme.RowHeight;
        rowElement.flexibleWidth = 1f;

        Transform label = row.Find("Label");
        if (label is RectTransform labelRt)
        {
            LayoutElement labelElement = label.GetComponentOrNull<LayoutElement>() ?? label.gameObject.AddComponent<LayoutElement>();
            labelElement.minWidth = SettingsPanelLayout.LabelWidth;
            labelElement.preferredWidth = SettingsPanelLayout.LabelWidth;
            labelElement.flexibleWidth = 0f;
            labelElement.minHeight = SettingsPanelTheme.RowHeight;
            labelElement.preferredHeight = SettingsPanelTheme.RowHeight;
            labelRt.sizeDelta = new Vector2(SettingsPanelLayout.LabelWidth, SettingsPanelTheme.RowHeight);

            TMP_Text labelText = label.GetComponent<TMP_Text>();
            if (labelText != null)
            {
                labelText.fontSize = SettingsPanelTheme.RowLabelFontSize;
                labelText.color = SettingsPanelTheme.RowLabel;
                labelText.alignment = TextAlignmentOptions.MidlineLeft;
                labelText.margin = Vector4.zero;
                labelText.textWrappingMode = TextWrappingModes.NoWrap;
                labelText.overflowMode = TextOverflowModes.Overflow;
            }
        }

        Transform cell = row.Find("KeyCell");
        if (cell is RectTransform cellRt)
        {
            LayoutElement cellElement = cell.GetComponentOrNull<LayoutElement>() ?? cell.gameObject.AddComponent<LayoutElement>();
            cellElement.minWidth = CellWidth;
            cellElement.preferredWidth = CellWidth;
            cellElement.flexibleWidth = 0f;
            cellElement.minHeight = CellHeight;
            cellElement.preferredHeight = CellHeight;
            cellElement.flexibleHeight = 0f;
            cellRt.sizeDelta = new Vector2(CellWidth, CellHeight);
        }
    }

    static Transform FindDeep(Transform parent, string objectName)
    {
        if (parent == null)
            return null;

        if (parent.name == objectName)
            return parent;

        for (int i = 0; i < parent.childCount; i++)
        {
            Transform found = FindDeep(parent.GetChild(i), objectName);
            if (found != null)
                return found;
        }

        return null;
    }
}
