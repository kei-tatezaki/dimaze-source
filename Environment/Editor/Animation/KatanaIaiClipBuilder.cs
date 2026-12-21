#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 刀の 3 段目「居合い」のクリップ hero_katana_iai.anim を組み立てる。
/// DIMAZE > Animation > Build Katana Iai Clip で作り直せる（刀の鞘の位置も Katana.prefab に書き込む）。
///
/// ■ 動き（2026-10-06 自分「2 段目が終わったら鞘に納刀して構える。3 段目は抜刀」）
///   0.00〜0.16 納刀: 右手を左の腰の柄へ、左手で鞘の口を握る
///   0.16〜0.40 構え: その姿勢（KatanaFx がこの間でアニメを止め、移動・攻撃・被弾まで構え続ける）
///   0.40〜0.52 抜刀: 柄から前を通って右へ、横一文字に振り抜く（0.47 が正面＝斬撃が飛ぶ）
///   0.52〜0.72 残心: 振り抜いた腕を残す。左手は鞘を引いたまま
///   0.72〜1.00 戻り: 待機の腕へ
///
/// ■ 作り方
///   体と脚は待機（hero_idle）のまま。腕だけ 2 本の骨の IK（肩→肘→手）で手を目標へ置く。
///   目標は鞘の位置から決める: 鞘は待機の姿勢で「腰の骨（hips）」に付けた位置。
///   その付け方（腰から見た位置・向き）は Katana.prefab の KatanaFx にも書き込むので、ゲーム中の鞘と手が必ず合う。
/// </summary>
public static class KatanaIaiClipBuilder
{
    const string AnimDir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";
    const string IdleClipPath = AnimDir + "hero_idle.anim";
    public const string OutClipPath = AnimDir + "hero_katana_iai.anim";
    const string PlayerPrefabPath = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";
    const string KatanaPrefabPath = "Assets/_Project/RogueAI/Items/Prefabs/Equippables/Katana.prefab";
    const string ItemDataPath = "Assets/_Project/RogueAI/Items/Data/Item_Katana.asset";

    public const float Length = 1.0f;
    public const float SheatheEnd = 0.16f;
    public const float DrawStart = 0.40f;
    public const float SlashTime = 0.47f;
    public const float FollowEnd = 0.52f;
    public const float HoldEnd = 0.72f;

    // 鞘（体から見た口の位置・傾き。KatanaFx と同じ決め方）
    public static Vector3 SayaMouthOffset = new Vector3(-0.24f, 0.95f, 0.2f);
    public static Vector2 SayaAngles = new Vector2(-30f, 22f);

    // 抜刀の手の通り道（体から見た位置: x 右 / y 上 / z 前）
    static readonly Vector3 SweepFrontLeft = new Vector3(-0.22f, 1.08f, 0.5f);
    static readonly Vector3 SweepFront = new Vector3(0.1f, 1.15f, 0.5f);
    static readonly Vector3 SweepEnd = new Vector3(0.5f, 1.15f, 0.22f);

    // 胴のひねり（度。上軸まわり、マイナスで胸が左を向く＝右肩が前へ出て、左腰の柄に右手が届く）と前傾（度）
    public static float StanceTwist = -45f, StanceLean = 25f;
    public static float FollowTwist = 30f, FollowLean = 8f;

    public static string LastReport = "";

    [MenuItem("DIMAZE/Animation/Build Katana Iai Clip")]
    public static void BuildMenu()
    {
        Build();
        Debug.Log("[KatanaIaiClipBuilder] " + OutClipPath + " を作り直しました。" + LastReport);
    }

    public static AnimationClip Build()
    {
        var idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        GameObject hero = Object.Instantiate(player.transform.Find("hero_model").gameObject);
        hero.hideFlags = HideFlags.HideAndDontSave;
        hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        try
        {
            return BuildWith(hero, idleClip);
        }
        finally
        {
            Object.DestroyImmediate(hero);
        }
    }

