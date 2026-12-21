#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 素手（とナックル）用のダッシュ攻撃 hero_dashPunch.anim を組み立てる。
/// DIMAZE > Animation > Build Dash Punch Clip で作り直せる。
///
/// ■ 動き（2026-09-22 自分「右から振りかぶって左下に一気に抜ける感じ」）
///   右腕を右上・後ろへ振りかぶる → 踏み込みと同時に、正面を通って左下へ一気に振り抜く
///   → 振り抜いた形で残る → 腕を下ろす
///   胴も一緒にひねる（振りかぶりで右肩を引き、振り抜きで左へ回り切る）。
///   左腕は振りの釣り合いで後ろへ引く。
///
/// ■ 下半身
/// 剣のダッシュ突き（hero_attackHitC＝DashThrust の中身）をそのまま使う。
/// 踏み込み・滑り・踏ん張りの足さばきが同じなので、当たり判定の窓（正規化 0.16〜0.38 ＝ 0.24〜0.57 秒）や
/// 砂埃のタイミングもそのまま合う。腕が正面を通るのは約 0.25 秒（窓の頭）。
///
/// ■ 作り方
/// 剣の突きは胸が横を向いたまま進むので、元の骨の角度をそのまま写すと腕が横へ出る。
/// 腕の形（伸ばした腕・拳）は素手パンチ hero_punchC の伸び切り、下ろした形は hero_idle から取り、
/// 「肩からどっちへ向けるか」だけ上腕を回して体の正面基準で決め直している。
/// 向きは (side=右腕の外側, up=上, fwd=体の正面) の成分で書く。
/// </summary>
public static class DashPunchClipBuilder
{
    const string AnimDir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";
    public const string BaseClipPath = AnimDir + "hero_attackHitC.anim";
    public const string PunchClipPath = AnimDir + "hero_punchC.anim";
    public const string IdleClipPath = AnimDir + "hero_idle.anim";
    public const string OutClipPath = AnimDir + "hero_dashPunch.anim";
    const string PlayerPrefabPath = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";

    // タイミング（秒。クリップは 1.5 秒、移動へ戻る遷移は 0.93 秒から）
    public static float WindupStart = 0.02f;
    public static float WindupEnd = 0.17f;     // 振りかぶり切る
    public static float SwingEnd = 0.31f;      // 左下へ振り抜き切る
    public static float HoldEnd = 0.58f;       // 振り抜いた形のまま踏ん張る
    public static float RecoverEnd = 0.92f;    // 腕を下ろし切る

    public static float PunchExtendTime = 0.29f;

    // 右腕の向き
    public static Vector3 WindupDir = new Vector3(0.6f, 0.7f, -0.3f);    // 右上・少し後ろ
    public static Vector3 SwingMidDir = new Vector3(0.05f, 0.1f, 1f);    // 正面（ここで当たる）
    public static Vector3 SwingEndDir = new Vector3(-0.6f, -0.85f, 0.25f); // 左下へ抜ける
    public static Vector3 RestDir = new Vector3(0.18f, -0.97f, 0.1f);    // 体の横に下ろす

    // 左腕（外側＝左）
    public static Vector3 LeftPullDir = new Vector3(0.3f, -0.7f, -0.6f);

    // 胴のひねり（度）。正は右肩を後ろへ引く向き
    public static float WindupTwist = 28f;
    public static float SwingTwist = -32f;

    [MenuItem("DIMAZE/Animation/Build Dash Punch Clip")]
    public static void BuildMenu()
    {
        AnimationClip clip = Build();
        Debug.Log("[DashPunchClipBuilder] " + OutClipPath + " を作り直しました。 len=" + clip.length);
    }

    public static AnimationClip Build()
    {
        var baseClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(BaseClipPath);
        var punchClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(PunchClipPath);
        var idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);

