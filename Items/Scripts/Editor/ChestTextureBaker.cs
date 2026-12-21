using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 宝箱のベースマップをレア度ごとに焼く。
///
/// 元アセット (Stylized Fantasy Chest) のアルベドは写真寄りの塗りで、
/// 陰影・AO・ハイライトがテクスチャに焼き込まれている。
/// そのままセル調シェーダーに載せると、実ライトの陰影と喧嘩して濁る
/// （壺 `PotRare_BaseMap` で通った道。`claude/pot_rare_and_potion_drop.md`）。
///
/// そこでここでは元絵を「線」と「面」に分解して塗り直す:
///   ・小さいスケールの暗さ  = 板の溝・鋲のふち → 線として残す（インク）
///   ・大きいスケールの明暗  = 板ごとの色味の差 → 2 階調に丸めて面の色に使う
///   ・広い範囲の陰影 (AO)   = 捨てる。シェーダー側の 2 階調セルに任せる
///   ・材質 (木 / 金属 / 宝石) は元絵の彩度と色相で判定し、レア度の配色で塗り替える
///   ・材質の境目には必ずインクを入れる。手で描いた線画に見せるための要
///
/// 色を変えたくなったら <see cref="Palettes"/> の表だけ書き換えて焼き直せばよい。
/// メニュー: DIMAZE > Art > Bake Chest Textures
/// </summary>
public static class ChestTextureBaker
{
    const int Size = 1024;

    const string SrcTexturePath =
        "Assets/3D Assets/Stylized Fantasy Chest/Textures/sf_chest_iron_Albedo.png";

    const string OutDir = "Assets/_Project/RogueAI/Items/Textures";
    const string MatDir = "Assets/_Project/RogueAI/Items/Materials";

    // ───────────────────────────────────────────────
    //  配色
    // ───────────────────────────────────────────────

    /// <summary>
    /// レア度ごとの配色。
    ///
    /// 2026-11-17（本人「木じゃなくて完全に鉱物のチェストにしよう」）: 木の板をやめて、箱ぜんたいを鉱物にした。
    /// 鉄 / 翡翠 / サファイア / アメジスト / 金。木の箱は拠点のチェスト（素材をしまう箱・ChestBase_Storage.png）だけになり、
    /// 「茶色い木の箱＝自分の倉庫」「鉱物の箱＝ダンジョンの宝」と形が同じでも一目で分かれる。
    /// 元絵の「木」の領域を箱の本体（WoodDark / WoodLight という名前のまま）、「金属」の領域を帯・鋲・棘として塗る。
    /// 本体と帯は、明るさをはっきり変えて、箱の作りが読めるようにする。
    ///
    /// 注意（2026-11-17）: 元絵（Assets/3D Assets/Stylized Fantasy Chest）が今のプロジェクトに無く、このメニューは動かない。
    /// 今の 5 枚は、前に焼いた Common の絵を材質ごとに読み取って下の色で塗り直した物
    ///（道具: Assets/ClaudeTmp~/HUB/chest_mineral_recolor.py。元の 5 枚は ClaudeTmp~/2026-11-17/before/chest_textures/）。
    /// 元絵を戻せば、このメニューで同じ色に焼き直せる。
    /// </summary>
    struct Palette
    {
        public ItemRarity Rarity;
        public string Body;          // 素体の名前（鉄 / 銀 / 金）。ログ用
        public Color WoodDark;
        public Color WoodLight;
        public Color MetalDark;
        public Color MetalLight;
        public Color GemDeep;
        public Color GemLight;
        public Color Ink;            // 線の色
        public Color Outline;        // 反転ハル輪郭線の色
        public float GemEmission;    // 宝石の発光量（0 で光らない）
        public Color Shade;          // セルの影色
        public Color Rim;            // セルリムの色
    }

    static Color Hex(uint rgb) => new Color(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        1f);

