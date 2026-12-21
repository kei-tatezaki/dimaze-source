using UnityEngine;

/// <summary>
/// 進化したスペルイーターの「足した口」（つぼみ 2〜4）の形と動きのばらつき（2026-11-15 夜）。
///
/// 本人 11-15 01:47「進化したスペルイーターが規則的すぎるから、もっと自然な感じにして欲しい」。
/// 前は 2 つ目からの口が、首の根元から水平な扇（+20°・-20°・+40°）にぴったり並び、
/// 同じ長さ・同じ大きさ・同じ時間で伸び縮みしていた（作り物の扇風機のように見える）。
///
/// 今は口ごとに「生まれた順の個性」を持たせる:
///   ・向き: 左右の角度をずらし、上下にも振る（上を向く口・少しうつむく口）。ゆっくり首を振るように漂う
///   ・長さと大きさ: 後から生えた口ほど短く小さい（若いつぼみ）。息をするように少し伸び縮みする
///   ・時間: 1 つ目の口より少し遅れて伸び、待っている間の揺れも口ごとに速さと拍がずれる
///   ・生える所: 手首の少し後ろ・横から、口ごとに違う所から
/// 本物の口（<see cref="SpellEaterVisual"/>）と枝の画面の「今の姿」（<see cref="SpellEaterTreePreview"/>）の両方が使う。
/// 戻す: <see cref="Natural"/> = false（前の扇の形）。
/// </summary>
public static class SpellEaterExtraMouths
{
    public static bool Natural = true;

    // 口 1〜3（0 は本物の口なので使わない）
    static readonly float[] Yaw = { 0f, 26f, -18f, 47f };
    static readonly float[] Pitch = { 0f, 13f, -7f, 27f };
    static readonly float[] LenK = { 1f, 0.78f, 0.93f, 0.63f };   // 順番どおりに短くすると階段に見えたので混ぜた
    static readonly float[] SizeK = { 1f, 0.86f, 0.96f, 0.74f };
    static readonly float[] Lag = { 0f, 0.05f, 0.11f, 0.08f };
    static readonly float[] Speed = { 1f, 0.83f, 1.17f, 0.94f };
    static readonly float[] Phase = { 0f, 0.31f, 0.93f, 0.57f };
    static readonly float[] Back = { 0f, 0.05f, 0.11f, 0.08f };
    static readonly float[] Side = { 0f, 0.035f, -0.03f, 0.05f };
    // 首のたわみ（長さに対する割合）: 横・縦。まっすぐな円錐が並ぶと作り物に見えたので、口ごとに違う向きへ反らせる
    static readonly float[] BowSide = { 0f, -0.16f, 0.12f, -0.2f };
    static readonly float[] BowUp = { 0f, 0.1f, -0.06f, 0.16f };

    public struct Pose
    {
        public DrainMawConcept.Frame frame;
        /// <summary>首の根元（つるの出る所）。</summary>
        public Vector3 root;
        public float lenK, sizeK;
        /// <summary>首の真ん中のたわみ（長さ 1m あたり。<see cref="DrainMawAnim.NeckBow"/> に長さを掛けて入れる）。</summary>
        public Vector3 bowPerMeter;
        /// <summary>狙っている物へ伸びている時の首の長さ（m）と、その効き具合（0 = いつもの姿、1 = 物まで伸びきる）。</summary>
        public float aimLen, aimBlend;
    }

    // ── つぼみが別の物を食べに行く（2026-11-20 本人「範囲内に複数魔法があった時、蕾が2個だと2こ吸えるようにしたい」）──
    // 1 つ目の口が食べた後、i 番目のつぼみが次の物へ首を伸ばす。判定は本体の箱が次の物へ向き直って取る（見た目はつぼみ）。
    static readonly System.Func<Vector3>[] s_aim = new System.Func<Vector3>[4];
    static readonly float[] s_aimStart = { -10f, -10f, -10f, -10f }, s_aimEnd = { -10f, -10f, -10f, -10f };

    /// <summary>i 番目（1〜3）のつぼみを point へ伸ばす。seconds 経つか <see cref="ReleaseBud"/> で戻る。</summary>
    public static void AimBudAt(int i, System.Func<Vector3> point, float seconds)
    {
        if (i < 1 || i >= s_aim.Length || point == null) return;
        s_aim[i] = point; s_aimStart[i] = Time.unscaledTime; s_aimEnd[i] = Time.unscaledTime + seconds;
    }

