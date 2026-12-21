using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 剣モーションの作り直し（Claude 2026-10-25）。元のクリップは触らず、新しいクリップ（*_B.anim）を作る。
///
/// 元のモーションは腕だけで振っていて、振りかぶり（溜め）がほぼ無く、胴が動かない。
/// ここで次を足す:
/// ・溜め: 振り始めの姿勢を、振る向きと逆へもう一段深くする（Slerp の外挿）＋一瞬止める
/// ・振り: 元の振りを短い時間に詰めて速くする
/// ・インパクト: 振り抜いた形で少し止める
/// ・戻り: 元の後半をゆっくり流す
/// ・胴: 溜めで振りと逆へ捻り、振りで一気に捻り戻す（spine 6 割 / chest 4 割）。前傾も同じ流れで
/// 腰（torsoControl）は動かさない（動かすと足ごと沈んで地面にめり込む。ActionFeel 設計書 §13）。
/// </summary>
public static class SwordMotionRemake
{
    public struct Seg
    {
        public int frames;          // この区間の新しいコマ数
        public float srcA, srcB;    // 元クリップのどのコマからどのコマまでを流すか
        public float exA, exB;      // 溜めの深さ（0=元のまま。0.4 で振り始めの姿勢を 4 割深く）
        public float twA, twB;      // 胴の捻り（-1〜1。1 = twistDeg だけ振る向きへ）
        public float lnA, lnB;      // 前傾（-1〜1。1 = leanDeg だけ前へ）
        public int ease;            // 0=直線 1=出だし速く(ease out) 2=後ろ速く(ease in) 3=両端ゆっくり
        public Seg(int f, float sa, float sb, float ea, float eb, float ta, float tb, float la, float lb, int e)
        { frames = f; srcA = sa; srcB = sb; exA = ea; exB = eb; twA = ta; twB = tb; lnA = la; lnB = lb; ease = e; }
    }

    static string Dir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/Sword/";
    const string SwordDir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/Sword/";
    const string AnimDir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";

    /// <summary>素手・ナックルの 3 段（2026-10-25）。1・2 段目は 2 コマ引いて 3 コマで突く。3 段目は溜めを 4 コマに詰めて 3 コマで打つ。</summary>
    public static string BuildPunchSet()
    {
        Dir = AnimDir;
        try
        {
            string r = "";
            r += BuildPullBack("hero_punchA", "hero_punchA_v2", 2f, 12f, 6f, new[]
            {
                new Seg(2, 0f, 0f,   0f, 0.8f,  0f, -0.8f,  0f, -0.4f, 1),
                new Seg(3, 0f, 4f,   0.8f, 0f, -0.8f, 0.9f, -0.4f, 1f, 2),
                new Seg(2, 4f, 4.3f, 0f, 0f,    0.9f, 1f,    1f, 1f, 0),
                new Seg(5, 4.3f, 13f, 0f, 0f,   1f, 0f,      1f, 0f, 13),
            }) + "\n";
            r += BuildPullBack("hero_punchB", "hero_punchB_v2", 1.5f, 12f, 6f, new[]
            {
                new Seg(2, 0f, 0f,   0f, 0.8f,  0f, -0.8f,  0f, -0.4f, 1),
                new Seg(3, 0f, 3.5f, 0.8f, 0f, -0.8f, 0.9f, -0.4f, 1f, 2),
                new Seg(2, 3.5f, 3.8f, 0f, 0f,  0.9f, 1f,    1f, 1f, 0),
                new Seg(5, 3.8f, 13f, 0f, 0f,   1f, 0f,      1f, 0f, 13),
            }) + "\n";
            r += Build("hero_punch_combo_3", "hero_punch_combo_3_v2", 12f, 0f, 0f, new[]
            {
                new Seg(2, 0f, 2.5f,   0f, 0f, 0f, 0f, 0f, 0f, 0),
                new Seg(3, 2.5f, 10f,  0f, 0f, 0f, 0f, 0f, 0f, 1),
                new Seg(3, 10f, 14f,   0f, 0f, 0f, 0f, 0f, 0f, 2),
                new Seg(2, 14f, 14.5f, 0f, 0f, 0f, 0f, 0f, 0f, 1),
                new Seg(5, 14.5f, 19f, 0f, 0f, 0f, 0f, 0f, 0f, 13),
            });
            AssetDatabase.SaveAssets();
            return r;
        }
        finally { Dir = SwordDir; }
    }