    static Palette[] Palettes => new[]
    {
        // ── 鉄。ダンジョンにいちばん多い。地味でよい ──
        new Palette
        {
            Rarity = ItemRarity.Common, Body = "鉄",
            WoodDark = Hex(0x4A525D), WoodLight = Hex(0x737F8C),
            MetalDark = Hex(0x23282F), MetalLight = Hex(0x414A55),
            GemDeep = Hex(0x4A5560), GemLight = Hex(0x7C8A96),
            Ink = Hex(0x2A1E18), Outline = Hex(0x2A211C),
            GemEmission = 0f,
            Shade = new Color(0.46f, 0.50f, 0.68f), Rim = new Color(0.62f, 0.72f, 0.88f),
        },
        // ── 翡翠。緑の石の箱に、暗い鉄の帯 ──
        new Palette
        {
            Rarity = ItemRarity.Uncommon, Body = "翡翠",
            WoodDark = Hex(0x226349), WoodLight = Hex(0x45976F),
            MetalDark = Hex(0x1C2C2D), MetalLight = Hex(0x3A5355),
            GemDeep = Hex(0x2F6B52), GemLight = Hex(0x6FB38A),
            Ink = Hex(0x231F1A), Outline = Hex(0x3C7A5C),
            GemEmission = 0.8f,
            Shade = new Color(0.44f, 0.54f, 0.62f), Rim = new Color(0.60f, 0.88f, 0.74f),
        },
        // ── サファイア。青い石の箱に、明るい銀の帯。ここから「当たり」 ──
        new Palette
        {
            Rarity = ItemRarity.Rare, Body = "サファイア",
            WoodDark = Hex(0x274A86), WoodLight = Hex(0x4E7FC8),
            MetalDark = Hex(0x74859F), MetalLight = Hex(0xC2CEDE),
            GemDeep = Hex(0x2E5A91), GemLight = Hex(0x6F9FD8),
            Ink = Hex(0x1F2530), Outline = Hex(0x4B76A8),
            GemEmission = 1.1f,
            Shade = new Color(0.42f, 0.48f, 0.70f), Rim = new Color(0.64f, 0.80f, 1.00f),
        },
        // ── アメジスト。紫の石の箱に、明るい銀の帯 ──
        new Palette
        {
            Rarity = ItemRarity.Epic, Body = "アメジスト",
            WoodDark = Hex(0x4D3083), WoodLight = Hex(0x8659C6),
            MetalDark = Hex(0x72709A), MetalLight = Hex(0xBDBAE0),
            GemDeep = Hex(0x5B3C93), GemLight = Hex(0xA884E0),
            Ink = Hex(0x221D2C), Outline = Hex(0x8560BE),
            GemEmission = 1.4f,
            Shade = new Color(0.46f, 0.42f, 0.68f), Rim = new Color(0.78f, 0.68f, 1.00f),
        },
        // ── 金。箱ぜんたいが金、帯は濃い青銅。層に数回しか出ない ──
        new Palette
        {
            Rarity = ItemRarity.Legendary, Body = "金",
            WoodDark = Hex(0xB98522), WoodLight = Hex(0xF0C75C),
            MetalDark = Hex(0x6E4514), MetalLight = Hex(0xA8752A),
            GemDeep = Hex(0xA8571E), GemLight = Hex(0xFFE0A0),
            Ink = Hex(0x2B1809), Outline = Hex(0xE0A84A),
            GemEmission = 2.2f,
            Shade = new Color(0.40f, 0.46f, 0.70f), Rim = new Color(1.00f, 0.86f, 0.46f),
        },
    };

    // ───────────────────────────────────────────────
    //  焼く
    // ───────────────────────────────────────────────

    [MenuItem("DIMAZE/Art/Bake Chest Textures")]
    public static void Bake()
    {
        Color[] src = LoadSourceDownsampled(out int size);
        if (src == null)
            return;

        float[] value = new float[size * size];
        float[] sat = new float[size * size];
        float[] hue = new float[size * size];
        byte[] cls = new byte[size * size];   // 0=木 1=金属 2=宝石

        for (int i = 0; i < src.Length; i++)
        {
            Color.RGBToHSV(src[i], out float h, out float s, out float v);
            hue[i] = h * 360f;
            sat[i] = s;
            value[i] = v;
            cls[i] = Classify(hue[i], s, v);
        }

        // 材質判定を多数決でならす。
        // これが無いと、鉄の帯に散っている少し茶色いムラが 1 つ 1 つ「木の島」と判定され、
        // 材質の境目のインクが全部そこに入ってヒョウ柄になる（実際なった）。
        cls = MajorityFilter(cls, size, 3, 2);

        // 小さいスケール = 線、大きいスケール = 面。2 種類のぼかしで分ける
        float[] fine = BoxBlur(value, size, 2);
        float[] broad = BoxBlur(value, size, 18);
        bool[] edge = ClassEdges(cls, size);

        foreach (Palette p in Palettes)
            BakeOne(p, size, src, value, sat, hue, cls, fine, broad, edge);

        BakeGemEmissionMask(size, cls);

        AssetDatabase.Refresh();

        foreach (Palette p in Palettes)
            BuildMaterials(p);

        AssetDatabase.SaveAssets();
        Debug.Log($"[ChestTextureBaker] {Palettes.Length} 段階ぶんのベースマップと材質を焼いた → {OutDir} / {MatDir}");
    }

