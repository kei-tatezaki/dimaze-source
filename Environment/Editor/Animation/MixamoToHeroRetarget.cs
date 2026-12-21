#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Mixamo のモーション（骨だけの FBX）を、主人公（Generic の骨組み）の .anim に移す（2026-10-18）。
/// 両方の骨組みに Humanoid の対応表を作り、HumanPoseHandler で「人の姿勢」を経由して写す。
/// 主人公の骨の名前・クリップのパスは変えないので、出来た .anim はそのまま主人公の Animator / ドレイン儀式で使える。
/// 指・顔・髪は写さない（主人公の待機の値のまま）。
/// </summary>
public static class MixamoToHeroRetarget
{
    public const string MixamoDir = "Assets/_Project/RogueAI/Characters/Player/Mixamo/";
    public const string OutDir = "Assets/_Project/RogueAI/Characters/Player/Mixamo/Hero/";
    const string PlayerPrefabPath = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";
    const float Fps = 30f;

    static readonly string[,] HeroMap =
    {
        { "Hips", "torsoControl" }, { "Spine", "spine" }, { "Chest", "chest" }, { "Neck", "neck" }, { "Head", "head" },
        { "LeftShoulder", "shoulder.L" }, { "LeftUpperArm", "upper_arm.L" }, { "LeftLowerArm", "forearm.L" }, { "LeftHand", "hand.L" },
        { "RightShoulder", "shoulder.R" }, { "RightUpperArm", "upper_arm.R" }, { "RightLowerArm", "forearm.R" }, { "RightHand", "hand.R" },
        { "LeftUpperLeg", "thigh.L" }, { "LeftLowerLeg", "shin.L" }, { "LeftFoot", "foot.L" }, { "LeftToes", "toe_L" },
        { "RightUpperLeg", "thigh.R" }, { "RightLowerLeg", "shin.R" }, { "RightFoot", "foot.R" }, { "RightToes", "toe_R" },
    };
    static readonly string[,] MixMap =
    {
        { "Hips", "Hips" }, { "Spine", "Spine" }, { "Chest", "Spine1" }, { "UpperChest", "Spine2" }, { "Neck", "Neck" }, { "Head", "Head" },
        { "LeftShoulder", "LeftShoulder" }, { "LeftUpperArm", "LeftArm" }, { "LeftLowerArm", "LeftForeArm" }, { "LeftHand", "LeftHand" },
        { "RightShoulder", "RightShoulder" }, { "RightUpperArm", "RightArm" }, { "RightLowerArm", "RightForeArm" }, { "RightHand", "RightHand" },
        { "LeftUpperLeg", "LeftUpLeg" }, { "LeftLowerLeg", "LeftLeg" }, { "LeftFoot", "LeftFoot" }, { "LeftToes", "LeftToeBase" },
        { "RightUpperLeg", "RightUpLeg" }, { "RightLowerLeg", "RightLeg" }, { "RightFoot", "RightFoot" }, { "RightToes", "RightToeBase" },
    };

