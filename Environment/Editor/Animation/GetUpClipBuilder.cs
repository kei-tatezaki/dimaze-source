#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// ダウンから起き上がるクリップ（hero_getUp.anim）を、既存のクリップの姿勢から作る。
///
/// 2026-11-04 本人「普通にプレイヤーの全てのアニメーションが固い」「ダウンしてから起き上がるモーションはないしね」
/// 今は Knockback Land（hero_groundImpact、あお向けで倒れる）の後、0.1 秒の切り替えでいきなり立ち姿に戻っていた。
///
/// 作り方: キーになる姿勢を既存のクリップから拾い、骨ごとに滑らかな曲線（Catmull-Rom）でつなぐ。
///   K0 あお向け（hero_groundImpact の終わり）
///   K1 片膝をついて手を床につく（wakeUp 4.0 秒）
///   K2 しゃがんだまま押し上げる（wakeUp 4.5 秒）
///   K3 立ち姿（hero_idle 0 秒）
/// K0→K1 は胴が後ろから前へ起き上がる（腹筋で起きる）向きに回る。
/// heroArmature の位置は 0 に固定（wakeUp は 0.82m 後ろにずれる残骸を持っているため）。
/// 時間の配分と緩急は Keys の値で変える。メニュー DIMAZE > Animation > Build Get Up Clip。
/// </summary>
public static class GetUpClipBuilder
{
    const string Dir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";
    const string OutPath = Dir + "hero_getUp.anim";

    struct Key { public string clip; public float at; public float time; }

    // time: 起き上がりクリップ上の時刻（秒）。at: 元のクリップの時刻（秒）
    static readonly Key[] Keys =
    {
        new Key { clip = Dir + "hero_groundImpact  1.anim", at = 1.60f, time = 0.00f },
        new Key { clip = Dir + "wakeUp.anim",                at = 4.00f, time = 0.28f },
        new Key { clip = Dir + "wakeUp.anim",                at = 4.50f, time = 0.44f },
        new Key { clip = Dir + "hero_idle.anim",             at = 0.00f, time = 0.60f },
    };
    const float Fps = 60f;

    [MenuItem("DIMAZE/Animation/Build Get Up Clip")]
    public static void BuildMenu() { Debug.Log(Build()); }

    public static string Build()
    {
        var clips = new AnimationClip[Keys.Length];
        for (int i = 0; i < Keys.Length; i++)
        {
            clips[i] = AssetDatabase.LoadAssetAtPath<AnimationClip>(Keys[i].clip);
            if (clips[i] == null) return "missing clip " + Keys[i].clip;
        }
        var baseBindings = AnimationUtility.GetCurveBindings(clips[0]);

        // 骨ごと・種類ごとにまとめる
        var rotPaths = new HashSet<string>();
        var vecProps = new List<EditorCurveBinding>();
        foreach (var b in baseBindings)
        {
            if (b.type != typeof(Transform)) continue;
            if (b.propertyName.StartsWith("m_LocalRotation")) rotPaths.Add(b.path);
            else vecProps.Add(b);
        }

        float len = Keys[Keys.Length - 1].time;
        int frames = Mathf.RoundToInt(len * Fps);
        var outClip = new AnimationClip { frameRate = Fps, name = "hero_getUp" };

        // 回転: 各キーの四元数を、前のキーと同じ半球にそろえてから Catmull-Rom でつなぐ
        foreach (var path in rotPaths)
        {
            var q = new Quaternion[Keys.Length];
            for (int i = 0; i < Keys.Length; i++)
            {
                q[i] = SampleRot(clips[i], path, Keys[i].at, clips[0], Keys[0].at);
                if (i > 0 && Quaternion.Dot(q[i - 1], q[i]) < 0f) q[i] = new Quaternion(-q[i].x, -q[i].y, -q[i].z, -q[i].w);
            }
            var cx = new AnimationCurve(); var cy = new AnimationCurve(); var cz = new AnimationCurve(); var cw = new AnimationCurve();
            Quaternion prev = q[0];
            for (int f = 0; f <= frames; f++)
            {
                float t = f / Fps;
                Vector4 v = CatmullAt(t, i => new Vector4(q[i].x, q[i].y, q[i].z, q[i].w));
                var qq = new Quaternion(v.x, v.y, v.z, v.w);
                float mag = Mathf.Sqrt(Quaternion.Dot(qq, qq));
                if (mag > 1e-5f) qq = new Quaternion(qq.x / mag, qq.y / mag, qq.z / mag, qq.w / mag);
                if (Quaternion.Dot(prev, qq) < 0f) qq = new Quaternion(-qq.x, -qq.y, -qq.z, -qq.w);
                prev = qq;
                cx.AddKey(new Keyframe(t, qq.x)); cy.AddKey(new Keyframe(t, qq.y)); cz.AddKey(new Keyframe(t, qq.z)); cw.AddKey(new Keyframe(t, qq.w));
            }
            Linearize(cx); Linearize(cy); Linearize(cz); Linearize(cw);
            outClip.SetCurve(path, typeof(Transform), "m_LocalRotation.x", cx);
            outClip.SetCurve(path, typeof(Transform), "m_LocalRotation.y", cy);
            outClip.SetCurve(path, typeof(Transform), "m_LocalRotation.z", cz);
            outClip.SetCurve(path, typeof(Transform), "m_LocalRotation.w", cw);
        }
        // 位置・大きさ: heroArmature の位置は 0 固定、他は同じ曲線でつなぐ
        foreach (var b in vecProps)
        {
            var val = new float[Keys.Length];
            for (int i = 0; i < Keys.Length; i++)
                val[i] = (b.path == "heroArmature" && b.propertyName.StartsWith("m_LocalPosition")) ? 0f : SampleFloat(clips[i], b, Keys[i].at, clips[0], Keys[0].at);
            var c = new AnimationCurve();
            for (int f = 0; f <= frames; f++)
            {
                float t = f / Fps;
                c.AddKey(new Keyframe(t, CatmullAt(t, i => new Vector4(val[i], 0, 0, 0)).x));
            }
            Linearize(c);
            outClip.SetCurve(b.path, typeof(Transform), b.propertyName, c);
        }
        outClip.EnsureQuaternionContinuity();

        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(OutPath);
        if (existing != null) { EditorUtility.CopySerialized(outClip, existing); EditorUtility.SetDirty(existing); }
        else AssetDatabase.CreateAsset(outClip, OutPath);
        AssetDatabase.SaveAssets();
        return "built " + OutPath + " len=" + len + " rotBones=" + rotPaths.Count + " vec=" + vecProps.Count;
    }

