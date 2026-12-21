#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(ItemData))]
[CanEditMultipleObjects]
public class ItemDataEditor : Editor
{
    static readonly string[] CategoryLabels =
    {
        "None",
        "Weapon",
        "Head",
        "Chest",
        "Legs",
        "Boots",
        "Skill Book",
        "Vehicle",
        "Magic Stone",
        "Scroll",
        "Consumable",
        "Shield",
        "Soul",
    };

    SerializedProperty itemId;
    SerializedProperty displayName;
    SerializedProperty itemCategory;
    SerializedProperty icon;
    SerializedProperty iconPrefab;
    SerializedProperty maxStack;
    SerializedProperty contextAction;
    SerializedProperty weaponPower;
    SerializedProperty playerFixedAttack;
    SerializedProperty weaponAttackMultiplier;
    SerializedProperty weaponDefenseBonus;
    SerializedProperty weaponPenetration;
    SerializedProperty staffSpellPrefab;
    SerializedProperty staffStealSkill;
    SerializedProperty staffPlayerSpellPrefab;
    SerializedProperty weaponKind;
    SerializedProperty attackRange;
    SerializedProperty attackWidth;
    SerializedProperty downPoint;
    SerializedProperty weaponBodyPrefab;
    SerializedProperty weaponVisualLocalScale;
    SerializedProperty weaponHandAttachLocalScale;
    SerializedProperty weaponPointLocalEuler;
    SerializedProperty weaponAttackAnimSpeed;
    SerializedProperty attackClip1;
    SerializedProperty attackClip2;
    SerializedProperty attackClip3;
    SerializedProperty slashArcProfile;
    SerializedProperty bloodProfile;
    SerializedProperty comboTiming;
    SerializedProperty swingSfxClips;
    SerializedProperty swingSfxVolume;
    SerializedProperty hitSfxClips;
    SerializedProperty hitSfxFinisherClips;
    SerializedProperty hitSfxVolume;
    SerializedProperty locomotionIdleClip;
    SerializedProperty locomotionWalkClip;
    SerializedProperty locomotionRunClip;
    SerializedProperty ammoItemId;
    SerializedProperty ammoPerShot;
    SerializedProperty shieldBodyPrefab;
    SerializedProperty armorBodyPrefab;
    SerializedProperty skillDefinition;
    SerializedProperty soulData;
    SerializedProperty bodySlotType;
    SerializedProperty inventorySlotSize;
    SerializedProperty vehicleWorldPrefab;
    SerializedProperty scrapItemId;
    SerializedProperty baseMaxDurability;
    SerializedProperty baseMaxFuel;
    SerializedProperty driveFuelPerSecond;
    SerializedProperty boostFuelPerSecond;
    SerializedProperty consumableFuelRestore;
    SerializedProperty worldDropPrefab;
    SerializedProperty returnShopSceneName;
    SerializedProperty returnArrivalSpawnId;
    SerializedProperty useEffects;
    SerializedProperty useCastKind;
    SerializedProperty usePresentation;
    SerializedProperty useSfxClips;
    SerializedProperty useSfxVolume;
    SerializedProperty useSfxPitchJitter;
    SerializedProperty useSfxSpatial;
    SerializedProperty description;

    // 復活（消耗品カテゴリで描く）
    SerializedProperty reviveOnDeath;
    SerializedProperty reviveHealthRatio;
    SerializedProperty reviveInvincibleSeconds;
    SerializedProperty reviveVfxPrefab;
    SerializedProperty reviveSfx;
    SerializedProperty reviveBannerMessage;