    public static string BuildAll()
    {
        string r = "";
        // 1 段目: 横薙ぎ。元の振りは 1〜6 コマ
        r += Build("hero_sword_slash1", "hero_sword_slash1_B", 6f, 24f, 12f, new[]
        {
            new Seg(5, 0f, 0f,   0f, 0.45f,  0f, -1f,    0f, -0.4f, 1),   // 溜め
            new Seg(1, 0f, 0.5f, 0.45f, 0.45f, -1f, -1f, -0.4f, -0.4f, 0), // 一瞬止める
            new Seg(3, 0.5f, 6f, 0.45f, 0f, -1f, 0.85f,  -0.4f, 1f, 2),   // 振り（後ろほど速い）
            new Seg(2, 6f, 7f,   0f, 0f,    0.85f, 1f,   1f, 1f, 0),      // インパクト
            new Seg(8, 7f, 15f,  0f, 0f,    1f, 0f,      1f, 0f, 3),      // 戻り
        }) + "\n";
        // 2 段目: 返しの横薙ぎ
        r += Build("hero_sword_slash2", "hero_sword_slash2_B", 6f, 26f, 12f, new[]
        {
            new Seg(4, 0f, 0f,   0f, 0.4f,  0f, -1f,    0f, -0.3f, 1),
            new Seg(1, 0f, 0.5f, 0.4f, 0.4f, -1f, -1f,  -0.3f, -0.3f, 0),
            new Seg(3, 0.5f, 6f, 0.4f, 0f,  -1f, 0.85f, -0.3f, 1f, 2),
            new Seg(2, 6f, 7f,   0f, 0f,    0.85f, 1f,   1f, 1f, 0),
            new Seg(8, 7f, 15f,  0f, 0f,    1f, 0f,      1f, 0f, 3),
        }) + "\n";
        // 3 段目: 振りかぶって振り下ろす。元の振りかぶりは 0〜11、振り下ろしは 11〜15
        r += Build("hero_sword_jumpSlash", "hero_sword_jumpSlash_B", 15f, 18f, 18f, new[]
        {
            new Seg(9, 0f, 11f,  0f, 0.3f,  0f, -1f,    0f, -0.6f, 1),   // 振りかぶり（少し詰める）
            new Seg(2, 11f, 11.3f, 0.3f, 0.3f, -1f, -1f, -0.6f, -0.6f, 0), // 溜めを止める
            new Seg(3, 11.3f, 15f, 0.3f, 0f, -1f, 0.8f, -0.6f, 1f, 2),   // 振り下ろし
            new Seg(3, 15f, 16f,  0f, 0f,   0.8f, 1f,    1f, 1f, 0),      // インパクト（長め）
            new Seg(6, 16f, 22f,  0f, 0f,   1f, 0f,      1f, 0f, 3),      // 戻り
        });
        AssetDatabase.SaveAssets();
        return r;
    }

    static float Ease(float u, int mode)
    {
        switch (mode)
        {
            case 1: return 1f - (1f - u) * (1f - u);
            case 2: return u * u;
            case 3: return u * u * (3f - 2f * u);
            default: return u;
        }
    }

    /// <summary>
    /// 引きの作り方を変えた版（2026-10-25 研究）。
    /// 「振りの頂点と逆へ外挿」は剣が反対側へ回り込んで失敗したので、
    /// 「振り始めの数コマの動きを、そのまま逆向きに延長」する（同じ弧の上を後ろへ引く）。腕・胴・首だけに掛け、脚は元のまま。
    /// </summary>
    public static string BuildPullBack(string srcName, string dstName, float refFrame, float twistDeg, float leanDeg, Seg[] segs)
    {
        s_refOverride = refFrame;
        s_upperOnly = true;
        try { return Build(srcName, dstName, refFrame, twistDeg, leanDeg, segs); }
        finally { s_refOverride = -1f; s_upperOnly = false; }
    }