        GameObject hero = Object.Instantiate(player.transform.Find("hero_model").gameObject);
        hero.hideFlags = HideFlags.HideAndDontSave;
        hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        try
        {
            return BuildWith(hero, baseClip, punchClip, idleClip);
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

    static AnimationClip BuildWith(GameObject hero, AnimationClip baseClip, AnimationClip punchClip, AnimationClip idleClip)
    {
        var basePaths = new HashSet<string>();
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(baseClip))
            if (b.propertyName == "m_LocalRotation.x")
                basePaths.Add(b.path);

        var bones = new List<Bone>();
        Transform upperR = null, upperL = null, handR = null, handL = null, shoulderR = null, shoulderL = null, chest = null;
        string chestPath = null;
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
                case "chest": chest = t; chestPath = PathOf(hero.transform, t); break;
            }

            string p = PathOf(hero.transform, t);
            if (!basePaths.Contains(p))
                continue;
            bool r = p.Contains("/shoulder.R");
            bool l = p.Contains("/shoulder.L");
            if (r || l)
                bones.Add(new Bone { path = p, t = t, right = r });
        }

        Quaternion[] extend = SamplePose(hero, punchClip, PunchExtendTime, bones);
        Quaternion[] idle = SamplePose(hero, idleClip, 0f, bones);

        float fps = baseClip.frameRate > 0f ? baseClip.frameRate : 24f;
        int frames = Mathf.RoundToInt(baseClip.length * fps);
        string[] comps = { "x", "y", "z", "w" };

        int n = bones.Count + 1; // 最後の 1 本は胸
        var keys = new List<Keyframe>[n, 4];
        for (int i = 0; i < n; i++)
            for (int c = 0; c < 4; c++)
                keys[i, c] = new List<Keyframe>();
        var prev = new Quaternion[n];

        for (int f = 0; f <= frames; f++)
        {
            float time = f / fps;
            Quaternion[] run = SamplePose(hero, baseClip, time, bones);

            Vector3 fwd = hero.transform.forward;
            Vector3 up = Vector3.up;
            Vector3 sideR = SideOf(shoulderR, shoulderL, fwd, up);

            // --- 胴のひねり（胸をワールドの上軸まわりに回す）
            if (chest != null)
            {
                float twist = Twist(time);
                // 正の角度で右肩が後ろへ行く向きを、その場で決める
                float sign = Vector3.Dot(Quaternion.AngleAxis(10f, up) * sideR, fwd) < 0f ? 1f : -1f;
                chest.rotation = Quaternion.AngleAxis(twist * sign, up) * chest.rotation;
            }

            // --- 腕の形
            for (int i = 0; i < bones.Count; i++)
            {
                bones[i].t.localRotation = bones[i].right
                    ? RightArmShape(time, run[i], idle[i], extend[i])
                    : LeftArmShape(time, run[i], idle[i]);
            }

            // --- 腕の向き（胸を回したあとの肩の位置から）
            sideR = SideOf(shoulderR, shoulderL, fwd, up);
            float wr;
            Vector3 aimR = RightAim(time, fwd, up, sideR, out wr);
            AimUpperArm(upperR, handR, aimR, wr);

            Vector3 pullL = Dir(LeftPullDir, fwd, up, -sideR);
            Vector3 restL = Dir(RestDir, fwd, up, -sideR);
            Vector3 aimL = time <= HoldEnd ? pullL : Vector3.Slerp(pullL, restL, Smooth(Inv(HoldEnd, RecoverEnd, time)));
            AimUpperArm(upperL, handL, aimL, Smooth(Inv(WindupStart, SwingEnd, time)));

            for (int i = 0; i < n; i++)
            {
                Quaternion q = i < bones.Count ? bones[i].t.localRotation
                    : (chest != null ? chest.localRotation : Quaternion.identity);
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
        outClip.name = "hero_dashPunch";

        for (int i = 0; i < n; i++)
        {
            string path = i < bones.Count ? bones[i].path : chestPath;
            if (path == null)
                continue;
            for (int c = 0; c < 4; c++)
            {
                var curve = new AnimationCurve(keys[i, c].ToArray());
                for (int k = 0; k < curve.length; k++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(curve, k, AnimationUtility.TangentMode.ClampedAuto);
                    AnimationUtility.SetKeyRightTangentMode(curve, k, AnimationUtility.TangentMode.ClampedAuto);
                }
                AnimationUtility.SetEditorCurve(outClip,
                    EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalRotation." + comps[c]),
                    curve);
            }
        }

        AnimationUtility.SetAnimationEvents(outClip, AnimationUtility.GetAnimationEvents(baseClip));

        if (isNew)
            AssetDatabase.CreateAsset(outClip, OutClipPath);
        else
            EditorUtility.SetDirty(outClip);
        AssetDatabase.SaveAssets();
        return outClip;
    }

    // ------------------------------------------------------------------ 胴

    static float Twist(float t)
    {
        if (t <= WindupStart)
            return 0f;
        if (t <= WindupEnd)
            return Mathf.Lerp(0f, WindupTwist, Smooth(Inv(WindupStart, WindupEnd, t)));
        if (t <= SwingEnd)
            return Mathf.Lerp(WindupTwist, SwingTwist, SwingEase(Inv(WindupEnd, SwingEnd, t)));
        if (t <= HoldEnd)
            return SwingTwist;
        if (t <= RecoverEnd)
            return Mathf.Lerp(SwingTwist, 0f, Smooth(Inv(HoldEnd, RecoverEnd, t)));
        return 0f;
    }

    // ------------------------------------------------------------------ 右腕

    static Quaternion RightArmShape(float t, Quaternion run, Quaternion idle, Quaternion extend)
    {
        if (t <= WindupStart)
            return run;
        if (t <= WindupEnd)
            return Quaternion.Slerp(run, extend, Smooth(Inv(WindupStart, WindupEnd, t)));
        if (t <= HoldEnd)
            return extend;
        if (t <= RecoverEnd)
            return Quaternion.Slerp(extend, idle, Smooth(Inv(HoldEnd, RecoverEnd, t)));
        return idle;
    }

    static Vector3 RightAim(float t, Vector3 fwd, Vector3 up, Vector3 side, out float weight)
    {
        Vector3 windup = Dir(WindupDir, fwd, up, side);
        Vector3 mid = Dir(SwingMidDir, fwd, up, side);
        Vector3 end = Dir(SwingEndDir, fwd, up, side);
        Vector3 rest = Dir(RestDir, fwd, up, side);

        weight = 1f;
        if (t <= WindupStart) { weight = 0f; return windup; }
        if (t <= WindupEnd) { weight = Smooth(Inv(WindupStart, WindupEnd, t)); return windup; }
        if (t <= SwingEnd)
        {
            // 振りかぶり → 正面 → 左下 を一続きの弧で。はじめ溜めて、一気に加速して抜ける
            float s = SwingEase(Inv(WindupEnd, SwingEnd, t));
            return s < 0.5f
                ? Vector3.Slerp(windup, mid, s * 2f)
                : Vector3.Slerp(mid, end, (s - 0.5f) * 2f);
        }
        if (t <= HoldEnd)
            return end;
        if (t <= RecoverEnd)
            return Vector3.Slerp(end, rest, Smooth(Inv(HoldEnd, RecoverEnd, t)));
        return rest;
    }

    // ------------------------------------------------------------------ 左腕

    static Quaternion LeftArmShape(float t, Quaternion run, Quaternion idle)
    {
        if (t <= WindupStart)
            return run;
        if (t <= SwingEnd)
            return Quaternion.Slerp(run, idle, Smooth(Inv(WindupStart, SwingEnd, t)));
        return idle;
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

    /// <summary>振りの速さ。頭は少し溜め、真ん中で一番速く、最後はすっと止まる。</summary>
    static float SwingEase(float s)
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
