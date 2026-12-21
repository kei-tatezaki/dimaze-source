#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// ジャンプまわりの動きをコードで作る（2026-11-10 本人「縁を掴む時にモーションないし、投げる時もモーションがないし、ちゃんと持ってもいない」
/// → 選択「縁に手をかけて登る・杭を投げる・杭をちゃんと握る・引っ張られる＋空中ジャンプ」「コードで作る。低クオリティなら既製の動きへ」）。
///
/// 作り方（RushPoseBuilder と同じ）: 待機（hero_idle 0 秒）の姿勢から、骨を主人公の向き（右 X・上 Y・前 Z）で狙って曲げた
/// 「決めの姿勢」をいくつか作り、時刻を付けて .anim に書く（間は Unity の曲線でなめらかにつなぐ）。指も曲げる。
/// メニュー DIMAZE > Animation > Build Jump Action Clips。
/// </summary>
public static class JumpActionClipBuilder
{
    public const string Dir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";
    const string IdlePath = Dir + "hero_idle.anim";
    const string PlayerPrefab = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";
    const string HipPath = "heroArmature/hips.002";

    // ── 骨をまとめて持つ ──────────────
    public sealed class Rig
    {
        public Transform root, pr;
        readonly Dictionary<string, Transform> _b = new Dictionary<string, Transform>();
        public Transform this[string n]
        {
            get
            {
                if (_b.TryGetValue(n, out var t)) return t;
                foreach (var x in root.GetComponentsInChildren<Transform>(true)) if (x.name == n) { _b[n] = x; return x; }
                _b[n] = null; return null;
            }
        }
        public static Vector3 V(float r, float u, float f) => new Vector3(r, u, f);

