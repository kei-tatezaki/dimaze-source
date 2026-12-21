#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 突進魔法の姿勢を作る。⚠ 2026-11-04 午後から、構えと突きの本物は Blender で手付けした物（このビルダーは上書きしない）。
///
/// 2026-11-04 13:42 本人「突進魔法は左手で魔法陣を出して、左足は前、右足は後ろ、右手は後ろ、
/// 発動したら、右手を突き出す。剣は前にだす。」「スキルは全部発動中は動けなくしよう。今動けるから低クオリティに感じるのかも」
///
/// 作り方: 待機（hero_idle 0 秒）の姿勢から、骨を世界の向きで狙って曲げる（腕・脚は「この骨をこの向きへ」）。
///   構え k=0: 腰を落とし左足を前・右足を後ろ。胴は左肩が前へ出るようにひねる。左腕は前へ伸ばして手のひらを前へ（魔法陣を出す手）。
///             右腕は後ろへ引き、剣先は前を向く（突く前のため）。
///   突き k=1: 胴を逆にひねって右肩を前へ、右腕を前へ突き出す（剣先も前）。左腕は胸の前へ引く。腰はさらに落ちる。
/// 向きは主人公の前（+Z）・右（+X）・上（+Y）で書く。値は Stance / Thrust の表で変える。
/// メニュー DIMAZE > Animation > Build Rush Pose Clips。
/// </summary>
public static class RushPoseBuilder
{
    const string Dir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";
    public const string StancePath = Dir + "hero_rushStance.anim";
    public const string ThrustPath = Dir + "hero_rushThrust.anim";
    const string IdlePath = Dir + "hero_idle.anim";
    const string PlayerPrefab = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";

    public struct PoseDef
    {
        public float hipDrop, hipYaw, spineYaw, chestYaw, chestPitch, headYaw;
        public Vector3 thighL, shinL, thighR, shinR;
        public Vector3 upperL, foreL, handL;
        public Vector3 upperR, foreR, bladeR;
        // 2026-11-19 追加（書かなければ 0 = 今まで通り）
        /// <summary>足首の置き場所（右, 床からの高さ, 前。m）。ゼロでなければ脚は IK で解き、thigh/shin の向きは使わない。</summary>
        public Vector3 footL, footR;
        /// <summary>ひざの向き（右, 上, 前）。ゼロなら前。</summary>
        public Vector3 kneeL, kneeR;
        /// <summary>腰の位置のずらし（右, 上, 前。m）。hipDrop とは別に足す。</summary>
        public Vector3 hipShift;
        /// <summary>骨盤の前傾（度）・胸の横の傾き（度。正 = 右へ倒す）・頭の前傾（度）・足先のひねり（度）。</summary>
        public float hipPitch, chestRoll, headPitch, footYawL, footYawR;
    }

    /// <summary>2 本の骨の IK。根 a から先 t へ、ひざを pole の側に曲げる。</summary>
    static void LegIk(Transform thigh, Transform shin, Transform foot, Vector3 target, Vector3 pole)
    {
        if (thigh == null || shin == null || foot == null) return;
        float l1 = Vector3.Distance(thigh.position, shin.position), l2 = Vector3.Distance(shin.position, foot.position);
        Vector3 to = target - thigh.position;
        float d = Mathf.Clamp(to.magnitude, Mathf.Abs(l1 - l2) + 0.01f, l1 + l2 - 0.005f);
        Vector3 dir = to.normalized;
        float cos = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
        float a = Mathf.Acos(cos) * Mathf.Rad2Deg;
        Vector3 axis = Vector3.Cross(dir, pole);
        if (axis.sqrMagnitude < 1e-6f) axis = Vector3.Cross(dir, Vector3.forward);
        Vector3 thighDir = Quaternion.AngleAxis(a, axis.normalized) * dir;
        Aim(thigh, shin, thighDir);
        Vector3 knee = thigh.position + thighDir * l1;
        Aim(shin, foot, (thigh.position + dir * d) - knee);
    }

    // (右, 上, 前)
    public static PoseDef Stance = new PoseDef
    {
        hipDrop = 0.10f, hipYaw = 18f, spineYaw = 10f, chestYaw = 12f, chestPitch = 6f, headYaw = -32f,
        thighL = new Vector3(-0.10f, -1f, 0.55f), shinL = new Vector3(-0.04f, -1f, -0.06f),
        thighR = new Vector3(0.10f, -1f, -0.42f), shinR = new Vector3(0.05f, -1f, -0.55f),
        upperL = new Vector3(-0.22f, -0.06f, 1f), foreL = new Vector3(-0.10f, 0.02f, 1f), handL = new Vector3(0f, 0.85f, 0.4f),
        upperR = new Vector3(0.30f, -0.72f, -0.62f), foreR = new Vector3(0.18f, -0.50f, -0.12f), bladeR = new Vector3(-0.06f, 0.04f, 1f),
    };

    public static PoseDef Thrust = new PoseDef
    {
        hipDrop = 0.14f, hipYaw = -6f, spineYaw = -10f, chestYaw = -14f, chestPitch = 14f, headYaw = 18f,
        thighL = new Vector3(-0.08f, -1f, 0.80f), shinL = new Vector3(-0.03f, -1f, -0.02f),
        thighR = new Vector3(0.08f, -1f, -0.62f), shinR = new Vector3(0.04f, -1f, -0.75f),
        upperL = new Vector3(-0.35f, -0.80f, -0.25f), foreL = new Vector3(0.10f, -0.35f, 0.45f), handL = new Vector3(0.2f, -0.2f, 0.6f),
        upperR = new Vector3(-0.04f, 0.02f, 1f), foreR = new Vector3(-0.02f, 0.02f, 1f), bladeR = new Vector3(0f, 0.02f, 1f),
    };

