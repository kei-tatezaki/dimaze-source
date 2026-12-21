#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 爪のダッシュ攻撃「裂爪ラッシュ」のクリップ hero_clawRush.anim を組み立てる。
/// DIMAZE > Animation > Build Claw Rush Clip で作り直せる。時間割は <see cref="ClawRushTimeline"/>。
///
/// ■ 動き（2026-09-23 自分「滑りながらの回転斬り」。ルイージの DA は参考だけ）
///   踏み込みで少し逆へひねって溜める → 両腕を横へ広げ、滑りながら体ごと 2 回転。
///   半回転ごとに左右の爪が交互に正面を通って斬る（4 回）
///   → 回り終わりで正面を向き、両腕を振りかぶって、正面で交差させながら斬り下ろす → 残す → 下ろす
///
/// ■ 作り方
///   下半身は剣のダッシュ突き（hero_attackHitC）の踏み込みと踏ん張り。回転は腰の骨（hips.002）を上軸で回す
///   （脚も一緒に回る＝足を開いたまま独楽のように滑る）。滑る距離は SimpleSwordAttack の clawRushLunge〜。
///   腕は待機の腕（hero_idle。まっすぐで手が開いている）を、上腕の向きだけ回して決める。
///   向きは体（回転後）の (side=その腕の外側, up=上, fwd=体の正面) の成分。
/// </summary>
public static class ClawRushClipBuilder
{
    const string AnimDir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";
    public const string BaseClipPath = AnimDir + "hero_attackHitC.anim";
    public const string IdleClipPath = AnimDir + "hero_idle.anim";
    public const string OutClipPath = AnimDir + "hero_clawRush.anim";
    const string PlayerPrefabPath = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";

    // 回転中の腕（体に対して）: 真横へ広げて少し下げる。前へ出すと左右の爪が等間隔で正面を通らない
    public static Vector3 SpinArm = new Vector3(1f, -0.12f, 0f);
    // 回転の前: 走りの腕 → 横へ広げる
    public static float ArmOpenEnd = 0.12f;

    // 回り終わり（2 回転 = 720°）から交差斬りまで
    public static float FinisherWindupEnd = 0.84f;
    public static float FinisherSwingEnd = 0.95f;
    public static float FinisherHoldEnd = 1.08f;
    public static float RecoverEnd = 1.35f;
    public static Vector3 FinisherHigh = new Vector3(0.55f, 0.75f, 0.2f);  // 外側の上へ振りかぶる
    public static Vector3 FinisherMid = new Vector3(0.05f, 0.05f, 1f);    // 正面
    public static Vector3 FinisherLow = new Vector3(-0.45f, -0.7f, 0.55f); // 内側の下へ抜ける（左右で交差）
    public static Vector3 RestDir = new Vector3(0.18f, -0.97f, 0.1f);

    [MenuItem("DIMAZE/Animation/Build Claw Rush Clip")]
    public static void BuildMenu()
    {
        AnimationClip clip = Build();
        Debug.Log("[ClawRushClipBuilder] " + OutClipPath + " を作り直しました。 len=" + clip.length);
    }

    public static AnimationClip Build()
    {
        var baseClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(BaseClipPath);
        var idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);

        GameObject hero = Object.Instantiate(player.transform.Find("hero_model").gameObject);
        hero.hideFlags = HideFlags.HideAndDontSave;
        hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        try
        {
            return BuildWith(hero, baseClip, idleClip);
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
        public bool right;
    }

    /// <summary>腰の回転（度・体の上軸まわり）。正は「右腕の外側が正面へ来る」向き。</summary>
    public static float SpinYaw(float t)
    {
        float omega = 180f / ClawRushTimeline.HalfTurnSeconds;
        // 最初の正面（右腕）で 90°になるように始点を決める。始点は少し負＝逆へひねって溜める
        float yawAtStart = 90f - omega * (ClawRushTimeline.RakeTimes[0] - ClawRushTimeline.SpinStart);
        float spinEnd = ClawRushTimeline.SpinStart + (720f - yawAtStart) / omega;

        if (t <= ClawRushTimeline.SpinStart)
            return Mathf.Lerp(0f, yawAtStart, Smooth(Inv(0f, ClawRushTimeline.SpinStart, t)));
        if (t <= spinEnd)
            return yawAtStart + omega * (t - ClawRushTimeline.SpinStart);
        return 720f;
    }