        /// <summary>骨を「子への向き」が dir（右・上・前）になるよう回す。</summary>
        public void Aim(string bone, string child, Vector3 dir)
        {
            var b = this[bone]; var c = this[child];
            if (b == null || c == null || dir.sqrMagnitude < 1e-6f) return;
            Vector3 cur = c.position - b.position;
            if (cur.sqrMagnitude < 1e-8f) return;
            b.rotation = Quaternion.FromToRotation(cur.normalized, dir.normalized) * b.rotation;
        }
        public void Turn(string bone, Vector3 axis, float deg)
        {
            var b = this[bone]; if (b == null) return;
            b.rotation = Quaternion.AngleAxis(deg, axis.normalized) * b.rotation;
        }
        /// <summary>腕の 2 本骨 IK。手首を target（根からの位置・右上前）へ、肘を pole の向きへ。</summary>
        public void ArmIK(string s, Vector3 target, Vector3 pole)
        {
            TwoBone(this["upper_arm." + s], this["forearm." + s], this["hand." + s], target, pole);
        }
        public void LegIK(string s, Vector3 target, Vector3 pole)
        {
            TwoBone(this["thigh." + s], this["shin." + s], this["foot." + s], target, pole);
        }
        void TwoBone(Transform a0, Transform a1, Transform a2, Vector3 targetLocal, Vector3 pole)
        {
            if (a0 == null || a1 == null || a2 == null) return;
            Vector3 target = root.position + targetLocal;
            Vector3 s = a0.position;
            float la = Vector3.Distance(s, a1.position), lb = Vector3.Distance(a1.position, a2.position);
            Vector3 to = target - s;
            float c = Mathf.Clamp(to.magnitude, Mathf.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
            Vector3 dir = to.normalized;
            float cosA = Mathf.Clamp((la * la + c * c - lb * lb) / (2f * la * c), -1f, 1f);
            Vector3 perp = Vector3.ProjectOnPlane(pole, dir);
            if (perp.sqrMagnitude < 1e-6f) perp = Vector3.ProjectOnPlane(Vector3.up, dir);
            perp.Normalize();
            Vector3 mid = s + (dir * cosA + perp * Mathf.Sqrt(1f - cosA * cosA)) * la;
            Vector3 end = s + dir * c;
            Quaternion r2 = a2.rotation;
            a0.rotation = Quaternion.FromToRotation(a1.position - s, mid - s) * a0.rotation;
            a1.rotation = Quaternion.FromToRotation(a2.position - a1.position, end - a1.position) * a1.rotation;
            a2.rotation = r2;
        }
        /// <summary>手の向き: 指（中指の付け根）を fingers へ、手のひらを palm の側へ。</summary>
        public void Hand(string s, Vector3 fingers, Vector3 palm)
        {
            var h = this["hand." + s]; var mf = this["MF." + s];
            if (h == null || mf == null) return;
            Aim("hand." + s, "MF." + s, fingers);
            Vector3 f = (mf.position - h.position).normalized;
            Vector3 curPalm = PalmNormal(s);
            Vector3 want = Vector3.ProjectOnPlane(palm, f);
            Vector3 cp = Vector3.ProjectOnPlane(curPalm, f);
            if (want.sqrMagnitude > 1e-6f && cp.sqrMagnitude > 1e-6f)
                h.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(cp, want, f), f) * h.rotation;
        }
        /// <summary>手のひらの向き（親指のある側を手のひらとみなす）。</summary>
        public Vector3 PalmNormal(string s)
        {
            var h = this["hand." + s]; var mf = this["MF." + s]; var i = this["IF." + s]; var l = this["LF." + s]; var t = this["T." + s];
            Vector3 f = (mf.position - h.position).normalized;
            Vector3 across = (i.position - l.position).normalized;
            Vector3 n = Vector3.Cross(across, f).normalized;
            Vector3 thumb = (this["TB." + s] != null ? this["TB." + s].position : t.position) - h.position;
            if (Vector3.Dot(n, thumb) < 0f) n = -n;
            return n;
        }
        /// <summary>指を握る（0 開き〜1 拳）。親指は thumb。</summary>
        public void Curl(string s, float amt, float thumb)
        {
            Vector3 palm = PalmNormal(s);
            foreach (string fn in new[] { "IF", "MF", "RF", "LF" })
            {
                string[] j = { fn + "." + s, fn + "B." + s, fn + "C." + s };
                float[] deg = { 75f, 95f, 70f };
                for (int k = 0; k < 2; k++)
                {
                    var b = this[j[k]]; var c = this[j[k + 1]];
                    if (b == null || c == null) continue;
                    Vector3 d = (c.position - b.position).normalized;
                    Vector3 axis = Vector3.Cross(d, palm);
                    if (axis.sqrMagnitude < 1e-6f) continue;
                    b.rotation = Quaternion.AngleAxis(deg[k] * amt, axis.normalized) * b.rotation;
                }
                var last = this[j[2]];
                if (last != null && this[j[1]] != null)
                {
                    Vector3 d = last.forward; // 先の骨は子が無いので親の向きに合わせて曲げる
                    Vector3 pd = (last.position - this[j[1]].position).normalized;
                    Vector3 axis = Vector3.Cross(pd, palm);
                    if (axis.sqrMagnitude > 1e-6f) last.rotation = Quaternion.AngleAxis(deg[2] * amt, axis.normalized) * last.rotation;
                }
            }
            // 親指: 手のひらの上へ倒す
            var t0 = this["T." + s]; var t1 = this["TB." + s]; var t2 = this["TC." + s];
            if (t0 != null && t1 != null)
            {
                Vector3 d = (t1.position - t0.position).normalized;
                Vector3 toward = (this["MFB." + s] != null ? this["MFB." + s].position : this["MF." + s].position) - t0.position;
                Vector3 axis = Vector3.Cross(d, toward);
                if (axis.sqrMagnitude > 1e-6f) t0.rotation = Quaternion.AngleAxis(35f * thumb, axis.normalized) * t0.rotation;
                if (t2 != null)
                {
                    Vector3 d2 = (t2.position - t1.position).normalized;
                    Vector3 ax2 = Vector3.Cross(d2, palm);
                    if (ax2.sqrMagnitude > 1e-6f) t1.rotation = Quaternion.AngleAxis(40f * thumb, ax2.normalized) * t1.rotation;
                }
            }
        }
        public void HipShift(Vector3 d)
        {
            var h = this["hips.002"]; if (h != null) h.position += d;
        }
        /// <summary>頭（首と半々）を水平方向へ向ける。</summary>
        public void LookYaw(float deg)
        {
            Turn("neck", Vector3.up, deg * 0.5f); Turn("head", Vector3.up, deg * 0.5f);
        }
    }

    public struct Key
    {
        public float t;
        public Action<Rig> pose;
        public Key(float t, Action<Rig> pose) { this.t = t; this.pose = pose; }
    }

    // ── 姿勢の部品 ──────────────
    static Vector3 V(float r, float u, float f) => new Vector3(r, u, f);

    /// <summary>杭を右手に構える（槍投げの構え。手は右肩の上・後ろ、杭の先は前）。</summary>
    public static void PoseStakeReady(Rig g)
    {
        g.Turn("chest", Vector3.up, 12f);              // 右肩を少し後ろへ
        g.ArmIK("R", V(0.40f, 1.58f, -0.22f), V(0.7f, -0.3f, -0.7f));   // 手は右肩の上・少し後ろ（頭から離す）、肘は外・下・後ろ
        g.Hand("R", V(-1f, 0.25f, 0f), V(0f, 1f, 0.1f));                   // 手のひらを上に、指は内側へ（人さし指が前＝杭の先が前）
        g.Curl("R", 1f, 1f);
    }

