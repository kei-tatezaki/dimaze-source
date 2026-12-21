using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 上半身だけで流すスキルの「失われるひねり」を測り、スキル定義へ曲線として保存する。
///
/// <b>なぜ要るか。</b>このモデルの骨は、胴のひねりを <c>torsoControl</c>（上半身と下半身の共通の根）が持っている。
/// 上半身のマスクはここを含められない（足もつられて回る）ので、上半身だけで流すと胴のひねりが抜け、
/// 胸のひねりだけが残って体が大きく開く（腕が横へ流れる）。
/// 抜けたぶんを背骨（spine）で水平に足し戻すために、クリップごと・時間ごとの補正量をここで測っておく。
///
/// 測り方: 同じ時刻で「全身で流した姿勢」と「上半身だけ（マスク外の骨は走りの姿勢）」の肩の線の向きを比べ、その差を補正量とする。
/// </summary>
public static class UpperBodyTwistBaker
{
    const string PlayerPrefabPath = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";
    const string MaskPath = "Assets/_Project/RogueAI/Characters/Player/Animator/UpperBody_CastMask.mask";
    const int Samples = 21;

    [MenuItem("RogueAI/Skills/上半身のひねり補正を測り直す")]
    public static void BakeAllFromMenu()
    {
        string report = BakeAll();
        Debug.Log("[UpperBodyTwistBaker]\n" + report);
    }

