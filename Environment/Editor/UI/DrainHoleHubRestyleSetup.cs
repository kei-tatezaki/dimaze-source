using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 右下の戦闘 HUD（ドレインホールの軸＋スキルホイール）を組み直す（2026-10-26）。
///
/// 本人「UI のクオリティを上げたい。ドレインホールに自然に目がいかない」。
///   ・軸: 四角い板＋静止画 → 丸い枠＋動く渦（DIMAZE/UI/VortexHub、DrainHoleHubVortexVisual）
///   ・軸を一回り大きく（250 → 260）、少し内側へ（切れない・角から離す）
///   ・空き枠: 3 重の同心円（渦と紛らわしい）→ 小さな点線の輪（空の受け口）
///   ・枠を一回り小さく（200 → 180）、半径を広げて（288 → 310）軸の魔力リングと重ならないように
///   ・ボタンの絵: 軸の右下の角の内側 → 魔力リングの外（右下）
///
/// Main Canvas.prefab だけを書き換える（シーンは触らない）。何度実行しても同じ結果。
/// メニュー DIMAZE/UI/Restyle Drain Hole Hub (2026-10-26)
/// </summary>
public static class DrainHoleHubRestyleSetup
{
    const string PrefabPath = "Assets/_Project/RogueAI/UI/Prefabs/Main Canvas.prefab";
    const string SpriteDir = "Assets/_Project/RogueAI/UI/Resources/UiTheme/Sprites/";
    const string MaterialDir = "Assets/_Project/RogueAI/UI/Resources/UiTheme/Materials/";
    const string MaterialPath = MaterialDir + "M_UI_VortexHub.mat";
    const string ShaderName = "DIMAZE/UI/VortexHub";

    const float HubSize = 260f;
    const float SlotSize = 180f;
    const float WheelRadius = 322f;
    const float KeycapHeight = 72f;
    static readonly Vector2 HotbarRootPos = new(-2f, -143f);   // 軸の中心が右下角から (-250, 215) に来る