    /// <summary>投げ切り（腕を前の下へ振り抜き、胴を左へひねって前へかぶせる）。</summary>
    static void PoseThrowRelease(Rig g)
    {
        g.Turn("spine", Vector3.up, -14f);
        g.Turn("chest", Vector3.up, -22f);
        g.Turn("chest", Vector3.right, 8f);
        g.ArmIK("R", V(0.10f, 1.30f, 0.62f), V(0.7f, -0.6f, 0.1f));
        g.Hand("R", V(0f, -0.1f, 1f), V(-0.4f, -0.8f, 0.2f));
        g.Curl("R", 0.25f, 0.2f);                        // 放した手
        g.ArmIK("L", V(-0.22f, 1.10f, 0.12f), V(-0.8f, -0.4f, -0.3f));   // 左手は胸へ引く
        g.Curl("L", 0.7f, 0.5f);
        g.HipShift(V(0f, -0.04f, 0.03f));
    }

    static void PoseThrowFollow(Rig g)
    {
        g.Turn("spine", Vector3.up, -18f);
        g.Turn("chest", Vector3.up, -26f);
        g.Turn("chest", Vector3.right, 11f);
        g.ArmIK("R", V(-0.12f, 1.00f, 0.42f), V(0.6f, -0.7f, 0.2f));    // 体の前を横切って左下へ
        g.Hand("R", V(-0.5f, -0.6f, 0.5f), V(-0.5f, 0.2f, -0.6f));
        g.Curl("R", 0.35f, 0.3f);
        g.ArmIK("L", V(-0.30f, 1.00f, -0.05f), V(-0.8f, -0.3f, -0.4f));
        g.Curl("L", 0.7f, 0.5f);
        g.HipShift(V(0f, -0.05f, 0.03f));
    }


    // ── 縁のぼり（0.46 秒。PlayerLedgeMantle: 0〜0.30 秒で縁の高さへ上がり（出だしと終わりがゆっくり）、0.30〜0.46 秒で縁の上へ）──
    // 根（足元）がコードで持ち上がるので、手の位置は「縁の高さ − 上がった分」に置く（縁 1.4m を想定。実際の縁へは実行時に IK で合わせる）
    static void MantleHang(Rig g)   // 両手を縁にかけてぶら下がる
    {
        g.Turn("spine", Vector3.right, 10f);
        g.ArmIK("L", V(-0.22f, 1.80f, 0.34f), V(-0.6f, -0.3f, -0.6f));
        g.ArmIK("R", V(0.22f, 1.80f, 0.34f), V(0.6f, -0.3f, -0.6f));
        g.Hand("L", V(0f, 0.2f, 1f), V(0f, -1f, 0f)); g.Curl("L", 0.6f, 0.4f);
        g.Hand("R", V(0f, 0.2f, 1f), V(0f, -1f, 0f)); g.Curl("R", 0.6f, 0.4f);
        g.LegIK("L", V(-0.10f, 0.05f, -0.05f), V(0f, 0.2f, 1f));
        g.LegIK("R", V(0.10f, 0.12f, 0.10f), V(0f, 0.2f, 1f));
        g.HipShift(V(0f, -0.05f, -0.04f));
    }
    static void MantlePull(Rig g)   // 腕で引き上げる（肘を後ろへ・右膝を上げる）
    {
        g.Turn("spine", Vector3.right, 18f);
        g.Turn("chest", Vector3.right, 10f);
        g.ArmIK("L", V(-0.26f, 1.02f, 0.38f), V(-0.5f, -0.2f, -1f));
        g.ArmIK("R", V(0.26f, 1.02f, 0.38f), V(0.5f, -0.2f, -1f));
        g.Hand("L", V(0f, 0f, 1f), V(0f, -1f, 0f)); g.Curl("L", 0.6f, 0.4f);
        g.Hand("R", V(0f, 0f, 1f), V(0f, -1f, 0f)); g.Curl("R", 0.6f, 0.4f);
        g.HipShift(V(0f, -0.10f, 0.02f));
        g.LegIK("R", V(0.14f, 0.40f, 0.30f), V(0f, 0.3f, 1f));
        g.LegIK("L", V(-0.10f, 0.02f, -0.18f), V(0f, -0.2f, 1f));
    }
    static void MantlePush(Rig g)   // 縁の上で腕を突っ張り、右膝を縁に乗せる
    {
        g.Turn("spine", Vector3.right, 30f);
        g.Turn("chest", Vector3.right, 12f);
        g.HipShift(V(0f, -0.28f, -0.02f));
        g.ArmIK("L", V(-0.26f, 0.24f, 0.36f), V(-0.4f, 0f, -1f));
        g.ArmIK("R", V(0.26f, 0.24f, 0.36f), V(0.4f, 0f, -1f));
        g.Hand("L", V(0f, 0f, 1f), V(0f, -1f, 0f)); g.Curl("L", 0.25f, 0.2f);
        g.Hand("R", V(0f, 0f, 1f), V(0f, -1f, 0f)); g.Curl("R", 0.25f, 0.2f);
        g.LegIK("R", V(0.14f, 0.06f, 0.26f), V(0f, 0.4f, 1f));
        g.LegIK("L", V(-0.10f, -0.05f, -0.30f), V(0f, -0.3f, 1f));
    }
    static void MantleCrouch(Rig g) // 縁の上にしゃがんで乗る
    {
        g.Turn("spine", Vector3.right, 22f);
        g.Turn("chest", Vector3.right, 6f);
        g.HipShift(V(0f, -0.30f, 0f));
        g.LegIK("R", V(0.14f, 0.02f, 0.16f), V(0f, 0.3f, 1f));
        g.LegIK("L", V(-0.12f, 0.02f, -0.10f), V(0f, 0.3f, 1f));
        g.ArmIK("L", V(-0.30f, 0.55f, 0.40f), V(-0.6f, -0.3f, -0.6f));
        g.ArmIK("R", V(0.30f, 0.55f, 0.40f), V(0.6f, -0.3f, -0.6f));
        g.Curl("L", 0.4f, 0.3f); g.Curl("R", 0.4f, 0.3f);
    }
    static void MantleRise(Rig g)   // 立ち上がりかけ（ここから歩き・走りへつなぐ）
    {
        g.Turn("spine", Vector3.right, 8f);
        g.HipShift(V(0f, -0.10f, 0f));
        g.LegIK("R", V(0.12f, 0.02f, 0.10f), V(0f, 0.2f, 1f));
        g.LegIK("L", V(-0.12f, 0.02f, -0.04f), V(0f, 0.2f, 1f));
    }