    // ── 2026-11-19 追加: 突進の動きを増やす（踏み切り・突進中・当たり・止まり・残心・跳ね返り）。脚は IK ──
    public const string ResDir = "Assets/_Project/RogueAI/Characters/Player/Resources/RushAnim/";

    /// <summary>踏み切りの沈み（発動の最初の数コマ）。</summary>
    public static PoseDef Crouch = new PoseDef
    {
        hipDrop = 0.32f, hipShift = new Vector3(0f, 0f, -0.10f), hipYaw = 30f, hipPitch = 14f, spineYaw = 14f, chestYaw = 18f, chestPitch = 20f, headPitch = -8f,
        footL = new Vector3(-0.14f, 0f, 0.42f), footR = new Vector3(0.16f, 0f, -0.38f), kneeL = new Vector3(-0.2f, 0f, 1f), kneeR = new Vector3(0.5f, 0f, 0.8f), footYawL = -5f, footYawR = 45f,
        upperL = new Vector3(-0.25f, -0.25f, 1f), foreL = new Vector3(-0.05f, 0.05f, 1f), handL = new Vector3(0f, 0.85f, 0.4f),
        upperR = new Vector3(0.45f, -0.45f, -0.8f), foreR = new Vector3(0.1f, -0.15f, 0.3f), bladeR = new Vector3(-0.05f, 0.05f, 1f),
    };

    /// <summary>突進中（低く長く踏み込んだ突き）。</summary>
    public static PoseDef Lunge = new PoseDef
    {
        hipDrop = 0.26f, hipShift = new Vector3(0f, 0f, 0.18f), hipYaw = -10f, hipPitch = 18f, spineYaw = -10f, chestYaw = -18f, chestPitch = 18f, headPitch = -14f,
        footL = new Vector3(-0.12f, 0f, 0.62f), footR = new Vector3(0.12f, 0.06f, -0.62f), kneeL = new Vector3(-0.1f, 0f, 1f), kneeR = new Vector3(0.2f, -0.3f, 1f), footYawR = 20f,
        upperL = new Vector3(-0.45f, -0.55f, -0.6f), foreL = new Vector3(-0.35f, -0.35f, -0.75f), handL = new Vector3(-0.2f, -0.4f, -0.8f),
        upperR = new Vector3(-0.05f, 0f, 1f), foreR = new Vector3(-0.02f, 0.02f, 1f), bladeR = new Vector3(0f, 0.02f, 1f),
    };

    /// <summary>当たった瞬間の押し込み（さらに深く・肩を入れる）。</summary>
    public static PoseDef Drive = new PoseDef
    {
        hipDrop = 0.34f, hipShift = new Vector3(0f, 0f, 0.30f), hipYaw = -16f, hipPitch = 22f, spineYaw = -12f, chestYaw = -26f, chestPitch = 26f, headPitch = -20f,
        footL = new Vector3(-0.12f, 0f, 0.78f), footR = new Vector3(0.12f, 0.10f, -0.60f), kneeL = new Vector3(-0.1f, 0f, 1f), kneeR = new Vector3(0.2f, -0.3f, 1f), footYawR = 20f,
        upperL = new Vector3(-0.5f, -0.4f, -0.7f), foreL = new Vector3(-0.4f, -0.2f, -0.85f), handL = new Vector3(-0.2f, -0.3f, -0.9f),
        upperR = new Vector3(-0.08f, -0.02f, 1f), foreR = new Vector3(-0.02f, 0f, 1f), bladeR = new Vector3(0f, 0f, 1f),
    };

    /// <summary>突進中の揺れ（Lunge より少し深い。行き来させて、風に押されている感じを出す）。</summary>
    public static PoseDef LungeB = new PoseDef
    {
        hipDrop = 0.30f, hipShift = new Vector3(0f, 0f, 0.22f), hipYaw = -12f, hipPitch = 21f, spineYaw = -11f, chestYaw = -20f, chestPitch = 23f, headPitch = -17f,
        footL = new Vector3(-0.12f, 0f, 0.66f), footR = new Vector3(0.12f, 0.09f, -0.62f), kneeL = new Vector3(-0.1f, 0f, 1f), kneeR = new Vector3(0.2f, -0.3f, 1f), footYawR = 20f,
        upperL = new Vector3(-0.5f, -0.45f, -0.65f), foreL = new Vector3(-0.4f, -0.25f, -0.8f), handL = new Vector3(-0.2f, -0.35f, -0.85f),
        upperR = new Vector3(-0.06f, -0.01f, 1f), foreR = new Vector3(-0.02f, 0.01f, 1f), bladeR = new Vector3(0f, 0.01f, 1f),
    };

