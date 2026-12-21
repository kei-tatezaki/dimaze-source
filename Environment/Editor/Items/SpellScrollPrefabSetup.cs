using UnityEditor;
using UnityEngine;

/// <summary>
/// 魔法のスクロールの見た目・落ちているアイテム・スクロール定義・アイテムをまとめて作ってつなぐ（2026-10-07 作り直し）。
/// 何度実行してもよい。スクロールを増やすときは <see cref="Variants"/> に 1 行足して、絵（gen_scroll.py）を用意する。
///
/// <para>
/// 作るもの（1 種類につき）:
/// 材質（紙の表・裏・光）／見た目のプレハブ SpellScroll_{Name}_Visual／落ちているアイテム DropItem_SpellScroll_{Name}／
/// スクロール定義 SpellScroll_{Name}／使用効果 Effect_SpellScroll_{Name}／アイテム Item_SpellScroll_{Name}（ItemBox の一覧にも登録）。
/// <b>スクロール定義の数値は、作るときだけ初期値を入れる</b>（既にあれば触らない ―― Inspector で調整した値を消さないため）。
/// </para>
///
/// 絶対零度のスキル（Skill_AbsoluteZero・SkillEffect_AbsoluteZero）もここで作る（無ければ）。
/// </summary>
public static class SpellScrollPrefabSetup
{
    const string ArtDir = "Assets/_Project/RogueAI/Items/Art/SpellScroll";
    const string DataDir = "Assets/_Project/RogueAI/Items/Data/SpellScroll";
    const string DropDir = "Assets/_Project/RogueAI/Items/Prefabs/DropItems";
    const string DropTemplate = DropDir + "/DropItem_Return_scroll.prefab";
    const string ItemTemplate = "Assets/_Project/RogueAI/Items/Data/Item_ReturnScroll.asset";
    const string IceCircleStyle = "Assets/_Project/RogueAI/Combat/VFX/MagicCircle/Styles/MagicCircle_Ice.asset";
    const string ItemBoxPrefab = "Assets/_Project/RogueAI/Inventory/Prefabs/ItemBox.prefab";
    const string SfxDir = "Assets/_Project/RogueAI/Audio/SFX/SpellScroll";

    const string SkillDir = "Assets/_Project/RogueAI/Skills/Data";
    const string AbsoluteZeroSkillPath = SkillDir + "/Skill_AbsoluteZero.asset";
    const string AbsoluteZeroEffectPath = SkillDir + "/SkillEffect_AbsoluteZero.asset";
    const string AbsoluteZeroVfxDir = "Assets/_Project/RogueAI/Skills/Art/AbsoluteZero";

    const float SheetWidth = 0.5f;
    const float SheetHeight = 0.62f;

    sealed class Variant
    {
        public string name;          // ファイル名の一部（IceSpear）
        public string itemId;        // spell_scroll_ice_spear
        public string displayName;   // 英語の仮名（表示は GameStrings の item.{id}.name）
        public string skillPath;     // 撃つ魔法のスキル定義
        public Color knob;           // 軸の玉の色
        public Color knobEmission;
        public int sellPrice;
        public int buyPrice;
        public System.Action<SpellScrollDefinition> defaults; // 新しく作るときだけ入れる初期値
    }

