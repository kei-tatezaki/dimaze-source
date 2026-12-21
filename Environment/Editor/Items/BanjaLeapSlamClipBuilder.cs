using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// バンジャの長刀の 3 段目（hero_sword_banjaLeapSlam.anim）を、既存のプレイヤークリップ 2 本から組み立てる。
///   hero_sword_jumpSlash      … しゃがみ・跳躍・頭上への振りかぶり
///   hero_downPunchB(ground)   … 剣が床に付いたまま硬直 → 起き上がり
/// 振り下ろしは「振りかぶり（剣先が頭の後ろ）」から「床に付いた構え」への補間。
/// downPunchB の頭（剣を右横に構えた姿勢）を経由すると、剣が左 → 右 → 下と振れるので使わない。
///
/// 区間は実時間（攻撃速度 <see cref="AttackAnimSpeed"/> で割った秒）で決める。
/// 変えたら BanjaBladeFx の takeoffN / apexN / fallN / landN / finisherHitWindow も合わせる（Build の戻り値に出る）。
/// </summary>
public static class BanjaLeapSlamClipBuilder
{
    const string Dir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";
    const string OutPath = Dir + "Sword/hero_sword_banjaLeapSlam.anim";
    const float AttackAnimSpeed = 1.25f; // Item_BanjaBlade.weaponAttackAnimSpeed

    enum Kind { Play, Blend, BlendAccel }

    struct Seg
    {
        public Kind kind;
        public float realSeconds;
        public bool fromJump; public float a0, a1;
        public bool toJump; public float b0;
        public string label;
    }

    [MenuItem("RogueAI/Items/Build Banja Leap Slam Clip")]
    static void BuildMenu() => Debug.Log(Build(true));

    static List<Seg> Segments()
    {
        return new List<Seg>
        {
            new Seg { kind = Kind.Play, realSeconds = 0.18f, fromJump = true, a0 = 0f, a1 = 0f, label = "しゃがみ（モデルは BanjaBladeFx が沈める）" },
            new Seg { kind = Kind.Play, realSeconds = 0.25f, fromJump = true, a0 = 0f, a1 = 0.333f, label = "跳ぶ・振りかぶる" },
            new Seg { kind = Kind.Play, realSeconds = 0.12f, fromJump = true, a0 = 0.333f, a1 = 0.40f, label = "最高点で振りかぶりきる" },
            new Seg { kind = Kind.BlendAccel, realSeconds = 0.10f, fromJump = true, a0 = 0.40f, toJump = false, b0 = 0.125f, label = "振り下ろす（加速）" },
            new Seg { kind = Kind.Play, realSeconds = 0.55f, fromJump = false, a0 = 0.125f, a1 = 0.62f, label = "隙: 剣を床に付けたまま" },
            new Seg { kind = Kind.Play, realSeconds = 0.40f, fromJump = false, a0 = 0.62f, a1 = -1f, label = "起き上がる" },
        };
    }

