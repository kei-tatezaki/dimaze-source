using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 渦の本体になる<b>竜巻</b>の面を手続きで作る。手元から前方へ伸びる回転体。
///
/// <b>なぜ漏斗（平たい面）をやめたのか。</b>
/// 漏斗は縁が平らなので、<b>真横から見ると厚みゼロの線</b>になって消える。
/// どれだけ透け方を調整しても、面が視線と平行になった瞬間に画面から居なくなる ――
/// 「横から見ると透明になる」の正体はこれで、パラメータでは直せない。
///
/// 竜巻は軸方向に長さを持つので、どの角度から見ても形が残る。
/// 正面から見れば口が開いた渦、横から見れば手から伸びる漏斗雲。
/// しかも「手から出ている」という出どころが、形そのもので説明される。
///
/// <b>形。</b>根元（手元）は細く、口へ向かって開く回転体。
/// 両端は塞がない ―― 塞いだ瞬間に「底のある器」になって穴でなくなる。
/// 開いているので、手前の壁越しに向こう側の壁が見える。
///
/// <b>ローカル空間の約束（<see cref="DrainHoleMesh"/> と同じ）。</b>
/// X / Y は −0.5〜+0.5、Z も −0.5〜+0.5 の単位の箱。
/// Z は<b>根元が手前 (−0.5)、口が奥 (+0.5)</b>。
/// <c>SyncVisual</c> が Z を「手から口までの距離」に伸ばすので、
/// そのまま手から前方へ伸びる竜巻になる。
///
/// UV の約束:
/// <list type="bullet">
/// <item>uv0.x = 軸に沿った位置（0=根元・手元 / 1=口）。<c>_Open</c> はこれで切るので、
///       伸びる方向が「手から前へ」になる</item>
/// <item>uv0.y = 円周方向（0..1）</item>
/// </list>
/// </summary>
public static class DrainHoleTornadoMesh
{
    /// <summary>
    /// 竜巻の面を作る。呼び出し側が <see cref="Object.Destroy(Object)"/> する責任を持つ。
    /// </summary>
    /// <param name="segments">円周方向の分割数。少ないと多角形の筒に見える。</param>
    /// <param name="rings">軸方向の分割数。少ないと開き方が段になる。</param>
    /// <param name="rootRadius">根元（手元）の半径。0.5 が箱の縁。</param>
    /// <param name="flarePower">開き方。1 で素直な円錐、大きいほど根元が細長く、口の手前で一気に開く。</param>
    /// <param name="irregularity">輪郭の崩し具合。0 で完全な回転体（整いすぎた円）。</param>
    /// <param name="lobes">円周方向の大きなうねりの数。<b>整数でなければならない</b>（継ぎ目が合わなくなる）。</param>
    /// <param name="seed">崩し方の種。同じ値なら毎回同じ形。</param>
    public static Mesh Create(
        int segments = 96,
        int rings = 40,
        float rootRadius = 0.06f,
        float flarePower = 2.2f,
        float irregularity = 0.22f,
        int lobes = 3,
        int seed = 20260906)
    {
        segments = Mathf.Clamp(segments, 8, 256);
        rings = Mathf.Clamp(rings, 4, 128);
        rootRadius = Mathf.Clamp(rootRadius, 0.005f, 0.45f);
        flarePower = Mathf.Clamp(flarePower, 0.3f, 8f);
        irregularity = Mathf.Clamp01(irregularity);
        lobes = Mathf.Clamp(lobes, 1, 12);

        // 崩しの位相。種から作るので、同じ種なら毎回同じ形になる。
        var rng = new System.Random(seed);
        float p1 = (float)rng.NextDouble() * Mathf.PI * 2f;
        float p2 = (float)rng.NextDouble() * Mathf.PI * 2f;
        float p3 = (float)rng.NextDouble() * Mathf.PI * 2f;

        int cols = segments + 1;      // 継ぎ目の UV を閉じるため 1 列重ねる
        int rowCount = rings + 1;

        var vertices = new List<Vector3>(rowCount * cols);
        var normals = new List<Vector3>(rowCount * cols);
        var uv0 = new List<Vector2>(rowCount * cols);
        var indices = new List<int>(rings * segments * 6);

        for (int i = 0; i < rowCount; i++)
        {
            float t = i / (float)rings;                 // 0=根元 / 1=口
            float baseRadius = RadiusAt(t, rootRadius, flarePower);
            float z = Mathf.Lerp(-0.5f, 0.5f, t);

            const float h = 0.004f;
            float tA = Mathf.Clamp01(t - h);
            float tB = Mathf.Clamp01(t + h);
            float dz = tB - tA;

            for (int j = 0; j < cols; j++)
            {
                float a01 = j / (float)segments;
                float angle = a01 * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);

                float radius = baseRadius * Warp(angle, t, irregularity, lobes, p1, p2, p3);
                vertices.Add(new Vector3(cos * radius, sin * radius, z));

                // 法線は<b>崩したあとの形</b>から取る。崩す前の円錐の法線を使うと、
                // 凹んだ所が出っ張って見える（陰影と形が食い違う）。
                float rA = RadiusAt(tA, rootRadius, flarePower) * Warp(angle, tA, irregularity, lobes, p1, p2, p3);
                float rB = RadiusAt(tB, rootRadius, flarePower) * Warp(angle, tB, irregularity, lobes, p1, p2, p3);
                float dr = rB - rA;

                Vector3 n = new(cos * dz, sin * dz, -dr);
                if (n.sqrMagnitude < 1e-10f)
                    n = new Vector3(cos, sin, 0f);
                normals.Add(n.normalized);

                uv0.Add(new Vector2(t, a01));
            }
        }