    /// <summary>当たった瞬間の「詰まり」（腕が一瞬たたまれ、体が遅れる）。この次に Drive で押し抜く。</summary>
    public static PoseDef Jam = new PoseDef
    {
        hipDrop = 0.24f, hipShift = new Vector3(0f, 0f, 0.10f), hipYaw = -6f, hipPitch = 14f, spineYaw = -6f, chestYaw = -8f, chestPitch = 12f, headPitch = -10f,
        footL = new Vector3(-0.12f, 0f, 0.62f), footR = new Vector3(0.12f, 0.06f, -0.62f), kneeL = new Vector3(-0.1f, 0f, 1f), kneeR = new Vector3(0.2f, -0.3f, 1f), footYawR = 20f,
        upperL = new Vector3(-0.45f, -0.55f, -0.6f), foreL = new Vector3(-0.35f, -0.35f, -0.75f), handL = new Vector3(-0.2f, -0.4f, -0.8f),
        upperR = new Vector3(0.15f, -0.2f, 0.95f), foreR = new Vector3(-0.2f, 0.15f, 0.95f), bladeR = new Vector3(0f, 0.02f, 1f),
    };

    /// <summary>止まり（体を横へ開いて深く沈み、前の足を伸ばして滑る。左手は床へ、剣は後ろ上へ流れる）。</summary>
    public static PoseDef Brake = new PoseDef
    {
        hipDrop = 0.50f, hipShift = new Vector3(0f, 0f, -0.05f), hipYaw = 70f, spineYaw = 8f, chestPitch = 22f, chestRoll = -8f, headPitch = -6f,
        footL = new Vector3(-0.05f, 0f, 0.75f), footR = new Vector3(0.12f, 0f, -0.25f), kneeL = new Vector3(-0.5f, 0f, 0.9f), kneeR = new Vector3(0.9f, 0f, 0.3f), footYawL = 55f, footYawR = 85f,
        upperL = new Vector3(-0.3f, -0.8f, 0.5f), foreL = new Vector3(-0.1f, -0.9f, 0.4f), handL = new Vector3(0f, -0.9f, 0.4f),
        upperR = new Vector3(0.6f, 0.1f, -0.7f), foreR = new Vector3(0.5f, 0.3f, -0.8f), bladeR = new Vector3(0.3f, 0.35f, -0.9f),
    };

    /// <summary>構え（Stance）と同じ形を、脚だけ IK の足の置き場所で書いたもの。焼く動きの出だしに使う。</summary>
    public static PoseDef StanceIk
    {
        get { PoseDef p = Stance; p.footL = new Vector3(-0.12f, 0f, 0.38f); p.footR = new Vector3(0.13f, 0f, -0.45f);
              p.kneeL = new Vector3(-0.1f, 0f, 1f); p.kneeR = new Vector3(0.3f, 0f, 0.9f); p.footYawL = 9f; p.footYawR = 14f; return p; }
    }

    /// <summary>滑りの終わり（Brake からさらに沈み、体が前へ寄る）。</summary>
    public static PoseDef BrakeDeep
    {
        get { PoseDef p = Brake; p.hipDrop += 0.05f; p.hipShift += new Vector3(0f, 0f, 0.10f); p.chestPitch += 8f; p.headPitch -= 6f;
              p.upperR = new Vector3(0.7f, -0.1f, -0.6f); p.foreR = new Vector3(0.6f, 0.05f, -0.8f); p.bladeR = new Vector3(0.4f, 0.1f, -0.9f); return p; }
    }

    /// <summary>のけぞりの戻りかけ（体が起き、剣が下りてくる）。</summary>
    public static PoseDef RecoilSettle
    {
        get { PoseDef p = Recoil; p.hipShift = new Vector3(0f, 0f, -0.12f); p.hipPitch = -3f; p.chestPitch = -6f; p.headPitch = 2f;
              p.upperR = new Vector3(0.4f, -0.2f, 0.7f); p.foreR = new Vector3(0.2f, 0.3f, 0.8f); p.bladeR = new Vector3(-0.1f, 0.5f, 0.8f);
              p.upperL = new Vector3(-0.6f, -0.5f, 0.2f); p.foreL = new Vector3(-0.4f, -0.2f, 0.6f); return p; }
    }

    /// <summary>血振り（立ち上がりながら、剣を右下へ払う）。</summary>
    public static PoseDef Flick = new PoseDef
    {
        hipDrop = 0.20f, hipYaw = 45f, spineYaw = 6f, chestYaw = 4f, chestPitch = 6f,
        footL = new Vector3(-0.06f, 0f, 0.42f), footR = new Vector3(0.10f, 0f, -0.30f), kneeL = new Vector3(-0.4f, 0f, 0.9f), kneeR = new Vector3(0.9f, 0f, 0.2f), footYawL = 35f, footYawR = 75f,
        upperL = new Vector3(-0.35f, -0.85f, 0.25f), foreL = new Vector3(-0.1f, -0.5f, 0.8f), handL = new Vector3(0f, -0.2f, 1f),
        upperR = new Vector3(0.8f, -0.55f, 0.1f), foreR = new Vector3(0.85f, -0.5f, 0.15f), bladeR = new Vector3(0.7f, -0.7f, 0.15f),
    };

