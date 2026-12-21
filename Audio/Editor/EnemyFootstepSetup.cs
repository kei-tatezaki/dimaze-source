#if UNITY_EDITOR
using System.Collections.Generic;
using DungeonGen;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// 足音一式をプレハブに付けるエディタ専用ツール。Tools > Audio > Footsteps > Setup Prefabs
/// 何度実行しても同じ状態になる（既にあれば設定だけ上書き）。実行時には何も足さない。
///
/// やること:
///   1. 床ごとの重ね方 <see cref="FootstepSurfaceBank"/>（Audio/Sound/Footsteps/FootstepSurfaces.asset）を作る
///   2. 草・茂み・水たまりのプレハブに <see cref="FootstepSurfaceZone"/>（ここは草／水）を付ける
///   3. 主人公と敵のプレハブに <see cref="CharacterFootsteps"/> と音源を付ける
/// </summary>
public static class EnemyFootstepSetup
{
    const string Root = "Assets/_Project/RogueAI/";
    const string Enemies = Root + "Characters/Enemies/";
    const string EnemyClipDir = Root + "Audio/Sound/Enemy/Footsteps";
    const string FootDir = Root + "Audio/Sound/Footsteps";
    const string BankPath = FootDir + "/FootstepSurfaces.asset";
    const string MixerPath = Root + "Resources/Audio/GameAudioMixer.mixer";

    sealed class Spec
    {
        public string prefab, family, sourceName = "FootstepSource";
        public float stride, slowStride = 1f, minSpeed = 0.25f, maxSpeed = 0f;
        public float maxDistance;
        public Vector2 volume, pitch;
        public float fullSpeed = 3f;
        public float overlay = 1f;
        public bool keepSourceSettings;
    }

    static readonly Spec[] Specs =
    {
        // 主人公: 既にある子「FootstepAudio」を使う。ふだんは SimplePlayerController のアニメーションイベント（OnFootstep）から鳴る。
        // 歩幅方式は保険（イベントが来ない時だけ）。歩き 1.4m/s・走り 5.8・ブースト 9.4m/s、回避（約 11m/s）は鳴らさない
        new Spec { prefab = "Characters/Player/Prefabs/Player.prefab", family = "Player", sourceName = "FootstepAudio", keepSourceSettings = true,
                   stride = 2.0f, slowStride = 0.42f, fullSpeed = 5.8f, minSpeed = 0.5f, maxSpeed = 10f,
                   volume = new Vector2(0.25f, 0.55f), pitch = new Vector2(0.94f, 1.06f), overlay = 1f },

        // 敵（バンジャはつま先の実測が不安定なので歩幅）
        new Spec { prefab = "Characters/Enemies/Bnaja/Banja.prefab", family = "Boot", stride = 1.2f, maxDistance = 16f, volume = new Vector2(0.35f, 0.8f), pitch = new Vector2(0.95f, 1.08f), fullSpeed = 3.5f },
        new Spec { prefab = "Characters/Enemies/Banja_Rebuild/Banja_Sword.prefab", family = "Boot", stride = 1.3f, maxDistance = 16f, volume = new Vector2(0.35f, 0.8f), pitch = new Vector2(0.92f, 1.04f), fullSpeed = 3.5f },
        new Spec { prefab = "Characters/Enemies/Gorotsuki/ゴロツキ.prefab", family = "Boot", stride = 1.35f, maxDistance = 17f, volume = new Vector2(0.45f, 0.9f), pitch = new Vector2(0.78f, 0.9f), fullSpeed = 3f, overlay = 1.2f },
        new Spec { prefab = "Characters/Enemies/Gorotsuki/ゴロツキ主.prefab", family = "Heavy", stride = 2.6f, maxDistance = 26f, volume = new Vector2(0.7f, 1f), pitch = new Vector2(0.85f, 0.98f), fullSpeed = 3f, overlay = 1.6f },
        new Spec { prefab = "Characters/Enemies/Spider/Prefabs/Spider.prefab", family = "Chitin", stride = 0.8f, maxDistance = 13f, volume = new Vector2(0.3f, 0.75f), pitch = new Vector2(0.9f, 1.15f), fullSpeed = 6f, overlay = 0.45f },
        new Spec { prefab = "Characters/Enemies/TreeMonster/Prefabs/TreeMonster_Void_Wanderer.prefab", family = "Root", stride = 0.45f, maxDistance = 18f, volume = new Vector2(0.5f, 0.9f), pitch = new Vector2(0.85f, 1.0f), fullSpeed = 0.6f, overlay = 1.1f },
    };

    [MenuItem("Tools/Audio/Footsteps/Setup Prefabs")]
    public static void SetupAll()
    {
        var log = new System.Text.StringBuilder("[FootstepSetup]\n");
        FootstepSurfaceBank bank = BuildBank(log);
        AddZones(log);

        var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerPath);
        AudioMixerGroup sfx = null;
        if (mixer != null)
            foreach (var g in mixer.FindMatchingGroups("SFX"))
                if (g.name == "SFX") sfx = g;