    // ── 杭に引っ張られる（くり返し）──
    static void PullPose(Rig g, float flutter)
    {
        g.Turn("spine", Vector3.right, 32f);
        g.Turn("chest", Vector3.right, 14f);
        g.Aim("thigh.L", "shin.L", V(-0.10f, -0.85f, -0.35f - flutter));
        g.Aim("shin.L", "foot.L", V(-0.05f, -0.45f, -0.95f));
        g.Aim("thigh.R", "shin.R", V(0.10f, -0.80f, 0.05f + flutter));
        g.Aim("shin.R", "foot.R", V(0.05f, -0.75f, -0.70f));
        g.ArmIK("L", V(-0.25f, 1.55f, 0.75f), V(-0.5f, -0.5f, 0f));   // 左手（スペルイーター）を前へ。実行時に杭へ向け直す
        g.Hand("L", V(0f, 0.2f, 1f), V(0f, 0f, 1f)); g.Curl("L", 0.15f, 0.1f);
        g.ArmIK("R", V(0.35f, 0.85f, -0.40f), V(0.6f, 0f, 0.4f));      // 右手は後ろへ流す
        g.Curl("R", 0.6f, 0.4f);
    }

    // ── 空中ジャンプ（前宙・0.42 秒）──
    static void Tuck(Rig g, float flip, float tuck)
    {
        // 腰を中心に回すと逆さのとき頭が足元まで下がって見えるので、回っている間は腰を持ち上げる
        g.HipShift(V(0f, 0.18f * tuck + 0.42f * Mathf.Sin(flip * 0.5f * Mathf.Deg2Rad), 0f));
        g.Turn("hips.002", Vector3.right, flip);
        // 体を丸める（向きは丸めた体の中で決める＝回す前の向きで書いて、最後に回す…ではなく、回した後の座標で書く）
        Quaternion q = Quaternion.AngleAxis(flip, Vector3.right);
        g.Turn("spine", q * Vector3.right, 25f * tuck);
        g.Turn("chest", q * Vector3.right, 15f * tuck);
        g.Aim("thigh.L", "shin.L", q * Vector3.Slerp(V(-0.1f, -1f, 0.05f), V(-0.12f, 0.35f, 1f), tuck));
        g.Aim("shin.L", "foot.L", q * Vector3.Slerp(V(0f, -1f, -0.1f), V(-0.05f, -1f, -0.15f), tuck));
        g.Aim("thigh.R", "shin.R", q * Vector3.Slerp(V(0.1f, -1f, 0.05f), V(0.12f, 0.35f, 1f), tuck));
        g.Aim("shin.R", "foot.R", q * Vector3.Slerp(V(0f, -1f, -0.1f), V(0.05f, -1f, -0.15f), tuck));
        g.Aim("upper_arm.L", "forearm.L", q * Vector3.Slerp(V(-0.4f, -1f, 0f), V(-0.35f, -0.4f, 1f), tuck));
        g.Aim("forearm.L", "hand.L", q * Vector3.Slerp(V(-0.2f, -1f, 0.2f), V(0.3f, -0.8f, 0.3f), tuck));
        g.Aim("upper_arm.R", "forearm.R", q * Vector3.Slerp(V(0.4f, -1f, 0f), V(0.35f, -0.4f, 1f), tuck));
        g.Aim("forearm.R", "hand.R", q * Vector3.Slerp(V(0.2f, -1f, 0.2f), V(-0.3f, -0.8f, 0.3f), tuck));
        g.Curl("L", 0.7f * tuck, 0.5f * tuck); g.Curl("R", 0.7f * tuck, 0.5f * tuck);
    }