    /// <summary>残心（立ち上がりかけ。剣は下ろす）。</summary>
    public static PoseDef Zanshin = new PoseDef
    {
        hipDrop = 0.14f, hipYaw = 40f, spineYaw = 5f, chestYaw = 5f, chestPitch = 4f,
        footL = new Vector3(-0.06f, 0f, 0.32f), footR = new Vector3(0.10f, 0f, -0.28f), kneeL = new Vector3(-0.4f, 0f, 0.9f), kneeR = new Vector3(0.9f, 0f, 0.2f), footYawL = 30f, footYawR = 70f,
        upperL = new Vector3(-0.3f, -0.9f, 0.15f), foreL = new Vector3(-0.15f, -0.85f, 0.4f), handL = new Vector3(0f, -0.8f, 0.5f),
        upperR = new Vector3(0.5f, -0.8f, -0.2f), foreR = new Vector3(0.45f, -0.75f, -0.45f), bladeR = new Vector3(0.25f, -0.6f, -0.75f),
    };

    /// <summary>跳ね返り（弾かれてのけぞる。剣は上へ跳ねる）。</summary>
    public static PoseDef Recoil = new PoseDef
    {
        hipDrop = 0.18f, hipShift = new Vector3(0f, 0f, -0.2f), hipYaw = 15f, hipPitch = -10f, spineYaw = 4f, chestYaw = 10f, chestPitch = -16f, headPitch = 8f,
        footL = new Vector3(-0.12f, 0f, 0.35f), footR = new Vector3(0.14f, 0f, -0.42f), kneeL = new Vector3(-0.1f, 0f, 1f), kneeR = new Vector3(0.5f, 0f, 0.8f), footYawR = 40f,
        upperL = new Vector3(-0.75f, -0.1f, 0.2f), foreL = new Vector3(-0.6f, 0.4f, 0.3f), handL = new Vector3(0f, 0.7f, 0.5f),
        upperR = new Vector3(0.35f, 0.25f, 0.75f), foreR = new Vector3(0.1f, 0.75f, 0.4f), bladeR = new Vector3(-0.2f, 0.85f, 0.4f),
    };

    sealed class Snapshot { public Dictionary<string, Quaternion> rot; public Vector3 hip; }

    // ── 1 コマずつ焼く動き（2026-11-19）──
    // 姿勢の鍵を「腰と脚 → 胴 → 頭・腕」の順に少しずつ遅らせて混ぜ（力が体を伝わる順）、毎コマ脚の IK を解いて 60fps で書く。
    // 鍵と鍵の間をただ混ぜるのと違い、足が床を滑らず、振りに行き過ぎ（オーバーシュート）と遅れ（フォロースルー）が付く。
    public enum Ease { Smooth, Snap, In, Out }

    public struct MKey
    {
        public float t; public PoseDef p; public Ease ease;
        public MKey(float t, PoseDef p, Ease ease = Ease.Smooth) { this.t = t; this.p = p; this.ease = ease; }
    }

    /// <summary>部位ごとの遅れ（秒）。腰と脚が 0。</summary>
    public static float DelayTorso = 0.018f, DelayHead = 0.035f, DelayArmR = 0.03f, DelayArmL = 0.045f;
    /// <summary>足を動かすときに持ち上げる高さ（m）。これより近い移動は持ち上げない。</summary>
    public static float StepLift = 0.07f, StepMinMove = 0.12f;

    static float EaseU(Ease e, float u)
    {
        u = Mathf.Clamp01(u);
        switch (e)
        {
            case Ease.Snap: { const float c1 = 1.9f, c3 = c1 + 1f; float v = u - 1f; return 1f + c3 * v * v * v + c1 * v * v; }   // 行き過ぎて戻る
            case Ease.In: return u * u;
            case Ease.Out: return 1f - (1f - u) * (1f - u);
            default: return u * u * (3f - 2f * u);
        }
    }

    static void Seg(MKey[] k, float t, out int i0, out int i1, out float u)
    {
        if (t <= k[0].t) { i0 = i1 = 0; u = 0f; return; }
        for (int i = 1; i < k.Length; i++)
            if (t <= k[i].t) { i0 = i - 1; i1 = i; u = EaseU(k[i].ease, (t - k[i - 1].t) / Mathf.Max(1e-4f, k[i].t - k[i - 1].t)); return; }
        i0 = i1 = k.Length - 1; u = 0f;
    }

    static Vector3 DirLerp(Vector3 a, Vector3 b, float u)
    {
        if (a.sqrMagnitude < 1e-8f) return b;
        if (b.sqrMagnitude < 1e-8f) return a;
        return Vector3.SlerpUnclamped(a.normalized, b.normalized, u);
    }

    static Vector3 FootLerp(Vector3 a, Vector3 b, float u)
    {
        float uc = Mathf.Clamp01(u);
        Vector3 p = Vector3.Lerp(a, b, uc);
        float move = new Vector2(b.x - a.x, b.z - a.z).magnitude;
        if (move > StepMinMove) p.y += StepLift * Mathf.Sin(uc * Mathf.PI);
        return p;
    }