    static float s_refOverride = -1f;
    static bool s_upperOnly;

    static bool IsUpper(string path)
    {
        string p = path.ToLowerInvariant();
        int i = p.LastIndexOf('/');
        string leaf = i >= 0 ? p.Substring(i + 1) : p;
        return p.Contains("/spine") && (leaf.Contains("spine") || leaf.Contains("chest") || leaf.Contains("neck") || leaf.Contains("head")
            || leaf.Contains("shoulder") || leaf.Contains("upper_arm") || leaf.Contains("forearm") || leaf.Contains("hand") || p.Contains("hand."));
    }

    public static string BuildPullBackShort()
    {
        // 1 段目・短い版: 2 コマで浅く引く（止めなし）→ 4 コマで振る → 2 コマ残す → 6 コマで戻る（計 14 コマ）
        string r = BuildPullBack("hero_sword_slash1", "hero_sword_slash1_D", 3f, 18f, 8f, new[]
        {
            new Seg(2, 0f, 0f,   0f, 0.8f,  0f, -0.8f,  0f, -0.4f, 1),
            new Seg(4, 0f, 7f,   0.8f, 0f, -0.8f, 0.9f, -0.4f, 1f, 0),
            new Seg(2, 7f, 7.3f, 0f, 0f,    0.9f, 1f,    1f, 1f, 0),
            new Seg(6, 7.3f, 15f, 0f, 0f,   1f, 0f,      1f, 0f, 3),
        });
        AssetDatabase.SaveAssets();
        return r;
    }

    public static string BuildPullBackShortClean()
    {
        // _D と同じ。ただし戻りは元の 7.3→15 を再生せず、姿勢を直接つなぐ（元クリップの「第二の振り」を消す）
        string r = BuildPullBack("hero_sword_slash1", "hero_sword_slash1_E", 3f, 18f, 8f, new[]
        {
            new Seg(2, 0f, 0f,   0f, 0.8f,  0f, -0.8f,  0f, -0.4f, 1),
            new Seg(4, 0f, 7f,   0.8f, 0f, -0.8f, 0.9f, -0.4f, 1f, 0),
            new Seg(2, 7f, 7.3f, 0f, 0f,    0.9f, 1f,    1f, 1f, 0),
            new Seg(6, 7.3f, 15f, 0f, 0f,   1f, 0f,      1f, 0f, 13),
        });
        AssetDatabase.SaveAssets();
        return r;
    }

    public static string BuildJumpRetime()
    {
        // 3 段目: 姿勢は元のまま、時間だけ組み替える。溜め中のじわじわした動きを 4 コマで止め、
        // 振りを「後ろ速く」(加速しながら当たる) 3 コマにし、2 コマで急に止めてから流す（計 18 コマ）
        string r = Build("hero_sword_jumpSlash", "hero_sword_jumpSlash_F", 13f, 0f, 0f, new[]
        {
            new Seg(3, 0f, 3.5f,   0f, 0f, 0f, 0f, 0f, 0f, 1),
            new Seg(4, 3.5f, 11f,  0f, 0f, 0f, 0f, 0f, 0f, 1),
            new Seg(3, 11f, 15f,   0f, 0f, 0f, 0f, 0f, 0f, 2),
            new Seg(2, 15f, 16.5f, 0f, 0f, 0f, 0f, 0f, 0f, 1),
            new Seg(6, 16.5f, 22f, 0f, 0f, 0f, 0f, 0f, 0f, 3),
        });
        AssetDatabase.SaveAssets();
        return r;
    }