    /// <summary>クリップを作る。save=false なら保存せず、剣先の軌道だけ調べる。</summary>
    public static string Build(bool save)
    {
        var js = AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + "Sword/hero_sword_jumpSlash.anim");
        var dp = AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + "hero_downPunchB(ground).anim");
        if (js == null || dp == null)
            return "source clip missing";

        List<Seg> segs = Segments();
        float totalReal = 0f;
        foreach (Seg s in segs) totalReal += s.realSeconds;
        float len = totalReal * AttackAnimSpeed;

        var map = new Dictionary<string, EditorCurveBinding>();
        foreach (var b in AnimationUtility.GetCurveBindings(js)) map[b.path + "|" + b.propertyName] = b;
        foreach (var b in AnimationUtility.GetCurveBindings(dp)) map[b.path + "|" + b.propertyName] = b;
        var cjs = new Dictionary<string, AnimationCurve>();
        var cdp = new Dictionary<string, AnimationCurve>();
        foreach (var kv in map)
        {
            AnimationCurve c1 = AnimationUtility.GetEditorCurve(js, kv.Value);
            AnimationCurve c2 = AnimationUtility.GetEditorCurve(dp, kv.Value);
            cjs[kv.Key] = c1 ?? c2;
            cdp[kv.Key] = c2 ?? c1;
        }
        float Ev(bool jump, string key, float t) => (jump ? cjs[key] : cdp[key]).Evaluate(t);

        var rotPaths = new HashSet<string>();
        foreach (var kv in map)
            if (kv.Value.propertyName == "m_LocalRotation.x")
                rotPaths.Add(kv.Value.path);

        int frames = Mathf.CeilToInt(len * 30f) + 1;

        // 振り下ろし区間は右腕を IK で動かす（剣が体の正面の縦の面を通って、頭上から床へ落ちる）
        var rig = new SlamArmRig();
        foreach (Seg s in segs)
            if (s.kind == Kind.BlendAccel)
                rig.Prepare(s.fromJump ? js : dp, s.a0, s.toJump ? js : dp, s.b0);
        var outKeys = new Dictionary<string, Keyframe[]>();
        foreach (string k in map.Keys) outKeys[k] = new Keyframe[frames];
        var prevQ = new Dictionary<string, Quaternion>();

        for (int f = 0; f < frames; f++)
        {
            float ta = Mathf.Min(len, f / 30f);
            float real = ta / AttackAnimSpeed;
            float acc = 0f;
            Seg seg = segs[segs.Count - 1];
            float u = 1f;
            foreach (Seg s in segs)
            {
                if (real <= acc + s.realSeconds + 1e-6f)
                {
                    seg = s;
                    u = s.realSeconds > 0f ? Mathf.Clamp01((real - acc) / s.realSeconds) : 1f;
                    break;
                }
                acc += s.realSeconds;
            }

            float tA, tB = 0f, w = 0f;
            bool blend = seg.kind != Kind.Play;
            if (!blend)
            {
                float a1 = seg.a1 < 0f ? (seg.fromJump ? js.length : dp.length) : seg.a1;
                tA = Mathf.Lerp(seg.a0, a1, u);
            }
            else
            {
                tA = seg.a0;
                tB = seg.b0;
                w = seg.kind == Kind.BlendAccel ? u * u : u * u * (3f - 2f * u);
            }

            var frameVals = new Dictionary<string, float>();
            foreach (var kv in map)
            {
                if (kv.Value.propertyName.StartsWith("m_LocalRotation")) continue;
                float v = Ev(seg.fromJump, kv.Key, tA);
                if (blend) v = Mathf.Lerp(v, Ev(seg.toJump, kv.Key, tB), w);
                outKeys[kv.Key][f] = new Keyframe(ta, v);
                frameVals[kv.Key] = v;
            }
            var frameRots = new Dictionary<string, Quaternion>();
            foreach (string path in rotPaths)
            {
                string kx = path + "|m_LocalRotation.x", ky = path + "|m_LocalRotation.y", kz = path + "|m_LocalRotation.z", kw = path + "|m_LocalRotation.w";
                var q = new Quaternion(Ev(seg.fromJump, kx, tA), Ev(seg.fromJump, ky, tA), Ev(seg.fromJump, kz, tA), Ev(seg.fromJump, kw, tA)).normalized;
                if (blend)
                {
                    var qb = new Quaternion(Ev(seg.toJump, kx, tB), Ev(seg.toJump, ky, tB), Ev(seg.toJump, kz, tB), Ev(seg.toJump, kw, tB)).normalized;
                    q = Quaternion.Slerp(q, qb, w).normalized;
                }
                frameRots[path] = q;
            }

            if (seg.kind == Kind.BlendAccel && rig.Ready)
                rig.Solve(frameVals, frameRots, w);

            foreach (string path in rotPaths)
            {
                string kx = path + "|m_LocalRotation.x", ky = path + "|m_LocalRotation.y", kz = path + "|m_LocalRotation.z", kw = path + "|m_LocalRotation.w";
                Quaternion q = frameRots[path];
                if (prevQ.TryGetValue(path, out Quaternion pq) && Quaternion.Dot(pq, q) < 0f)
                    q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                prevQ[path] = q;
                outKeys[kx][f] = new Keyframe(ta, q.x);
                outKeys[ky][f] = new Keyframe(ta, q.y);
                outKeys[kz][f] = new Keyframe(ta, q.z);
                outKeys[kw][f] = new Keyframe(ta, q.w);
            }
        }

        rig.Dispose();
        var clip = new AnimationClip { name = "hero_sword_banjaLeapSlam", frameRate = 30 };
        foreach (var kv in map)
        {
            var c = new AnimationCurve(outKeys[kv.Key]);
            for (int i = 0; i < c.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.ClampedAuto);
            }
            AnimationUtility.SetEditorCurve(clip, kv.Value, c);
        }
        var st = AnimationUtility.GetAnimationClipSettings(clip);
        st.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(clip, st);

        var sb = new StringBuilder();
        sb.AppendLine(TipPathReport(clip, len));
        float t0 = 0f;
        foreach (Seg s in segs)
        {
            sb.AppendLine($"n {t0 / totalReal:F3}-{(t0 + s.realSeconds) / totalReal:F3}  {s.label}");
            t0 += s.realSeconds;
        }
        sb.AppendLine($"len={len:F2} real={totalReal:F2}");

        if (save)
        {
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(OutPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(clip, existing);
                EditorUtility.SetDirty(existing);
            }
            else
                AssetDatabase.CreateAsset(clip, OutPath);
            AssetDatabase.SaveAssets();
            sb.AppendLine("saved " + OutPath);
        }
        else
            Object.DestroyImmediate(clip);
        return sb.ToString();
    }


    /// <summary>
    /// 振り下ろしの右腕 IK。肩から見た手の位置と剣の向きを、体の縦の面（肩の高さの前後）で角度補間する。
    /// 角度は「頭上の後ろ → 真上 → 前 → 前下」と上を回る向きに決め打ちするので、左右へ振れない。
    /// </summary>
    class SlamArmRig
    {
        const string ArmPath = "heroArmature/hips.002/torsoControl/spine/chest/shoulder.R/upper_arm.R";
        GameObject model;
        Transform upper, fore, hand, blade;
        Dictionary<string, Transform> byPath;
        float r0, r1, phi0, phi1, x0, x1;   // 肩→手（体の座標）
        float th0, th1, bx0, bx1;           // 剣の向き
        public bool Ready { get; private set; }

        public void Prepare(AnimationClip from, float tFrom, AnimationClip to, float tTo)
        {
            var player = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab");
            if (player == null) return;
            model = Object.Instantiate(player.transform.Find("hero_model").gameObject);
            model.hideFlags = HideFlags.HideAndDontSave;
            model.transform.position = Vector3.zero;
            model.transform.rotation = Quaternion.identity;
            upper = model.transform.Find(ArmPath);
            if (upper == null) return;
            fore = upper.Find("forearm.R");
            hand = fore != null ? fore.Find("hand.R") : null;
            if (hand == null) return;
            blade = new GameObject("WP").transform;
            blade.SetParent(hand, false);
            blade.localRotation = Quaternion.Euler(7f, 26f, 273f);
            byPath = new Dictionary<string, Transform>();
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                byPath[AnimationUtility.CalculateTransformPath(t, model.transform)] = t;

            from.SampleAnimation(model, tFrom);
            Measure(out r0, out phi0, out x0, out th0, out bx0);
            to.SampleAnimation(model, tTo);
            Measure(out r1, out phi1, out x1, out th1, out bx1);
            // 上を回る: 角度は後ろ上（大）→ 前下（小）へ単調に減らす
            while (phi1 > phi0) phi1 -= 360f;
            while (th1 > th0) th1 -= 360f;
            Ready = true;
        }

        void Measure(out float r, out float phi, out float x, out float th, out float bx)
        {
            Vector3 rel = model.transform.InverseTransformVector(hand.position - upper.position);
            r = new Vector2(rel.y, rel.z).magnitude;
            phi = Mathf.Atan2(rel.y, rel.z) * Mathf.Rad2Deg;
            x = rel.x;
            Vector3 d = model.transform.InverseTransformDirection(blade.up);
            th = Mathf.Atan2(d.y, d.z) * Mathf.Rad2Deg;
            bx = d.x;
        }

        public void Solve(Dictionary<string, float> vals, Dictionary<string, Quaternion> rots, float w)
        {
            // この瞬間の体の姿勢を置く
            foreach (var kv in rots)
                if (byPath.TryGetValue(kv.Key, out Transform t)) t.localRotation = kv.Value;
            foreach (var kv in vals)
            {
                int bar = kv.Key.IndexOf('|');
                string path = kv.Key.Substring(0, bar), prop = kv.Key.Substring(bar + 1);
                if (!byPath.TryGetValue(path, out Transform t)) continue;
                if (prop.StartsWith("m_LocalPosition"))
                {
                    Vector3 lp = t.localPosition;
                    if (prop.EndsWith(".x")) lp.x = kv.Value; else if (prop.EndsWith(".y")) lp.y = kv.Value; else lp.z = kv.Value;
                    t.localPosition = lp;
                }
            }

            Transform root = model.transform;
            float r = Mathf.Lerp(r0, r1, w);
            float phi = Mathf.Lerp(phi0, phi1, w) * Mathf.Deg2Rad;
            float x = Mathf.Lerp(x0, x1, w);
            Vector3 relT = new Vector3(x, Mathf.Sin(phi) * r, Mathf.Cos(phi) * r);
            Vector3 target = upper.position + root.TransformVector(relT);

            // 2 本の骨の IK（肘はいまの曲がる向きを保つ）
            Vector3 a = upper.position, b = fore.position, c = hand.position;
            float la = (b - a).magnitude, lb = (c - b).magnitude;
            Vector3 toT = target - a;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(la - lb) + 1e-4f, la + lb - 1e-4f);
            Vector3 dir = toT.normalized;
            Vector3 pole = Vector3.ProjectOnPlane(b - a, dir);
            if (pole.sqrMagnitude < 1e-8f) pole = Vector3.ProjectOnPlane(root.TransformDirection(Vector3.down), dir);
            pole.Normalize();
            float cosA = Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f);
            Vector3 elbow = a + dir * (la * cosA) + pole * (la * Mathf.Sqrt(1f - cosA * cosA));
            upper.rotation = Quaternion.FromToRotation(b - a, elbow - a) * upper.rotation;
            fore.rotation = Quaternion.FromToRotation(hand.position - fore.position, (a + dir * d) - fore.position) * fore.rotation;

            // 剣の向き（縦の面で上を回す）
            float th = Mathf.Lerp(th0, th1, w) * Mathf.Deg2Rad;
            Vector3 bd = new Vector3(Mathf.Lerp(bx0, bx1, w), Mathf.Sin(th), Mathf.Cos(th)).normalized;
            hand.rotation = Quaternion.FromToRotation(blade.up, root.TransformDirection(bd)) * hand.rotation;

            rots[ArmPath] = upper.localRotation;
            rots[ArmPath + "/forearm.R"] = fore.localRotation;
            rots[ArmPath + "/forearm.R/hand.R"] = hand.localRotation;
        }

        public void Dispose()
        {
            if (model != null) Object.DestroyImmediate(model);
        }
    }

    /// <summary>剣先（刃 1.4m 先）の軌道をキャラの向き基準で出す。x=右、y=上、z=前。横に振れていないかを見る。</summary>
    static string TipPathReport(AnimationClip clip, float len)
    {
        var player = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab");
        if (player == null) return "";
        var m = Object.Instantiate(player.transform.Find("hero_model").gameObject);
        m.hideFlags = HideFlags.HideAndDontSave;
        m.transform.position = new Vector3(500f, 0f, 0f);
        Transform hand = null;
        foreach (Transform tr in m.GetComponentsInChildren<Transform>())
            if (tr.name == "hand.R") hand = tr;
        var wp = new GameObject("WP").transform;
        wp.SetParent(hand, false);
        wp.localRotation = Quaternion.Euler(7f, 26f, 273f);
        var sb = new StringBuilder();
        float minX = 99f, maxX = -99f;
        for (int i = 0; i <= 50; i++)
        {
            float n = i / 50f;
            clip.SampleAnimation(m, n * len);
            Vector3 l = m.transform.InverseTransformPoint(wp.position + wp.up * 1.4f);
            if (n >= 0.25f && n <= 0.45f)
            {
                sb.AppendLine($"{n:F2} tip x={l.x:F2} y={l.y:F2} z={l.z:F2}");
                minX = Mathf.Min(minX, l.x);
                maxX = Mathf.Max(maxX, l.x);
            }
        }
        Object.DestroyImmediate(m);
        sb.AppendLine($"slam tip x range {minX:F2}..{maxX:F2}");
        return sb.ToString();
    }
}