    /// <summary>時刻 t の姿勢。部位ごとに遅らせた時刻で鍵を混ぜる。</summary>
    public static PoseDef SampleMotion(MKey[] k, float t)
    {
        var o = new PoseDef();
        Seg(k, t, out int a, out int b, out float u);
        PoseDef A = k[a].p, B = k[b].p;
        o.hipDrop = Mathf.LerpUnclamped(A.hipDrop, B.hipDrop, u);
        o.hipShift = Vector3.LerpUnclamped(A.hipShift, B.hipShift, u);
        o.hipYaw = Mathf.LerpUnclamped(A.hipYaw, B.hipYaw, u);
        o.hipPitch = Mathf.LerpUnclamped(A.hipPitch, B.hipPitch, u);
        o.footL = FootLerp(A.footL, B.footL, u); o.footR = FootLerp(A.footR, B.footR, u);
        o.kneeL = DirLerp(A.kneeL, B.kneeL, Mathf.Clamp01(u)); o.kneeR = DirLerp(A.kneeR, B.kneeR, Mathf.Clamp01(u));
        o.footYawL = Mathf.Lerp(A.footYawL, B.footYawL, Mathf.Clamp01(u)); o.footYawR = Mathf.Lerp(A.footYawR, B.footYawR, Mathf.Clamp01(u));
        o.thighL = B.thighL; o.shinL = B.shinL; o.thighR = B.thighR; o.shinR = B.shinR;

        Seg(k, t - DelayTorso, out a, out b, out u); A = k[a].p; B = k[b].p;
        o.spineYaw = Mathf.LerpUnclamped(A.spineYaw, B.spineYaw, u);
        o.chestYaw = Mathf.LerpUnclamped(A.chestYaw, B.chestYaw, u);
        o.chestPitch = Mathf.LerpUnclamped(A.chestPitch, B.chestPitch, u);
        o.chestRoll = Mathf.LerpUnclamped(A.chestRoll, B.chestRoll, u);

        Seg(k, t - DelayHead, out a, out b, out u); A = k[a].p; B = k[b].p;
        o.headPitch = Mathf.LerpUnclamped(A.headPitch, B.headPitch, u);
        o.headYaw = Mathf.LerpUnclamped(A.headYaw, B.headYaw, u);

        Seg(k, t - DelayArmR, out a, out b, out u); A = k[a].p; B = k[b].p;
        o.upperR = DirLerp(A.upperR, B.upperR, u); o.foreR = DirLerp(A.foreR, B.foreR, u); o.bladeR = DirLerp(A.bladeR, B.bladeR, u);

        Seg(k, t - DelayArmL, out a, out b, out u); A = k[a].p; B = k[b].p;
        o.upperL = DirLerp(A.upperL, B.upperL, u); o.foreL = DirLerp(A.foreL, B.foreL, u); o.handL = DirLerp(A.handL, B.handL, u);
        return o;
    }

    /// <summary>毎コマの姿勢をそのまま鍵にして書く（60fps）。</summary>
    static void WriteBaked(AnimationClip clip, HashSet<string> rotPaths, string hipPath, List<Snapshot> frames, float fps)
    {
        foreach (var path in rotPaths)
        {
            if (!frames[0].rot.ContainsKey(path)) continue;
            var kx = new Keyframe[frames.Count]; var ky = new Keyframe[frames.Count]; var kz = new Keyframe[frames.Count]; var kw = new Keyframe[frames.Count];
            Quaternion prev = frames[0].rot[path];
            bool moves = false;
            for (int i = 0; i < frames.Count; i++)
            {
                Quaternion q = frames[i].rot[path];
                if (Quaternion.Dot(prev, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                if (i > 0 && Quaternion.Angle(prev, q) > 0.01f) moves = true;
                prev = q;
                float t = i / fps;
                kx[i] = new Keyframe(t, q.x); ky[i] = new Keyframe(t, q.y); kz[i] = new Keyframe(t, q.z); kw[i] = new Keyframe(t, q.w);
            }
            if (!moves) { kx = new[] { kx[0], kx[kx.Length - 1] }; ky = new[] { ky[0], ky[ky.Length - 1] }; kz = new[] { kz[0], kz[kz.Length - 1] }; kw = new[] { kw[0], kw[kw.Length - 1] }; }
            var cx = new AnimationCurve(kx); var cy = new AnimationCurve(ky); var cz = new AnimationCurve(kz); var cw = new AnimationCurve(kw);
            Smooth(cx); Smooth(cy); Smooth(cz); Smooth(cw);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.x", cx);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.y", cy);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.z", cz);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.w", cw);
        }
        string[] axis = { "x", "y", "z" };
        for (int c = 0; c < 3; c++)
        {
            var ks = new Keyframe[frames.Count];
            for (int i = 0; i < frames.Count; i++) ks[i] = new Keyframe(i / fps, frames[i].hip[c]);
            var cv = new AnimationCurve(ks); Smooth(cv);
            clip.SetCurve(hipPath, typeof(Transform), "m_LocalPosition." + axis[c], cv);
        }
        clip.EnsureQuaternionContinuity();
    }

    // 動きの台本（時刻は秒）
    public static MKey[] ThrustMotion() => new[]
    {
        // 突進は離した瞬間に走り出すので、沈む間は入れない（溜めは構えの側）。一気に押し出して（行き過ぎ）、低い突きへ落ち着く
        new MKey(0f, StanceIk), new MKey(0.08f, Drive, Ease.Snap), new MKey(0.22f, Lunge),
        new MKey(0.30f, LungeB), new MKey(0.38f, Lunge), new MKey(0.46f, LungeB), new MKey(0.54f, Lunge), new MKey(0.62f, LungeB),
    };
    public static MKey[] ImpactMotion() => new[]
    {
        new MKey(0f, Lunge), new MKey(0.03f, Jam, Ease.Out), new MKey(0.11f, Drive, Ease.Snap), new MKey(0.20f, Drive), new MKey(0.34f, Lunge),
        new MKey(0.42f, LungeB), new MKey(0.50f, Lunge), new MKey(0.58f, LungeB), new MKey(0.66f, Lunge),
    };
    public static MKey[] BrakeMotion() => new[]
    {
        new MKey(0f, Lunge), new MKey(0.11f, Brake, Ease.Out), new MKey(0.30f, BrakeDeep), new MKey(0.43f, Flick, Ease.Snap), new MKey(0.60f, Zanshin),
    };
    public static MKey[] RecoilMotion() => new[]
    {
        new MKey(0f, Lunge), new MKey(0.07f, Recoil, Ease.Snap), new MKey(0.24f, RecoilSettle), new MKey(0.46f, Zanshin),
    };