    /// <summary>本番用（2026-10-25）。1 段目 = _E、2 段目 = 短い引き版、3 段目 = _F と同じ配分。名前は _v2。</summary>
    public static string BuildFinalSet()
    {
        string r = "";
        r += BuildPullBack("hero_sword_slash1", "hero_sword_slash1_v2", 3f, 18f, 8f, new[]
        {
            new Seg(2, 0f, 0f,   0f, 0.8f,  0f, -0.8f,  0f, -0.4f, 1),
            new Seg(4, 0f, 7f,   0.8f, 0f, -0.8f, 0.9f, -0.4f, 1f, 0),
            new Seg(2, 7f, 7.3f, 0f, 0f,    0.9f, 1f,    1f, 1f, 0),
            new Seg(6, 7.3f, 15f, 0f, 0f,   1f, 0f,      1f, 0f, 13),
        }) + "\n";
        r += BuildPullBack("hero_sword_slash2", "hero_sword_slash2_v2", 2f, 18f, 8f, new[]
        {
            new Seg(2, 0f, 0f,   0f, 0.7f,  0f, -0.8f,  0f, -0.4f, 1),
            new Seg(4, 0f, 6f,   0.7f, 0f, -0.8f, 0.9f, -0.4f, 1f, 0),
            new Seg(2, 6f, 6.4f, 0f, 0f,    0.9f, 1f,    1f, 1f, 0),
            new Seg(6, 6.4f, 15f, 0f, 0f,   1f, 0f,      1f, 0f, 13),
        }) + "\n";
        r += Build("hero_sword_jumpSlash", "hero_sword_jumpSlash_v2", 13f, 0f, 0f, new[]
        {
            new Seg(3, 0f, 3.5f,   0f, 0f, 0f, 0f, 0f, 0f, 1),
            new Seg(4, 3.5f, 11f,  0f, 0f, 0f, 0f, 0f, 0f, 1),
            new Seg(3, 11f, 15f,   0f, 0f, 0f, 0f, 0f, 0f, 2),
            new Seg(2, 15f, 16.5f, 0f, 0f, 0f, 0f, 0f, 0f, 1),
            new Seg(6, 16.5f, 22f, 0f, 0f, 0f, 0f, 0f, 0f, 3),
        });
        AssetDatabase.SaveAssets();
        return r;
    }

    public static string BuildPullBack2()
    {
        // 2 段目（返し）: 振り始め 0→2 コマの動きを逆に延長して引く
        string r = BuildPullBack("hero_sword_slash2", "hero_sword_slash2_C", 2f, 18f, 8f, new[]
        {
            new Seg(3, 0f, 0f,   0f, 1.0f,  0f, -1f,    0f, -0.5f, 1),
            new Seg(1, 0f, 0f,   1.0f, 1.0f, -1f, -1f,  -0.5f, -0.5f, 0),
            new Seg(5, 0f, 6f,   1.0f, 0f,  -1f, 0.9f,  -0.5f, 1f, 0),
            new Seg(2, 6f, 6.4f, 0f, 0f,    0.9f, 1f,    1f, 1f, 0),
            new Seg(8, 6.4f, 15f, 0f, 0f,   1f, 0f,      1f, 0f, 3),
        });
        AssetDatabase.SaveAssets();
        return r;
    }

    public static string BuildPullBackAll()
    {
        string r = "";
        // 1 段目: 振り始め 0→3 コマの動きを逆に延長して 3 コマで引く → 1 コマ止め → 元の 0→7 を 4 コマで振る → 2 コマ残す → 戻り
        r += BuildPullBack("hero_sword_slash1", "hero_sword_slash1_C", 3f, 18f, 8f, new[]
        {
            new Seg(3, 0f, 0f,   0f, 1.0f,  0f, -1f,    0f, -0.5f, 1),
            new Seg(1, 0f, 0f,   1.0f, 1.0f, -1f, -1f,  -0.5f, -0.5f, 0),
            new Seg(5, 0f, 7f,   1.0f, 0f,  -1f, 0.9f,  -0.5f, 1f, 0),
            new Seg(2, 7f, 7.3f, 0f, 0f,    0.9f, 1f,    1f, 1f, 0),
            new Seg(8, 7.3f, 15f, 0f, 0f,   1f, 0f,      1f, 0f, 3),
        });
        AssetDatabase.SaveAssets();
        return r;
    }