    static AnimationClip BuildWith(GameObject hero, AnimationClip baseClip, AnimationClip idleClip)
    {
        var basePaths = new HashSet<string>();
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(baseClip))
            if (b.propertyName == "m_LocalRotation.x")
                basePaths.Add(b.path);

        var bones = new List<Bone>();
        Transform upperR = null, upperL = null, handR = null, handL = null, shoulderR = null, shoulderL = null, hips = null;
        string hipsPath = null;
        foreach (Transform t in hero.GetComponentsInChildren<Transform>(true))
        {
            switch (t.name)
            {
                case "upper_arm.R": upperR = t; break;
                case "upper_arm.L": upperL = t; break;
                case "hand.R": handR = t; break;
                case "hand.L": handL = t; break;
                case "shoulder.R": shoulderR = t; break;
                case "shoulder.L": shoulderL = t; break;
                case "hips.002": hips = t; hipsPath = PathOf(hero.transform, t); break;
            }

            string p = PathOf(hero.transform, t);
            if (!basePaths.Contains(p))
                continue;
            bool r = p.Contains("/shoulder.R");
            bool l = p.Contains("/shoulder.L");
            if (r || l)
                bones.Add(new Bone { path = p, t = t, right = r });
        }

        Quaternion[] idle = SamplePose(hero, idleClip, 0f, bones);
        Vector3 fwd0 = hero.transform.forward;
        Vector3 up = Vector3.up;
        // 右腕の外側（待機の姿勢で肩が真横に並ぶときに一度だけ決める）
        Vector3 sideR0 = SideOf(shoulderR, shoulderL, fwd0, up);
        // 正の回転で右腕の外側が正面へ来る符号
        float sign = Vector3.Dot(Quaternion.AngleAxis(90f, up) * sideR0, fwd0) > 0f ? 1f : -1f;

        float keyFps = 60f;
        float length = ClawRushTimeline.ClipLength;
        int frames = Mathf.RoundToInt(length * keyFps);
        string[] comps = { "x", "y", "z", "w" };

        int n = bones.Count + 1; // 最後は腰
        var keys = new List<Keyframe>[n, 4];
        for (int i = 0; i < n; i++)
            for (int c = 0; c < 4; c++)
                keys[i, c] = new List<Keyframe>();
        var prev = new Quaternion[n];

        for (int f = 0; f <= frames; f++)
        {
            float time = f / keyFps;
            Quaternion[] run = SamplePose(hero, baseClip, Mathf.Min(time, baseClip.length), bones);

            // --- 腰を回す（体ごと回転）
            float yaw = SpinYaw(time) * sign;
            Quaternion spin = Quaternion.AngleAxis(yaw, up);
            if (hips != null)
            {
                // 元の突きは胸が横を向いたり正面へ戻ったりする。その向きを打ち消してから回すので、
                // 胸（肩の並び）の向きがいつも回転の角度どおりになる＝爪が正面を通る時刻が表のとおりになる
                Vector3 curSide = Vector3.ProjectOnPlane(shoulderR.position - shoulderL.position, up);
                float baseYaw = curSide.sqrMagnitude > 1e-6f ? Vector3.SignedAngle(sideR0, curSide, up) : 0f;
                hips.rotation = Quaternion.AngleAxis(yaw - baseYaw, up) * hips.rotation;
            }

            Vector3 fwd = spin * fwd0;
            Vector3 sideR = spin * sideR0;

            // --- 腕の形: 走りの腕 → 待機の腕（まっすぐ・手を開く）
            float shapeW = Smooth(Inv(0f, ArmOpenEnd, time));
            for (int i = 0; i < bones.Count; i++)
                bones[i].t.localRotation = Quaternion.Slerp(run[i], idle[i], shapeW);

            // --- 腕の向き
            Vector3 aimR = ArmAim(time, fwd, up, sideR, true);
            Vector3 aimL = ArmAim(time, fwd, up, -sideR, false);
            AimUpperArm(upperR, handR, aimR, shapeW);
            AimUpperArm(upperL, handL, aimL, shapeW);

            for (int i = 0; i < n; i++)
            {
                Quaternion q = i < bones.Count ? bones[i].t.localRotation
                    : (hips != null ? hips.localRotation : Quaternion.identity);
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
        EditorUtility.CopySerialized(baseClip, outClip);
        outClip.name = "hero_clawRush";

        for (int i = 0; i < n; i++)
        {
            string path = i < bones.Count ? bones[i].path : hipsPath;
            if (path == null)
                continue;
            for (int c = 0; c < 4; c++)
            {
                var curve = new AnimationCurve(keys[i, c].ToArray());
                for (int k = 0; k < curve.length; k++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.Linear);
                }
                AnimationUtility.SetEditorCurve(outClip,
                    EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation." + comps[c]),
                    curve);
            }
        }

        AnimationUtility.SetAnimationEvents(outClip, new AnimationEvent[0]);

        if (isNew)
            AssetDatabase.CreateAsset(outClip, OutClipPath);
        else
            EditorUtility.SetDirty(outClip);
        AssetDatabase.SaveAssets();
        return outClip;
    }