    /// <summary>木 / 金属 / 宝石 のどれか。元絵の彩度と色相で決める。</summary>
    static byte Classify(float hueDeg, float s, float v)
    {
        // 宝石は水色〜青紫で、彩度も明度も高い
        if (s > 0.25f && v > 0.35f && hueDeg >= 150f && hueDeg <= 260f)
            return 2;

        // 金具・鋲・棘。ほぼ無彩色
        if (s < 0.22f)
            return 1;

        return 0;
    }

    static void BakeOne(
        Palette p, int size, Color[] src,
        float[] value, float[] sat, float[] hue, byte[] cls,
        float[] fine, float[] broad, bool[] edge)
    {
        var px = new Color32[size * size];

        for (int i = 0; i < px.Length; i++)
        {
            float v = value[i];

            // 面の色: 周囲より明るい板／金具を明色側に振る。2 階調ではなく
            // 緩い補間にしてあるのは、板ごとの差は残したいが陰影は要らないため
            float tone = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.90f, 1.12f, v / Mathf.Max(broad[i], 0.001f)));

            Color baseColor;
            switch (cls[i])
            {
                case 2:
                    baseColor = Color.Lerp(p.GemDeep, p.GemLight, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 0.95f, v)));
                    break;
                case 1:
                    // 金属だけは「周囲との差」ではなく絶対的な明るさで決める。
                    // 帯の中の細かいムラまで明暗に変換すると、鉄の帯がヒョウ柄になる（実際なった）。
                    // 暗い帯はどこまでも暗い帯、明るい棘と鋲は明るい、でよい
                    float metalTone = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.30f, 0.62f, broad[i]));
                    baseColor = Color.Lerp(p.MetalDark, p.MetalLight, metalTone);
                    break;
                default:
                    baseColor = Color.Lerp(p.WoodDark, p.WoodLight, tone);
                    break;
            }

            // 線: 周囲より急に暗いところ（板の溝・鋲のふち・革紐の陰）
            //
            // 金属は元絵の鋲まわりに細かい暗点が多く、同じ強さで線にすると
            // 斑（ヒョウ柄）になって「汚れた鉄」に見えた。材質ごとに効きを変えている。
            float inkGain = cls[i] == 1 ? 2.4f : 6.0f;
            float ink = Mathf.Clamp01((fine[i] - v) * inkGain);

            // 真っ黒に近いところは元から「隙間」なので必ず線にする
            ink = Mathf.Max(ink, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.07f, 0.02f, v)));

            // 材質の境目。ここに線が入ると一気に線画に見える
            if (edge[i])
                ink = Mathf.Max(ink, 0.75f);

            float inkStrength = cls[i] == 1 ? 0.62f : 0.94f;
            Color outCol = Color.Lerp(baseColor, p.Ink, Mathf.Clamp01(ink) * inkStrength);
            px[i] = new Color32(
                (byte)(Mathf.Clamp01(outCol.r) * 255f),
                (byte)(Mathf.Clamp01(outCol.g) * 255f),
                (byte)(Mathf.Clamp01(outCol.b) * 255f),
                255);
        }

        WritePng(px, size, $"{OutDir}/ChestBase_{p.Rarity}.png", srgb: true);
    }

    /// <summary>宝石だけを白く抜いたマスク。全レア度で共有し、色は材質の Emission Color で変える。</summary>
    static void BakeGemEmissionMask(int size, byte[] cls)
    {
        var mask = new float[size * size];
        for (int i = 0; i < mask.Length; i++)
            mask[i] = cls[i] == 2 ? 1f : 0f;

        // 1px の点在ノイズを均す
        float[] soft = BoxBlur(mask, size, 1);

        var px = new Color32[size * size];
        for (int i = 0; i < px.Length; i++)
        {
            byte v = (byte)(Mathf.Clamp01(soft[i] * soft[i]) * 255f);
            px[i] = new Color32(v, v, v, 255);
        }

        WritePng(px, size, $"{OutDir}/ChestGem_EmissionMask.png", srgb: false);
    }

    // ───────────────────────────────────────────────
    //  下ごしらえ
    // ───────────────────────────────────────────────

    /// <summary>
    /// 元 PNG を読み込んで <see cref="Size"/> に落とす。
    /// インポート設定の Read/Write を触らずに済むよう、ファイルを直接デコードしている。
    /// </summary>
    static Color[] LoadSourceDownsampled(out int size)
    {
        size = Size;

        string full = Path.Combine(Directory.GetCurrentDirectory(), SrcTexturePath);
        if (!File.Exists(full))
        {
            Debug.LogError($"[ChestTextureBaker] 元テクスチャが無い: {SrcTexturePath}");
            return null;
        }

        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
        if (!tex.LoadImage(File.ReadAllBytes(full)))
        {
            Debug.LogError($"[ChestTextureBaker] 元テクスチャを読めない: {SrcTexturePath}");
            Object.DestroyImmediate(tex);
            return null;
        }

        int sw = tex.width, sh = tex.height;
        Color[] srcPx = tex.GetPixels();
        Object.DestroyImmediate(tex);

        var result = new Color[size * size];
        int stepX = Mathf.Max(1, sw / size);
        int stepY = Mathf.Max(1, sh / size);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // 縮小は単純な箱平均。高周波のノイズが落ちて線が拾いやすくなる
                Color acc = Color.black;
                int n = 0;
                for (int oy = 0; oy < stepY; oy++)
                {
                    int sy = Mathf.Min(sh - 1, y * stepY + oy);
                    for (int ox = 0; ox < stepX; ox++)
                    {
                        int sx = Mathf.Min(sw - 1, x * stepX + ox);
                        acc += srcPx[sy * sw + sx];
                        n++;
                    }
                }
                result[y * size + x] = acc / Mathf.Max(1, n);
            }
        }

        return result;
    }

    static float[] BoxBlur(float[] a, int size, int radius)
    {
        if (radius <= 0)
            return (float[])a.Clone();

        var tmp = new float[a.Length];
        var outv = new float[a.Length];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float sum = 0f;
                int n = 0;
                for (int o = -radius; o <= radius; o++)
                {
                    int sx = Mathf.Clamp(x + o, 0, size - 1);
                    sum += a[y * size + sx];
                    n++;
                }
                tmp[y * size + x] = sum / n;
            }
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float sum = 0f;
                int n = 0;
                for (int o = -radius; o <= radius; o++)
                {
                    int sy = Mathf.Clamp(y + o, 0, size - 1);
                    sum += tmp[sy * size + x];
                    n++;
                }
                outv[y * size + x] = sum / n;
            }
        }

        return outv;
    }

    /// <summary>近傍で多数決を取って、1〜数 px の飛び地を消す。</summary>
    static byte[] MajorityFilter(byte[] cls, int size, int radius, int iterations)
    {
        byte[] cur = cls;

        for (int it = 0; it < iterations; it++)
        {
            var next = new byte[cur.Length];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int c0 = 0, c1 = 0, c2 = 0;
                    for (int oy = -radius; oy <= radius; oy++)
                    {
                        int sy = Mathf.Clamp(y + oy, 0, size - 1);
                        for (int ox = -radius; ox <= radius; ox++)
                        {
                            int sx = Mathf.Clamp(x + ox, 0, size - 1);
                            switch (cur[sy * size + sx])
                            {
                                case 1: c1++; break;
                                case 2: c2++; break;
                                default: c0++; break;
                            }
                        }
                    }

                    byte best = 0;
                    int bestCount = c0;
                    if (c1 > bestCount) { best = 1; bestCount = c1; }
                    if (c2 > bestCount) { best = 2; }
                    next[y * size + x] = best;
                }
            }
            cur = next;
        }

        return cur;
    }

    static bool[] ClassEdges(byte[] cls, int size)
    {
        var edge = new bool[cls.Length];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int i = y * size + x;
                byte c = cls[i];
                bool diff =
                    (x > 0 && cls[i - 1] != c) ||
                    (x < size - 1 && cls[i + 1] != c) ||
                    (y > 0 && cls[i - size] != c) ||
                    (y < size - 1 && cls[i + size] != c);
                edge[i] = diff;
            }
        }
        return edge;
    }

    static void WritePng(Color32[] px, int size, string assetPath, bool srgb)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, !srgb);
        tex.SetPixels32(px);
        tex.Apply(false, false);

        Directory.CreateDirectory(Path.GetDirectoryName(assetPath));
        File.WriteAllBytes(assetPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null)
            return;

        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = srgb;
        importer.mipmapEnabled = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.maxTextureSize = Size;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.SaveAndReimport();
    }

    // ───────────────────────────────────────────────
    //  材質
    // ───────────────────────────────────────────────

    /// <summary>
    /// レア度 1 つぶんの材質を作る（既にあれば上書き）。
    ///
    /// 本体は壺と同じ <c>DIMAZE/Character</c>（2 階調セル＋明るさ下限＋セルリム）。
    /// 輪郭線は従来どおり反転ハルの別材質で、マテリアルスロットの 2 番目に入れる。
    /// </summary>
    static void BuildMaterials(Palette p)
    {
        Directory.CreateDirectory(MatDir);

        var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>($"{OutDir}/ChestBase_{p.Rarity}.png");
        var gemMask = AssetDatabase.LoadAssetAtPath<Texture2D>($"{OutDir}/ChestGem_EmissionMask.png");

        Material body = LoadOrCreate($"{MatDir}/M_Chest_{p.Rarity}.mat", "DIMAZE/Character");
        body.SetTexture("_BaseMap", baseMap);
        body.SetColor("_BaseColor", Color.white);

        // 焼いた絵をそのまま出す。持ち上げると線が灰色になって甘くなる
        body.SetFloat("_AlbedoGamma", 1f);
        body.SetFloat("_AlbedoFloor", 0f);

        body.SetColor("_ShadeColor", p.Shade);
        body.SetFloat("_ShadeThreshold", 0.5f);
        body.SetFloat("_ShadeSoftness", 0.018f);   // 壺と同じ。キャラより硬い境界＝物の質感
        body.SetFloat("_MinBrightness", 0.85f);    // 暗いダンジョンで沈ませない

        // リムは「レア度の気配」程度に留める。キャラと同じ強さだと
        // 箱の縁が光の帯になって、焼いた線画が全部飛ぶ（最初これで失敗した）
        body.SetColor("_RimColor", p.Rim);
        body.SetFloat("_RimIntensity", p.GemEmission > 0f ? 0.42f : 0.26f);
        body.SetFloat("_RimWidth", 0.13f);
        body.SetFloat("_RimSoftness", 0.05f);

        bool emissive = p.GemEmission > 0f;
        body.SetFloat("_UseEmission", emissive ? 1f : 0f);
        if (emissive)
        {
            body.EnableKeyword("_EMISSION");
            body.SetTexture("_EmissionMap", gemMask);
            body.SetColor("_EmissionColor", p.GemLight * p.GemEmission);
            body.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        else
        {
            body.DisableKeyword("_EMISSION");
            body.SetColor("_EmissionColor", Color.black);
            body.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        }

        EditorUtility.SetDirty(body);

        Material outline = LoadOrCreate($"{MatDir}/M_ChestOutline_{p.Rarity}.mat", "RogueAI/OutlineInvertedHull");
        outline.SetColor("_OutlineColor", p.Outline);
        // 宝箱は 1.5m ほど。壺(0.02)と同じ幅だと太いので少し細くしてある
        outline.SetFloat("_OutlineWidth", 0.018f);
        EditorUtility.SetDirty(outline);
    }

    static Material LoadOrCreate(string path, string shaderName)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader shader = Shader.Find(shaderName);
        if (shader == null)
            Debug.LogError($"[ChestTextureBaker] シェーダーが見つからない: {shaderName}");

        if (existing != null)
        {
            if (shader != null && existing.shader != shader)
                existing.shader = shader;
            return existing;
        }

        var mat = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }
}