    void OnEnable()
    {
        itemId = serializedObject.FindProperty("itemId");
        displayName = serializedObject.FindProperty("displayName");
        itemCategory = serializedObject.FindProperty("itemCategory");
        icon = serializedObject.FindProperty("icon");
        iconPrefab = serializedObject.FindProperty("iconPrefab");
        maxStack = serializedObject.FindProperty("maxStack");
        contextAction = serializedObject.FindProperty("contextAction");
        weaponPower = serializedObject.FindProperty("weaponPower");
        playerFixedAttack = serializedObject.FindProperty("playerFixedAttack");
        weaponAttackMultiplier = serializedObject.FindProperty("weaponAttackMultiplier");
        weaponDefenseBonus = serializedObject.FindProperty("weaponDefenseBonus");
        weaponPenetration = serializedObject.FindProperty("weaponPenetration");
        staffSpellPrefab = serializedObject.FindProperty("staffSpellPrefab");
        staffStealSkill = serializedObject.FindProperty("staffStealSkill");
        staffPlayerSpellPrefab = serializedObject.FindProperty("staffPlayerSpellPrefab");
        weaponKind = serializedObject.FindProperty("weaponKind");
        attackRange = serializedObject.FindProperty("attackRange");
        attackWidth = serializedObject.FindProperty("attackWidth");
        downPoint = serializedObject.FindProperty("downPoint");
        weaponBodyPrefab = serializedObject.FindProperty("weaponBodyPrefab");
        weaponVisualLocalScale = serializedObject.FindProperty("weaponVisualLocalScale");
        weaponHandAttachLocalScale = serializedObject.FindProperty("weaponHandAttachLocalScale");
        weaponPointLocalEuler = serializedObject.FindProperty("weaponPointLocalEuler");
        weaponAttackAnimSpeed = serializedObject.FindProperty("weaponAttackAnimSpeed");
        attackClip1 = serializedObject.FindProperty("attackClip1");
        attackClip2 = serializedObject.FindProperty("attackClip2");
        attackClip3 = serializedObject.FindProperty("attackClip3");
        slashArcProfile = serializedObject.FindProperty("slashArcProfile");
        bloodProfile = serializedObject.FindProperty("bloodProfile");
        comboTiming = serializedObject.FindProperty("comboTiming");
        swingSfxClips = serializedObject.FindProperty("swingSfxClips");
        swingSfxVolume = serializedObject.FindProperty("swingSfxVolume");
        hitSfxClips = serializedObject.FindProperty("hitSfxClips");
        hitSfxFinisherClips = serializedObject.FindProperty("hitSfxFinisherClips");
        hitSfxVolume = serializedObject.FindProperty("hitSfxVolume");
        locomotionIdleClip = serializedObject.FindProperty("locomotionIdleClip");
        locomotionWalkClip = serializedObject.FindProperty("locomotionWalkClip");
        locomotionRunClip = serializedObject.FindProperty("locomotionRunClip");
        ammoItemId = serializedObject.FindProperty("ammoItemId");
        ammoPerShot = serializedObject.FindProperty("ammoPerShot");
        shieldBodyPrefab = serializedObject.FindProperty("shieldBodyPrefab");
        armorBodyPrefab = serializedObject.FindProperty("armorBodyPrefab");
        skillDefinition = serializedObject.FindProperty("skillDefinition");
        soulData = serializedObject.FindProperty("soulData");
        bodySlotType = serializedObject.FindProperty("bodySlotType");
        inventorySlotSize = serializedObject.FindProperty("inventorySlotSize");
        vehicleWorldPrefab = serializedObject.FindProperty("vehicleWorldPrefab");
        scrapItemId = serializedObject.FindProperty("scrapItemId");
        baseMaxDurability = serializedObject.FindProperty("baseMaxDurability");
        baseMaxFuel = serializedObject.FindProperty("baseMaxFuel");
        driveFuelPerSecond = serializedObject.FindProperty("driveFuelPerSecond");
        boostFuelPerSecond = serializedObject.FindProperty("boostFuelPerSecond");
        consumableFuelRestore = serializedObject.FindProperty("consumableFuelRestore");
        worldDropPrefab = serializedObject.FindProperty("worldDropPrefab");
        returnShopSceneName = serializedObject.FindProperty("returnShopSceneName");
        returnArrivalSpawnId = serializedObject.FindProperty("returnArrivalSpawnId");
        useEffects = serializedObject.FindProperty("useEffects");
        useCastKind = serializedObject.FindProperty("useCastKind");
        usePresentation = serializedObject.FindProperty("usePresentation");
        useSfxClips = serializedObject.FindProperty("useSfxClips");
        useSfxVolume = serializedObject.FindProperty("useSfxVolume");
        useSfxPitchJitter = serializedObject.FindProperty("useSfxPitchJitter");
        useSfxSpatial = serializedObject.FindProperty("useSfxSpatial");
        description = serializedObject.FindProperty("description");

        reviveOnDeath = serializedObject.FindProperty("reviveOnDeath");
        reviveHealthRatio = serializedObject.FindProperty("reviveHealthRatio");
        reviveInvincibleSeconds = serializedObject.FindProperty("reviveInvincibleSeconds");
        reviveVfxPrefab = serializedObject.FindProperty("reviveVfxPrefab");
        reviveSfx = serializedObject.FindProperty("reviveSfx");
        reviveBannerMessage = serializedObject.FindProperty("reviveBannerMessage");
    }