    /// <summary>キーの間の時間の進み方（緩急）。各区間はゆっくり始まりゆっくり止まるが、区間の境目では止まらず次へ流れる（Catmull-Rom）。</summary>
    static Vector4 CatmullAt(float t, System.Func<int, Vector4> v)
    {
        int n = Keys.Length;
        int seg = 0;
        while (seg < n - 2 && t > Keys[seg + 1].time) seg++;
        float t0 = Keys[seg].time, t1 = Keys[seg + 1].time;
        float u = Mathf.Clamp01((t - t0) / Mathf.Max(1e-4f, t1 - t0));
        // 最初の区間だけ「ため」を入れる（ゆっくり出て一気に起きる）。最後の区間は止まり際をやわらかく
        if (seg == 0) u = u * u * (3f - 2f * u) * 0.35f + u * u * 0.65f;
        else if (seg == n - 2) u = 1f - (1f - u) * (1f - u);
        Vector4 p0 = v(Mathf.Max(0, seg - 1)), p1 = v(seg), p2 = v(seg + 1), p3 = v(Mathf.Min(n - 1, seg + 2));
        float u2 = u * u, u3 = u2 * u;
        return 0.5f * ((2f * p1) + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 + (-p0 + 3f * p1 - 3f * p2 + p3) * u3);
    }

    static Quaternion SampleRot(AnimationClip clip, string path, float at, AnimationClip fallback, float fallbackAt)
    {
        float x = SampleFloat(clip, path, "m_LocalRotation.x", at, fallback, fallbackAt);
        float y = SampleFloat(clip, path, "m_LocalRotation.y", at, fallback, fallbackAt);
        float z = SampleFloat(clip, path, "m_LocalRotation.z", at, fallback, fallbackAt);
        float w = SampleFloat(clip, path, "m_LocalRotation.w", at, fallback, fallbackAt);
        var q = new Quaternion(x, y, z, w);
        float m = Mathf.Sqrt(Quaternion.Dot(q, q));
        return m > 1e-5f ? new Quaternion(x / m, y / m, z / m, w / m) : Quaternion.identity;
    }

    static float SampleFloat(AnimationClip clip, EditorCurveBinding b, float at, AnimationClip fallback, float fallbackAt)
        => SampleFloat(clip, b.path, b.propertyName, at, fallback, fallbackAt);

    static float SampleFloat(AnimationClip clip, string path, string prop, float at, AnimationClip fallback, float fallbackAt)
    {
        var b = EditorCurveBinding.FloatCurve(path, typeof(Transform), prop);
        var c = AnimationUtility.GetEditorCurve(clip, b);
        if (c != null) return c.Evaluate(at);
        var fc = AnimationUtility.GetEditorCurve(fallback, b);
        return fc != null ? fc.Evaluate(fallbackAt) : 0f;
    }

    static void Linearize(AnimationCurve c)
    {
        for (int i = 0; i < c.length; i++)
        {
            AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.Linear);
            AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.Linear);
        }
    }
}
#endif