    /// <summary>姿勢を時刻ごとに並べてクリップにする。</summary>
    static void WritePoseKeys(AnimationClip clip, HashSet<string> rotPaths, string hipPath, float[] times, Snapshot[] snaps)
    {
        foreach (var path in rotPaths)
        {
            if (!snaps[0].rot.ContainsKey(path)) continue;
            var cx = new AnimationCurve(); var cy = new AnimationCurve(); var cz = new AnimationCurve(); var cw = new AnimationCurve();
            Quaternion prev = snaps[0].rot[path];
            for (int i = 0; i < times.Length; i++)
            {
                Quaternion q = snaps[i].rot[path];
                if (Quaternion.Dot(prev, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                prev = q;
                cx.AddKey(times[i], q.x); cy.AddKey(times[i], q.y); cz.AddKey(times[i], q.z); cw.AddKey(times[i], q.w);
            }
            Smooth(cx); Smooth(cy); Smooth(cz); Smooth(cw);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.x", cx);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.y", cy);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.z", cz);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.w", cw);
        }
        string[] axis = { "x", "y", "z" };
        for (int c = 0; c < 3; c++)
        {
            var cv = new AnimationCurve();
            for (int i = 0; i < times.Length; i++) cv.AddKey(times[i], snaps[i].hip[c]);
            Smooth(cv);
            clip.SetCurve(hipPath, typeof(Transform), "m_LocalPosition." + axis[c], cv);
        }
        clip.EnsureQuaternionContinuity();
    }