    public override void OnInspectorGUI()
    {
        if (itemCategory == null || icon == null)
        {
            EditorGUILayout.HelpBox(
                "ItemData のシリアライズが壊れています。スクリプトを Reimport するか、アセットを作り直してください。",
                MessageType.Error);
            return;
        }

        serializedObject.Update();

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("アイテム種類", EditorStyles.boldLabel);

        int categoryIndex = Mathf.Clamp(itemCategory.enumValueIndex, 0, CategoryLabels.Length - 1);
        int newIndex = EditorGUILayout.Popup("種類", categoryIndex, CategoryLabels);
        if (newIndex != categoryIndex)
            itemCategory.enumValueIndex = newIndex;

        var category = (ItemCategory)itemCategory.enumValueIndex;

        if (category == ItemCategory.SkillBook)
        {
            EditorGUILayout.Space(10);
            DrawSkillBookSection();
        }

        EditorGUILayout.Space(10);
        EditorGUILayout.LabelField("共通", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(itemId, new GUIContent("Item ID"));
        EditorGUILayout.PropertyField(displayName, new GUIContent("表示名"));
        if (description != null)
        {
            EditorGUILayout.PropertyField(description, new GUIContent("説明（味付け）"));
            EditorGUILayout.HelpBox(
                "回復量や持続時間はここに書かない。効果側が自動で 1 行出す。\n"
                + "ここは「古い薬草の匂いがする」のような一文だけ。空でよい。",
                MessageType.None);
        }
        DrawIconField();
        EditorGUILayout.PropertyField(iconPrefab, new GUIContent("アイコン Prefab（UI用・任意）"));
        EditorGUILayout.PropertyField(maxStack, new GUIContent("最大スタック"));
        EditorGUILayout.PropertyField(contextAction, new GUIContent("右クリックアクション"));

        if (consumableFuelRestore != null && category == ItemCategory.None)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.PropertyField(consumableFuelRestore, new GUIContent("燃料回復量（給油アイテム）"));
        }

        if (category != ItemCategory.None && category != ItemCategory.SkillBook)
        {
            EditorGUILayout.Space(10);
            DrawCategoryOnlySection(category);
        }
        else if (category == ItemCategory.None)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.HelpBox(
                "種類を選んでください（Weapon / Magic Stone / Scroll など）。",
                MessageType.Info);
        }

        if (bodySlotType != null)
            bodySlotType.intValue = ItemData.CategoryToLegacySlot(category);