    static readonly Variant[] Variants =
    {
        new()
        {
            name = "IceSpear", itemId = "spell_scroll_ice_spear", displayName = "Ice Spear Scroll",
            skillPath = SkillDir + "/Skill_WizardIceSpear.asset",
            knob = new Color(0.42f, 0.68f, 1f), knobEmission = new Color(0.12f, 0.3f, 0.6f),
            sellPrice = 20, buyPrice = 60,
            defaults = d =>
            {
                d.placement.anchor = SpellScrollAnchor.PlayerRightFront;
                d.placement.facing = SpellScrollPaperFacing.AimDirection;
                d.aim.mode = SpellScrollAimMode.NearestEnemy;
                d.timing.openSeconds = 0.22f;
                d.timing.castDelaySeconds = 0.3f;
                d.circle.mode = SpellScrollCircleMotionMode.LiftOff;
                d.circle.startSeconds = 0.09f;
                d.ending.mode = SpellScrollEndMode.Burn;
                d.sounds.charge = AssetDatabase.LoadAssetAtPath<AudioClip>(SfxDir + "/SFX_SpellScroll_CircleAppear.wav");
            },
        },
        new()
        {
            name = "AbsoluteZero", itemId = "spell_scroll_absolute_zero", displayName = "Absolute Zero Scroll",
            skillPath = AbsoluteZeroSkillPath,
            knob = new Color(0.55f, 0.88f, 1f), knobEmission = new Color(0.2f, 0.45f, 0.6f),
            sellPrice = 45, buyPrice = 150,
            defaults = d =>
            {
                // 頭の上に寝かせて開き、魔法陣が足元へ降りて範囲いっぱいに広がったら発動（自分 10-07）
                d.placement.anchor = SpellScrollAnchor.PlayerOverhead;
                d.placement.facing = SpellScrollPaperFacing.FaceDown;
                d.aim.mode = SpellScrollAimMode.FacingAtUse;
                d.timing.openSeconds = 0.25f;
                d.timing.castDelaySeconds = 1.1f;
                d.circle.mode = SpellScrollCircleMotionMode.DropToGround;
                d.circle.startSeconds = 0.2f;
                d.circle.dropPortion = 0.3f;
                d.circle.matchSpellArea = true;
                d.circle.spinDegreesPerSecond = 50f;
                d.circle.spinBoost = 3f;
                d.circle.groundFadeSeconds = 0.6f;
                d.ending.mode = SpellScrollEndMode.Burn;
                d.ending.delaySeconds = 0.2f;
                d.sounds.charge = AssetDatabase.LoadAssetAtPath<AudioClip>(SfxDir + "/SFX_SpellScroll_CircleDescend.wav");
            },
        },
        // 2026-10-12: 火球・ビーム（眼光レーザー）のスクロール。絵は gen_scroll_fire_beam.py
        new()
        {
            name = "FireBall", itemId = "spell_scroll_fire_ball", displayName = "Fireball Scroll",
            skillPath = SkillDir + "/Skill_WizardFireBall.asset",
            knob = new Color(0.92f, 0.43f, 0.16f), knobEmission = new Color(0.55f, 0.18f, 0.05f),
            sellPrice = 40, buyPrice = 120,
            defaults = d =>
            {
                d.placement.anchor = SpellScrollAnchor.PlayerRightFront;
                d.placement.facing = SpellScrollPaperFacing.AimDirection;
                d.aim.mode = SpellScrollAimMode.NearestEnemy;
                d.timing.openSeconds = 0.22f;
                d.timing.castDelaySeconds = 0.4f;
                d.circle.mode = SpellScrollCircleMotionMode.LiftOff;
                d.circle.startSeconds = 0.09f;
                d.ending.mode = SpellScrollEndMode.Burn;
                d.sounds.charge = AssetDatabase.LoadAssetAtPath<AudioClip>(SfxDir + "/SFX_SpellScroll_CircleAppear.wav");
            },
        },
        new()
        {
            name = "WatcherLaser", itemId = "spell_scroll_watcher_laser", displayName = "Eye Beam Scroll",
            skillPath = SkillDir + "/Skill_WatcherLaser.asset",
            knob = new Color(0.88f, 0.2f, 0.31f), knobEmission = new Color(0.5f, 0.05f, 0.12f),
            sellPrice = 45, buyPrice = 150,
            defaults = d =>
            {
                d.placement.anchor = SpellScrollAnchor.PlayerRightFront;
                d.placement.facing = SpellScrollPaperFacing.AimDirection;
                d.aim.mode = SpellScrollAimMode.NearestEnemy;
                d.timing.openSeconds = 0.22f;
                d.timing.castDelaySeconds = 0.6f;
                d.circle.mode = SpellScrollCircleMotionMode.LiftOff;
                d.circle.startSeconds = 0.09f;
                d.circle.spinBoost = 3.5f;
                d.ending.mode = SpellScrollEndMode.Burn;
                d.sounds.charge = AssetDatabase.LoadAssetAtPath<AudioClip>(SfxDir + "/SFX_SpellScroll_CircleAppear.wav");
            },
        },
    };