    struct Bone
    {
        public string path;
        public Transform t;
    }

    static AnimationClip BuildWith(GameObject hero, AnimationClip idleClip)
    {
        var rotPaths = new HashSet<string>();
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(idleClip))
            if (b.propertyName == "m_LocalRotation.x")
                rotPaths.Add(b.path);

        var bones = new List<Bone>();
        var byName = new Dictionary<string, Transform>();
        foreach (Transform t in hero.GetComponentsInChildren<Transform>(true))
        {
            byName[t.name] = t;
            string p = PathOf(hero.transform, t);
            if (rotPaths.Contains(p))
                bones.Add(new Bone { path = p, t = t });
        }
        Transform hips = byName["hips"];
        Transform spine = byName["spine"];
        Transform upR = byName["upper_arm.R"], loR = byName["forearm.R"], handR = byName["hand.R"];
        Transform upL = byName["upper_arm.L"], loL = byName["forearm.L"], handL = byName["hand.L"];
        Transform root = hero.transform;
        Vector3 fwd = root.forward, up = root.up, right = root.right;

        // ---- 待機の姿勢で鞘の位置を決め、腰から見た置き方を覚える
        idleClip.SampleAnimation(hero, 0f);
        Vector3 mouth = root.position + right * SayaMouthOffset.x + up * SayaMouthOffset.y + fwd * SayaMouthOffset.z;
        Quaternion pitch = Quaternion.AngleAxis(SayaAngles.x, right);
        Quaternion yaw = Quaternion.AngleAxis(-SayaAngles.y, up);
        Vector3 along = (yaw * pitch * (-fwd)).normalized;
        Vector3 xAxis = Vector3.ProjectOnPlane(-up, along).normalized;
        Vector3 zAxis = Vector3.Cross(xAxis, along).normalized;
        Quaternion sayaRot = Quaternion.LookRotation(zAxis, along);
        Vector3 sayaLocalPos = hips.InverseTransformPoint(mouth);
        Quaternion sayaLocalRot = Quaternion.Inverse(hips.rotation) * sayaRot;
        // 刀のプレハブに鞘の置き方が入っていれば（自分が手で置いたもの）、そちらを使う
        bool usePrefabSaya = false;
        var katanaPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(KatanaPrefabPath);
        if (katanaPrefab != null && katanaPrefab.GetComponent<KatanaFx>() != null)
        {
            var kso = new SerializedObject(katanaPrefab.GetComponent<KatanaFx>());
            if (kso.FindProperty("sayaOnHip").boolValue)
            {
                sayaLocalPos = kso.FindProperty("sayaHipLocalPosition").vector3Value;
                sayaLocalRot = Quaternion.Euler(kso.FindProperty("sayaHipLocalEuler").vector3Value);
                usePrefabSaya = true;
            }
        }

        // 柄（右手）と鞘の口（左手）の位置。鞘のメッシュ座標（+Y が先、鍔が y≈0）× 0.5
        // 鞘の原点＝鍔の位置。+Y（鞘の先）の逆へ 0.1m が柄の握り、+Y へ 0.05m が鞘の口の少し奥（m）
        System.Func<Vector3> hiltNow = () => hips.TransformPoint(sayaLocalPos) + (hips.rotation * sayaLocalRot) * new Vector3(0f, -0.1f, 0f);
        System.Func<Vector3> sayaGripNow = () => hips.TransformPoint(sayaLocalPos) + (hips.rotation * sayaLocalRot) * new Vector3(0f, 0.05f, 0f);

        float keyFps = 60f;
        int frames = Mathf.RoundToInt(Length * keyFps);
        string[] comps = { "x", "y", "z", "w" };
        int n = bones.Count;
        var keys = new List<Keyframe>[n, 4];
        for (int i = 0; i < n; i++)
            for (int c = 0; c < 4; c++)
                keys[i, c] = new List<Keyframe>();
        var prev = new Quaternion[n];
        var report = new System.Text.StringBuilder();