    /// <summary>伸ばしていたつぼみを戻す（食べ終わった・口を閉じた）。i = 0 で全部。</summary>
    public static void ReleaseBud(int i = 0)
    {
        for (int k = 1; k < s_aim.Length; k++)
            if ((i == 0 || i == k) && s_aim[k] != null) s_aimEnd[k] = Mathf.Min(s_aimEnd[k], Time.unscaledTime + 0.1f);
    }

    static float AimBlend(int i)
    {
        if (i < 1 || i >= s_aim.Length || s_aim[i] == null) return 0f;
        float now = Time.unscaledTime;
        float b = Mathf.Min(Mathf.Clamp01((now - s_aimStart[i]) / 0.1f), Mathf.Clamp01((s_aimEnd[i] + 0.2f - now) / 0.2f));
        if (now > s_aimEnd[i] + 0.2f) s_aim[i] = null;
        return b;
    }

    /// <summary>i 番目（1〜3）の口の向き・根元・長さと大きさの倍率。</summary>
    public static Pose Get(int i, DrainMawConcept.Frame baseFrame, float time)
    {
        var p = new Pose { lenK = 1f, sizeK = 1f, root = baseFrame.o };
        float yaw = i < SpellEaterTree.MouthAngles.Length ? SpellEaterTree.MouthAngles[i] : 0f, pitch = 0f;
        if (Natural && i > 0 && i < Yaw.Length)
        {
            // ゆっくり首を振る（口ごとに違う速さ・違う向き）
            float nx = Mathf.PerlinNoise(time * 0.45f * Speed[i], i * 7.3f) - 0.5f;
            float ny = Mathf.PerlinNoise(i * 3.1f, time * 0.38f * Speed[i]) - 0.5f;
            yaw = Yaw[i] + nx * 14f;
            pitch = Pitch[i] + ny * 12f;
            float breathe = 1f + 0.05f * Mathf.Sin(time * (1.3f + 0.4f * i) + Phase[i] * 6.28f);
            p.lenK = LenK[i] * breathe;
            p.sizeK = SizeK[i];
            p.root = baseFrame.o - baseFrame.f * Back[i] + baseFrame.r * Side[i] + Vector3.up * (0.015f * i);
            float sway = 1f + 0.35f * (Mathf.PerlinNoise(time * 0.6f, i * 5.7f) - 0.5f);
            p.bowPerMeter = (baseFrame.r * BowSide[i] + Vector3.up * BowUp[i]) * sway;
        }
        Vector3 f2 = Quaternion.AngleAxis(yaw, Vector3.up) * baseFrame.f;
        Vector3 r2 = Vector3.Cross(Vector3.up, f2);
        if (r2.sqrMagnitude < 1e-4f) r2 = Vector3.right;
        r2.Normalize();
        f2 = Quaternion.AngleAxis(-pitch, r2) * f2;   // 右手系で r 軸まわりに負 = 上を向く
        float ab = AimBlend(i);
        if (ab > 0.001f)
        {
            Vector3 to = s_aim[i]() - p.root;
            float d = to.magnitude;
            if (d > 0.05f)
            {
                f2 = Vector3.Slerp(f2, to / d, ab).normalized;
                r2 = Vector3.Cross(Vector3.up, f2);
                if (r2.sqrMagnitude < 1e-4f) r2 = Vector3.right;
                r2.Normalize();
                p.aimLen = d; p.aimBlend = ab;
                p.bowPerMeter *= 1f - ab;
            }
        }
        p.frame = new DrainMawConcept.Frame { o = p.root, f = f2, r = r2, u = Vector3.Cross(f2, r2) };
        return p;
    }

    /// <summary>
    /// 伸び縮みの時間を口ごとにずらす。t = 1 つ目の口の時間。
    /// waiting（構えて待っている・噛みついて待っている）なら、口ごとの速さと拍で揺れる。
    /// 伸びる時は少し遅れて出て、引っ込み終わる時には 1 つ目に追いつく（最後だけ残らない）。
    /// </summary>
    public static float Time01(int i, float t, bool waiting, float clock, float tEnd)
    {
        if (!Natural || i <= 0 || i >= Lag.Length)
            return waiting ? 0.10f + Mathf.PingPong(clock, 0.17f) : t;
        if (waiting)
            return 0.10f + Mathf.PingPong(clock * Speed[i] + Phase[i], 0.17f);
        float k = tEnd > 0f ? Mathf.Clamp01(t / tEnd) : 1f;
        return Mathf.Max(0f, t - Lag[i] * (1f - k));
    }
}
