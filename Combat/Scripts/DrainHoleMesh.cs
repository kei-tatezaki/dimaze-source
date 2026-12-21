using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ドレインホールの「触手」メッシュを手続きで作る。
///
/// <b>なぜ漏斗（閉じた面）をやめたのか。</b>
/// 最初は円錐状の面で穴を作っていたが、面である限り<b>手前の面が向こう側を隠す</b>ので、
/// どちらを向けても「回っている円盤」にしか見えなかった。
/// 向きを裏返して口をカメラ側にすれば中は見えるが、今度は
/// <b>口が敵と反対を向く</b>という本末転倒になる（渦は敵の攻撃を飲むためのもの）。
///
/// 面をやめて<b>数本のリボン</b>にすると両方立つ。
/// 隙間から向こう側が見えるので板にならず、口は敵側へ開いたままにできる。
///
/// <b>形。</b>対数らせんに沿った帯を <see cref="Create"/> の本数だけ、
/// 等間隔の位相で配置する。中心では細く、外へ行くほど太くなり、
/// 先端でまた細く抜ける ―― 筆で一息に引いた線の太り方。
///
/// <b>ローカル空間の約束。</b>
/// X / Y は −0.5〜+0.5、Z も −0.5〜+0.5 の「単位の箱」。
/// そのまま <c>localScale</c> を掛ければ判定 Box と一致する。
/// Z は<b>中心が手前 (−)、外側の先端が奥 (+)</b>。
/// 口が敵側へ開き、根元がプレイヤー側に残る形。
///
/// UV の約束（シェーダー <c>DIMAZE/Combat/DrainHole</c> と対）:
/// <list type="bullet">
/// <item>uv0.x = 触手に沿った位置（0=中心の根元 / 1=外側の先端）</item>
/// <item>uv0.y = 幅方向（0..1、0.5 が芯）</item>
/// <item>uv1.x = 触手ごとの乱数（0..1）。1本ずつ濃さと震えを散らす</item>
/// <item>uv1.y = 触手の通し番号を本数で割った値</item>
/// </list>
/// </summary>
public static class DrainHoleMesh
{
    /// <summary>
    /// 触手メッシュを作る。呼び出し側が <see cref="Object.Destroy(Object)"/> する責任を持つ。
    /// </summary>
    /// <param name="tentacles">触手の本数。3〜5 本が墨絵の渦に近い。増やすと竜巻寄りになる。</param>
    /// <param name="segments">1本あたりの分割数。少ないとカクつく。</param>
    /// <param name="turns">中心から先端までに巻く回数。1.0 で一周。</param>
    /// <param name="innerRadius">根元の半径（0.5 が箱の縁）。0 に近いほど中心へ吸い込まれて見える。</param>
    /// <param name="width">帯の最大幅（単位の箱に対する比）。</param>
    /// <param name="depth">奥行きの効き。0 で完全に平ら、1 で箱の Z いっぱいに口が開く。</param>
    /// <param name="seed">1本ごとのばらつきの種。同じ値なら毎回同じ形。</param>
    /// <param name="sides">管の断面の角数。4 で角ばり、8 以上で滑らか。</param>
    /// <param name="curl">口の手前で内側へ巻き戻す量。0 で開いて終わるラッパ、
    /// 上げるほど前方の空間を抱え込む檻になる。</param>
    /// <param name="curlStart">巻き戻しが始まる位置（0..1）。遅いほど先端だけが内へ寄る。</param>
    public static Mesh Create(
        int tentacles = 4,
        int segments = 56,
        float turns = 1.35f,
        float innerRadius = 0.05f,
        float width = 0.17f,
        float depth = 1f,
        int seed = 20260903,
        int sides = 8,
        float curl = 0f,
        float curlStart = 0.6f,
        float widthRootScale = 0.06f,
        float widthPeakAt = 0.78f)
    {
        sides = Mathf.Clamp(sides, 3, 24);
        tentacles = Mathf.Clamp(tentacles, 1, 24);
        segments = Mathf.Clamp(segments, 8, 256);
        turns = Mathf.Clamp(turns, 0.1f, 6f);
        innerRadius = Mathf.Clamp(innerRadius, 0.005f, 0.45f);
        width = Mathf.Clamp(width, 0.01f, 0.5f);
        depth = Mathf.Clamp01(depth);

        var random = new System.Random(seed);

        int perTentacle = (segments + 1) * (sides + 1);
        var vertices = new List<Vector3>(tentacles * perTentacle);
        var normals = new List<Vector3>(vertices.Capacity);
        var uv0 = new List<Vector2>(vertices.Capacity);
        var uv1 = new List<Vector2>(vertices.Capacity);
        var indices = new List<int>(tentacles * segments * sides * 6);

        for (int i = 0; i < tentacles; i++)
        {
            float phase = i / (float)tentacles * Mathf.PI * 2f;
            float jitter = (float)random.NextDouble();

            // 1本ごとに巻き数と太さを少し散らす。完全に揃うと機械の羽根に見える。
            float myTurns = turns * Mathf.Lerp(0.88f, 1.12f, jitter);
            float myWidth = width * Mathf.Lerp(0.7f, 1.25f, (float)random.NextDouble());

            // 触手ごとに奥行きをずらす。全部が同じ面に乗っていると、
            // どれだけ本数を増やしても1枚の板に模様を描いたようにしか見えない。
            float depthPhase = (i / (float)tentacles) - 0.5f;

            // ── 本物の管として押し出す ──
            //
            // 板を十字に組む方式はやめた。あれは「どの角度でも幅が残る」だけで、
            // 面の向きが2つしかないので陰影が段になり、結局は板に見える。
            // 背骨のまわりに輪を回して閉じた管にすると、法線が全周そろって
            // 本物の丸みが出るうえ、<b>前後の触手が互いに隠し合う</b>。
            int rings = segments + 1;
            int cols = sides + 1;          // 継ぎ目の UV を閉じるため1列重ねる
            int baseIndex = vertices.Count;

            // フレームを1周ぶん持ち回る（平行移動フレーム）。
            // 毎回その場で外積から作ると、背骨がねじれる箇所で輪が急回転して
            // 管が捻れて潰れる。前の輪の向きを引き継いで少しずつ回す。
            Vector3 prevNormal = Vector3.zero;

            for (int j = 0; j < rings; j++)
            {
                float t = j / (float)segments;

                Vector3 p = PointOnSpiral(t, phase, myTurns, innerRadius, depth, depthPhase, curl, curlStart);

                float dt = 1f / segments;
                Vector3 ahead = PointOnSpiral(Mathf.Min(1f, t + dt), phase, myTurns, innerRadius, depth, depthPhase, curl, curlStart);
                Vector3 behind = PointOnSpiral(Mathf.Max(0f, t - dt), phase, myTurns, innerRadius, depth, depthPhase, curl, curlStart);
                Vector3 tangent = ahead - behind;
                if (tangent.sqrMagnitude < 1e-10f)
                    tangent = Vector3.right;
                tangent.Normalize();

                Vector3 normal;
                if (prevNormal == Vector3.zero)
                {
                    normal = Vector3.Cross(tangent, Vector3.forward);
                    if (normal.sqrMagnitude < 1e-8f)
                        normal = Vector3.Cross(tangent, Vector3.up);
                }
                else
                {
                    // 前の輪の向きから接線成分を抜いて、ねじれを最小にする。
                    normal = prevNormal - tangent * Vector3.Dot(prevNormal, tangent);
                    if (normal.sqrMagnitude < 1e-8f)
                        normal = Vector3.Cross(tangent, Vector3.up);
                }

                normal.Normalize();
                prevNormal = normal;

                Vector3 binormal = Vector3.Cross(tangent, normal).normalized;
                float radius = WidthProfile(t, widthRootScale, widthPeakAt) * myWidth * 0.5f;

                for (int k = 0; k < cols; k++)
                {
                    float around = k / (float)sides;
                    float angle = around * Mathf.PI * 2f;

                    Vector3 dir = normal * Mathf.Cos(angle) + binormal * Mathf.Sin(angle);

                    vertices.Add(p + dir * radius);
                    normals.Add(dir);                       // 外向き。管の丸みはここで決まる
                    uv0.Add(new Vector2(t, around));
                    uv1.Add(new Vector2(jitter, i / (float)tentacles));
                }
            }

            for (int j = 0; j < segments; j++)
            {
                for (int k = 0; k < sides; k++)
                {
                    int a = baseIndex + j * cols + k;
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

        var mesh = new Mesh { name = "DrainHoleTentacles" };
        mesh.indexFormat = vertices.Count > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;

        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv0);
        mesh.SetUVs(1, uv1);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// 対数らせん上の1点。
    ///
    /// 半径を指数で伸ばすと、中心付近で巻きが詰まり外側で大きく開く ――
    /// 墨で一息に巻いたときの間隔になる。等間隔（アルキメデス）だと蚊取り線香になる。
    /// </summary>
    static Vector3 PointOnSpiral(
        float t, float phase, float turns, float innerRadius, float depth, float depthPhase,
        float curl, float curlStart)
    {
        float r = innerRadius * Mathf.Pow(0.5f / innerRadius, t);
        float angle = phase + t * turns * Mathf.PI * 2f;

        // ── 包み込み ──
        //
        // 半径が単調に開くだけだと、前方へ<b>広がって終わる</b>ラッパになる。
        // 口の手前で内側へ巻き戻すと、腕が前方の空間を抱え込む形になり、
        // 「開いている」ではなく「掴みに行っている」に見える。
        // 先端は z を進めたまま内へ寄るので、爪が前で閉じる檻になる。
        if (curl > 0.0001f && t > curlStart)
        {
            float k = Mathf.InverseLerp(curlStart, 1f, t);
            r *= Mathf.Lerp(1f, 1f - Mathf.Clamp01(curl), Mathf.SmoothStep(0f, 1f, k));
        }

        // 中心が手前 (−0.5)、外側の先端が奥 (+0.5)。口が敵側へ開く。
        float z = Mathf.Lerp(-0.5f, 0.5f, t);

        // 触手ごとに奥行きを上下させて、1枚の面に揃わないようにする。
        // 外側ほど大きく振れるので、先端がばらけて塊に見える。
        z += Mathf.Sin(t * Mathf.PI) * depthPhase * 0.55f;

        return new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, z * depth);
    }

    /// <summary>
    /// 帯の太り方。
    ///
    /// <b>根元から先へ向かって育つ。</b>
    /// 以前は 35% の地点でもう最大の太さに達し、中ほどがいちばん太かった ――
    /// これだと腕が<b>最初から最後まで同じ太さ</b>に見えて、
    /// 「だんだん大きくなる」ではなく「ずっと大きい」になる。
    /// 手元から絞り出されて育っていく形にするには、太さのピークを口の側へ寄せ、
    /// 根元を細く長く保つ必要がある。
    ///
    /// 先端だけは急に抜く。管の端は塞いでいないので、太さが残ったまま終わると
    /// <b>切った筒の口</b>がそのまま見える（払いの先が輪切りになる）。
    /// </summary>
    /// <param name="rootScale">根元の太さ（最大に対する比）。小さいほど手元が細い。</param>
    /// <param name="peakAt">いちばん太くなる位置（0..1）。口の側へ寄せるほど「育つ」。</param>
    static float WidthProfile(float t, float rootScale, float peakAt)
    {
        peakAt = Mathf.Clamp(peakAt, 0.15f, 0.95f);

        // 根元 → ピーク。3乗で立ち上げると、序盤が長く細いまま保たれる。
        float k = Mathf.InverseLerp(0f, peakAt, t);
        float rise = k * k * k;
        float w = Mathf.Lerp(Mathf.Clamp01(rootScale), 1f, rise);

        // ピーク → 先端。ここだけ一気に抜く。
        if (t > peakAt)
        {
            float f = Mathf.InverseLerp(peakAt, 1f, t);
            w *= 1f - Mathf.SmoothStep(0f, 1f, f);
        }

        // 0 にすると三角形が潰れて法線が壊れるので、見えない程度まで絞る。
        return Mathf.Max(0.015f, w);
    }
}