        for (int i = 0; i < rings; i++)
        {
            for (int j = 0; j < segments; j++)
            {
                int a = i * cols + j;
                int b = a + cols;

                indices.Add(a);
                indices.Add(b);
                indices.Add(a + 1);

                indices.Add(a + 1);
                indices.Add(b);
                indices.Add(b + 1);
            }
        }

        var mesh = new Mesh { name = "DrainHoleTornado" };
        mesh.indexFormat = vertices.Count > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;

        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv0);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// 軸に沿った位置 <paramref name="t"/>（0=根元 / 1=口）の半径。
    ///
    /// <paramref name="power"/> を上げるほど根元が細長く伸び、口の手前で一気に開く ――
    /// 竜巻の輪郭。1 にすると素直な円錐で、ラッパのように見える。
    /// </summary>
    static float RadiusAt(float t, float rootRadius, float power) =>
        Mathf.Lerp(rootRadius, 0.5f, Mathf.Pow(Mathf.Clamp01(t), power));

    /// <summary>
    /// 半径に掛ける崩しの倍率。<b>完全な回転体をやめるための関数。</b>
    ///
    /// 数式どおりの円錐は、どれだけ質感を作り込んでも「整いすぎている」と読まれる。
    /// 自然物に完全な円は無いので、円であること自体が作り物の記号になる。
    ///
    /// <b>角度の整数倍だけで作る。</b>円周は 0 と 2π が同じ場所なので、
    /// 整数倍でない波を混ぜると継ぎ目で段差が出る（縫い目が1本見える）。
    /// 大きなうねり（lobes 本）＋中くらい＋細かい、の3層。
    ///
    /// <paramref name="t"/> を位相に混ぜてあるので、うねりが軸に沿って
    /// ゆっくりねじれる ―― 同じ断面が積み上がった「押し出し」に見えなくなる。
    /// </summary>
    static float Warp(float angle, float t, float amount, int lobes, float p1, float p2, float p3)
    {
        if (amount <= 0.0001f)
            return 1f;

        // <b>低い周波数を主にする。</b>細かい波を強くすると、荒い丸ではなく
        // ちりめん（布の皺）になって、別種の「作り込みすぎ」に着地する。
        // 手描きの丸が荒く見えるのは、<b>大きく数回ずれている</b>からで、
        // 細かく震えているからではない。
        float big = Mathf.Sin(angle * lobes + p1 + t * 2.1f);
        float mid = Mathf.Sin(angle * (lobes + 2) + p2 - t * 1.4f) * 0.35f;
        float fine = Mathf.Sin(angle * (lobes * 3) + p3 + t * 3.3f) * 0.10f;

        // 端で完全に潰れないよう下限を置く。0 以下になると面が裏返る。
        return Mathf.Max(0.25f, 1f + (big + mid + fine) * amount * 0.45f);
    }
}