        for (int f = 0; f <= frames; f++)
        {
            float time = f / keyFps;
            idleClip.SampleAnimation(hero, 0f);
            var basePose = new Quaternion[n];
            for (int i = 0; i < n; i++)
                basePose[i] = bones[i].t.localRotation;

            Vector3 hilt = hiltNow();
            Vector3 sayaGrip = sayaGripNow();

            // ---- 胴: 構えで左へひねって前へ傾け、抜刀で右へ振り抜く
            float twist, lean;
            if (time <= SheatheEnd)
            {
                float w = Smooth(Inv(0f, SheatheEnd, time));
                twist = StanceTwist * w; lean = StanceLean * w;
            }
            else if (time <= DrawStart) { twist = StanceTwist; lean = StanceLean; }
            else if (time <= FollowEnd)
            {
                float w = Fast(Inv(DrawStart, FollowEnd, time));
                twist = Mathf.Lerp(StanceTwist, FollowTwist, w); lean = Mathf.Lerp(StanceLean, FollowLean, w);
            }
            else if (time <= HoldEnd) { twist = FollowTwist; lean = FollowLean; }
            else
            {
                float w = 1f - Smooth(Inv(HoldEnd, Length, time));
                twist = FollowTwist * w; lean = FollowLean * w;
            }
            if (spine != null)
                spine.rotation = Quaternion.AngleAxis(twist, up) * Quaternion.AngleAxis(lean, right) * spine.rotation;

            // ---- 右手
            float wR;
            Vector3 targetR;
            if (time <= SheatheEnd)
            {
                wR = Smooth(Inv(0f, SheatheEnd, time));
                targetR = hilt;
            }
            else if (time <= DrawStart)
            {
                wR = 1f;
                targetR = hilt;
            }
            else if (time <= FollowEnd)
            {
                wR = 1f;
                float s = Fast(Inv(DrawStart, FollowEnd, time));
                targetR = SweepPoint(s, hilt, root);
            }
            else if (time <= HoldEnd)
            {
                wR = 1f;
                targetR = SweepPoint(1f, hilt, root);
            }
            else
            {
                wR = 1f - Smooth(Inv(HoldEnd, Length, time));
                targetR = SweepPoint(1f, hilt, root);
            }

            // ---- 左手: 鞘の口を握る（抜刀の間も鞘を引いたまま）
            float wL = time <= SheatheEnd ? Smooth(Inv(0f, SheatheEnd, time))
                : time <= HoldEnd ? 1f
                : 1f - Smooth(Inv(HoldEnd, Length, time));

            Quaternion upR0 = upR.localRotation, loR0 = loR.localRotation;
            Vector3 poleR = upR.position + right * 0.25f - fwd * 0.35f - up * 0.25f;
            SolveTwoBone(upR, loR, handR, targetR, poleR);
            upR.localRotation = Quaternion.Slerp(upR0, upR.localRotation, wR);
            loR.localRotation = Quaternion.Slerp(loR0, loR.localRotation, wR);

            Quaternion upL0 = upL.localRotation, loL0 = loL.localRotation;
            Vector3 poleL = upL.position - right * 0.3f - fwd * 0.25f - up * 0.15f;
            SolveTwoBone(upL, loL, handL, sayaGrip, poleL);
            upL.localRotation = Quaternion.Slerp(upL0, upL.localRotation, wL);
            loL.localRotation = Quaternion.Slerp(loL0, loL.localRotation, wL);

            if (f == Mathf.RoundToInt(0.3f * keyFps) || f == Mathf.RoundToInt(SlashTime * keyFps))
                report.Append($" t{time:F2}: 右手のずれ {(handR.position - targetR).magnitude:F3}m（肩から {(targetR - upR.position).magnitude:F2}m / 腕 {((loR.position - upR.position).magnitude + (handR.position - loR.position).magnitude):F2}m） 左手のずれ {(handL.position - sayaGrip).magnitude:F3}m;");

            for (int i = 0; i < n; i++)
            {
                Quaternion q = bones[i].t.localRotation;
                if (f > 0 && Quaternion.Dot(prev[i], q) < 0f)
                    q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                prev[i] = q;
                keys[i, 0].Add(new Keyframe(time, q.x));
                keys[i, 1].Add(new Keyframe(time, q.y));
                keys[i, 2].Add(new Keyframe(time, q.z));
                keys[i, 3].Add(new Keyframe(time, q.w));
            }
        }

