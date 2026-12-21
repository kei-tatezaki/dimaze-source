using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 待機中、心臓から腕を伝って手までへばりつく触手メッシュを手続きで作る。
///
/// <b>なぜモデルに焼き込まないのか。</b>
/// 焼き込むと、触手の形を触るたびにモデルを書き出し直すことになる。
/// ここでは<b>ボーン鎖に沿った螺旋</b>を実行時に生成し、
/// 頂点ごとに元のスケルトンのボーンへウェイトを振って
/// <see cref="SkinnedMeshRenderer"/> に渡す。
/// 腕が曲がれば触手も一緒に曲がる ―― モデル側は一切触らない。
///
/// <b>形。</b>chest → shoulder → upper_arm → forearm → hand を結ぶ曲線を芯にして、
/// その周りを <see cref="Create"/> の本数ぶん、位相をずらした螺旋で巻く。
/// 芯からの距離（＝巻きつく半径）はジョイントごとに変えられるので、
/// 胸では太く広がり、手首では細く締まる。
///
/// <b>ローカル空間の約束。</b>
/// 頂点は<b>ワールド座標のまま</b>吐く。呼び出し側は
/// <c>bindposes[i] = bones[i].worldToLocalMatrix</c> を渡し、
/// <see cref="SkinnedMeshRenderer"/> を持つ GameObject を原点・無回転・等倍に置く。
/// こうすると生成した瞬間のポーズがそのままバインドポーズになるので、
/// 生成時にどんな姿勢でも破綻しない。
///
/// UV の約束（シェーダー <c>DIMAZE/Combat/DrainHole</c> と対。
/// <see cref="DrainHoleMesh"/> と同じ規則にしてあるので、材質を共有できる）:
/// <list type="bullet">
/// <item>uv0.x = 触手に沿った位置（0=胸の根元 / 1=手の先）</item>
/// <item>uv0.y = 断面の周方向（0..1）</item>
/// <item>uv1.x = 1本ごとの乱数 / uv1.y = 通し番号を本数で割った値</item>
/// </list>
/// </summary>
public static class DrainHoleCoilMesh
{
    /// <summary>
    /// 腕に巻きつく触手を作る。呼び出し側が <see cref="Object.Destroy(Object)"/> する責任を持つ。
    /// </summary>
    /// <param name="jointsWorld">胸→手のジョイント位置（ワールド）。2 点以上。</param>
    /// <param name="jointRadii">ジョイントごとの巻きつき半径（m）。<paramref name="jointsWorld"/> と同じ長さ。</param>
    /// <param name="boneWeights">生成した頂点ぶんのウェイト。<paramref name="jointsWorld"/> の添字がボーン番号。</param>
    /// <param name="strands">触手の本数。</param>
    /// <param name="turns">胸から手までに巻く回数。</param>
    /// <param name="strokeWidth">触手そのものの最大の太さ（直径・m）。</param>
    /// <param name="samplesPerSegment">ジョイント間の分割数。少ないとカクつく。</param>
    /// <param name="sides">管の断面の角数。</param>
    /// <param name="seed">1本ごとのばらつきの種。</param>
    public static Mesh Create(
        IReadOnlyList<Vector3> jointsWorld,
        IReadOnlyList<float> jointRadii,
        out BoneWeight[] boneWeights,
        int strands = 3,
        float turns = 2.6f,
        float strokeWidth = 0.045f,
        int samplesPerSegment = 14,
        int sides = 7,
        int seed = 20260905)
    {
        boneWeights = null;

        if (jointsWorld == null || jointsWorld.Count < 2)
            return null;

        strands = Mathf.Clamp(strands, 1, 12);
        sides = Mathf.Clamp(sides, 3, 16);
        samplesPerSegment = Mathf.Clamp(samplesPerSegment, 3, 48);
        turns = Mathf.Clamp(turns, 0.1f, 12f);
        strokeWidth = Mathf.Max(0.002f, strokeWidth);

        // ── 1. 芯を作る ──
        // 直線で繋ぐと肩や肘で折れ、そこだけ触手が角ばる。
        // Catmull-Rom で通すと関節をなめらかに回り込む。
        SampleCenterline(
            jointsWorld, jointRadii, samplesPerSegment,
            out List<Vector3> center, out List<float> wrapRadius,
            out List<int> boneA, out List<float> boneBlend, out List<float> tArc);

        int count = center.Count;
        if (count < 3)
            return null;

        // ── 2. 芯に沿った枠を持ち回る ──
        // 毎回その場で外積から作ると、関節で枠が急回転して螺旋が捻れて潰れる。
        BuildFrames(center, out List<Vector3> tangent, out List<Vector3> normal, out List<Vector3> binormal);

        var random = new System.Random(seed);

        int cols = sides + 1;                    // 継ぎ目の UV を閉じるため 1 列重ねる
        int capacity = strands * count * cols;
        var vertices = new List<Vector3>(capacity);
        var normals = new List<Vector3>(capacity);
        var uv0 = new List<Vector2>(capacity);
        var uv1 = new List<Vector2>(capacity);
        var weights = new List<BoneWeight>(capacity);
        var indices = new List<int>(strands * (count - 1) * sides * 6);

        var spine = new Vector3[count];

        for (int s = 0; s < strands; s++)
        {
            float phase = s / (float)strands * Mathf.PI * 2f;
            float jitter = (float)random.NextDouble();

            // 1本ごとに巻き数と太さを散らす。完全に揃うと機械のコイルに見える。
            float myTurns = turns * Mathf.Lerp(0.9f, 1.1f, jitter);
            float myWidth = strokeWidth * Mathf.Lerp(0.75f, 1.2f, (float)random.NextDouble());

            // 芯の周りを回る螺旋。
            for (int i = 0; i < count; i++)
            {
                float angle = phase + tArc[i] * myTurns * Mathf.PI * 2f;
                Vector3 offset = normal[i] * Mathf.Cos(angle) + binormal[i] * Mathf.Sin(angle);
                spine[i] = center[i] + offset * wrapRadius[i];
            }

            int baseIndex = vertices.Count;
            Vector3 prevRingNormal = Vector3.zero;

            for (int i = 0; i < count; i++)
            {
                Vector3 ahead = spine[Mathf.Min(count - 1, i + 1)];
                Vector3 behind = spine[Mathf.Max(0, i - 1)];
                Vector3 tan = ahead - behind;
                if (tan.sqrMagnitude < 1e-12f)
                    tan = tangent[i];
                tan.Normalize();

                Vector3 nrm;
                if (prevRingNormal == Vector3.zero)
                {
                    nrm = Vector3.Cross(tan, Vector3.up);
                    if (nrm.sqrMagnitude < 1e-8f)
                        nrm = Vector3.Cross(tan, Vector3.right);
                }
                else
                {
                    nrm = prevRingNormal - tan * Vector3.Dot(prevRingNormal, tan);
                    if (nrm.sqrMagnitude < 1e-8f)
                        nrm = Vector3.Cross(tan, Vector3.up);
                }

                nrm.Normalize();
                prevRingNormal = nrm;

                Vector3 bin = Vector3.Cross(tan, nrm).normalized;
                float radius = WidthProfile(tArc[i]) * myWidth * 0.5f;

                var weight = new BoneWeight
                {
                    boneIndex0 = boneA[i],
                    weight0 = 1f - boneBlend[i],
                    boneIndex1 = boneA[i] + 1,
                    weight1 = boneBlend[i],
                };

                for (int k = 0; k < cols; k++)
                {
                    float around = k / (float)sides;
                    float a = around * Mathf.PI * 2f;
                    Vector3 dir = nrm * Mathf.Cos(a) + bin * Mathf.Sin(a);

                    vertices.Add(spine[i] + dir * radius);
                    normals.Add(dir);
                    uv0.Add(new Vector2(tArc[i], around));
                    uv1.Add(new Vector2(jitter, s / (float)strands));
                    weights.Add(weight);
                }
            }

            for (int i = 0; i < count - 1; i++)
            {
                for (int k = 0; k < sides; k++)
                {
                    int a = baseIndex + i * cols + k;
                    int b = a + cols;

                    indices.Add(a);
                    indices.Add(b);
                    indices.Add(a + 1);

                    indices.Add(a + 1);
                    indices.Add(b);
                    indices.Add(b + 1);
                }
            }
        }

        var mesh = new Mesh { name = "DrainHoleArmCoil" };
        mesh.indexFormat = vertices.Count > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;

        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv0);
        mesh.SetUVs(1, uv1);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();