        foreach (Spec s in Specs)
        {
            string path = Root + s.prefab;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { log.AppendLine("  見つからない: " + path); continue; }
            AudioClip[] clips = s.family == "Player" ? LoadClips(FootDir, "Step_Stone_") : LoadClips(EnemyClipDir, "Enemy_Step_" + s.family + "_");
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform t = FindDeep(root.transform, s.sourceName);
                if (t == null)
                {
                    t = new GameObject(s.sourceName).transform;
                    t.SetParent(root.transform, false);
                    t.localPosition = new Vector3(0f, 0.1f, 0f);
                }
                var src = t.GetComponent<AudioSource>();
                if (src == null) src = t.gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false; src.loop = false;
                if (!s.keepSourceSettings)
                {
                    src.spatialBlend = 1f; src.rolloffMode = AudioRolloffMode.Linear;
                    src.minDistance = 1.5f; src.maxDistance = s.maxDistance;
                    src.dopplerLevel = 0f; src.spread = 60f; src.priority = 140;
                }
                if (sfx != null) src.outputAudioMixerGroup = sfx;

                var fs = root.GetComponent<CharacterFootsteps>();
                if (fs == null) fs = root.AddComponent<CharacterFootsteps>();
                var so = new SerializedObject(fs);
                so.FindProperty("source").objectReferenceValue = src;
                var arr = so.FindProperty("clips"); arr.arraySize = clips.Length;
                for (int i = 0; i < clips.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
                so.FindProperty("surfaces").objectReferenceValue = bank;
                so.FindProperty("surfaceOverlayScale").floatValue = s.overlay;
                so.FindProperty("volume").vector2Value = s.volume;
                so.FindProperty("pitch").vector2Value = s.pitch;
                so.FindProperty("strideLength").floatValue = s.stride;
                so.FindProperty("slowStrideScale").floatValue = s.slowStride;
                so.FindProperty("fullStrengthSpeed").floatValue = s.fullSpeed;
                so.FindProperty("minSpeed").floatValue = s.minSpeed;
                so.FindProperty("maxSpeed").floatValue = s.maxSpeed;
                so.ApplyModifiedPropertiesWithoutUndo();

                var det = root.GetComponent<CharacterFootstepDetector>();
                if (det != null) Object.DestroyImmediate(det, true);

                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.AppendLine($"  {s.prefab}: {s.family} ×{clips.Length} 歩幅 {s.stride}m");
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        AssetDatabase.SaveAssets();
        Debug.Log(log.ToString());
    }

    static FootstepSurfaceBank BuildBank(System.Text.StringBuilder log)
    {
        var bank = AssetDatabase.LoadAssetAtPath<FootstepSurfaceBank>(BankPath);
        if (bank == null)
        {
            bank = ScriptableObject.CreateInstance<FootstepSurfaceBank>();
            AssetDatabase.CreateAsset(bank, BankPath);
        }
        bank.stone.baseVolume = 1f; bank.stone.overlayClips = new AudioClip[0];
        bank.grass.baseVolume = 0.4f; bank.grass.overlayVolume = 0.9f; bank.grass.overlayClips = LoadClips(FootDir, "Surf_Grass_");
        bank.water.baseVolume = 0.3f; bank.water.overlayVolume = 1f; bank.water.overlayClips = LoadClips(FootDir, "Surf_Water_");
        EditorUtility.SetDirty(bank);
        log.AppendLine($"  床: 草 ×{bank.grass.overlayClips.Length} 水 ×{bank.water.overlayClips.Length}");
        return bank;
    }

    static void AddZones(System.Text.StringBuilder log)
    {
        void Zone(string path, FootstepSurfaceKind kind, float radius)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var z = root.GetComponent<FootstepSurfaceZone>();
                if (z == null) z = root.AddComponent<FootstepSurfaceZone>();
                var so = new SerializedObject(z);
                so.FindProperty("kind").enumValueIndex = (int)kind;
                so.FindProperty("radius").floatValue = radius;
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        int n = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root + "Environment/Nature/Prefabs" }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            string name = System.IO.Path.GetFileNameWithoutExtension(p);
            if (name.StartsWith("N_Tree")) continue;
            float r = name.StartsWith("N_Bush") ? 0.9f : 0.55f;
            Zone(p, FootstepSurfaceKind.Grass, r);
            n++;
        }
        string puddle = Root + "Environment/Nature/AmbientProps/P_Puddle.prefab";
        if (AssetDatabase.LoadAssetAtPath<GameObject>(puddle) != null) { Zone(puddle, FootstepSurfaceKind.Water, 1.0f); n++; }
        log.AppendLine($"  床の目印: {n} プレハブ");
    }

    static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t) { var r = FindDeep(c, name); if (r != null) return r; }
        return null;
    }

    static AudioClip[] LoadClips(string dir, string prefix)
    {
        var list = new List<AudioClip>();
        foreach (string guid in AssetDatabase.FindAssets(prefix + " t:AudioClip", new[] { dir }))
        {
            var c = AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(guid));
            if (c != null && c.name.StartsWith(prefix)) list.Add(c);
        }
        list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        return list.ToArray();
    }
}
#endif