    static Transform F(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    static void Aim(Transform bone, Transform child, Vector3 dir)
    {
        if (bone == null || child == null || dir.sqrMagnitude < 1e-6f) return;
        Vector3 cur = child.position - bone.position;
        if (cur.sqrMagnitude < 1e-8f) return;
        bone.rotation = Quaternion.FromToRotation(cur.normalized, dir.normalized) * bone.rotation;
    }

    /// <summary>剣の刃の向き（手の座標）。剣が付いていなければ手の向き（指の方）。</summary>
    public static Vector3 BladeLocalAxis(Transform handR)
    {
        Transform wp = null;
        foreach (Transform c in handR) if (c.name == "WeaponPosition") wp = c;
        Renderer best = null; float bestLen = 0f;
        if (wp != null)
            foreach (var r in wp.GetComponentsInChildren<Renderer>(true))
            {
                float l = r.bounds.size.magnitude;
                if (l > bestLen) { bestLen = l; best = r; }
            }
        if (best != null)
        {
            // 刃の先 = 手から一番遠い頂点の方向
            var mf = best.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                Vector3 far = Vector3.zero; float fd = -1f;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    Vector3 w = best.transform.TransformPoint(v);
                    float d = (w - handR.position).sqrMagnitude;
                    if (d > fd) { fd = d; far = w; }
                }
                return handR.InverseTransformDirection((far - handR.position).normalized);
            }
            return handR.InverseTransformDirection((best.bounds.center - handR.position).normalized);
        }
        return new Vector3(0f, 1f, 0f);
    }

    /// <summary>
    /// 主人公（Animator の付いた物の根）に姿勢を当てる。先に待機を当ててから呼ぶ。
    /// bladeLocal: 手の座標での剣の向き（BladeLocalAxis）。
    /// </summary>
    public static void Apply(Transform root, PoseDef p, Vector3 bladeLocal)
    {
        Quaternion yr = Quaternion.Euler(0f, root.eulerAngles.y, 0f);
        Vector3 R(Vector3 v) => yr * v;
        Vector3 up = Vector3.up, fwd = yr * Vector3.forward, right = yr * Vector3.right;

        var hips2 = F(root, "hips.002"); var hips = F(root, "hips");
        var thL = F(root, "thigh.L"); var shL = F(root, "shin.L"); var ftL = F(root, "foot.L");
        var thR = F(root, "thigh.R"); var shR = F(root, "shin.R"); var ftR = F(root, "foot.R");
        var spine = F(root, "spine"); var chest = F(root, "chest"); var neck = F(root, "neck"); var head = F(root, "head");
        var uaL = F(root, "upper_arm.L"); var faL = F(root, "forearm.L"); var hdL = F(root, "hand.L");
        var uaR = F(root, "upper_arm.R"); var faR = F(root, "forearm.R"); var hdR = F(root, "hand.R");
        var mfL = F(root, "MF.L");

        // 足の向きは待機のまま（床に平ら）。腰のひねりの分だけ回す
        Quaternion footL = ftL ? ftL.rotation : Quaternion.identity, footR = ftR ? ftR.rotation : Quaternion.identity;
        Quaternion headW = head ? head.rotation : Quaternion.identity;

        // 待機のときの足首の高さ = 床の基準（IK の足の高さはここから測る）
        float ankleY = ftL && ftR ? Mathf.Min(ftL.position.y, ftR.position.y) : 0f;

        if (hips2) hips2.position += -up * p.hipDrop + R(p.hipShift);
        if (hips) hips.rotation = Quaternion.AngleAxis(p.hipPitch, right) * Quaternion.AngleAxis(p.hipYaw, up) * hips.rotation;
        if (spine) spine.rotation = Quaternion.AngleAxis(p.spineYaw, up) * spine.rotation;
        if (chest) chest.rotation = Quaternion.AngleAxis(p.chestRoll, -fwd) * Quaternion.AngleAxis(p.chestPitch, right) * Quaternion.AngleAxis(p.chestYaw, up) * chest.rotation;

        bool ikL = p.footL.sqrMagnitude > 1e-8f, ikR = p.footR.sqrMagnitude > 1e-8f;
        if (ikL) LegIk(thL, shL, ftL, root.position + R(new Vector3(p.footL.x, 0f, p.footL.z)) + up * (ankleY + p.footL.y), R(p.kneeL.sqrMagnitude > 1e-8f ? p.kneeL : Vector3.forward));
        else { Aim(thL, shL, R(p.thighL)); Aim(shL, ftL, R(p.shinL)); }
        if (ikR) LegIk(thR, shR, ftR, root.position + R(new Vector3(p.footR.x, 0f, p.footR.z)) + up * (ankleY + p.footR.y), R(p.kneeR.sqrMagnitude > 1e-8f ? p.kneeR : Vector3.forward));
        else { Aim(thR, shR, R(p.thighR)); Aim(shR, ftR, R(p.shinR)); }
        if (ftL) ftL.rotation = Quaternion.AngleAxis(ikL ? p.footYawL : p.hipYaw * 0.5f, up) * footL;
        if (ftR) ftR.rotation = Quaternion.AngleAxis(ikR ? p.footYawR : p.hipYaw * 0.8f, up) * footR;

        Aim(uaL, faL, R(p.upperL)); Aim(faL, hdL, R(p.foreL));
        if (hdL && mfL) Aim(hdL, mfL, R(p.handL));
        Aim(uaR, faR, R(p.upperR)); Aim(faR, hdR, R(p.foreR));
        if (hdR)
        {
            Vector3 cur = hdR.TransformDirection(bladeLocal);
            hdR.rotation = Quaternion.FromToRotation(cur, R(p.bladeR).normalized) * hdR.rotation;
        }

        // 頭は前（突進の向き）を見る
        if (head) head.rotation = Quaternion.AngleAxis(p.headYaw * 0f, up) * headW;
        if (neck && head)
        {
            Vector3 hf = head.forward; hf.y = 0f;
            if (hf.sqrMagnitude > 1e-4f)
            {
                float yaw = Vector3.SignedAngle(hf, fwd, up);
                neck.rotation = Quaternion.AngleAxis(yaw * 0.5f, up) * neck.rotation;
                head.rotation = Quaternion.AngleAxis(yaw * 0.5f, up) * head.rotation;
            }
        }
        if (head && Mathf.Abs(p.headPitch) > 0.01f) head.rotation = Quaternion.AngleAxis(p.headPitch, right) * head.rotation;
    }

    static void SampleIdle(GameObject animRoot)
    {
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
        if (idle != null) idle.SampleAnimation(animRoot, 0f);
    }

    [MenuItem("DIMAZE/Animation/Build Rush Pose Clips")]
    public static void BuildMenu() { Debug.Log(Build()); }

    public static string Build()
    {
        var pf = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdlePath);
        if (pf == null || idle == null) return "missing prefab/idle";
        var go = (GameObject)Object.Instantiate(pf);
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var an = go.GetComponentInChildren<Animator>(true);
            Transform root = an != null ? an.transform : go.transform;
            root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var sword = AttachMockSword(root);
            var handR = F(root, "hand.R");
            // クリップの道（heroArmature/...）の起点は hero_model（Animator の付いた Player ではない）。11/04 Player から探して骨が見つからず、腰の位置しか入っていなかった
            var arm = F(root, "heroArmature");
            Transform pr = arm != null && arm.parent != null ? arm.parent : root;
            SampleIdle(pr.gameObject);
            Vector3 blade = BladeLocalAxis(handR);

            var bindings = AnimationUtility.GetCurveBindings(idle);
            var rotPaths = new HashSet<string>();
            foreach (var b in bindings) if (b.type == typeof(Transform) && b.propertyName.StartsWith("m_LocalRotation")) rotPaths.Add(b.path);
            const string hipPath = "heroArmature/hips.002";

            Dictionary<string, Quaternion> Snap(PoseDef p, out Vector3 hipLocal)
            {
                SampleIdle(pr.gameObject);
                root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Apply(root, p, blade);
                var d = new Dictionary<string, Quaternion>();
                foreach (var path in rotPaths) { var t = pr.Find(path); if (t) d[path] = t.localRotation; }
                var h = pr.Find(hipPath); hipLocal = h ? h.localPosition : Vector3.zero;
                return d;
            }
            var s0 = Snap(Stance, out Vector3 h0);
            var s1 = Snap(Thrust, out Vector3 h1);

            // 構え: 0〜0.5 秒、同じ姿勢
            var stance = new AnimationClip { frameRate = 60f, name = "hero_rushStance" };
            WriteKeys(stance, rotPaths, hipPath, new[] { 0f, 0.5f }, new[] { 0f, 0f }, s0, s1, h0, h1);

            // 2026-11-19: 突きを「沈む → 飛び出す（行き過ぎ）→ 低い突き」に。当たり・止まり・跳ね返りを足す
            Snapshot Sn(PoseDef p) { var sn = new Snapshot(); sn.rot = Snap(p, out sn.hip); return sn; }
            AnimationClip Bake(string name, MKey[] keys)
            {
                var clip = new AnimationClip { frameRate = 60f, name = name };
                var frames = new List<Snapshot>();
                int n = Mathf.RoundToInt(keys[keys.Length - 1].t * 60f) + 1;
                for (int fi = 0; fi < n; fi++) frames.Add(Sn(SampleMotion(keys, fi / 60f)));
                WriteBaked(clip, rotPaths, hipPath, frames, 60f);
                return clip;
            }
            var thrust = Bake("hero_rushThrust", ThrustMotion());
            var impact = Bake("hero_rushImpact", ImpactMotion());
            var brake = Bake("hero_rushBrake", BrakeMotion());
            var recoil = Bake("hero_rushRecoil", RecoilMotion());
            // ⚠ 構え（hero_rushStance）と突き（hero_rushThrust）の本物は、11/04 に Blender で手付けして FBX から入れた物
            // （claude/skill_root_rush_beam_1104.md）。ここで上書きしない。11/19 に一度これで上書きして、構えが古い形に戻ってしまった。
            // 焼いた突きは別名で Resources に置くだけ（使っていない）。
            System.IO.Directory.CreateDirectory(ResDir);
            Save(thrust, ResDir + "hero_rushThrust_baked.anim");
            Save(impact, ResDir + "hero_rushImpact.anim"); Save(brake, ResDir + "hero_rushBrake.anim"); Save(recoil, ResDir + "hero_rushRecoil.anim");
            AssetDatabase.SaveAssets();
            return "built rush clips bones=" + rotPaths.Count + " found=" + s0.Count + " blade=" + blade;
        }
        finally { Object.DestroyImmediate(go); }
    }

    static void WriteKeys(AnimationClip clip, HashSet<string> rotPaths, string hipPath, float[] times, float[] ks,
        Dictionary<string, Quaternion> a, Dictionary<string, Quaternion> b, Vector3 ha, Vector3 hb)
    {
        foreach (var path in rotPaths)
        {
            if (!a.ContainsKey(path)) continue;
            var cx = new AnimationCurve(); var cy = new AnimationCurve(); var cz = new AnimationCurve(); var cw = new AnimationCurve();
            Quaternion prev = a[path];
            for (int i = 0; i < times.Length; i++)
            {
                Quaternion q = Quaternion.SlerpUnclamped(a[path], b[path], ks[i]);
                if (Quaternion.Dot(prev, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                prev = q;
                cx.AddKey(times[i], q.x); cy.AddKey(times[i], q.y); cz.AddKey(times[i], q.z); cw.AddKey(times[i], q.w);
            }
            Smooth(cx); Smooth(cy); Smooth(cz); Smooth(cw);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.x", cx);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.y", cy);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.z", cz);
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.w", cw);
        }
        string[] axis = { "x", "y", "z" };
        for (int c = 0; c < 3; c++)
        {
            var cv = new AnimationCurve();
            for (int i = 0; i < times.Length; i++) cv.AddKey(times[i], Mathf.LerpUnclamped(ha[c], hb[c], ks[i]));
            Smooth(cv);
            clip.SetCurve(hipPath, typeof(Transform), "m_LocalPosition." + axis[c], cv);
        }
        clip.EnsureQuaternionContinuity();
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

    /// <summary>見本・剣の向きを測る用に、鉄の剣を右手の WeaponPosition に付ける（ゲームの装備と同じ付け方）。</summary>
    public static GameObject AttachMockSword(Transform root)
    {
        var handR = F(root, "hand.R");
        if (handR == null) return null;
        Transform wp = null;
        foreach (Transform c in handR) if (c.name == "WeaponPosition") wp = c;
        if (wp == null) return null;
        if (wp.childCount > 0) return wp.GetChild(0).gameObject;
        var sp = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/RogueAI/Items/Prefabs/Equippables/iron_Sword.prefab");
        if (sp == null) return null;
        // ゲームの装備と同じ置き方（WeaponGrip を WeaponPosition の原点に合わせる）。大きさは鉄の剣の
        // weaponHandAttachLocalScale（0.5）。11/04 1 倍で付けて見本の剣が倍の大きさになっていた
        float scale = 0.5f;
        var data = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/_Project/RogueAI/Items/Data/iron_Sword.asset");
        if (data != null)
        {
            var so = new SerializedObject(data);
            var prop = so.FindProperty("weaponHandAttachLocalScale");
            if (prop != null && prop.vector3Value.x > 0f) scale = prop.vector3Value.x;
        }
        var s = WeaponEquipAnchor.SpawnAtWeaponPosition(wp, sp, scale);
        if (s == null) return null;
        s.hideFlags = HideFlags.DontSave;
        foreach (var mb in s.GetComponentsInChildren<MonoBehaviour>(true)) if (mb) mb.enabled = false;
        foreach (var col in s.GetComponentsInChildren<Collider>(true)) if (col) col.enabled = false;
        return s;
    }
}
#endif