        if (serializedObject.ApplyModifiedProperties())
            EditorUtility.SetDirty(target);
    }

    void DrawIconField()
    {
        var data = target as ItemData;

        EditorGUILayout.PropertyField(icon, new GUIContent("アイコン（Sprite）"));

        Rect dropRect = GUILayoutUtility.GetLastRect();
        HandleIconDragAndDrop(dropRect);

        if (icon != null && icon.objectReferenceValue == null && skillDefinition != null)
        {
            var skill = skillDefinition.objectReferenceValue as PlayerSkillDefinition;
            if (skill != null && skill.icon != null)
            {
                EditorGUILayout.HelpBox(
                    $"未設定のとき UI は Skill Definition のアイコン（{skill.icon.name}）を使います。",
                    MessageType.None);
            }
        }

        EditorGUILayout.HelpBox(
            "回復キノコと同じく Items/Prefabs/Icons の Prefab を iconPrefab に指定。\n" +
            "Visual 子の Scale / Rotation / Position と ItemIconBakeProfile で写し方を調整 → PNG 生成。",
            MessageType.Info);

        DrawIconPrefabBakeControls(data);

        if (data != null && (data.weaponBodyPrefab != null || data.iconPrefab != null))
        {
            EditorGUILayout.Space(4);
            if (GUILayout.Button("アイコンPNGを生成（Items/Icons）"))
            {
                if (ItemIconProjectBaker.BakeAndAssign(data))
                {
                    serializedObject.Update();
                    icon.objectReferenceValue = data.icon;
                    serializedObject.ApplyModifiedProperties();
                    AssetDatabase.SaveAssets();
                }
            }
        }
    }

    void DrawIconPrefabBakeControls(ItemData data)
    {
        if (data == null || data.iconPrefab == null)
            return;

        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField("アイコン Prefab 調整", EditorStyles.boldLabel);

        if (GUILayout.Button("Icon Prefab を開く"))
            AssetDatabase.OpenAsset(data.iconPrefab);

        var profile = data.iconPrefab.GetComponent<ItemIconBakeProfile>();
        if (profile == null)
        {
            EditorGUILayout.HelpBox(
                "iconPrefab ルートに ItemIconBakeProfile を Add Component すると Zoom / 刃先寄せ / カメラ角度を調整できます。",
                MessageType.None);
            return;
        }

        var profileObject = new SerializedObject(profile);
        profileObject.Update();
        EditorGUILayout.PropertyField(profileObject.FindProperty("zoom"), new GUIContent("Zoom（小=大きく）"));
        EditorGUILayout.PropertyField(profileObject.FindProperty("tipFocus"), new GUIContent("刃先寄せ"));
        EditorGUILayout.PropertyField(profileObject.FindProperty("viewEuler"), new GUIContent("カメラ角度"));
        EditorGUILayout.PropertyField(profileObject.FindProperty("cameraDistance"), new GUIContent("カメラ距離"));
        if (profileObject.ApplyModifiedProperties())
            EditorUtility.SetDirty(profile);
    }

    void HandleIconDragAndDrop(Rect dropRect)
    {
        Event e = Event.current;
        if (e == null || (e.type != EventType.DragUpdated && e.type != EventType.DragPerform))
            return;

        if (!dropRect.Contains(e.mousePosition))
            return;

        Sprite sprite = ExtractSpriteFromDrag();
        if (sprite == null)
        {
            DragAndDrop.visualMode = DragAndDropVisualMode.Rejected;
            return;
        }

        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        if (e.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            icon.objectReferenceValue = sprite;
            GUI.changed = true;
            e.Use();
        }

        e.Use();
    }

    static Sprite ExtractSpriteFromDrag()
    {
        foreach (Object obj in DragAndDrop.objectReferences)
        {
            if (obj is Sprite sprite)
                return sprite;

            if (obj is Texture2D texture)
                return LoadSpriteFromTexture(texture);
        }

        return null;
    }

    static Sprite LoadSpriteFromTexture(Texture2D texture)
    {
        if (texture == null)
            return null;

        string path = AssetDatabase.GetAssetPath(texture);
        if (string.IsNullOrEmpty(path))
            return null;

        Sprite direct = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (direct != null)
            return direct;

        Object[] assets = AssetDatabase.LoadAllAssetsAtPath(path);
        foreach (Object asset in assets)
        {
            if (asset is Sprite sprite)
                return sprite;
        }

        return null;
    }

    /// <summary>武器種が Staff のときだけ出す杖セクション。</summary>
    void DrawStaffSection()
    {
        if (weaponKind == null || weaponKind.enumValueIndex != (int)WeaponKind.Staff)
            return;

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Staff（杖）", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "杖は殴らない武器。近接ヒット判定は出ず、attackClip1 が唱えモーションとして再生される。\n" +
            "プレイヤー用と敵用で呪文の系統が分かれている点に注意。",
            MessageType.Info);

        EditorGUILayout.PropertyField(
            staffPlayerSpellPrefab, new GUIContent("プレイヤー呪文（攻撃ボタン）"));
        EditorGUILayout.HelpBox(
            "プレイヤーがこの杖を装備すると一緒に生成され、攻撃ボタンで発動する。" +
            "PlayerStaffSpell 派生（PlayerStaffProjectileSpell など）を持つプレハブを指定。\n" +
            "スキル枠は使わない＝習得もストックも不要で、常に撃てる。",
            MessageType.None);

        EditorGUILayout.Space(4);
        EditorGUILayout.PropertyField(staffSpellPrefab, new GUIContent("敵用 呪文モジュール"));
        EditorGUILayout.PropertyField(staffStealSkill, new GUIContent("吸収で奪えるスキル"));
        EditorGUILayout.HelpBox(
            "こちらは敵（ウィザード）がこの杖を持ったときの呪文。WizardAttackBase 派生。\n" +
            "奪えるスキルは、その呪文をドレインホールで吸収したときプレイヤーが習得するもの。",
            MessageType.None);
    }

    void DrawSkillBookSection()
    {
        EditorGUILayout.LabelField("スキルブック（必須）", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(skillDefinition, new GUIContent("習得スキル（Player Skill Definition）"));

        if (skillDefinition.objectReferenceValue == null)
        {
            EditorGUILayout.HelpBox(
                "ここに Skill_SwordQi などの Player Skill Definition を指定しないと、インベントリで「使用」しても習得できません。",
                MessageType.Warning);
            return;
        }

        var skill = skillDefinition.objectReferenceValue as PlayerSkillDefinition;
        if (skill == null)
            return;

        EditorGUI.indentLevel++;
        EditorGUILayout.LabelField("Skill ID", skill.skillId);
        EditorGUILayout.LabelField("Skill 表示名", skill.displayName);
        EditorGUILayout.LabelField("Behaviour Key", skill.behaviourKey);
        EditorGUI.indentLevel--;

        EditorGUILayout.HelpBox(
            "ItemBox の itemDataList にこの Item Data を登録してください。ドロップ見た目は DropItem プレハブ側で設定。",
            MessageType.Info);
    }

    public override Texture2D RenderStaticPreview(string assetPath, Object[] unityObjects, int width, int height)
    {
        var data = target as ItemData;
        if (data != null)
        {
            Sprite sprite = data.ResolveIconSprite();
            if (sprite != null)
            {
                Texture2D preview = AssetPreview.GetAssetPreview(sprite);
                if (preview != null)
                    return preview;
            }
        }

        return base.RenderStaticPreview(assetPath, unityObjects, width, height);
    }

    void DrawCategoryOnlySection(ItemCategory category)
    {
        switch (category)
        {
            case ItemCategory.Weapon:
                EditorGUILayout.LabelField("武器", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(weaponPower, new GUIContent("Power（攻撃加算。敵・仲間の武器用）"));
                EditorGUILayout.PropertyField(playerFixedAttack, new GUIContent("プレイヤー固定攻撃力（-1 で未設定 = 基礎攻撃力 + Power）"));
                EditorGUILayout.PropertyField(weaponAttackMultiplier, new GUIContent("攻撃倍率"));
                EditorGUILayout.PropertyField(weaponDefenseBonus, new GUIContent("防御加算"));
                EditorGUILayout.PropertyField(weaponPenetration, new GUIContent("貫通力"));
                EditorGUILayout.HelpBox(
                    "貫通力: 相手の防御力をこの値だけ無視する。実効防御 = max(0, 防御 - 貫通)。\n" +
                    "0 なら従来どおり防御力がそのまま効く。レア度・個体値の倍率がかかる。",
                    MessageType.None);
                EditorGUILayout.PropertyField(weaponKind, new GUIContent("武器種類"));
                EditorGUILayout.PropertyField(attackRange, new GUIContent("攻撃ボックス・奥行き（m / 0=既定）"));
                EditorGUILayout.PropertyField(attackWidth, new GUIContent("攻撃ボックス・横幅（m / 0=既定）"));
                EditorGUILayout.PropertyField(downPoint, new GUIContent("ダウンポイント（1ヒット）"));
                EditorGUILayout.HelpBox(
                    "近接攻撃はプレイヤー前方のボックス範囲内に敵がいれば命中する（剣メッシュの当たり判定ではない）。Scene ビューに緑の枠で表示。0 は SimpleSwordAttack の既定値を使用。\n" +
                    "ダウンポイント: 近接ヒット1回で敵ダウンゲージへ加算する値（ダメージ量とは無関係）。",
                    MessageType.None);
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("属性鉱石", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("oreDamage"), new GUIContent("鉱石ダメージ（-1 = 武器種の既定）"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("elementAffinity"), new GUIContent("対応する属性"));
                EditorGUILayout.HelpBox(
                    "鉱石ダメージ: 属性鉱石（耐久 6）を 1 回でどれだけ削るか。-1 なら武器種の既定（剣・斧 2 / ナックル 1 / 杖・弓 0）。\n" +
                    "対応する属性: プレイヤーにその属性バフが付いているとき、この武器の通常攻撃に属性が乗る（雷=会心 / 炎=燃焼 / 毒=毒 / 氷=冷え）。None なら何も起きない。\n" +
                    "設計: Docs/Design/属性鉱石_設計.md",
                    MessageType.None);
                EditorGUILayout.PropertyField(weaponBodyPrefab, new GUIContent("装備時 3D モデル"));
                EditorGUILayout.PropertyField(weaponVisualLocalScale, new GUIContent("ドロップ表示スケール"));
                EditorGUILayout.PropertyField(weaponHandAttachLocalScale, new GUIContent("手元装備ワールドスケール（0=1,1,1）"));
                EditorGUILayout.PropertyField(weaponPointLocalEuler, new GUIContent("WeaponPosition 回転（度）"));
                EditorGUILayout.PropertyField(weaponAttackAnimSpeed, new GUIContent("攻撃アニメ速度"));
                EditorGUILayout.HelpBox(
                    "手元: weaponHandAttachLocalScale はワールド目標倍率。親 lossyScale で割った値が localScale になる。\n" +
                    "ドロップ: weaponVisualLocalScale は WorldDroppedItem 専用。\n" +
                    "回転: weaponPointLocalEuler → WeaponPosition.localRotation。持ち手は WeaponGrip。\n" +
                    "攻撃速度: 1=通常。1.3 なら約 1.3 倍速。",
                    MessageType.Info);
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("攻撃アニメーション（任意）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "装備時、Animator の Attack / Attack2 / Attack3 ステートのクリップを差し替えます。未設定の段はプレイヤー既定クリップのまま。",
                    MessageType.None);
                EditorGUILayout.PropertyField(attackClip1, new GUIContent("1段目"));
                EditorGUILayout.PropertyField(attackClip2, new GUIContent("2段目"));
                EditorGUILayout.PropertyField(attackClip3, new GUIContent("3段目"));
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("剣筋（任意）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "SlashArcProfile を入れると、1〜3 段目に剣筋が出る（刀の残像は出なくなる）。\n"
                    + "段ごとの向き・範囲・時間は、プレイ中にプレイヤーの WeaponSlashArcDriver の「Record To Profile」をオンにして振ると、実際の振りから自動で書き込まれる。",
                    MessageType.None);
                EditorGUILayout.PropertyField(slashArcProfile, new GUIContent("剣筋の設定"));
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("武器に付く血（任意）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "WeaponBloodProfile を入れると、斬った敵の血（敵の EnemyBloodProfile の色）が刃に付く。\n"
                    + "当てるほど増え、血振りの区間で刃から飛ぶ（刀）。区間が無い武器は時間で薄れて滴が落ちる。血を出さない敵では付かない。",
                    MessageType.None);
                EditorGUILayout.PropertyField(bloodProfile, new GUIContent("血の設定"));
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("攻撃のタイミング（任意）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "WeaponComboTiming を入れると、1〜3 段目の当たり判定・次の攻撃の受付・刃が走り出す時間・踏み込みの強さをこの値にする。\n"
                    + "空ならプレイヤーの既定値。下のボタンで、剣筋の記録（いちばん速く振った区間）を当たり判定と刃が走り出す時間に入れられる。",
                    MessageType.None);
                EditorGUILayout.PropertyField(comboTiming, new GUIContent("攻撃のタイミング"));
                var timingAsset = comboTiming.objectReferenceValue as WeaponComboTiming;
                var arcAsset = slashArcProfile.objectReferenceValue as SlashArcProfile;
                using (new EditorGUI.DisabledScope(timingAsset == null || arcAsset == null || arcAsset.strokes == null || arcAsset.strokes.Count == 0))
                {
                    if (GUILayout.Button("剣筋の記録から当たり判定と刃が走り出す時間を入れる"))
                    {
                        Undo.RecordObject(timingAsset, "剣筋の記録から当たり判定");
                        int n = 0;
                        for (int st = 0; st < 3; st++)
                        {
                            var stroke = arcAsset.FindStroke(st);
                            var stage = timingAsset.Get(st);
                            if (stroke == null || stage == null || !stroke.baked)
                                continue;
                            stage.hitWindow = new Vector2(stroke.startN, stroke.endN);
                            stage.swingStart = stroke.startN;
                            n++;
                        }
                        EditorUtility.SetDirty(timingAsset);
                        AssetDatabase.SaveAssetIfDirty(timingAsset);
                        Debug.Log($"[WeaponComboTiming] {timingAsset.name}: 剣筋の記録から {n} 段の当たり判定を入れた");
                    }
                }
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("素振り音（任意）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "この武器を振ったときの音。未設定ならプレイヤー既定の剣の音が鳴る。\n"
                    + "複数入れるとランダムで選ばれ、ピッチも自動で ±5% 揺らぐ。",
                    MessageType.None);
                EditorGUILayout.PropertyField(swingSfxClips, new GUIContent("素振り音"), true);
                EditorGUILayout.PropertyField(swingSfxVolume, new GUIContent("音量（0=既定）"));
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("当たり音（任意）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "この武器で敵に当てたときの音。未設定ならプレイヤー既定の当たり音（全武器共通）が鳴る。\n"
                    + "空にすれば前の音に戻る。",
                    MessageType.None);
                EditorGUILayout.PropertyField(hitSfxClips, new GUIContent("当たり音（1・2撃目）"), true);
                EditorGUILayout.PropertyField(hitSfxFinisherClips, new GUIContent("当たり音（3撃目）"), true);
                EditorGUILayout.PropertyField(hitSfxVolume, new GUIContent("当たり音の音量"));
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("移動アニメーション（任意）", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox(
                    "弓など武器種別の Idle / Walk / Run 差し替え。未設定の段はプレイヤー既定のまま。",
                    MessageType.None);
                EditorGUILayout.PropertyField(locomotionIdleClip, new GUIContent("Idle"));
                EditorGUILayout.PropertyField(locomotionWalkClip, new GUIContent("Walk"));
                EditorGUILayout.PropertyField(locomotionRunClip, new GUIContent("Run"));
                DrawStaffSection();
                EditorGUILayout.Space(6);
                EditorGUILayout.PropertyField(worldDropPrefab, new GUIContent("DropItem プレハブ"));
                EditorGUILayout.PropertyField(ammoItemId, new GUIContent("弾薬 itemId"));
                EditorGUILayout.PropertyField(ammoPerShot, new GUIContent("1射消費数"));
                break;

            case ItemCategory.Consumable:
                EditorGUILayout.LabelField("消耗品", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(maxStack, new GUIContent("最大スタック"));
                EditorGUILayout.PropertyField(worldDropPrefab, new GUIContent("DropItem プレハブ"));

                // **使用パイプラインをここに出していなかったので、消耗品の効果を GUI から刺せなかった。**
                // Scroll だけが描画対象で、消耗品は .asset を直接書くか Debug Inspector が必要だった。
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("使用パイプライン", EditorStyles.boldLabel);
                if (useCastKind != null)
                    EditorGUILayout.PropertyField(useCastKind, new GUIContent("Cast Kind"));
                if (useEffects != null)
                    EditorGUILayout.PropertyField(useEffects, new GUIContent("Use Effects"), true);
                if (usePresentation != null)
                    EditorGUILayout.PropertyField(usePresentation, new GUIContent("Use Presentation"));
                EditorGUILayout.HelpBox(
                    "Use Effects が空だと「使う」が出ない。回復なら Heal Player、"
                    + "速度アップなら Move Speed Buff を刺す。\n"
                    + "死亡時に自動で消える復活アイテムは Use Effects を空にして、下の Revive 欄を使う。",
                    MessageType.Info);

                DrawUseSfxSection();

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("復活（死亡時に自動消費）", EditorStyles.boldLabel);
                if (reviveOnDeath != null)
                    EditorGUILayout.PropertyField(reviveOnDeath, new GUIContent("死亡時に復活する"));
                if (reviveOnDeath != null && reviveOnDeath.boolValue)
                {
                    if (reviveHealthRatio != null)
                        EditorGUILayout.PropertyField(reviveHealthRatio, new GUIContent("復活時 HP 割合"));
                    if (reviveInvincibleSeconds != null)
                        EditorGUILayout.PropertyField(reviveInvincibleSeconds, new GUIContent("復活後の無敵秒"));
                    if (reviveVfxPrefab != null)
                        EditorGUILayout.PropertyField(reviveVfxPrefab, new GUIContent("復活 VFX"));
                    if (reviveSfx != null)
                        EditorGUILayout.PropertyField(reviveSfx, new GUIContent("復活 SE"));
                    if (reviveBannerMessage != null)
                        EditorGUILayout.PropertyField(reviveBannerMessage, new GUIContent("バナー文言"));
                }
                break;

            case ItemCategory.Head:
            case ItemCategory.Chest:
            case ItemCategory.Legs:
            case ItemCategory.Boots:
                EditorGUILayout.LabelField($"防具（{CategoryLabels[(int)category]}）", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(armorBodyPrefab, new GUIContent("装備時 3D モデル"));
                break;

            case ItemCategory.Shield:
                EditorGUILayout.LabelField("盾", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(shieldBodyPrefab, new GUIContent("装備時 3D モデル"));
                EditorGUILayout.PropertyField(worldDropPrefab, new GUIContent("DropItem プレハブ"));
                break;

            case ItemCategory.Soul:
                EditorGUILayout.LabelField("ソウル", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(soulData, new GUIContent("ソウルデータ (SoulData)"));
                EditorGUILayout.PropertyField(worldDropPrefab, new GUIContent("DropItem プレハブ"));
                break;

            case ItemCategory.Vehicle:
                EditorGUILayout.LabelField("乗り物", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(inventorySlotSize, new GUIContent("占有スロット数"));
                EditorGUILayout.PropertyField(vehicleWorldPrefab, new GUIContent("召喚プレハブ"));
                EditorGUILayout.PropertyField(scrapItemId, new GUIContent("スクラップ itemId"));
                EditorGUILayout.PropertyField(baseMaxDurability, new GUIContent("初期耐久"));
                EditorGUILayout.PropertyField(baseMaxFuel, new GUIContent("初期燃料 / タンク"));
                EditorGUILayout.PropertyField(driveFuelPerSecond, new GUIContent("走行燃料/秒"));
                EditorGUILayout.PropertyField(boostFuelPerSecond, new GUIContent("ブースト追加燃料/秒"));
                break;

            case ItemCategory.MagicStone:
                EditorGUILayout.LabelField("魔石", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(worldDropPrefab, new GUIContent("DropItem プレハブ"));
                EditorGUILayout.HelpBox(
                    "個体ごとに Lv を持つ。同じ itemId・同じ Lv だけ個数スタックする。",
                    MessageType.Info);
                break;

            case ItemCategory.Scroll:
                EditorGUILayout.LabelField("スクロール", EditorStyles.boldLabel);
                EditorGUILayout.PropertyField(worldDropPrefab, new GUIContent("DropItem プレハブ"));
                EditorGUILayout.PropertyField(returnShopSceneName, new GUIContent("帰還先シーン"));
                EditorGUILayout.PropertyField(returnArrivalSpawnId, new GUIContent("帰還スポーン ID"));
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("使用パイプライン", EditorStyles.boldLabel);
                if (useCastKind != null)
                    EditorGUILayout.PropertyField(useCastKind, new GUIContent("Cast Kind"));
                if (useEffects != null)
                    EditorGUILayout.PropertyField(useEffects, new GUIContent("Use Effects"), true);
                if (usePresentation != null)
                    EditorGUILayout.PropertyField(usePresentation, new GUIContent("Use Presentation"));
                EditorGUILayout.HelpBox(
                    "ChanneledPlayer: 消費→演出→効果。ノックバックで効果キャンセル。帰還は Effect に Return Home、VFX は Presentation。",
                    MessageType.Info);

                DrawUseSfxSection();
                break;
        }
    }

    /// <summary>使った瞬間に鳴る音。効果が通ったときだけ鳴る（失敗したら鳴らない）。</summary>
    void DrawUseSfxSection()
    {
        if (useSfxClips == null)
            return;

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("使用音（任意）", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(useSfxClips, new GUIContent("使用 SE"), true);

        if (useSfxClips.arraySize > 0)
        {
            if (useSfxVolume != null)
                EditorGUILayout.PropertyField(useSfxVolume, new GUIContent("音量（0 で既定 0.9）"));
            if (useSfxPitchJitter != null)
                EditorGUILayout.PropertyField(useSfxPitchJitter, new GUIContent("ピッチのばらつき"));
            if (useSfxSpatial != null)
                EditorGUILayout.PropertyField(useSfxSpatial, new GUIContent("3D で鳴らす"));
        }

        EditorGUILayout.HelpBox(
            "効果が成立した瞬間に 1 回だけ鳴る。複数入れるとランダムで選ばれるので、"
            + "連続で飲んでも同じ音が続かない。\n"
            + "HP 満タンで回復を弾いたときなど、失敗したときは鳴らない。",
            MessageType.None);
    }
}
#endif