    // ── 書き出し ──────────────

    [MenuItem("DIMAZE/Animation/Build Jump Action Clips")]
    public static void BuildMenu() { Debug.Log(BuildAll()); }

    public static string BuildAll()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(Build("hero_stakeHold", new[]
        {
            new Key(0f, PoseStakeReady),
            new Key(1f, PoseStakeReady),
        }, loop: true)).Append('\n');
        sb.Append(Build("hero_stakeThrow", new[]
        {
            new Key(0f, PoseStakeReady),
            new Key(0.05f, g => { PoseStakeReady(g); g.Turn("chest", Vector3.up, 10f); g.ArmIK("R", V(0.34f, 1.66f, -0.22f), V(0.6f, -0.2f, -0.8f)); }),  // 一瞬さらに引く
            new Key(0.12f, PoseThrowRelease),
            new Key(0.24f, PoseThrowFollow),
            new Key(0.46f, PoseStakeReady),
        }, loop: false)).Append('\n');
        sb.Append(Build("hero_mantle", new[]
        {
            new Key(0f, MantleHang),
            new Key(0.12f, MantlePull),
            new Key(0.22f, MantlePush),
            new Key(0.32f, MantleCrouch),
            new Key(0.46f, MantleRise),
        }, loop: false)).Append('\n');
        sb.Append(Build("hero_stakePull", new[]
        {
            new Key(0f, g => PullPose(g, 0f)),
            new Key(0.25f, g => PullPose(g, 0.12f)),
            new Key(0.5f, g => PullPose(g, 0f)),
        }, loop: true)).Append('\n');
        sb.Append(Build("hero_airJump", new[]
        {
            new Key(0f, g => Tuck(g, 0f, 0.2f)),
            new Key(0.05f, g => Tuck(g, 40f, 0.8f)),
            new Key(0.10f, g => Tuck(g, 110f, 1f)),
            new Key(0.16f, g => Tuck(g, 190f, 1f)),
            new Key(0.22f, g => Tuck(g, 270f, 1f)),
            new Key(0.29f, g => Tuck(g, 340f, 0.6f)),
            new Key(0.42f, g => Tuck(g, 360f, 0.1f)),
        }, loop: false)).Append('\n');
        AssetDatabase.SaveAssets();
        return sb.ToString();
    }

    /// <summary>決めの姿勢を順に作って 1 本のクリップに書く。</summary>
    public static string Build(string name, Key[] keys, bool loop)
    {
        var pf = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
        if (pf == null || idle == null) return "missing prefab/idle";
        var go = (GameObject)UnityEngine.Object.Instantiate(pf);
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var g = MakeRig(go);
            var bindings = AnimationUtility.GetCurveBindings(idle);
            var rotPaths = new List<string>();
            foreach (var b in bindings) if (b.type == typeof(Transform) && b.propertyName == "m_LocalRotation.x") rotPaths.Add(b.path);

            var snaps = new List<Dictionary<string, Quaternion>>();
            var hips = new List<Vector3>();
            foreach (var k in keys)
            {
                idle.SampleAnimation(g.pr.gameObject, 0f);
                g.root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                k.pose(g);
                var d = new Dictionary<string, Quaternion>();
                foreach (var p in rotPaths) { var t = g.pr.Find(p); if (t) d[p] = t.localRotation; }
                snaps.Add(d);
                var h = g.pr.Find(HipPath); hips.Add(h ? h.localPosition : Vector3.zero);
            }

            var clip = new AnimationClip { frameRate = 60f, name = name };
            foreach (var p in rotPaths)
            {
                if (!snaps[0].ContainsKey(p)) continue;
                var cx = new AnimationCurve(); var cy = new AnimationCurve(); var cz = new AnimationCurve(); var cw = new AnimationCurve();
                Quaternion prev = snaps[0][p];
                for (int i = 0; i < keys.Length; i++)
                {
                    Quaternion q = snaps[i][p];
                    if (Quaternion.Dot(prev, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    prev = q;
                    cx.AddKey(keys[i].t, q.x); cy.AddKey(keys[i].t, q.y); cz.AddKey(keys[i].t, q.z); cw.AddKey(keys[i].t, q.w);
                }
                Smooth(cx); Smooth(cy); Smooth(cz); Smooth(cw);
                clip.SetCurve(p, typeof(Transform), "m_LocalRotation.x", cx);
                clip.SetCurve(p, typeof(Transform), "m_LocalRotation.y", cy);
                clip.SetCurve(p, typeof(Transform), "m_LocalRotation.z", cz);
                clip.SetCurve(p, typeof(Transform), "m_LocalRotation.w", cw);
            }
            string[] ax = { "x", "y", "z" };
            for (int c = 0; c < 3; c++)
            {
                var cv = new AnimationCurve();
                for (int i = 0; i < keys.Length; i++) cv.AddKey(keys[i].t, hips[i][c]);
                Smooth(cv);
                clip.SetCurve(HipPath, typeof(Transform), "m_LocalPosition." + ax[c], cv);
            }
            clip.EnsureQuaternionContinuity();
            var st = AnimationUtility.GetAnimationClipSettings(clip);
            st.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, st);
            Save(clip, Dir + name + ".anim");
            return name + " keys=" + keys.Length + " bones=" + snaps[0].Count;
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    public static Rig MakeRig(GameObject go)
    {
        var an = go.GetComponentInChildren<Animator>(true);
        var g = new Rig { root = an != null ? an.transform : go.transform };
        var arm = g["heroArmature"];
        g.pr = arm != null && arm.parent != null ? arm.parent : g.root;
        return g;
    }

    /// <summary>
    /// 握った杭の向き（手の座標）と握る点（手の座標）。構えの姿勢で「手のひらを横切って前を向く軸」を測る。
    /// </summary>
    public static string MeasureGrip()
    {
        var pf = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
        var go = (GameObject)UnityEngine.Object.Instantiate(pf);
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var g = MakeRig(go);
            idle.SampleAnimation(g.pr.gameObject, 0f);
            g.root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            PoseStakeReady(g);
            var h = g["hand.R"];
            Vector3 across = (g["IF.R"].position - g["LF.R"].position).normalized;
            Vector3 tip = Vector3.Dot(across, Vector3.forward) >= 0f ? across : -across;
            Vector3 grip = (g["IFB.R"].position + g["MFB.R"].position + g["RFB.R"].position) / 3f;
            grip = Vector3.Lerp(grip, g["MF.R"].position, 0.4f);
            Vector3 lt = h.InverseTransformDirection(tip), lg = h.InverseTransformPoint(grip);
            return "tipLocal=" + lt.ToString("F4") + " gripLocal=" + lg.ToString("F5") + " handScale=" + h.lossyScale.x.ToString("F3") + " tipWorld=" + tip.ToString("F2");
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    static void Smooth(AnimationCurve c)
    {
        for (int i = 0; i < c.length; i++)
        {
            AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.ClampedAuto);
            AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.ClampedAuto);
        }
    }

    static void Save(AnimationClip clip, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing != null) { EditorUtility.CopySerialized(clip, existing); EditorUtility.SetDirty(existing); }
        else AssetDatabase.CreateAsset(clip, path);
    }


    // ── アニメーターへつなぐ ──────────────
    const string ControllerPath = "Assets/_Project/RogueAI/Characters/Player/Animator/PlayerAnimator.controller";
    const string UpperMaskPath = "Assets/_Project/RogueAI/Characters/Player/Animator/UpperBody_CastMask.mask";
    const string RightArmMaskPath = "Assets/_Project/RogueAI/Characters/Player/Animator/RightArm_StakeMask.mask";

    [MenuItem("DIMAZE/Animation/Wire Jump Action States")]
    public static void WireMenu() { Debug.Log(WireAnimator()); }

    public static string WireAnimator()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(ControllerPath);
        var upper = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperMaskPath);
        if (ctrl == null || upper == null) return "missing controller/mask";
        var sb = new System.Text.StringBuilder();

        // 右腕だけのマスク（上半身のマスクから shoulder.R より下だけ残す）
        var arm = AssetDatabase.LoadAssetAtPath<AvatarMask>(RightArmMaskPath);
        if (arm == null) { arm = new AvatarMask(); AssetDatabase.CreateAsset(arm, RightArmMaskPath); }
        arm.transformCount = upper.transformCount;
        for (int i = 0; i < upper.transformCount; i++)
        {
            string p = upper.GetTransformPath(i);
            arm.SetTransformPath(i, p);
            arm.SetTransformActive(i, p.Contains("shoulder.R"));
        }
        EditorUtility.SetDirty(arm);

        AnimationClip C(string n) => AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + n + ".anim");
        var sm = ctrl.layers[0].stateMachine;
        UnityEditor.Animations.AnimatorState Find(UnityEditor.Animations.AnimatorStateMachine m, string n)
        {
            foreach (var cs in m.states) if (cs.state.name == n) return cs.state;
            return null;
        }
        UnityEditor.Animations.AnimatorState Ensure(UnityEditor.Animations.AnimatorStateMachine m, string n, Motion motion, Vector3 pos)
        {
            var st = Find(m, n);
            if (st == null) { st = m.AddState(n, pos); sb.Append("+state " + n + " "); }
            st.motion = motion;
            st.tag = "JumpAction";
            st.writeDefaultValues = true;
            return st;
        }
        var inAir = Find(sm, "InAir");
        var loco = Find(sm, "Idle Walk Run Blend");
        var mantle = Ensure(sm, "Mantle", C("hero_mantle"), new Vector3(700, 520, 0));
        var airJ = Ensure(sm, "AirJump", C("hero_airJump"), new Vector3(700, 600, 0));
        var pull = Ensure(sm, "StakePull", C("hero_stakePull"), new Vector3(700, 680, 0));
        void Exit(UnityEditor.Animations.AnimatorState from, UnityEditor.Animations.AnimatorState to, float exitTime, float dur)
        {
            foreach (var tr in from.transitions) if (tr.destinationState == to && tr.hasExitTime) return;
            var t = from.AddTransition(to);
            t.hasExitTime = true; t.exitTime = exitTime; t.duration = dur; t.hasFixedDuration = true;
        }
        if (loco != null) Exit(mantle, loco, 0.92f, 0.12f);
        if (inAir != null) Exit(airJ, inAir, 0.9f, 0.1f);
        if (loco != null)
        {
            bool has = false;
            foreach (var tr in airJ.transitions) if (tr.destinationState == loco) has = true;
            if (!has)
            {
                var t = airJ.AddTransition(loco);
                t.hasExitTime = false; t.duration = 0.1f; t.hasFixedDuration = true;
                t.AddCondition(UnityEditor.Animations.AnimatorConditionMode.If, 0f, "Grounded");
            }
        }

        // 上半身の層（右腕で構える／上半身で投げる）。重みはコード（PlayerJumpActionAnim）が決める
        void EnsureLayer(string name, AvatarMask mask, string stateName, string clipName, bool returnToEmpty)
        {
            var layers = ctrl.layers;
            int idx = -1;
            for (int i = 0; i < layers.Length; i++) if (layers[i].name == name) idx = i;
            if (idx < 0)
            {
                ctrl.AddLayer(name);
                layers = ctrl.layers;
                idx = layers.Length - 1;
                sb.Append("+layer " + name + " ");
            }
            var L = layers[idx];
            L.avatarMask = mask; L.defaultWeight = 0f; L.blendingMode = UnityEditor.Animations.AnimatorLayerBlendingMode.Override;
            var lsm = L.stateMachine;
            var empty = Find(lsm, "Empty") ?? lsm.AddState("Empty", new Vector3(300, 0, 0));
            lsm.defaultState = empty;
            var st = Find(lsm, stateName) ?? lsm.AddState(stateName, new Vector3(300, 100, 0));
            st.motion = C(clipName);
            st.writeDefaultValues = true;
            if (returnToEmpty)
            {
                bool has = false;
                foreach (var tr in st.transitions) if (tr.destinationState == empty) has = true;
                if (!has) { var t = st.AddTransition(empty); t.hasExitTime = true; t.exitTime = 0.95f; t.duration = 0.05f; t.hasFixedDuration = true; }
            }
            layers[idx] = L;
            ctrl.layers = layers;
        }
        EnsureLayer("StakeHold", arm, "StakeHold", "hero_stakeHold", false);
        EnsureLayer("StakeThrow", upper, "StakeThrow", "hero_stakeThrow", true);
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        return "wired " + sb;
    }

    // ── 見直し用の絵 ──────────────
    /// <summary>クリップをいくつかの時刻で、横・斜め前から撮って 1 枚に並べる。</summary>
    public static string Review(string clipName, float[] times, string outPng, bool withStake)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + clipName + ".anim");
        var pf = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);
        if (clip == null || pf == null) return "missing";
        var scene = EditorSceneManager.NewPreviewScene();
        GameObject go = null, camGo = null, lightGo = null, stake = null;
        RenderTexture rt = null;
        try
        {
            go = (GameObject)UnityEngine.Object.Instantiate(pf);
            SceneManager_Move(go, scene);
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) if (mb) mb.enabled = false;
            // 同じフレームで何度も撮るので、撮るたびに皮膚を骨へ合わせ直す
            foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) { smr.forceMatrixRecalculationPerRender = true; smr.updateWhenOffscreen = true; }
            foreach (var an0 in go.GetComponentsInChildren<Animator>(true)) an0.enabled = false;
            foreach (var cv in go.GetComponentsInChildren<Canvas>(true)) cv.gameObject.SetActive(false);
            var g = MakeRig(go);
            g.root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            lightGo = new GameObject("L"); SceneManager_Move(lightGo, scene);
            var l = lightGo.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.3f; lightGo.transform.rotation = Quaternion.Euler(40f, -30f, 0f);
            camGo = new GameObject("C"); SceneManager_Move(camGo, scene);
            var cam = camGo.AddComponent<Camera>(); cam.scene = scene; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.32f, 0.34f, 0.38f);
            cam.fieldOfView = 30f; cam.nearClipPlane = 0.05f;
            if (withStake) { stake = BuildMockStake(); SceneManager_Move(stake, scene); }
            const int W = 360, H = 480;
            rt = new RenderTexture(W, H, 24); cam.targetTexture = rt;
            var views = new[] { new Vector3(4.2f, 1.2f, 0f), new Vector3(2.6f, 1.6f, 3.2f) };
            var sheet = new Texture2D(W * times.Length, H * views.Length, TextureFormat.RGB24, false);
            var tmp = new Texture2D(W, H, TextureFormat.RGB24, false);
            for (int vi = 0; vi < views.Length; vi++)
                for (int ti = 0; ti < times.Length; ti++)
                {
                    clip.SampleAnimation(g.pr.gameObject, times[ti]);
                    if (stake != null) PlaceMockStake(stake, g["hand.R"]);
                    Vector3 focus = g["hips"] != null ? g["hips"].position + Vector3.up * 0.25f : Vector3.up;
                    camGo.transform.position = focus + views[vi];
                    camGo.transform.LookAt(focus);
                    cam.Render();
                    RenderTexture.active = rt;
                    tmp.ReadPixels(new Rect(0, 0, W, H), 0, 0); tmp.Apply();
                    sheet.SetPixels(ti * W, (views.Length - 1 - vi) * H, W, H, tmp.GetPixels());
                }
            RenderTexture.active = null;
            System.IO.File.WriteAllBytes(outPng, sheet.EncodeToPNG());
            return "ok " + outPng;
        }
        finally
        {
            if (rt != null) rt.Release();
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    static void SceneManager_Move(GameObject go, UnityEngine.SceneManagement.Scene s) => UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, s);

    // 見直しの絵用の杭（細い円柱 0.9m）
    static GameObject BuildMockStake()
    {
        var s = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        UnityEngine.Object.DestroyImmediate(s.GetComponent<Collider>());
        s.transform.localScale = new Vector3(0.05f, 0.45f, 0.05f);
        var r = s.GetComponent<Renderer>();
        r.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = new Color(0.3f, 0.95f, 1f) };
        return s;
    }

    public static Vector3 GripTipLocal = new Vector3(0f, 0f, 1f);
    public static Vector3 GripPointLocal = Vector3.zero;

    static void PlaceMockStake(GameObject s, Transform hand)
    {
        Vector3 tip = hand.TransformDirection(GripTipLocal).normalized;
        Vector3 grip = hand.TransformPoint(GripPointLocal);
        s.transform.position = grip + tip * 0.1f;
        s.transform.rotation = Quaternion.FromToRotation(Vector3.up, tip);
    }
}
#endif