    public static string Build(string srcName, string dstName, float peakSrcFrame, float twistDeg, float leanDeg, Seg[] segs)
    {
        var src = AssetDatabase.LoadAssetAtPath<AnimationClip>(Dir + srcName + ".anim");
        if (src == null) return "no src " + srcName;
        float fps = src.frameRate;

        // 新しい時間軸: コマ番号 → (元のコマ, 溜め, 捻り, 前傾)
        var samples = new List<Vector4>();   // x=src frame, y=ex, z=twist, w=lean
        // ease >= 10: 間のコマを再生せず、srcA の姿勢から srcB の姿勢へ直接補間する（x=-1 のとき blend を使う）
        var blends = new List<Vector3>();    // x=srcA, y=srcB, z=u
        samples.Add(new Vector4(segs[0].srcA, segs[0].exA, segs[0].twA, segs[0].lnA));
        blends.Add(new Vector3(-1f, -1f, 0f));
        foreach (var s in segs)
        {
            bool poseBlend = s.ease >= 10;
            for (int i = 1; i <= s.frames; i++)
            {
                float u = Ease(i / (float)s.frames, poseBlend ? s.ease - 10 : s.ease);
                samples.Add(new Vector4(
                    poseBlend ? s.srcA : Mathf.Lerp(s.srcA, s.srcB, u), Mathf.Lerp(s.exA, s.exB, u),
                    Mathf.Lerp(s.twA, s.twB, u), Mathf.Lerp(s.lnA, s.lnB, u)));
                blends.Add(poseBlend ? new Vector3(s.srcA, s.srcB, u) : new Vector3(-1f, -1f, 0f));
            }
        }

        var bindings = AnimationUtility.GetCurveBindings(src);
        var curves = new Dictionary<EditorCurveBinding, AnimationCurve>();
        foreach (var b in bindings) curves[b] = AnimationUtility.GetEditorCurve(src, b);

        // 回転は骨ごとに 4 成分をまとめる
        var rotPaths = new Dictionary<string, EditorCurveBinding[]>();
        foreach (var b in bindings)
        {
            if (b.type != typeof(Transform) || !b.propertyName.StartsWith("m_LocalRotation.")) continue;
            if (!rotPaths.TryGetValue(b.path, out var arr)) rotPaths[b.path] = arr = new EditorCurveBinding[4];
            int idx = "xyzw".IndexOf(b.propertyName[b.propertyName.Length - 1]);
            arr[idx] = b;
        }

        // 胴の骨と、振る向き（右手が左へ流れるなら +）を、モデルに当てて調べる
        var temps = new List<Object>();
        GameObject rig = SwordMotionLab.SpawnRig(temps);
        try
        {
            Transform spine = SwordMotionLab.FindDeep(rig.transform, "spine");
            Transform chest = SwordMotionLab.FindDeep(rig.transform, "chest");
            Transform hand = SwordMotionLab.FindDeep(rig.transform, "hand.R");
            string spinePath = spine != null ? AnimationUtility.CalculateTransformPath(spine, rig.transform) : null;
            string chestPath = chest != null ? AnimationUtility.CalculateTransformPath(chest, rig.transform) : null;

            float swingSign = 1f;
            if (hand != null)
            {
                src.SampleAnimation(rig, 0f);
                Vector3 h0 = hand.position - rig.transform.position;
                src.SampleAnimation(rig, peakSrcFrame / fps);
                Vector3 h1 = hand.position - rig.transform.position;
                // 上から見て反時計回り（左へ）なら +（Unity は左手系: y 成分の符号が逆）
                float cross = h0.x * h1.z - h0.z * h1.x;
                swingSign = cross < 0f ? 1f : -1f;
            }

            int n = samples.Count;
            var outKeys = new Dictionary<EditorCurveBinding, Keyframe[]>();
            foreach (var b in bindings) outKeys[b] = new Keyframe[n];
            var prevQ = new Dictionary<string, Quaternion>();

            for (int f = 0; f < n; f++)
            {
                Vector4 sm = samples[f];
                float t = sm.x / fps;
                float tPeak = peakSrcFrame / fps;
                float time = f / fps;

                // 捻り・前傾の軸は、元の姿勢での親の向きから求める
                src.SampleAnimation(rig, t);
                Quaternion spineParent = spine != null ? spine.parent.rotation : Quaternion.identity;
                Quaternion chestParent = chest != null ? chest.parent.rotation : Quaternion.identity;

                foreach (var b in bindings)
                {
                    if (b.type == typeof(Transform) && b.propertyName.StartsWith("m_LocalRotation.")) continue;
                    float v = curves[b].Evaluate(t);
                    if (blends[f].x >= 0f) v = Mathf.Lerp(curves[b].Evaluate(blends[f].x / fps), curves[b].Evaluate(blends[f].y / fps), blends[f].z);
                    outKeys[b][f] = new Keyframe(time, v);
                }

                foreach (var kv in rotPaths)
                {
                    var arr = kv.Value;
                    if (arr[0].propertyName == null || arr[3].propertyName == null) continue;
                    Quaternion q = Q(curves, arr, t);
                    if (blends[f].x >= 0f) q = Quaternion.Slerp(Q(curves, arr, blends[f].x / fps), Q(curves, arr, blends[f].y / fps), blends[f].z);
                    if (sm.y != 0f && (!s_upperOnly || IsUpper(kv.Key)))
                    {
                        Quaternion qRef = Q(curves, arr, (s_refOverride >= 0f ? s_refOverride : peakSrcFrame) / fps);
                        q = Quaternion.SlerpUnclamped(qRef, q, 1f + sm.y);
                    }
                    if (kv.Key == spinePath || kv.Key == chestPath)
                    {
                        float share = kv.Key == spinePath ? 0.6f : 0.4f;
                        Quaternion parent = kv.Key == spinePath ? spineParent : chestParent;
                        Vector3 upL = Quaternion.Inverse(parent) * Vector3.up;
                        Vector3 rightL = Quaternion.Inverse(parent) * Vector3.right;
                        q = Quaternion.AngleAxis(sm.z * twistDeg * swingSign * share, upL)
                          * Quaternion.AngleAxis(sm.w * leanDeg * share, rightL) * q;
                    }
                    q = Normalize(q);
                    if (prevQ.TryGetValue(kv.Key, out var pq) && Quaternion.Dot(pq, q) < 0f)
                        q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    prevQ[kv.Key] = q;
                    outKeys[arr[0]][f] = new Keyframe(time, q.x);
                    outKeys[arr[1]][f] = new Keyframe(time, q.y);
                    outKeys[arr[2]][f] = new Keyframe(time, q.z);
                    outKeys[arr[3]][f] = new Keyframe(time, q.w);
                }
            }

            var dst = new AnimationClip { frameRate = fps, legacy = false };
            foreach (var b in bindings)
            {
                var c = new AnimationCurve(outKeys[b]);
                for (int i = 0; i < c.length; i++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(c, i, AnimationUtility.TangentMode.Linear);
                    AnimationUtility.SetKeyRightTangentMode(c, i, AnimationUtility.TangentMode.Linear);
                }
                AnimationUtility.SetEditorCurve(dst, b, c);
            }
            var settings = AnimationUtility.GetAnimationClipSettings(src);
            AnimationUtility.SetAnimationClipSettings(dst, settings);

            string path = Dir + dstName + ".anim";
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(dst, existing);
                existing.name = dstName;
                EditorUtility.SetDirty(existing);
            }
            else
            {
                AssetDatabase.CreateAsset(dst, path);
            }
            return dstName + " frames=" + (n - 1) + " len=" + ((n - 1) / fps).ToString("F3") + " swingSign=" + swingSign;
        }
        finally
        {
            foreach (var o in temps) if (o != null) Object.DestroyImmediate(o);
        }
    }

    static Quaternion Q(Dictionary<EditorCurveBinding, AnimationCurve> c, EditorCurveBinding[] a, float t) =>
        Normalize(new Quaternion(c[a[0]].Evaluate(t), c[a[1]].Evaluate(t), c[a[2]].Evaluate(t), c[a[3]].Evaluate(t)));

    static Quaternion Normalize(Quaternion q)
    {
        float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        return m > 1e-6f ? new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : Quaternion.identity;
    }
}