        AnimationClip outClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(OutClipPath);
        bool isNew = outClip == null;
        if (isNew)
            outClip = new AnimationClip();
        EditorUtility.CopySerialized(idleClip, outClip);
        outClip.name = "hero_katana_iai";
        var settings = AnimationUtility.GetAnimationClipSettings(outClip);
        settings.loopTime = false;
        settings.stopTime = Length;
        AnimationUtility.SetAnimationClipSettings(outClip, settings);

        // 待機のカーブ（4.9 秒）を消してから、1 秒ぶんを書き込む
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(outClip))
            AnimationUtility.SetEditorCurve(outClip, b, null);
        idleClip.SampleAnimation(hero, 0f);
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(idleClip))
        {
            if (!b.propertyName.StartsWith("m_LocalPosition") && !b.propertyName.StartsWith("m_LocalScale"))
                continue;
            AnimationCurve src = AnimationUtility.GetEditorCurve(idleClip, b);
            float v = src.Evaluate(0f);
            AnimationUtility.SetEditorCurve(outClip, b, AnimationCurve.Constant(0f, Length, v));
        }
        for (int i = 0; i < n; i++)
        {
            for (int c = 0; c < 4; c++)
            {
                var curve = new AnimationCurve(keys[i, c].ToArray());
                for (int k = 0; k < curve.length; k++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                }
                AnimationUtility.SetEditorCurve(outClip,
                    EditorCurveBinding.FloatCurve(bones[i].path, typeof(Transform), "m_LocalRotation." + comps[c]), curve);
            }
        }
        AnimationUtility.SetAnimationEvents(outClip, new AnimationEvent[0]);
        if (isNew)
            AssetDatabase.CreateAsset(outClip, OutClipPath);
        else
            EditorUtility.SetDirty(outClip);

        WriteKatanaSettings(outClip, sayaLocalPos, sayaLocalRot, hips, !usePrefabSaya);
        AssetDatabase.SaveAssets();
        LastReport = report.ToString() + $" 鞘（腰から） pos={sayaLocalPos:F4} rot={sayaLocalRot.eulerAngles:F1}";
        return outClip;
    }

    /// <summary>刀のプレハブとアイテムに、鞘の付け方・時刻・3 段目のクリップを書き込む。</summary>
    static void WriteKatanaSettings(AnimationClip clip, Vector3 sayaLocalPos, Quaternion sayaLocalRot, Transform hips, bool writeSaya)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(KatanaPrefabPath);
        try
        {
            var fx = root.GetComponent<KatanaFx>();
            var so = new SerializedObject(fx);
            if (writeSaya)
            {
                so.FindProperty("sayaHipLocalPosition").vector3Value = sayaLocalPos;
                so.FindProperty("sayaHipLocalEuler").vector3Value = sayaLocalRot.eulerAngles;
                so.FindProperty("sayaOnHip").boolValue = true;
            }
            so.FindProperty("stanceHoldN").floatValue = (SheatheEnd + 0.04f) / Length;
            so.FindProperty("drawStartN").floatValue = DrawStart / Length;
            so.FindProperty("slashN").floatValue = SlashTime / Length;
            so.FindProperty("finisherHitWindow").vector2Value = new Vector2((SlashTime - 0.05f) / Length, (FollowEnd + 0.03f) / Length);
            so.FindProperty("magicCutFromN").floatValue = 0.1f;
            so.FindProperty("magicCutUntilN").floatValue = HoldEnd / Length;
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, KatanaPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        var d = AssetDatabase.LoadAssetAtPath<ItemData>(ItemDataPath);
        if (d != null)
        {
            var dso = new SerializedObject(d);
            dso.FindProperty("attackClip3").objectReferenceValue = clip;
            dso.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(d);
        }
    }

    static Vector3 SweepPoint(float s, Vector3 hilt, Transform root)
    {
        Vector3 a = root.TransformPoint(SweepFrontLeft);
        Vector3 b = root.TransformPoint(SweepFront);
        Vector3 c = root.TransformPoint(SweepEnd);
        if (s < 0.25f)
            return Vector3.Lerp(hilt, a, s / 0.25f);
        if (s < 0.6f)
            return Vector3.Lerp(a, b, (s - 0.25f) / 0.35f);
        return Vector3.Lerp(b, c, (s - 0.6f) / 0.4f);
    }

    /// <summary>
    /// 肩→肘→手の 2 本の骨で、手を target に置く。肘は pole の側へ曲げる。
    /// 届かないときは腕を伸ばしきって target の方を向ける。
    /// </summary>
    static void SolveTwoBone(Transform upper, Transform lower, Transform end, Vector3 target, Vector3 pole)
    {
        Vector3 a = upper.position, b = lower.position, c = end.position;
        float lab = (b - a).magnitude, lcb = (c - b).magnitude;
        float lat = Mathf.Clamp((target - a).magnitude, 0.01f, lab + lcb - 0.002f);

        float acab0 = Angle(c - a, b - a);
        float babc0 = Angle(a - b, c - b);
        float acab1 = Mathf.Acos(Mathf.Clamp((lcb * lcb - lab * lab - lat * lat) / (-2f * lab * lat), -1f, 1f));
        float babc1 = Mathf.Acos(Mathf.Clamp((lat * lat - lab * lab - lcb * lcb) / (-2f * lab * lcb), -1f, 1f));

        Vector3 axis0 = Vector3.Cross(c - a, pole - a);
        if (axis0.sqrMagnitude < 1e-8f)
            axis0 = Vector3.Cross(c - a, Vector3.up);
        axis0.Normalize();

        upper.rotation = Quaternion.AngleAxis((acab1 - acab0) * Mathf.Rad2Deg, axis0) * upper.rotation;
        lower.rotation = Quaternion.AngleAxis((babc1 - babc0) * Mathf.Rad2Deg, axis0) * lower.rotation;

        Vector3 ac = end.position - upper.position;
        Vector3 at = target - upper.position;
        Vector3 axis1 = Vector3.Cross(ac, at);
        if (axis1.sqrMagnitude > 1e-10f)
            upper.rotation = Quaternion.AngleAxis(Vector3.Angle(ac, at), axis1.normalized) * upper.rotation;
    }

    static float Angle(Vector3 x, Vector3 y) => Vector3.Angle(x, y) * Mathf.Deg2Rad;
    static float Inv(float a, float b, float t) => Mathf.Clamp01((t - a) / Mathf.Max(1e-5f, b - a));
    static float Smooth(float s) => s * s * (3f - 2f * s);

    static float Fast(float s)
    {
        s = Mathf.Clamp01(s);
        return s < 0.5f ? 4f * s * s * s : 1f - Mathf.Pow(-2f * s + 2f, 3f) * 0.5f;
    }

    static string PathOf(Transform root, Transform t)
    {
        if (t == root)
            return "";
        string p = t.name;
        Transform x = t.parent;
        while (x != null && x != root)
        {
            p = x.name + "/" + p;
            x = x.parent;
        }
        return p;
    }
}
#endif