    [MenuItem("DIMAZE/UI/Restyle Drain Hole Hub (2026-10-26)")]
    public static void Apply()
    {
        var log = new System.Text.StringBuilder();

        Sprite disc = EnsureSprite("UiDiscSoft", 256, BuildDisc, log);
        Sprite ringDouble = EnsureSprite("UiRingBrassDouble", 256, BuildDoubleRing, log);
        Sprite socket = EnsureSprite("UiSocketMark", 128, BuildSocketMark, log);
        Material vortexMat = EnsureMaterial(log);
        if (disc == null || ringDouble == null || socket == null || vortexMat == null)
        {
            Debug.LogError("[DrainHoleHubRestyleSetup] 素材が作れなかった\n" + log);
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Transform hudT = root.transform.Find("PlayerPanel/PlayerSkillHotbarHud");
            if (hudT == null)
            {
                Debug.LogError("[DrainHoleHubRestyleSetup] PlayerSkillHotbarHud が無い");
                return;
            }

            ApplyHub(hudT, disc, ringDouble, vortexMat, log);
            ApplyWheel(hudT, socket, log);

            var hudRect = (RectTransform)hudT;
            hudRect.anchoredPosition = HotbarRootPos;
            log.AppendLine($"・ホットバーの原点 → {HotbarRootPos}");

            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        Debug.Log("[DrainHoleHubRestyleSetup] 適用しました\n" + log);
    }

    // ── 軸 ─────────────────────────────────────────

    static void ApplyHub(Transform hudT, Sprite disc, Sprite ringDouble, Material vortexMat, System.Text.StringBuilder log)
    {
        Transform hub = hudT.Find("DrainHoleHub");
        Transform cd = hub != null ? hub.Find("DimDecoyCooldownHud") : null;
        if (hub == null || cd == null)
        {
            log.AppendLine("・軸が見つからない");
            return;
        }

        var hubRect = (RectTransform)hub;
        hubRect.sizeDelta = new Vector2(HubSize, HubSize);
        var cdRect = (RectTransform)cd;
        cdRect.sizeDelta = new Vector2(HubSize, HubSize);

        // 外枠（状態で色が変わる。白い絵を PlayerDimDecoyCooldownHud が塗る）
        SetImage(cd.Find("Border"), ringDouble, Image.Type.Simple, null, Vector2.zero);
        // 暗い皿
        SetImage(cd.Find("Frame"), disc, Image.Type.Simple, UiTheme.WithAlpha(UiTheme.Ink, 0.94f), new Vector2(-14f, -14f));
        // 渦（材質で描く。sprite は円のマスク）
        Transform icon = cd.Find("Icon");
        SetImage(icon, disc, Image.Type.Simple, Color.white, new Vector2(-26f, -26f));
        if (icon != null)
        {
            var img = icon.GetComponent<Image>();
            img.material = vortexMat;
            img.preserveAspect = true;
        }
        // CT の覆い（放射状に消えていく）と、明けた瞬間の白
        SetImage(cd.Find("CooldownOverlay"), disc, Image.Type.Filled, UiTheme.WithAlpha(UiTheme.Ink, 0.74f), new Vector2(-14f, -14f));
        SetImage(cd.Find("ReadyFlash"), disc, Image.Type.Simple, new Color(1f, 1f, 1f, 0f), new Vector2(-14f, -14f));

        // ボタンの絵: 魔力リングの外（右下）。角の内側だとリングと重なる
        var hudComp = cd.GetComponent<PlayerDimDecoyCooldownHud>();
        if (hudComp != null)
        {
            var so = new SerializedObject(hudComp);
            // 角 (130,-130) からのずれ。中心が軸から約 218px（4 時の方向）＝魔力リング（半径 ~167）の外
            so.FindProperty("keycapAnchor").vector2Value = new Vector2(1f, 0f);
            so.FindProperty("keycapOffset").vector2Value = new Vector2(59f, 21f);
            so.FindProperty("keycapHeight").floatValue = 60f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // 動く渦の制御
        var vortex = hub.GetComponent<DrainHoleHubVortexVisual>();
        if (vortex == null)
            vortex = hub.gameObject.AddComponent<DrainHoleHubVortexVisual>();
        var vso = new SerializedObject(vortex);
        vso.FindProperty("vortexImage").objectReferenceValue = icon != null ? icon.GetComponent<Image>() : null;
        vso.FindProperty("vortexMaterial").objectReferenceValue = vortexMat;
        vso.FindProperty("pulseParent").objectReferenceValue = hubRect;
        vso.FindProperty("glowBase").floatValue = 0.88f;
        vso.FindProperty("glowBreath").floatValue = 0.12f;
        vso.FindProperty("openGlow").floatValue = 1.7f;
        vso.FindProperty("incomingGlowAdd").floatValue = 0.55f;
        vso.FindProperty("absorbFlash").floatValue = 1.9f;
        vso.FindProperty("cooldownGlow").floatValue = 0.6f;
        vso.ApplyModifiedPropertiesWithoutUndo();

        // 来ている魔法の魔法陣を渦へ吸い込ませる（2026-10-26「アイコンを見ただけで何ができるか分からない」）
        var incoming = cd.GetComponent<DrainHoleHubIncomingSpell>();
        if (incoming == null)
            incoming = cd.gameObject.AddComponent<DrainHoleHubIncomingSpell>();
        var iso = new SerializedObject(incoming);
        iso.FindProperty("host").objectReferenceValue = cdRect;
        iso.FindProperty("vortexRadius").floatValue = 100f;
        iso.FindProperty("circleSize").floatValue = 150f;
        iso.FindProperty("maxConcurrent").intValue = 4;
        iso.FindProperty("fallbackStyle").objectReferenceValue =
            AssetDatabase.LoadAssetAtPath<MagicCircleStyle>("Assets/_Project/RogueAI/Combat/VFX/MagicCircle/Styles/MagicCircle_Ice.asset");
        iso.ApplyModifiedPropertiesWithoutUndo();

        log.AppendLine("・軸: 丸い枠＋動く渦、260px、来ている魔法の魔法陣を吸い込む");
    }

    // ── ホイール ───────────────────────────────────

    static void ApplyWheel(Transform hudT, Sprite socket, System.Text.StringBuilder log)
    {
        var hud = hudT.GetComponent<PlayerSkillHotbarHud>();
        if (hud != null)
        {
            var so = new SerializedObject(hud);
            so.FindProperty("slotSize").floatValue = SlotSize;
            so.FindProperty("keycapHeight").floatValue = KeycapHeight;
            so.FindProperty("wheelCycleHintSize").floatValue = KeycapHeight;
            so.FindProperty("emptySlotSprite").objectReferenceValue = socket;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        Transform wheel = hudT.Find("WheelRoot");
        if (wheel == null)
            return;

        SetSlot(wheel.Find("WheelLeft"), new Vector2(-WheelRadius, 0f));
        SetSlot(wheel.Find("WheelTop"), new Vector2(0f, WheelRadius));
        SetSlot(wheel.Find("WheelRight"), new Vector2(WheelRadius, 0f));
        SetSlot(wheel.Find("WheelBottom"), new Vector2(0f, -WheelRadius));

        // 空き枠の絵は実行時に PlayerSkillHotbarHud が emptySlotSprite を貼る。prefab 側の Icon も合わせておく
        foreach (string name in new[] { "WheelLeft", "WheelTop", "WheelRight", "WheelBottom" })
        {
            Transform iconT = wheel.Find(name + "/Icon");
            if (iconT == null)
                continue;
            var img = iconT.GetComponent<Image>();
            if (img != null && img.sprite == null)
            {
                img.sprite = socket;
                img.type = Image.Type.Simple;
                img.preserveAspect = true;
            }
        }

        log.AppendLine($"・ホイール: 枠 {SlotSize}px、半径 {WheelRadius}、空き枠の印 → 点線の輪");
    }

    static void SetSlot(Transform slot, Vector2 pos)
    {
        if (slot == null)
            return;
        var rt = (RectTransform)slot;
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(SlotSize, SlotSize);
    }

    // ── 部品 ─────────────────────────────────────────

    static void SetImage(Transform t, Sprite sprite, Image.Type type, Color? color, Vector2 sizeDelta)
    {
        if (t == null)
            return;
        var img = t.GetComponent<Image>();
        if (img == null)
            return;
        img.sprite = sprite;
        img.type = type;
        img.preserveAspect = true;
        if (color.HasValue)
            img.color = color.Value;
        var rt = (RectTransform)t;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = sizeDelta;
    }

    static Material EnsureMaterial(System.Text.StringBuilder log)
    {
        Shader shader = Shader.Find(ShaderName);
        if (shader == null)
        {
            log.AppendLine("・シェーダー " + ShaderName + " が無い");
            return null;
        }
        if (!Directory.Exists(MaterialDir))
            Directory.CreateDirectory(MaterialDir);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            mat = new Material(shader) { name = "M_UI_VortexHub" };
            AssetDatabase.CreateAsset(mat, MaterialPath);
            log.AppendLine("・材質を作った " + MaterialPath);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }
        // 見た目の値（何度実行しても同じ）
        mat.SetFloat("_RimWidth", 0.038f);
        mat.SetFloat("_RimGain", 1.2f);
        mat.SetFloat("_HotGain", 0.7f);
        mat.SetFloat("_StreakGain", 1.5f);
        mat.SetFloat("_StreakSharp", 3.0f);
        mat.SetFloat("_HaloGain", 0.35f);
        mat.SetFloat("_CoreRadius", 0.20f);
        mat.SetFloat("_CoreOpen", 0.42f);
        mat.SetFloat("_RimRadius", 0.74f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Sprite EnsureSprite(string name, int size, System.Func<int, Color32[]> build, System.Text.StringBuilder log)
    {
        string path = SpriteDir + name + ".png";
        if (!Directory.Exists(SpriteDir))
            Directory.CreateDirectory(SpriteDir);

        if (!File.Exists(path))
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.SetPixels32(build(size));
            tex.Apply(false, false);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            log.AppendLine("・絵を作った " + path);
        }

        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer != null)
        {
            bool dirty = false;
            if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
            if (importer.spriteImportMode != SpriteImportMode.Single) { importer.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
            if (!importer.alphaIsTransparency) { importer.alphaIsTransparency = true; dirty = true; }
            if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (importer.filterMode != FilterMode.Bilinear) { importer.filterMode = FilterMode.Bilinear; dirty = true; }
            if (importer.wrapMode != TextureWrapMode.Clamp) { importer.wrapMode = TextureWrapMode.Clamp; dirty = true; }
            if (dirty)
                importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    // 白い円。縁は 2px ほど柔らかく
    static Color32[] BuildDisc(int size)
    {
        var px = new Color32[size * size];
        float half = size * 0.5f;
        float radius = half - 1.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Mathf.Sqrt((x + 0.5f - half) * (x + 0.5f - half) + (y + 0.5f - half) * (y + 0.5f - half));
            float a = Mathf.Clamp01(radius - d + 0.5f);
            px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
        }
        return px;
    }

    // 太い外輪 ＋ 細い内輪（白。色は貼る側が塗る）
    static Color32[] BuildDoubleRing(int size)
    {
        var px = new Color32[size * size];
        float half = size * 0.5f;
        float outerR = half - 2f;
        float outerW = size * 0.030f;       // 260px で約 7.8px
        float innerR = half * 0.835f;
        float innerW = size * 0.009f;       // 約 2.3px
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Mathf.Sqrt((x + 0.5f - half) * (x + 0.5f - half) + (y + 0.5f - half) * (y + 0.5f - half));
            float a = Mathf.Clamp01(outerW * 0.5f + 0.6f - Mathf.Abs(d - (outerR - outerW * 0.5f)));
            float b = Mathf.Clamp01(innerW * 0.5f + 0.6f - Mathf.Abs(d - innerR)) * 0.8f;
            // 外輪の内側に薄い影を落として厚みを出す
            float shade = Mathf.Clamp01((outerR - outerW - d) / (size * 0.05f));
            shade = (1f - shade) * 0.22f * (d < outerR - outerW ? 1f : 0f);
            float v = Mathf.Max(a, Mathf.Max(b, shade));
            px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(v * 255f));
        }
        return px;
    }

    // 空の受け口: 細い点線の輪（12 分割）
    static Color32[] BuildSocketMark(int size)
    {
        var px = new Color32[size * size];
        float half = size * 0.5f;
        float r = half * 0.36f;
        float w = size * 0.018f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = x + 0.5f - half, dy = y + 0.5f - half;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            float ring = Mathf.Clamp01(w * 0.5f + 0.6f - Mathf.Abs(d - r));
            float ang = Mathf.Atan2(dy, dx);
            float dash = Mathf.Repeat(ang / (Mathf.PI * 2f) * 12f, 1f) < 0.62f ? 1f : 0f;
            // 中心に小さな点
            float dot = Mathf.Clamp01(size * 0.02f - d + 0.5f) * 0.9f;
            float v = Mathf.Max(ring * dash, dot);
            px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(v * 255f));
        }
        return px;
    }
}