    static Transform Find(Transform root, string name, bool suffix)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (suffix ? (t.name == name || t.name.EndsWith(":" + name)) : t.name == name) return t;
        return null;
    }

    static Avatar BuildAvatar(GameObject go, string[,] map, bool suffix, out string err)
    {
        err = "";
        var human = new List<HumanBone>();
        for (int i = 0; i < map.GetLength(0); i++)
        {
            Transform t = Find(go.transform, map[i, 1], suffix);
            if (t == null) { err += map[i, 1] + " "; continue; }
            human.Add(new HumanBone { humanName = map[i, 0], boneName = t.name, limit = new HumanLimit { useDefaultValues = true } });
        }
        var skel = new List<SkeletonBone>();
        foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            skel.Add(new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale });
        var desc = new HumanDescription
        {
            human = human.ToArray(), skeleton = skel.ToArray(),
            upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
            armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
        };
        Avatar a = AvatarBuilder.BuildHumanAvatar(go, desc);
        if (!a.isValid || !a.isHuman) err += " avatar invalid";
        return a;
    }

    /// <summary>
    /// 骨組みを T ポーズへ（背骨〜頭は真上、腕は真横、脚は真下）。Humanoid の基準姿勢にする。
    /// Mixamo の骨だけの FBX は、置いたときの姿勢が T ポーズではなく 1 コマ目の姿勢なので、両方ともここで揃える。
    /// </summary>
    static void TPose(Transform root, string[,] map, bool suffix)
    {
        var m = new Dictionary<string, Transform>();
        for (int i = 0; i < map.GetLength(0); i++) { Transform t = Find(root, map[i, 1], suffix); if (t != null) m[map[i, 0]] = t; }
        Vector3 up = Vector3.up, right = Vector3.right;
        void Aim(string a, string b, Vector3 dir)
        {
            if (!m.TryGetValue(a, out Transform ta) || !m.TryGetValue(b, out Transform tb)) return;
            Vector3 cur = tb.position - ta.position; if (cur.sqrMagnitude < 1e-10f) return;
            ta.rotation = Quaternion.FromToRotation(cur, dir) * ta.rotation;
        }
        // 背骨: 腰から順に真上へ
        string top = m.ContainsKey("UpperChest") ? "UpperChest" : "Chest";
        Aim("Hips", "Spine", up); Aim("Spine", "Chest", up);
        if (top == "UpperChest") Aim("Chest", "UpperChest", up);
        Aim(top, "Neck", up); Aim("Neck", "Head", up);
        // 腕: 左は -X、右は +X（主人公も Mixamo も +Z を向く）
        Aim("LeftShoulder", "LeftUpperArm", -right); Aim("LeftUpperArm", "LeftLowerArm", -right); Aim("LeftLowerArm", "LeftHand", -right);
        Aim("RightShoulder", "RightUpperArm", right); Aim("RightUpperArm", "RightLowerArm", right); Aim("RightLowerArm", "RightHand", right);
        // 脚: 真下
        Aim("LeftUpperLeg", "LeftLowerLeg", -up); Aim("LeftLowerLeg", "LeftFoot", -up);
        Aim("RightUpperLeg", "RightLowerLeg", -up); Aim("RightLowerLeg", "RightFoot", -up);
    }

    [MenuItem("DIMAZE/Animation/Retarget Mixamo To Hero")]
    public static void RetargetAllMenu() { Debug.Log("[MixamoToHeroRetarget] " + RetargetAll()); }

    public static string RetargetAll()
    {
        var log = new System.Text.StringBuilder();
        if (!AssetDatabase.IsValidFolder(OutDir.TrimEnd('/'))) AssetDatabase.CreateFolder(MixamoDir.TrimEnd('/'), "Hero");
        foreach (string guid in AssetDatabase.FindAssets("t:GameObject", new[] { MixamoDir.TrimEnd('/') }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".fbx") || path.Contains("/Hero/")) continue;
            log.Append(Retarget(path)).Append('\n');
        }
        AssetDatabase.SaveAssets();
        return log.ToString();
    }

    public static string Retarget(string fbxPath)
    {
        var imp = (ModelImporter)AssetImporter.GetAtPath(fbxPath);
        if (imp.animationType != ModelImporterAnimationType.Generic)
        {
            imp.animationType = ModelImporterAnimationType.Generic; imp.SaveAndReimport();
        }
        AnimationClip src = null;
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbxPath))
            if (o is AnimationClip c && !c.name.StartsWith("__preview")) { src = c; break; }
        if (src == null) return fbxPath + ": クリップが無い";

        var mixModel = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        GameObject mix = Object.Instantiate(mixModel); mix.hideFlags = HideFlags.HideAndDontSave;
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        GameObject hero = Object.Instantiate(player.transform.Find("hero_model").gameObject); hero.hideFlags = HideFlags.HideAndDontSave;
        foreach (var an in hero.GetComponentsInChildren<Animator>(true)) an.enabled = false;
        foreach (var an in mix.GetComponentsInChildren<Animator>(true)) an.enabled = false;
        try
        {
            hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            mix.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(DrainRitualClipBuilder.IdleClipPath);

            // 主人公: 待機の姿勢 → T ポーズにして対応表を作る
            idle.SampleAnimation(hero, 0f);
            var restLocal = new Dictionary<Transform, (Vector3 p, Quaternion r)>();
            foreach (Transform t in hero.GetComponentsInChildren<Transform>(true)) restLocal[t] = (t.localPosition, t.localRotation);
            TPose(hero.transform, HeroMap, false);
            Avatar heroAv = BuildAvatar(hero, HeroMap, false, out string e1);
            // Mixamo: 置いた姿勢は 1 コマ目なので T ポーズへ揃える
            src.SampleAnimation(mix, 0f);
            TPose(mix.transform, MixMap, true);
            Avatar mixAv = BuildAvatar(mix, MixMap, true, out string e2);
            if (e1.Length > 0 || e2.Length > 0) return fbxPath + ": 対応表の失敗 hero[" + e1 + "] mix[" + e2 + "]";

            var hSrc = new HumanPoseHandler(mixAv, mix.transform);
            var hDst = new HumanPoseHandler(heroAv, hero.transform);
            var pose = new HumanPose();

            // 写す骨（主人公側）
            var bones = new List<Transform>();
            for (int i = 0; i < HeroMap.GetLength(0); i++) bones.Add(Find(hero.transform, HeroMap[i, 1], false));
            Transform torso = bones[0];
            Transform armature = Find(hero.transform, "heroArmature", false);
            string PathOf(Transform t) { return AnimationUtility.CalculateTransformPath(t, hero.transform); }

            int frames = Mathf.Max(1, Mathf.RoundToInt(src.length * Fps));
            var rk = new List<Keyframe>[bones.Count, 4];
            for (int i = 0; i < bones.Count; i++) for (int c = 0; c < 4; c++) rk[i, c] = new List<Keyframe>();
            var pk = new List<Keyframe>[3]; for (int c = 0; c < 3; c++) pk[c] = new List<Keyframe>();
            var prev = new Quaternion[bones.Count];
            Vector3 bodyPos0 = Vector3.zero; float torsoY0 = 0;
            for (int f = 0; f <= frames; f++)
            {
                float time = f / Fps;
                src.SampleAnimation(mix, time);
                hSrc.GetHumanPose(ref pose);
                if (f == 0) bodyPos0 = pose.bodyPosition;
                // 横の移動は残さない（その場で演じる）。上下は残す
                pose.bodyPosition = new Vector3(0f, pose.bodyPosition.y, 0f) + new Vector3(pose.bodyPosition.x - bodyPos0.x, 0, pose.bodyPosition.z - bodyPos0.z) * 0.6f;
                foreach (var kv in restLocal) { kv.Key.localPosition = kv.Value.p; kv.Key.localRotation = kv.Value.r; }
                hDst.SetHumanPose(ref pose);
                for (int i = 0; i < bones.Count; i++)
                {
                    Quaternion q = bones[i].localRotation;
                    if (f > 0 && Quaternion.Dot(prev[i], q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    prev[i] = q;
                    rk[i, 0].Add(new Keyframe(time, q.x)); rk[i, 1].Add(new Keyframe(time, q.y)); rk[i, 2].Add(new Keyframe(time, q.z)); rk[i, 3].Add(new Keyframe(time, q.w));
                }
                Vector3 lp = torso.localPosition;
                pk[0].Add(new Keyframe(time, lp.x)); pk[1].Add(new Keyframe(time, lp.y)); pk[2].Add(new Keyframe(time, lp.z));
            }

            var clip = new AnimationClip { name = "hero_" + System.IO.Path.GetFileNameWithoutExtension(fbxPath), frameRate = Fps };
            string[] comps = { "x", "y", "z", "w" };
            // 待機の曲線（指・顔・髪・位置）をまず写し、上書きしない骨は待機の最初の値で止める
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(idle))
            {
                AnimationCurve c = AnimationUtility.GetEditorCurve(idle, b);
                AnimationUtility.SetEditorCurve(clip, b, AnimationCurve.Constant(0f, src.length, c.Evaluate(0f)));
            }
            for (int i = 0; i < bones.Count; i++)
                for (int c = 0; c < 4; c++)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(PathOf(bones[i]), typeof(Transform), "m_LocalRotation." + comps[c]), new AnimationCurve(rk[i, c].ToArray()));
            for (int c = 0; c < 3; c++)
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(PathOf(torso), typeof(Transform), "m_LocalPosition." + comps[c]), new AnimationCurve(pk[c].ToArray()));
            // hipsControl / hips は待機のまま（T ポーズ用に動かしたのは腕と脚だけ）
            string outPath = OutDir + clip.name + ".anim";
            var old = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
            if (old == null) AssetDatabase.CreateAsset(clip, outPath);
            else { EditorUtility.CopySerialized(clip, old); EditorUtility.SetDirty(old); }
            hSrc.Dispose(); hDst.Dispose();
            return $"{outPath} len={src.length:F2}";
        }
        finally { Object.DestroyImmediate(hero); Object.DestroyImmediate(mix); }
    }
}
#endif