    // ------------------------------------------------------------------ 腕

    static Vector3 ArmAim(float t, Vector3 fwd, Vector3 up, Vector3 side, bool right)
    {
        Vector3 spinArm = Dir(SpinArm, fwd, up, side);
        Vector3 high = Dir(FinisherHigh, fwd, up, side);
        Vector3 mid = Dir(FinisherMid, fwd, up, side);
        Vector3 low = Dir(FinisherLow, fwd, up, side);
        Vector3 rest = Dir(RestDir, fwd, up, side);

        float spinEnd = SpinEndTime();
        if (t <= spinEnd)
            return spinArm;
        if (t <= FinisherWindupEnd)
            return Vector3.Slerp(spinArm, high, Smooth(Inv(spinEnd, FinisherWindupEnd, t)));
        if (t <= FinisherSwingEnd)
        {
            float s = Fast(Inv(FinisherWindupEnd, FinisherSwingEnd, t));
            return s < 0.5f ? Vector3.Slerp(high, mid, s * 2f) : Vector3.Slerp(mid, low, (s - 0.5f) * 2f);
        }
        if (t <= FinisherHoldEnd)
            return low;
        if (t <= RecoverEnd)
            return Vector3.Slerp(low, rest, Smooth(Inv(FinisherHoldEnd, RecoverEnd, t)));
        return rest;
    }

    public static float SpinEndTime()
    {
        float omega = 180f / ClawRushTimeline.HalfTurnSeconds;
        float yawAtStart = 90f - omega * (ClawRushTimeline.RakeTimes[0] - ClawRushTimeline.SpinStart);
        return ClawRushTimeline.SpinStart + (720f - yawAtStart) / omega;
    }

    // ------------------------------------------------------------------ util

    static Vector3 SideOf(Transform shoulderR, Transform shoulderL, Vector3 fwd, Vector3 up)
    {
        Vector3 s = Vector3.ProjectOnPlane(shoulderR.position - shoulderL.position, up);
        s = Vector3.ProjectOnPlane(s, fwd);
        if (s.sqrMagnitude < 1e-6f)
            s = Vector3.Cross(up, fwd);
        return s.normalized;
    }

    static Vector3 Dir(Vector3 local, Vector3 fwd, Vector3 up, Vector3 side) =>
        (side * local.x + up * local.y + fwd * local.z).normalized;

    static void AimUpperArm(Transform upper, Transform hand, Vector3 wantDir, float weight)
    {
        if (upper == null || hand == null || weight <= 0f)
            return;
        Vector3 cur = hand.position - upper.position;
        if (cur.sqrMagnitude < 1e-6f)
            return;
        Quaternion delta = Quaternion.FromToRotation(cur, wantDir);
        upper.rotation = Quaternion.Slerp(upper.rotation, delta * upper.rotation, weight);
    }

    static float Inv(float a, float b, float t) => Mathf.Clamp01((t - a) / Mathf.Max(1e-5f, b - a));
    static float Smooth(float s) => s * s * (3f - 2f * s);

    static float Fast(float s)
    {
        s = Mathf.Clamp01(s);
        return s < 0.5f ? 4f * s * s * s : 1f - Mathf.Pow(-2f * s + 2f, 3f) * 0.5f;
    }

    static Quaternion[] SamplePose(GameObject hero, AnimationClip clip, float time, List<Bone> bones)
    {
        clip.SampleAnimation(hero, time);
        var r = new Quaternion[bones.Count];
        for (int i = 0; i < bones.Count; i++)
            r[i] = bones[i].t.localRotation;
        return r;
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