    /// <summary>上半身だけで流す設定のスキルすべてについて、詠唱と構えのクリップの補正曲線を測って保存する。</summary>
    public static string BakeAll()
    {
        var sb = new System.Text.StringBuilder();
        var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (mask == null || prefab == null)
            return "マスクかプレイヤーのプレハブが見つからない";

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        try
        {
            var rig = new Rig(instance, mask);
            if (!rig.IsValid)
                return "骨（spine / shoulder.L / shoulder.R）が見つからない";

            foreach (string guid in AssetDatabase.FindAssets("t:PlayerSkillDefinition"))
            {
                var skill = AssetDatabase.LoadAssetAtPath<PlayerSkillDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (skill == null || !skill.castUpperBodyOnly)
                    continue;

                AnimationClip castClip = ResolveCastClip(skill);
                Undo.RecordObject(skill, "上半身の姿勢を測る");
                skill.castUpperBodyPose = castClip != null ? rig.MeasurePose(castClip) : new UpperBodyPoseCurve();
                skill.stanceUpperBodyPose = skill.holdStanceClip != null ? rig.MeasurePose(skill.holdStanceClip) : new UpperBodyPoseCurve();
                EditorUtility.SetDirty(skill);

                sb.AppendLine($"{skill.name}: 詠唱 {(castClip != null ? castClip.name : "なし")} / 構え {(skill.holdStanceClip != null ? skill.holdStanceClip.name : "なし")} を測った");
            }

            // 空振りの構え（プレイヤーの PlayerSwordQiSkill）も測る。
            var player = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            try
            {
                var qi = player.GetComponentInChildren<PlayerSwordQiSkill>(true);
                var clipField = typeof(PlayerSwordQiSkill).GetField("emptyFizzleAnimation", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var poseField = typeof(PlayerSwordQiSkill).GetField("emptyFizzlePose", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var fizzleClip = qi != null && clipField != null ? clipField.GetValue(qi) as AnimationClip : null;
                if (fizzleClip != null && poseField != null)
                {
                    poseField.SetValue(qi, rig.MeasurePose(fizzleClip));
                    PrefabUtility.SaveAsPrefabAsset(player, PlayerPrefabPath);
                    sb.AppendLine($"空振りの構え: {fizzleClip.name} を測った");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(player);
            }

            AssetDatabase.SaveAssets();
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }

        return sb.ToString();
    }

    static string Describe(AnimationClip clip, AnimationCurve curve)
    {
        if (clip == null || curve == null || curve.length == 0)
            return "なし";

        float min = float.MaxValue, max = float.MinValue;
        foreach (Keyframe k in curve.keys)
        {
            min = Mathf.Min(min, k.value);
            max = Mathf.Max(max, k.value);
        }

        return $"{clip.name}（{min:0}°〜{max:0}°）";
    }

    static AnimationClip ResolveCastClip(PlayerSkillDefinition skill)
    {
        var so = new SerializedObject(skill);
        SerializedProperty it = so.GetIterator();
        bool enter = true;
        while (it.Next(enter))
        {
            enter = true;
            if (it.propertyType == SerializedPropertyType.ObjectReference
                && it.objectReferenceValue is AnimationClip clip
                && it.propertyPath.Contains("castAnimation"))
                return clip;
        }

        return null;
    }

    sealed class Rig
    {
        readonly GameObject _animated;
        readonly Transform _root;
        readonly Transform _shoulderL;
        readonly Transform _shoulderR;
        readonly Transform _spine;
        readonly List<Transform> _bones = new List<Transform>();
        readonly HashSet<Transform> _upper = new HashSet<Transform>();
        readonly AnimationClip _lowerPose;

        public bool IsValid => _shoulderL != null && _shoulderR != null && _spine != null && _lowerPose != null;

        public Rig(GameObject instance, AvatarMask mask)
        {
            Animator animator = instance.GetComponentInChildren<Animator>(true);
            _animated = animator.gameObject;
            _root = animator.transform;

            foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
            {
                if (t == _root || !t.IsChildOf(_root))
                    continue;
                _bones.Add(t);
                if (t.name == "shoulder.L") _shoulderL = t;
                if (t.name == "shoulder.R") _shoulderR = t;
                if (t.name == "spine" && t.parent != null && t.parent.name == "torsoControl") _spine = t;
            }

            for (int i = 0; i < mask.transformCount; i++)
            {
                if (!mask.GetTransformActive(i))
                    continue;
                Transform t = _root.Find(mask.GetTransformPath(i));
                if (t != null)
                    _upper.Add(t);
            }

            string[] run = AssetDatabase.FindAssets("hero_run t:AnimationClip");
            if (run.Length > 0)
                _lowerPose = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(run[0]));
        }

        /// <summary>
        /// 時間（0〜1）ごとに、<b>全身で流したときの背骨の向き</b>（体の根から見た回転）を測る。
        /// 実行時はこの向きへ戻す ―― 胴のひねりも、走りの前傾も、本来の詠唱の姿勢になる。
        /// </summary>
        public UpperBodyPoseCurve MeasurePose(AnimationClip clip)
        {
            var pose = new UpperBodyPoseCurve();
            Quaternion previous = Quaternion.identity;
            for (int i = 0; i < Samples; i++)
            {
                float u = i / (float)(Samples - 1);
                clip.SampleAnimation(_animated, clip.length * u);
                Quaternion q = Quaternion.Inverse(_root.rotation) * _spine.rotation;
                // 補間で遠回りしないよう、前の値と同じ側の符号にそろえる。
                if (i > 0 && Quaternion.Dot(previous, q) < 0f)
                    q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                previous = q;
                pose.x.AddKey(u, q.x);
                pose.y.AddKey(u, q.y);
                pose.z.AddKey(u, q.z);
                pose.w.AddKey(u, q.w);
            }

            foreach (AnimationCurve c in new[] { pose.x, pose.y, pose.z, pose.w })
            {
                for (int k = 0; k < c.length; k++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(c, k, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(c, k, AnimationUtility.TangentMode.Linear);
                }
            }

            return pose;
        }

        /// <summary>時間（0〜1）ごとに、背骨へ足し戻す水平回転（度）。</summary>
        public AnimationCurve Measure(AnimationClip clip)
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < Samples; i++)
            {
                float u = i / (float)(Samples - 1);
                curve.AddKey(new Keyframe(u, MeasureAt(clip, u)));
            }

            for (int i = 0; i < curve.length; i++)
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            for (int i = 0; i < curve.length; i++)
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Linear);
            return curve;
        }

        float MeasureAt(AnimationClip clip, float u)
        {
            clip.SampleAnimation(_animated, clip.length * u);
            float full = ShoulderYaw();

            var upperPose = new Dictionary<Transform, Quaternion>();
            foreach (Transform t in _bones)
                upperPose[t] = t.localRotation;

            _lowerPose.SampleAnimation(_animated, 0f);
            foreach (Transform t in _bones)
            {
                if (_upper.Contains(t))
                    t.localRotation = upperPose[t];
            }

            float masked = ShoulderYaw();
            return Mathf.DeltaAngle(masked, full);
        }

        /// <summary>肩の線（左肩→右肩）の水平の向き。体の根の座標で見る。根の上方向まわりの回転と同じ向きに増える。</summary>
        float ShoulderYaw()
        {
            Vector3 a = _root.InverseTransformPoint(_shoulderL.position);
            Vector3 b = _root.InverseTransformPoint(_shoulderR.position);
            Vector3 d = b - a;
            return Mathf.Atan2(-d.z, d.x) * Mathf.Rad2Deg;
        }
    }
}
