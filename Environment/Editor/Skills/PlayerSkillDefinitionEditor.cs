#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(PlayerSkillDefinition))]
[CanEditMultipleObjects]
public class PlayerSkillDefinitionEditor : Editor
{
    SerializedProperty skillId;
    SerializedProperty displayName;
    SerializedProperty icon;
    SerializedProperty castAnimation;
    SerializedProperty castSfx;
    SerializedProperty effects;
    SerializedProperty requirement;
    SerializedProperty behaviourKey;
    SerializedProperty damageScaling;
    SerializedProperty baseDamage;

    SerializedProperty requiredWeaponKind;
    SerializedProperty minPower;
    SerializedProperty minSpeed;

    void OnEnable()
    {
        skillId = serializedObject.FindProperty("skillId");
        displayName = serializedObject.FindProperty("displayName");
        icon = serializedObject.FindProperty("icon");
        castAnimation = serializedObject.FindProperty("castAnimation");
        castSfx = serializedObject.FindProperty("castSfx");
        effects = serializedObject.FindProperty("effects");
        requirement = serializedObject.FindProperty("requirement");
        behaviourKey = serializedObject.FindProperty("behaviourKey");
        damageScaling = serializedObject.FindProperty("damageScaling");
        if (damageScaling != null)
        {
            baseDamage = damageScaling.FindPropertyRelative("baseDamage");
        }

        requiredWeaponKind = requirement?.FindPropertyRelative("requiredWeaponKind");
        minPower = requirement?.FindPropertyRelative("minPower");
        minSpeed = requirement?.FindPropertyRelative("minSpeed");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        EditorGUILayout.LabelField("基本", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(skillId);
        EditorGUILayout.PropertyField(displayName);
        EditorGUILayout.PropertyField(icon);
        EditorGUILayout.PropertyField(behaviourKey);

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("アクティブ条件（習得後）", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "スキルブックの習得には影響しません。SkillPanel の割当・戦闘中の発動に使います。\n" +
            "Power / Speed は装備ボーナスを除いた素の値（UnitStats の WithoutEquipment）と比較します。\n" +
            "0 の項目は条件なしです。",
            MessageType.Info);

        EditorGUILayout.PropertyField(requiredWeaponKind, new GUIContent("必要な武器種類"));
        EditorGUILayout.PropertyField(minPower, new GUIContent("必要 Power（Attack 素値）"));
        EditorGUILayout.PropertyField(minSpeed, new GUIContent("必要 Speed（MoveSpeed 素値）"));

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("与ダメージ", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "与ダメージ = ここに書いた固定値。プレイヤーの Attack は乗りません。\n" +
            "奪った技は自分で鍛えた物ではないので、誰が撃っても同じ威力です。\n" +
            "敵が撃ってきたときの脅威度＝奪った後の威力、として数値を決めてください。\n" +
            "0 = ダメージなし（盾・バフ用）。",
            MessageType.Info);

        if (damageScaling == null)
        {
            EditorGUILayout.HelpBox(
                "damageScaling が見つかりません。Unity を一度フォーカスし直すか、Skill データを Reimport してください。",
                MessageType.Warning);
        }
        else if (baseDamage != null)
        {
            EditorGUILayout.PropertyField(baseDamage, new GUIContent("固定ダメージ"));
        }
        else
        {
            EditorGUILayout.PropertyField(damageScaling, new GUIContent("与ダメージ"), true);
        }

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("コスト", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(serializedObject.FindProperty("cooldownSeconds"), new GUIContent("クールダウン（秒）"));

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("発動アニメ", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "clip 設定時: spawnNormalizedTimes（0〜1）でプレハブ出現タイミングをアニメと同期。\n" +
            "clip 未設定時: projectileSpawnDelaySeconds で入力からの遅延秒数。",
            MessageType.Info);
        EditorGUILayout.PropertyField(castAnimation, true);

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("発動 SE", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "timing で再生タイミングを指定。\n" +
            "Immediate=入力と同時 / FixedDelay=delaySeconds 後 / " +
            "AnimationNormalized=clip 上の animationNormalizedTime / MatchCastSpawn=剣気と同時。",
            MessageType.Info);
        if (castSfx != null)
            EditorGUILayout.PropertyField(castSfx, true);
        else
            EditorGUILayout.HelpBox("castSfx が見つかりません。Skill データを Reimport してください。", MessageType.Warning);

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("発動効果", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "上から順番に実行されます。例: Heal, Temporary Stat Bonus, Spawn SwordQi Projectile。",
            MessageType.Info);
        EditorGUILayout.PropertyField(effects, true);

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("奪取スキル残像（任意）", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(
            "設定時のみ、発動中に敵見た目の半透明残像をプレイヤーへ重ねて追従・アニメ再生します。\n" +
            "見た目専用（当たり判定なし）。未設定のスキルは今まで通りです。",
            MessageType.Info);
        EditorGUILayout.PropertyField(
            serializedObject.FindProperty("companionVisualPrefab"),
            new GUIContent("残像プレハブ"));
        EditorGUILayout.PropertyField(
            serializedObject.FindProperty("companionAttackClip"),
            new GUIContent("残像攻撃クリップ"));
        EditorGUILayout.PropertyField(
            serializedObject.FindProperty("companionOpacity"),
            new GUIContent("不透明度"));
        EditorGUILayout.PropertyField(
            serializedObject.FindProperty("companionLocalOffset"),
            new GUIContent("ローカルオフセット"));
        EditorGUILayout.PropertyField(
            serializedObject.FindProperty("companionPlaybackSpeed"),
            new GUIContent("再生速度"));
        EditorGUILayout.PropertyField(
            serializedObject.FindProperty("companionFadeOutSeconds"),
            new GUIContent("フェードアウト秒"));

        serializedObject.ApplyModifiedProperties();
    }
}
#endif