        boneWeights = weights.ToArray();
        return mesh;
    }

    /// <summary>
    /// ジョイント列を滑らかな芯に均す。
    ///
    /// 巻きつき半径・ボーンウェイト・弧長パラメータも同時に持たせる。
    /// 弧長で螺旋の角度を決めるのは、ジョイント間の長さがバラバラだからで、
    /// 添字で割ると短い区間（肩など）だけ巻きが詰まる。
    /// </summary>
    static void SampleCenterline(
        IReadOnlyList<Vector3> joints,
        IReadOnlyList<float> radii,
        int samplesPerSegment,
        out List<Vector3> center,
        out List<float> wrapRadius,
        out List<int> boneA,
        out List<float> boneBlend,
        out List<float> tArc)
    {
        int jointCount = joints.Count;
        int total = (jointCount - 1) * samplesPerSegment + 1;

        center = new List<Vector3>(total);
        wrapRadius = new List<float>(total);
        boneA = new List<int>(total);
        boneBlend = new List<float>(total);
        tArc = new List<float>(total);

        for (int s = 0; s < jointCount - 1; s++)
        {
            Vector3 p0 = joints[Mathf.Max(0, s - 1)];
            Vector3 p1 = joints[s];
            Vector3 p2 = joints[s + 1];
            Vector3 p3 = joints[Mathf.Min(jointCount - 1, s + 2)];

            float r1 = SafeRadius(radii, s);
            float r2 = SafeRadius(radii, s + 1);

            int steps = s == jointCount - 2 ? samplesPerSegment + 1 : samplesPerSegment;
            for (int k = 0; k < steps; k++)
            {
                float u = k / (float)samplesPerSegment;

                center.Add(CatmullRom(p0, p1, p2, p3, u));
                wrapRadius.Add(Mathf.Lerp(r1, r2, u));

                // ウェイトは曲線ではなく<b>区間</b>で決める。
                // ここを曲線で滑らかにすると、関節の外側で皮膚から浮く。
                boneA.Add(s);
                boneBlend.Add(u);
                tArc.Add(0f);       // 下で弧長に入れ替える
            }
        }

        // 弧長を測って 0..1 に正規化する。
        float length = 0f;
        var cumulative = new float[center.Count];
        for (int i = 1; i < center.Count; i++)
        {
            length += Vector3.Distance(center[i - 1], center[i]);
            cumulative[i] = length;
        }

        float inv = length > 1e-5f ? 1f / length : 0f;
        for (int i = 0; i < center.Count; i++)
            tArc[i] = cumulative[i] * inv;
    }

    static float SafeRadius(IReadOnlyList<float> radii, int index)
    {
        if (radii == null || radii.Count == 0)
            return 0.06f;

        return Mathf.Max(0.005f, radii[Mathf.Clamp(index, 0, radii.Count - 1)]);
    }

    /// <summary>芯に沿った平行移動フレーム。前の枠を引き継いで少しずつ回す。</summary>
    static void BuildFrames(
        List<Vector3> center,
        out List<Vector3> tangent,
        out List<Vector3> normal,
        out List<Vector3> binormal)
    {
        int count = center.Count;
        tangent = new List<Vector3>(count);
        normal = new List<Vector3>(count);
        binormal = new List<Vector3>(count);

        Vector3 prev = Vector3.zero;

        for (int i = 0; i < count; i++)
        {
            Vector3 ahead = center[Mathf.Min(count - 1, i + 1)];
            Vector3 behind = center[Mathf.Max(0, i - 1)];
            Vector3 tan = ahead - behind;
            if (tan.sqrMagnitude < 1e-12f)
                tan = Vector3.forward;
            tan.Normalize();

            Vector3 nrm;
            if (prev == Vector3.zero)
            {
                nrm = Vector3.Cross(tan, Vector3.up);
                if (nrm.sqrMagnitude < 1e-8f)
                    nrm = Vector3.Cross(tan, Vector3.right);
            }
            else
            {
                nrm = prev - tan * Vector3.Dot(prev, tan);
                if (nrm.sqrMagnitude < 1e-8f)
                    nrm = Vector3.Cross(tan, Vector3.up);
            }

            nrm.Normalize();
            prev = nrm;

            tangent.Add(tan);
            normal.Add(nrm);
            binormal.Add(Vector3.Cross(tan, nrm).normalized);
        }
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;

        return 0.5f * ((2f * p1)
            + (-p0 + p2) * t
            + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
            + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
    }

    /// <summary>
    /// 太り方。胸側は少し細く始まり、上腕〜前腕で一番太く、手先で抜ける。
    ///
    /// 手先を細く抜くのは、そこが渦になって出ていく口だから。
    /// 太いまま終わると「切断された管」に見える。
    /// </summary>
    static float WidthProfile(float t)
    {
        float rise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.22f, t));
        float fall = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.80f, 1f, t));
        return Mathf.Max(0.12f, Mathf.Lerp(0.45f, 1f, rise) * Mathf.Max(0.2f, fall));
    }
}