    [MenuItem("RogueAI/Items/Build Spell Scroll Prefabs")]
    public static void Build()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning("[SpellScrollPrefabSetup] Play 中は実行しない。");
            return;
        }

        EnsureAbsoluteZeroSkill();

        Material wood = MakeLitMaterial(ArtDir + "/M_SpellScroll_Wood.mat", new Color(0.45f, 0.27f, 0.14f), Color.black, 0.25f);
        foreach (Variant v in Variants)
            BuildVariant(v, wood);

        AssetDatabase.SaveAssets();
        Debug.Log("[SpellScrollPrefabSetup] 魔法のスクロール（" + Variants.Length + " 種類）を作ってつなぎました。");
    }

    // ── 1 種類ぶん ───────────────────────────

    static void BuildVariant(Variant v, Material wood)
    {
        string paperTex = $"{ArtDir}/T_SpellScroll_{v.name}_Paper.png";
        string backTex = $"{ArtDir}/T_SpellScroll_{v.name}_PaperBack.png";
        string glowTex = $"{ArtDir}/T_SpellScroll_{v.name}_Glow.png";
        string iconTex = $"{ArtDir}/Icon_SpellScroll_{v.name}.png";
        if (AssetDatabase.LoadAssetAtPath<Texture2D>(paperTex) == null)
        {
            Debug.LogError($"[SpellScrollPrefabSetup] 絵が無い: {paperTex}（gen_scroll.py で作る）");
            return;
        }

        ImportTextures(paperTex, backTex, glowTex, iconTex);

        // 氷槍は最初に作った名前のまま（M_SpellScroll_Paper など）を使い続ける。参照が切れないように。
        string suffix = v.name == "IceSpear" ? "" : "_" + v.name;
        Material paper = MakePaperMaterial($"{ArtDir}/M_SpellScroll_Paper{suffix}.mat", paperTex);
        Material paperBack = MakePaperMaterial($"{ArtDir}/M_SpellScroll_PaperBack{suffix}.mat", backTex);
        Material glow = MakeGlowMaterial($"{ArtDir}/M_SpellScroll_Glow{suffix}.mat", glowTex);
        Material knob = MakeLitMaterial($"{ArtDir}/M_SpellScroll_Knob{suffix}.mat", v.knob, v.knobEmission, 0.6f);

        SpellScrollVisual visual = BuildVisualPrefab($"{ArtDir}/SpellScroll_{v.name}_Visual.prefab", paper, paperBack, glow, wood, knob);

        ItemData item = EnsureItem(v);
        GameObject drop = BuildDropPrefab($"{DropDir}/DropItem_SpellScroll_{v.name}.prefab", visual, item);
        SpellScrollDefinition def = EnsureDefinition(v, visual);
        CastSpellScrollItemUseEffect effect = EnsureEffect(v, def);

        var so = new SerializedObject(item);
        so.FindProperty("icon").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Sprite>(iconTex);
        so.FindProperty("worldDropPrefab").objectReferenceValue = drop;
        SerializedProperty effects = so.FindProperty("useEffects");
        effects.arraySize = 1;
        effects.GetArrayElementAtIndex(0).objectReferenceValue = effect;
        so.ApplyModifiedPropertiesWithoutUndo();

        RegisterInItemBoxes(item);
    }

    static ItemData EnsureItem(Variant v)
    {
        string path = $"{DataDir}/Item_SpellScroll_{v.name}.asset";
        var item = AssetDatabase.LoadAssetAtPath<ItemData>(path);
        if (item != null)
            return item;

        AssetDatabase.CopyAsset(ItemTemplate, path);
        item = AssetDatabase.LoadAssetAtPath<ItemData>(path);
        var so = new SerializedObject(item);
        so.FindProperty("itemId").stringValue = v.itemId;
        so.FindProperty("displayName").stringValue = v.displayName;
        so.FindProperty("useCastKind").enumValueIndex = 0;
        so.FindProperty("usePresentation").objectReferenceValue = null;
        so.FindProperty("baseSellPrice").intValue = v.sellPrice;
        so.FindProperty("baseBuyPrice").intValue = v.buyPrice;
        so.FindProperty("maxStack").intValue = 20;
        so.ApplyModifiedPropertiesWithoutUndo();
        return item;
    }

    static SpellScrollDefinition EnsureDefinition(Variant v, SpellScrollVisual visual)
    {
        string path = $"{DataDir}/SpellScroll_{v.name}.asset";
        var def = AssetDatabase.LoadAssetAtPath<SpellScrollDefinition>(path);
        if (def == null)
        {
            def = ScriptableObject.CreateInstance<SpellScrollDefinition>();
            v.defaults?.Invoke(def);
            AssetDatabase.CreateAsset(def, path);
        }

        def.spell = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(v.skillPath);
        def.visualPrefab = visual;
        EditorUtility.SetDirty(def);
        return def;
    }

    static CastSpellScrollItemUseEffect EnsureEffect(Variant v, SpellScrollDefinition def)
    {
        string path = $"{DataDir}/Effect_SpellScroll_{v.name}.asset";
        var effect = AssetDatabase.LoadAssetAtPath<CastSpellScrollItemUseEffect>(path);
        if (effect == null)
        {
            effect = ScriptableObject.CreateInstance<CastSpellScrollItemUseEffect>();
            AssetDatabase.CreateAsset(effect, path);
        }

        var so = new SerializedObject(effect);
        so.FindProperty("scroll").objectReferenceValue = def;
        so.ApplyModifiedPropertiesWithoutUndo();
        return effect;
    }

    /// <summary>ItemBox.prefab と、開いているシーンの ItemBox（PersistentBootstrap。一覧が上書きされている）の両方へ。</summary>
    static void RegisterInItemBoxes(ItemData item)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(ItemBoxPrefab);
        try
        {
            if (AddToList(root.GetComponent<ItemBox>(), item))
                PrefabUtility.SaveAsPrefabAsset(root, ItemBoxPrefab);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        foreach (ItemBox box in Resources.FindObjectsOfTypeAll<ItemBox>())
        {
            if (EditorUtility.IsPersistent(box) || !box.gameObject.scene.IsValid())
                continue;
            if (AddToList(box, item))
            {
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(box.gameObject.scene);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(box.gameObject.scene);
            }
        }
    }

    static bool AddToList(ItemBox box, ItemData item)
    {
        if (box == null)
            return false;
        var so = new SerializedObject(box);
        SerializedProperty list = so.FindProperty("itemDataList");
        for (int i = 0; i < list.arraySize; i++)
        {
            if (list.GetArrayElementAtIndex(i).objectReferenceValue == item)
                return false;
        }
        list.arraySize++;
        list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = item;
        so.ApplyModifiedProperties();
        return true;
    }

    // ── 絶対零度のスキル ─────────────────────────

    static void EnsureAbsoluteZeroSkill()
    {
        var effect = AssetDatabase.LoadAssetAtPath<AbsoluteZeroSkillEffect>(AbsoluteZeroEffectPath);
        if (effect == null)
        {
            effect = ScriptableObject.CreateInstance<AbsoluteZeroSkillEffect>();
            AbsoluteZeroSettings s = effect.settings;
            s.groundDecalMaterial = EnsureFrozenGroundDecal();
            s.mistMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Combat/VFX/Frost/M_FrostPuff.mat");
            s.iceMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/RogueAI/Combat/VFX/Frost/M_FrostShell.mat");
            s.riseClips = new[] { AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/A.M.P. DEMO/AMP_Ice_Impact_01.wav") };
            s.shatterClips = new[]
            {
                AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath("b338e6f090395a244ba2566bb1ad16f3")),
                AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath("01a191512d8ecc7419682205656a2e80")),
                AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath("ebfef9e44b4308e4c9b9dbf077758612")),
            };
            AssetDatabase.CreateAsset(effect, AbsoluteZeroEffectPath);
        }

        var skill = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(AbsoluteZeroSkillPath);
        if (skill == null)
        {
            var ice = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(SkillDir + "/Skill_WizardIceSpear.asset");
            skill = ScriptableObject.CreateInstance<PlayerSkillDefinition>();
            skill.skillId = "absolute_zero";
            skill.displayName = "Absolute Zero";
            skill.icon = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Basic_RPG_Icons/Skills/04_Ice_Nova.png");
            skill.behaviourKey = "AbsoluteZero";
            skill.damageScaling.baseDamage = 30f; // 自分 10-07: ダメージ 30
            skill.carriesMagic = true;
            skill.cooldownSeconds = 1.5f;
            skill.sellPricePerStock = 20;
            if (ice != null)
            {
                skill.castAnimation.clip = ice.castAnimation.clip;
                skill.castAnimation.blendDuration = ice.castAnimation.blendDuration;
                skill.castSfx = ice.castSfx;
            }
            skill.effects = new PlayerSkillEffect[] { effect };
            AssetDatabase.CreateAsset(skill, AbsoluteZeroSkillPath);
        }
    }

    /// <summary>試作の凍った床のデカール（材質と絵）を本編のフォルダへ写す（試作のフォルダが消えても困らないように）。</summary>
    static Material EnsureFrozenGroundDecal()
    {
        if (!AssetDatabase.IsValidFolder(AbsoluteZeroVfxDir))
        {
            if (!AssetDatabase.IsValidFolder("Assets/_Project/RogueAI/Skills/Art"))
                AssetDatabase.CreateFolder("Assets/_Project/RogueAI/Skills", "Art");
            AssetDatabase.CreateFolder("Assets/_Project/RogueAI/Skills/Art", "AbsoluteZero");
        }

        string matPath = AbsoluteZeroVfxDir + "/M_FrozenGround_Decal.mat";
        string texPath = AbsoluteZeroVfxDir + "/T_FrozenGround.png";
        if (AssetDatabase.LoadAssetAtPath<Texture2D>(texPath) == null)
            AssetDatabase.CopyAsset("Assets/_Prototypes/LightningDash/VFX/T_FrozenGround.png", texPath);
        if (AssetDatabase.LoadAssetAtPath<Material>(matPath) == null)
            AssetDatabase.CopyAsset("Assets/_Prototypes/LightningDash/VFX/M_FrozenGround_Decal.mat", matPath);

        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        if (mat != null && tex != null)
        {
            foreach (string prop in mat.GetTexturePropertyNames())
            {
                Texture current = mat.GetTexture(prop);
                if (current != null && current.name == tex.name)
                    mat.SetTexture(prop, tex);
            }
            EditorUtility.SetDirty(mat);
        }
        return mat;
    }

    // ── 絵と材質 ───────────────────────────

    static void ImportTextures(string paper, string back, string glow, string icon)
    {
        foreach (string p in new[] { paper, back })
        {
            SetImporter(p, ti =>
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = true;
                ti.alphaSource = TextureImporterAlphaSource.None;
            });
        }
        SetImporter(glow, ti =>
        {
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.alphaIsTransparency = true;
        });
        SetImporter(icon, ti =>
        {
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
        });
    }

    static void SetImporter(string path, System.Action<TextureImporter> apply)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null)
        {
            Debug.LogError("[SpellScrollPrefabSetup] 絵が無い: " + path);
            return;
        }
        apply(ti);
        ti.SaveAndReimport();
    }

    static Material LoadOrCreate(string path, Shader shader)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        else if (m.shader != shader)
        {
            m.shader = shader;
        }
        return m;
    }

    /// <summary>紙の材質。表と裏は別の板（片面描画）にして、それぞれの絵を貼る。燃えて消える（DIMAZE/SpellScrollBurn）。</summary>
    static Material MakePaperMaterial(string path, string texPath)
    {
        Shader shader = Shader.Find("DIMAZE/SpellScrollBurn") ?? Shader.Find("Universal Render Pipeline/Unlit");
        Material m = LoadOrCreate(path, shader);
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        m.SetTexture("_BaseMap", tex);
        m.mainTexture = tex;
        m.SetColor("_BaseColor", Color.white);
        if (m.HasProperty("_Cull"))
            m.SetFloat("_Cull", 2f);
        EditorUtility.SetDirty(m);
        return m;
    }

    /// <summary>加算の材質は氷の魔法陣の材質を写して絵だけ替える（URP Particles/Unlit の加算設定をコードで組むと壊れやすい）。</summary>
    static Material MakeGlowMaterial(string path, string texPath)
    {
        var style = AssetDatabase.LoadAssetAtPath<MagicCircleStyle>(IceCircleStyle);
        Material source = style != null ? style.material : null;
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = source != null ? new Material(source) : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            AssetDatabase.CreateAsset(m, path);
        }
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        if (m.HasProperty("_BaseMap"))
            m.SetTexture("_BaseMap", tex);
        m.mainTexture = tex;
        if (m.HasProperty("_Cull"))
            m.SetFloat("_Cull", 0f);
        EditorUtility.SetDirty(m);
        return m;
    }

    static Material MakeLitMaterial(string path, Color color, Color emission, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit");
        Material m = LoadOrCreate(path, shader);
        m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Smoothness"))
            m.SetFloat("_Smoothness", smoothness);
        if (emission.maxColorComponent > 0.001f && m.HasProperty("_EmissionColor"))
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        EditorUtility.SetDirty(m);
        return m;
    }

    // ── 見た目プレハブ ─────────────────────────

    static SpellScrollVisual BuildVisualPrefab(string path, Material paper, Material paperBack, Material glow, Material wood, Material knob)
    {
        var root = new GameObject(System.IO.Path.GetFileNameWithoutExtension(path));
        try
        {
            var visual = root.AddComponent<SpellScrollVisual>();
            visual.sheetWidth = SheetWidth;
            visual.sheetHeight = SheetHeight;

            // 表（魔法陣）は撃つ向き＝ +Z を向く。Quad の表は -Z 向きなので Y に 180 度回す。
            visual.sheet = Quad("Sheet", root.transform, paper, 0f, front: true);
            visual.sheetBack = Quad("SheetBack", root.transform, paperBack, 0f, front: false);
            visual.glow = Quad("Glow", root.transform, glow, 0.006f, front: true);
            visual.flashRing = Quad("FlashRing", root.transform, glow, 0.012f, front: true);

            visual.topRoller = Roller("TopRoller", root.transform, wood, knob);
            visual.bottomRoller = Roller("BottomRoller", root.transform, wood, knob);

            visual.SetOpen(visual.idleOpen);
            return PrefabUtility.SaveAsPrefabAsset(root, path).GetComponent<SpellScrollVisual>();
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    static Renderer Quad(string name, Transform parent, Material material, float z, bool front)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        Object.DestroyImmediate(q.GetComponent<Collider>());
        q.transform.SetParent(parent, false);
        q.transform.localPosition = new Vector3(0f, 0f, z);
        if (front)
            q.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        var r = q.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return r;
    }

    static Transform Roller(string name, Transform parent, Material wood, Material knob)
    {
        var root = new GameObject(name).transform;
        root.SetParent(parent, false);

        GameObject rod = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        rod.name = "Rod";
        Object.DestroyImmediate(rod.GetComponent<Collider>());
        rod.transform.SetParent(root, false);
        rod.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        rod.transform.localScale = new Vector3(0.055f, SheetWidth * 0.5f + 0.035f, 0.055f);
        rod.GetComponent<MeshRenderer>().sharedMaterial = wood;

        foreach (float side in new[] { -1f, 1f })
        {
            GameObject k = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            k.name = side < 0 ? "KnobL" : "KnobR";
            Object.DestroyImmediate(k.GetComponent<Collider>());
            k.transform.SetParent(root, false);
            k.transform.localPosition = new Vector3(side * (SheetWidth * 0.5f + 0.06f), 0f, 0f);
            k.transform.localScale = Vector3.one * 0.075f;
            k.GetComponent<MeshRenderer>().sharedMaterial = knob;
        }

        return root;
    }

    // ── 落ちているアイテム ─────────────────────────

    static GameObject BuildDropPrefab(string path, SpellScrollVisual visualPrefab, ItemData item)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
            AssetDatabase.CopyAsset(DropTemplate, path);

        GameObject root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            foreach (string old in new[] { "StatScroll_Epic", "ScrollVisual" })
            {
                Transform t = root.transform.Find(old);
                if (t != null)
                    Object.DestroyImmediate(t.gameObject);
            }

            var inst = (SpellScrollVisual)PrefabUtility.InstantiatePrefab(visualPrefab, root.transform);
            inst.name = "ScrollVisual";
            inst.transform.localPosition = new Vector3(0f, 0.42f, 0f);
            inst.transform.localRotation = Quaternion.identity;
            inst.transform.localScale = Vector3.one * 0.85f;

            var drop = root.GetComponent<WorldDroppedItem>();
            var so = new SerializedObject(drop);
            so.FindProperty("itemId").stringValue = item != null ? item.itemId : "";
            so.FindProperty("itemData").objectReferenceValue = item;
            so.FindProperty("visualRoot").objectReferenceValue = inst.transform;
            so.ApplyModifiedPropertiesWithoutUndo();

            return PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
