#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// ドレインホール取得演出の主人公のクリップ hero_drainRitual.anim を組み立てる（2026-10-17 夜）。
/// DIMAZE > Animation > Build Drain Ritual Clip で作り直せる。キーポーズの確認画像は Render Drain Ritual Poses。
///
/// ■ きっかけ（本人）「めっちゃ背筋いい状態で渦触ってるし、驚いてるアニメもクオリティ低い」
///   前は待機のまま、腕と首だけを実行時に上書きしていた。腰・膝・背中が動かないので、棒立ちで触れているように見えた。
///
/// ■ 作り方
///   hero_idle（呼吸）を土台に、キーポーズ（腰の位置・背骨の曲げ・首・肩・手の位置・指・足の位置）を時間で補間し、
///   腕と脚は 2 本の骨の IK で解く（足は床に固定、手は肩からの位置で決める）。コマごとに全部の骨を焼く。
///   体の向きは +Z（前）、+X（右）。左手が球に触れる。
///   時間割は DrainOrbRitualDirector の v3（CoRitualV3）と同じ。
/// </summary>
public static class DrainRitualClipBuilder
{
    const string AnimDir = "Assets/_Project/RogueAI/Characters/Player/AnimesionHandoff/Animations/";
    public const string IdleClipPath = AnimDir + "hero_idle.anim";
    public const string FistClipPath = AnimDir + "hero_punchA.anim";
    public const string OutClipPath = AnimDir + "hero_drainRitual.anim";
    const string PlayerPrefabPath = "Assets/_Project/RogueAI/Characters/Player/Prefabs/Player.prefab";

    public const float Length = DrainRitualTimes.Length;
    const float Fps = 30f;
    const float FistTime = 0.25f;

    // ------------------------------------------------------------------ ポーズ

    /// <summary>1 つのキーポーズ。角度は度、位置はメートル。体の座標（x 右・y 上・z 前）。</summary>
    public class Pose
    {
        public float t;
        public Vector3 pelvis;          // 腰（torsoControl）をずらす
        public float pelvisPitch, pelvisYaw;
        public float spinePitch, spineYaw, spineRoll;
        public float chestPitch, chestYaw, chestRoll;
        public float neckPitch, neckYaw;
        public float headPitch, headYaw, headRoll;
        public float shrugL, shrugR;
        public float armL, armR;        // 0 = 待機の腕のまま、1 = 下の手の位置へ
        public Vector3 handL, handR;    // 肩からの手首の位置
        public Vector3 elbowL = new Vector3(-0.6f, -1f, -0.3f), elbowR = new Vector3(0.6f, -1f, -0.3f); // 肘が向く方向
        public Vector3 fingerL = new Vector3(0, -1, 0.3f), fingerR = new Vector3(0, -1, 0.3f);           // 指の先の向き
        public Vector3 palmL = new Vector3(1, 0, 0), palmR = new Vector3(-1, 0, 0);                    // 手のひらの向き
        public float curlL = 0f, curlR = 0f; // 0 = 待機の指、1 = 握りこぶし
        public Vector3 footL, footR;   // 足の置き場所のずらし（床の上）
        public float gripR;            // 1 = 右手で左の前腕をつかむ（handR の代わり）
        public float liftL, liftR;     // 足を運ぶときに浮かせる高さ（補間で決まる）
        public Pose Clone() => (Pose)MemberwiseClone();
    }

    public const float TTouch = DrainRitualTimes.TTouch, TBeat1 = DrainRitualTimes.TBeat1, TStartle = DrainRitualTimes.TStartle, TBeat2 = DrainRitualTimes.TBeat2, TLunge = DrainRitualTimes.TLunge, TLungeEnd = DrainRitualTimes.TLungeEnd, TEngulfEnd = DrainRitualTimes.TEngulfEnd, TConverge = DrainRitualTimes.TConverge, TConvergeEnd = DrainRitualTimes.TConvergeEnd, TWrapEnd = DrainRitualTimes.TWrapEnd, TArmUp = DrainRitualTimes.TArmUp, TArmUpEnd = DrainRitualTimes.TArmUpEnd, TGrow = DrainRitualTimes.TGrow, TGrowEnd = DrainRitualTimes.TGrowEnd, TEat = DrainRitualTimes.TEat, TEatEvery = DrainRitualTimes.TEatEvery, TShrink = DrainRitualTimes.TShrink, TShrinkEnd = DrainRitualTimes.TShrinkEnd, TGrant = DrainRitualTimes.TGrant, TFist = DrainRitualTimes.TFist, TEnd = DrainRitualTimes.TEnd;

    static List<Pose> s_keys;

    public static List<Pose> Keys()
    {
        if (s_keys != null) return s_keys;
        var k = new List<Pose>();
        var idle = new Pose { t = 0f };
        k.Add(idle);
        // ② 予備動作: 手を伸ばす前に、一瞬だけ重心を後ろへ引いて球を見る
        k.Add(new Pose { t = 0.28f, pelvis = new Vector3(0, -0.015f, -0.035f), spinePitch = -2, chestPitch = -1, neckPitch = 3, headPitch = 9, shrugL = 1 });

        // ① 近づいて、恐る恐る手を伸ばす（前の足に体重を乗せ、背中を丸めて覗き込む）
        var reach0 = new Pose
        {
            t = 0.55f, pelvis = new Vector3(0, -0.03f, 0.05f), spinePitch = 9, chestPitch = 5, neckPitch = 6, headPitch = 12,
            armL = 0.8f, handL = new Vector3(-0.02f, -0.26f, 0.32f), fingerL = new Vector3(0.1f, -0.4f, 1f), palmL = new Vector3(0.2f, -1f, 0.1f), curlL = 0.25f,
            footL = new Vector3(0, 0, 0.12f), shrugL = 2,
        };
        k.Add(reach0);
        var touch = new Pose
        {
            t = TTouch, pelvis = new Vector3(0.01f, -0.05f, 0.08f), spinePitch = 15, chestPitch = 7, spineYaw = -6, neckPitch = 6, headPitch = 14,
            armL = 1f, handL = new Vector3(0.04f, -0.14f, 0.5f), fingerL = new Vector3(0.05f, -0.15f, 1f), palmL = new Vector3(0.15f, -1f, 0.2f), curlL = 0.05f,
            footL = new Vector3(0, 0, 0.16f), shrugL = 3,
        };
        k.Add(touch);
        var hold = touch.Clone(); hold.t = TBeat1; hold.headPitch = 16; k.Add(hold);

        // ③ ドクン → 一拍 → ビクッ（腰を引き、背中を反らせ、肩をすくめて、手を胸へ引く。半歩下がる）
        var startle = new Pose
        {
            t = TStartle + 0.16f, pelvis = new Vector3(0, -0.07f, -0.11f), spinePitch = -9, chestPitch = -7, neckPitch = -5, headPitch = -9,
            shrugL = 14, shrugR = 12,
            armL = 1f, handL = new Vector3(0.05f, -0.16f, 0.21f), elbowL = new Vector3(-0.5f, -1f, -0.6f), fingerL = new Vector3(0.3f, 0.7f, 0.3f), palmL = new Vector3(0.6f, 0, -0.6f), curlL = 0.55f,
            armR = 0.9f, handR = new Vector3(-0.07f, -0.2f, 0.2f), elbowR = new Vector3(0.5f, -1f, -0.3f), fingerR = new Vector3(-0.2f, 0.8f, 0.4f), palmR = new Vector3(-0.2f, 0, 1f), curlR = 0.3f,
            footL = new Vector3(0, 0, -0.06f), footR = new Vector3(0.02f, 0, -0.04f),
        };
        k.Add(startle);
        // 身構えて、球から目を離さない（膝を曲げ、少し前かがみ）
        var wary = new Pose
        {
            t = 2.65f, pelvis = new Vector3(0, -0.09f, -0.06f), spinePitch = 7, chestPitch = 3, neckPitch = 2, headPitch = 9,
            shrugL = 7, shrugR = 6,
            armL = 1f, handL = new Vector3(0.05f, -0.21f, 0.25f), elbowL = new Vector3(-0.5f, -1f, -0.5f), fingerL = new Vector3(0.3f, 0.6f, 0.5f), palmL = new Vector3(0.6f, 0, -0.5f), curlL = 0.55f,
            armR = 1f, handR = new Vector3(-0.14f, -0.16f, 0.2f), elbowR = new Vector3(0.6f, -1f, -0.2f), fingerR = new Vector3(-0.15f, 1f, 0.15f), palmR = new Vector3(-0.1f, 0.1f, 1f), curlR = 0.15f,
            footL = new Vector3(0, 0, -0.06f), footR = new Vector3(0.02f, 0, -0.04f),
        };
        k.Add(wary);
        // 球が飛びかかる直前: 身構えが一瞬締まる（予備動作）
        var wary2 = wary.Clone(); wary2.t = TLunge - 0.02f; wary2.headPitch = 11; wary2.pelvis = new Vector3(0, -0.1f, -0.08f); wary2.shrugL = 9; wary2.shrugR = 8; k.Add(wary2);

        // ④-1 避けようとする（2026-10-18 本人「もっと主人公もよける感じで」）:
        //   右足を大きく後ろへ引き、腰を引いて上体を反らせ、顔を右へ背け、右腕で顔を庇う。左手だけ逃げ遅れる
        var dodge = new Pose
        {
            t = TLunge + 0.16f, pelvis = new Vector3(0.06f, -0.13f, -0.22f), spinePitch = -12, chestPitch = -8, spineYaw = 14, chestYaw = 10, spineRoll = -4,
            neckPitch = -6, neckYaw = 14, headPitch = -12, headYaw = 32, headRoll = -6,
            shrugL = 6, shrugR = 16,
            armL = 1f, handL = new Vector3(0.02f, -0.22f, 0.46f), elbowL = new Vector3(-0.5f, -1f, 0f), fingerL = new Vector3(0.1f, 0.2f, 1f), palmL = new Vector3(0.2f, -0.6f, 0.6f), curlL = -0.2f,
            armR = 1f, handR = new Vector3(-0.2f, 0.06f, 0.2f), elbowR = new Vector3(0.7f, -0.6f, 0.1f), fingerR = new Vector3(-0.3f, 1f, 0.2f), palmR = new Vector3(-0.3f, 0, 1f), curlR = 0.2f,
            footL = new Vector3(-0.02f, 0, -0.06f), footR = new Vector3(0.1f, 0, -0.38f),
        };
        k.Add(dodge);
        // ④-2 左手を捕まれて、前へ引き戻される（顔は背けたまま）
        var yank = new Pose
        {
            t = TLungeEnd + 0.12f, pelvis = new Vector3(0.05f, -0.12f, -0.06f), spinePitch = 16, chestPitch = 6, spineYaw = -6, neckPitch = 2, neckYaw = 10, headPitch = 8, headYaw = 22,
            shrugL = 0, shrugR = 12,
            armL = 1f, handL = new Vector3(0.02f, -0.2f, 0.6f), fingerL = new Vector3(0, -0.3f, 1f), palmL = new Vector3(0.2f, -1f, 0), curlL = -0.1f,
            armR = 1f, handR = new Vector3(-0.18f, 0f, 0.18f), elbowR = new Vector3(0.7f, -0.6f, 0.1f), fingerR = new Vector3(-0.3f, 1f, 0.2f), palmR = new Vector3(-0.3f, 0, 1f), curlR = 0.3f,
            footL = new Vector3(-0.02f, 0, 0.02f), footR = new Vector3(0.1f, 0, -0.34f),
        };
        k.Add(yank);
        // ④-3 全身を覆われてもがく: 背を丸めて縮こまり、右手で左肩の触手を掻きむしる
        var engulfed = new Pose
        {
            t = 3.6f, pelvis = new Vector3(0.03f, -0.17f, -0.1f), spinePitch = 20, chestPitch = 10, spineYaw = -8, spineRoll = 5, neckPitch = 10, neckYaw = -4, headPitch = 16, headYaw = 10,
            shrugL = 16, shrugR = 16,
            armL = 1f, handL = new Vector3(0.08f, -0.38f, 0.38f), elbowL = new Vector3(-0.5f, -1f, 0.1f), fingerL = new Vector3(0, -0.7f, 0.7f), palmL = new Vector3(0.3f, -0.7f, -0.3f), curlL = 0.7f,
            armR = 1f, handR = new Vector3(-0.36f, -0.12f, 0.12f), elbowR = new Vector3(0.6f, -1f, 0.2f), fingerR = new Vector3(-0.6f, -0.2f, 0.3f), palmR = new Vector3(-0.6f, 0, -0.4f), curlR = 0.75f,
            footL = new Vector3(-0.04f, 0, 0.0f), footR = new Vector3(0.08f, 0, -0.26f),
        };
        k.Add(engulfed);
        var engulfed2 = engulfed.Clone(); engulfed2.t = 4.05f; engulfed2.spineYaw = 6; engulfed2.headYaw = -12; engulfed2.spineRoll = -5; k.Add(engulfed2);
        // ④-4 触手が左腕へ集まる: 体が自由になって上体が起き、左腕を見る。右手で左の前腕をつかんで引き剥がそうとする
        var resist = new Pose
        {
            t = TConverge + 0.25f, pelvis = new Vector3(0.02f, -0.12f, -0.12f), spinePitch = 4, chestPitch = -2, spineYaw = -14, chestYaw = -8, neckPitch = 8, neckYaw = -12, headPitch = 22, headYaw = -22,
            shrugL = 4, shrugR = 10,
            armL = 1f, handL = new Vector3(0.06f, -0.36f, 0.42f), elbowL = new Vector3(-0.4f, -1f, 0.1f), fingerL = new Vector3(0, -0.7f, 0.7f), palmL = new Vector3(0.3f, -0.7f, -0.3f), curlL = 0.5f,
            armR = 1f, gripR = 1f, curlR = 0.85f,
            footL = new Vector3(-0.02f, 0, 0.0f), footR = new Vector3(0.06f, 0, -0.2f),
        };
        k.Add(resist);
        // ② 予備動作: 腕が持ち上がる前に、一度ぐっと沈んで腕が下へ引かれる
        var sink = resist.Clone(); sink.t = TConvergeEnd - 0.05f; sink.pelvis = new Vector3(0.02f, -0.16f, -0.1f); sink.spinePitch = 9; sink.headPitch = 24; sink.handL = new Vector3(0.05f, -0.44f, 0.36f); k.Add(sink);

        // ⑤ 腕が勝手に、妖精の方へ持ち上がる。右手は左の前腕を下から支えて踏ん張る（反動に耐える）
        var raise = new Pose
        {
            t = TArmUpEnd, pelvis = new Vector3(0.02f, -0.1f, -0.06f), spinePitch = 2, chestPitch = -4, spineYaw = -12, chestYaw = -12, neckPitch = -2, neckYaw = -6, headPitch = -6, headYaw = -10,
            shrugL = 8, shrugR = 6,
            armL = 1f, handL = new Vector3(0.05f, 0.12f, 0.6f), elbowL = new Vector3(-0.8f, -0.6f, 0), fingerL = new Vector3(0, 0.25f, 1f), palmL = new Vector3(0.15f, 0.1f, 1f), curlL = 0.15f,
            armR = 1f, gripR = 1f, curlR = 0.8f,
            footL = new Vector3(-0.02f, 0, 0.04f), footR = new Vector3(0.06f, 0, -0.22f),
        };
        k.Add(raise);
        var sustain = raise.Clone(); sustain.t = TShrink; sustain.pelvis = new Vector3(0.02f, -0.11f, -0.07f); k.Add(sustain);

        // ⑦ 渦が手に収まる。右手を離し、左の掌を胸の前で上へ向けて見つめる
        var palm = new Pose
        {
            t = TShrinkEnd + 0.25f, pelvis = new Vector3(0, -0.04f, 0.0f), spinePitch = 11, chestPitch = 4, spineYaw = -4, neckPitch = 8, headPitch = 22, headYaw = -6,
            shrugL = 3, shrugR = 1,
            armL = 1f, handL = new Vector3(0.2f, -0.1f, 0.3f), elbowL = new Vector3(-0.2f, -1f, -0.3f), fingerL = new Vector3(0.55f, 0.2f, 1f), palmL = new Vector3(0, 1f, 0.1f), curlL = 0.3f,
            armR = 0.3f, handR = new Vector3(0.02f, -0.5f, 0.06f), curlR = 0.2f,
            footL = new Vector3(-0.02f, 0, 0.02f), footR = new Vector3(0.03f, 0, -0.08f),
        };
        k.Add(palm);
        // ⑧ 取得: 息を吸って胸が上がる
        var breath = palm.Clone(); breath.t = TGrant + 0.5f; breath.chestPitch = -1; breath.spinePitch = 9; breath.shrugL = 5; breath.shrugR = 3; k.Add(breath);
        var hold2 = breath.Clone(); hold2.t = TFist; hold2.curlL = 0.05f; k.Add(hold2);
        // 掌を握って、顔を上げる（決意）
        var fist = breath.Clone(); fist.t = TFist + 0.35f; fist.curlL = 1f; fist.headPitch = 0; fist.neckPitch = 0; fist.headYaw = 0; fist.spinePitch = 2; fist.chestPitch = -3; fist.handL = new Vector3(0.15f, -0.17f, 0.24f); fist.fingerL = new Vector3(0.3f, 0.7f, 0.6f); fist.palmL = new Vector3(0.7f, 0, -0.5f); k.Add(fist);
        var fist2 = fist.Clone(); fist2.t = TEnd; k.Add(fist2);
        var end = new Pose { t = Length, footL = new Vector3(0, 0, 0), footR = new Vector3(0, 0, 0) };
        k.Add(end);
        s_keys = k;
        return k;
    }

    // ------------------------------------------------------------------ 補間

    static float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    /// <summary>キーの間のつなぎ方。ビクッ・飛びつきは速く、ほかはなめらかに。</summary>
    static float Ease(Pose a, Pose b, float u)
    {
        if (b.t - a.t < 0.25f)
            return 1f - Mathf.Pow(1f - Mathf.Clamp01(u), 3f); // 速く出て、すっと止まる
        return Smooth(u);
    }

    // ① 誇張（2026-10-18 本人「アニメーションのクオリティが低すぎる」）。ゲームのカメラの距離では 5〜15° の曲がりは動いて見えない
    const float ExPelvis = 1.35f, ExTorso = 1.6f, ExHead = 1.45f, ExShrug = 1.4f;

    public static Pose SampleRaw(float t)
    {
        Pose p = Sample(t);
        p.pelvis *= ExPelvis; p.pelvisPitch *= ExTorso; p.pelvisYaw *= ExTorso;
        p.spinePitch *= ExTorso; p.spineYaw *= ExTorso; p.spineRoll *= ExTorso;
        p.chestPitch *= ExTorso; p.chestYaw *= ExTorso; p.chestRoll *= ExTorso;
        p.neckPitch *= ExHead; p.neckYaw *= ExHead; p.headPitch *= ExHead; p.headYaw *= ExHead; p.headRoll *= ExHead;
        p.shrugL *= ExShrug; p.shrugR *= ExShrug;
        return p;
    }

    // ③ 自分の意思で動く所は、頭（視線）が体より先に向く。引っ張られる所は頭が遅れる（ばねのまま）
    static float HeadLeadWeight(float t)
    {
        float w = 0f;
        w = Mathf.Max(w, Window(t, 0f, 1.0f));      // 球を見てから手を伸ばす
        w = Mathf.Max(w, Window(t, 2.3f, 2.9f));    // 身構えて球を見据える
        w = Mathf.Max(w, Window(t, TConverge, TConverge + 0.5f)); // 左腕を見る
        w = Mathf.Max(w, Window(t, TShrink, TGrant + 0.3f));    // 掌を見る
        w = Mathf.Max(w, Window(t, TFist - 0.3f, TEnd - 0.1f)); // 前を見る
        return w;
    }

    static float Window(float t, float a, float b) => Smooth((t - a + 0.15f) / 0.15f) * (1f - Smooth((t - b) / 0.15f));
    const float HeadLead = 0.18f;

    // ------------------------------------------------------------------ ばね（2026-10-18 本人「動きが全体的に硬すぎる」）
    //
    // キーの間をなめらかな曲線でつなぐだけだと、全身が同じ瞬間に動き出して同じ瞬間に止まる＝ロボットに見える。
    // キーポーズを「目標」にして、体の部位ごとに強さの違うばねで追わせる:
    //   腰が先に動き、背骨・胸・首・頭・腕・手の順に少しずつ遅れてついてくる（重なり・フォロースルー）。
    //   減衰を少し弱くして、速い動き（ビクッ・引っ張られる）は行き過ぎてから戻る。
    //   足は床に置いたままにしたいので、足のばねはとても固くする。

    const float SpringDamping = 0.68f;
    const float SpringLead = 0.09f; // ばねの遅れのぶん、目標を少し先取りする（触れる瞬間などをずらさない）

    static float[] Flatten(Pose p)
    {
        var v = new List<float>(64);
        void V(Vector3 x) { v.Add(x.x); v.Add(x.y); v.Add(x.z); }
        V(p.pelvis); v.Add(p.pelvisPitch); v.Add(p.pelvisYaw);
        v.Add(p.spinePitch); v.Add(p.spineYaw); v.Add(p.spineRoll);
        v.Add(p.chestPitch); v.Add(p.chestYaw); v.Add(p.chestRoll);
        v.Add(p.neckPitch); v.Add(p.neckYaw);
        v.Add(p.headPitch); v.Add(p.headYaw); v.Add(p.headRoll);
        v.Add(p.shrugL); v.Add(p.shrugR); v.Add(p.armL); v.Add(p.armR);
        V(p.handL); V(p.handR); V(p.elbowL); V(p.elbowR); V(p.fingerL); V(p.fingerR); V(p.palmL); V(p.palmR);
        v.Add(p.curlL); v.Add(p.curlR); V(p.footL); V(p.footR); v.Add(p.gripR); v.Add(p.liftL); v.Add(p.liftR);
        return v.ToArray();
    }

    static Pose Unflatten(float[] v, float t)
    {
        int i = 0;
        Vector3 V() { var x = new Vector3(v[i], v[i + 1], v[i + 2]); i += 3; return x; }
        var p = new Pose { t = t };
        p.pelvis = V(); p.pelvisPitch = v[i++]; p.pelvisYaw = v[i++];
        p.spinePitch = v[i++]; p.spineYaw = v[i++]; p.spineRoll = v[i++];
        p.chestPitch = v[i++]; p.chestYaw = v[i++]; p.chestRoll = v[i++];
        p.neckPitch = v[i++]; p.neckYaw = v[i++];
        p.headPitch = v[i++]; p.headYaw = v[i++]; p.headRoll = v[i++];
        p.shrugL = v[i++]; p.shrugR = v[i++]; p.armL = Mathf.Clamp01(v[i++]); p.armR = Mathf.Clamp01(v[i++]);
        p.handL = V(); p.handR = V(); p.elbowL = V(); p.elbowR = V(); p.fingerL = V(); p.fingerR = V(); p.palmL = V(); p.palmR = V();
        p.curlL = v[i++]; p.curlR = v[i++]; p.footL = V(); p.footR = V(); p.gripR = Mathf.Clamp01(v[i++]); p.liftL = Mathf.Max(0f, v[i++]); p.liftR = Mathf.Max(0f, v[i++]);
        return p;
    }

    /// <summary>要素ごとのばねの固さ（固有角振動数 rad/s）。大きいほど速くついてくる。</summary>
    static float[] Omegas()
    {
        var w = new List<float>(64);
        void N(int n, float o) { for (int k = 0; k < n; k++) w.Add(o); }
        N(3, 14f); N(2, 13f);          // 腰
        N(3, 12f);                     // 背骨
        N(3, 10.5f);                   // 胸
        N(2, 9.5f);                    // 首
        N(3, 8.2f);                    // 頭（いちばん遅れる）
        N(2, 10f); N(2, 12f);          // 肩・腕の重み
        N(6, 10f);                     // 手の位置
        N(6, 9f);                      // 肘
        N(6, 7.5f); N(6, 7.5f);        // 指の向き・手のひら（手首が最後についてくる）
        N(2, 11f);                     // 指の握り
        N(6, 40f);                     // 足（床に置いたまま）
        N(1, 12f); N(2, 40f);          // つかむ・足の浮き
        return w.ToArray();
    }

    static List<float[]> s_sim;

    static void Simulate()
    {
        s_sim = new List<float[]>();
        int frames = Mathf.CeilToInt(Length * Fps) + 2;
        float[] om = Omegas();
        float[] x = Flatten(SampleRaw(0f));
        float[] vel = new float[x.Length];
        const int Sub = 6;
        float h = 1f / (Fps * Sub);
        for (int f = 0; f <= frames; f++)
        {
            s_sim.Add((float[])x.Clone());
            for (int sub = 0; sub < Sub; sub++)
            {
                float tt = f / Fps + sub * h;
                float[] target = Flatten(SampleRaw(tt + SpringLead));
                float hl = HeadLeadWeight(tt);
                if (hl > 0f)
                {
                    float[] ahead = Flatten(SampleRaw(tt + SpringLead + HeadLead));
                    for (int i = 11; i <= 15; i++) target[i] = Mathf.Lerp(target[i], ahead[i], hl);
                }
                for (int i = 0; i < x.Length; i++)
                {
                    float w0 = (i >= 11 && i <= 15) ? Mathf.Lerp(om[i], 14f, hl) : om[i];
                    float acc = w0 * w0 * (target[i] - x[i]) - 2f * SpringDamping * w0 * vel[i];
                    vel[i] += acc * h;
                    x[i] += vel[i] * h;
                }
            }
        }
    }

    /// <summary>ばねで追わせた後のポーズ。</summary>
    public static Pose Simulated(float t)
    {
        if (s_sim == null) Simulate();
        float ft = Mathf.Clamp(t * Fps, 0f, s_sim.Count - 1.001f);
        int a = Mathf.FloorToInt(ft);
        float u = ft - a;
        float[] A = s_sim[a], B = s_sim[a + 1];
        var r = new float[A.Length];
        for (int i = 0; i < r.Length; i++) r[i] = Mathf.Lerp(A[i], B[i], u);
        return Unflatten(r, t);
    }

    public static Pose Sample(float t)
    {
        var k = Keys();
        if (t <= k[0].t) return k[0].Clone();
        for (int i = 0; i < k.Count - 1; i++)
        {
            if (t > k[i + 1].t) continue;
            Pose a = k[i], b = k[i + 1];
            float u = Ease(a, b, (t - a.t) / Mathf.Max(1e-4f, b.t - a.t));
            return Lerp(a, b, u, t);
        }
        return k[k.Count - 1].Clone();
    }

    static Pose Lerp(Pose a, Pose b, float u, float t)
    {
        var p = new Pose { t = t };
        p.pelvis = Vector3.Lerp(a.pelvis, b.pelvis, u);
        p.pelvisPitch = Mathf.Lerp(a.pelvisPitch, b.pelvisPitch, u); p.pelvisYaw = Mathf.Lerp(a.pelvisYaw, b.pelvisYaw, u);
        p.spinePitch = Mathf.Lerp(a.spinePitch, b.spinePitch, u); p.spineYaw = Mathf.Lerp(a.spineYaw, b.spineYaw, u); p.spineRoll = Mathf.Lerp(a.spineRoll, b.spineRoll, u);
        p.chestPitch = Mathf.Lerp(a.chestPitch, b.chestPitch, u); p.chestYaw = Mathf.Lerp(a.chestYaw, b.chestYaw, u); p.chestRoll = Mathf.Lerp(a.chestRoll, b.chestRoll, u);
        p.neckPitch = Mathf.Lerp(a.neckPitch, b.neckPitch, u); p.neckYaw = Mathf.Lerp(a.neckYaw, b.neckYaw, u);
        p.headPitch = Mathf.Lerp(a.headPitch, b.headPitch, u); p.headYaw = Mathf.Lerp(a.headYaw, b.headYaw, u); p.headRoll = Mathf.Lerp(a.headRoll, b.headRoll, u);
        p.shrugL = Mathf.Lerp(a.shrugL, b.shrugL, u); p.shrugR = Mathf.Lerp(a.shrugR, b.shrugR, u);
        p.armL = Mathf.Lerp(a.armL, b.armL, u); p.armR = Mathf.Lerp(a.armR, b.armR, u);
        p.handL = Vector3.Lerp(a.armL > 0 ? a.handL : b.handL, b.armL > 0 ? b.handL : a.handL, u);
        p.handR = Vector3.Lerp(a.armR > 0 ? a.handR : b.handR, b.armR > 0 ? b.handR : a.handR, u);
        // ④ 手はまっすぐ線の上を動かさない。動く距離に応じて、上と外へ少しふくらんだ弧を通す
        {
            float arcL = (b.handL - a.handL).magnitude * Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI);
            float arcR = (b.handR - a.handR).magnitude * Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI);
            p.handL += new Vector3(-0.12f, 0.28f, 0f) * arcL;
            p.handR += new Vector3(0.12f, 0.28f, 0f) * arcR;
        }
        p.elbowL = Vector3.Slerp(a.elbowL.normalized, b.elbowL.normalized, u); p.elbowR = Vector3.Slerp(a.elbowR.normalized, b.elbowR.normalized, u);
        p.fingerL = Vector3.Slerp(a.fingerL.normalized, b.fingerL.normalized, u); p.fingerR = Vector3.Slerp(a.fingerR.normalized, b.fingerR.normalized, u);
        p.palmL = Vector3.Slerp(a.palmL.normalized, b.palmL.normalized, u); p.palmR = Vector3.Slerp(a.palmR.normalized, b.palmR.normalized, u);
        p.curlL = Mathf.Lerp(a.curlL, b.curlL, u); p.curlR = Mathf.Lerp(a.curlR, b.curlR, u);
        p.footL = Vector3.Lerp(a.footL, b.footL, u); p.footR = Vector3.Lerp(a.footR, b.footR, u);
        p.gripR = Mathf.Lerp(a.gripR, b.gripR, u);
        // 足を運ぶときだけ浮かせる
        p.liftL = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI) * Mathf.Min(0.07f, (b.footL - a.footL).magnitude * 0.5f);
        p.liftR = Mathf.Sin(Mathf.Clamp01(u) * Mathf.PI) * Mathf.Min(0.07f, (b.footR - a.footR).magnitude * 0.5f);
        return p;
    }

    // 生きている揺れ（キーの上に足す）: 触れて止めた間の指の震え、絡み付かれた腕の震え、吸うたびの反動
    static void AddLife(Pose p, float t)
    {
        // ③ 止めの時間を「生きている止め」に
        {
            // 触れて止める間: 息を止め（呼吸を弱める）、じわっと前へ乗り出し、指先がかすかに震える
            float hold = Smooth((t - TTouch) / 0.2f) * (1f - Smooth((t - TBeat1) / 0.1f));
            p.pelvis.z += 0.03f * Smooth((t - TTouch) / 0.8f) * hold;
            p.handL.z += 0.025f * Smooth((t - TTouch) / 0.8f) * hold;
            p.headPitch += 4f * Smooth((t - TTouch) / 0.8f) * hold;
            p.handL += new Vector3(Mathf.Sin(t * 71f), Mathf.Sin(t * 53f + 1f), 0) * 0.0035f * hold;
            // 妖精を吸う間: 反動に耐えて踏ん張り直す（重心が左右へ揺れる）、肩で息をする
            float suck = Smooth((t - TGrowEnd) / 0.3f) * (1f - Smooth((t - TShrink) / 0.3f));
            float sway = Mathf.Sin((t - TGrowEnd) * Mathf.PI * 2f / 1.6f);
            p.pelvis.x += 0.02f * sway * suck; p.spineRoll += 2.5f * sway * suck; p.headRoll -= 2f * sway * suck;
            float heave = Mathf.Sin(t * Mathf.PI * 2f / 1.1f);
            p.shrugL += 4f * heave * suck; p.shrugR += 4f * heave * suck; p.chestPitch -= 2f * heave * suck;
            p.pelvis.y -= 0.012f * (0.5f + 0.5f * Mathf.Sin(t * Mathf.PI * 2f / 2.3f)) * suck;
            // 掌を見る間: 深い呼吸、指がゆっくり丸まっていく、首がかすかに傾く
            float look = Smooth((t - TShrinkEnd) / 0.3f) * (1f - Smooth((t - TFist) / 0.2f));
            float deep = Mathf.Sin((t - TShrinkEnd) * Mathf.PI * 2f / 1.8f);
            p.chestPitch -= 2.5f * deep * look; p.shrugL += 2.5f * deep * look; p.shrugR += 2.5f * deep * look;
            p.curlL += 0.18f * Smooth((t - TShrinkEnd) / 1.6f) * look; p.headRoll += 4f * Smooth((t - TGrant) / 1f) * look;
        }
        float breathHold = 1f - 0.8f * (Smooth((t - TTouch) / 0.2f) * (1f - Smooth((t - TBeat1) / 0.1f)));
        // 止めている間も止めない: 呼吸（胸と背中）・重心の左右の揺れ・頭の小さな動き
        float breath = Mathf.Sin(t * Mathf.PI * 2f / 3.1f) * breathHold;
        p.chestPitch += -1.4f * breath; p.spinePitch += 0.6f * breath; p.shrugL += 1.2f * breath; p.shrugR += 1.2f * breath;
        p.pelvis.x += 0.009f * Mathf.Sin(t * Mathf.PI * 2f / 4.3f + 0.7f);
        p.headYaw += 2.2f * (Mathf.PerlinNoise(t * 0.55f, 3.1f) - 0.5f) * 2f;
        p.headPitch += 1.6f * (Mathf.PerlinNoise(7.3f, t * 0.6f) - 0.5f) * 2f;
        p.headRoll += 1.4f * (Mathf.PerlinNoise(t * 0.4f, 11.7f) - 0.5f) * 2f;
        // 振り払おうとする（3.1〜4.1）
        // 全身を覆われてもがく（体ごと左右へ振る）→ 腕へ集まる間は腕だけ振り払う
        float thrash = Smooth((t - TLungeEnd - 0.1f) / 0.15f) * (1f - Smooth((t - TConverge) / 0.3f));
        if (thrash > 0f)
        {
            float a1 = Mathf.Sin(t * 19f), a2 = Mathf.Sin(t * 31f + 1.3f);
            p.spineYaw += (7f * a1 + 2.5f * a2) * thrash; p.spineRoll += 4f * Mathf.Sin(t * 23f + 0.4f) * thrash;
            p.headYaw += 9f * Mathf.Sin(t * 17f + 2f) * thrash; p.headPitch += 4f * a2 * thrash;
            p.handL += new Vector3(0.06f * a1, 0.04f * a2, 0.03f * Mathf.Sin(t * 13f)) * thrash;
            p.handR += new Vector3(0.05f * Mathf.Sin(t * 21f), 0.05f * Mathf.Sin(t * 27f + 0.6f), 0) * thrash;
        }
        float shake = Smooth((t - TConverge) / 0.15f) * (1f - Smooth((t - (TConvergeEnd - 0.2f)) / 0.2f));
        if (shake > 0f)
        {
            p.handL += new Vector3(Mathf.Sin(t * 41f) * 0.045f, Mathf.Sin(t * 29f + 1f) * 0.03f, 0) * shake;
            p.spineYaw += Mathf.Sin(t * 41f) * 4f * shake;
        }
        // 腕が持ち上がる間の震え（勝手に動かされている）と、吸っている間の小さな震え
        float tremble = Smooth((t - TArmUp) / 0.2f) * (1f - Smooth((t - TShrink) / 0.4f));
        if (tremble > 0f)
        {
            float a = t < TGrowEnd ? 0.018f : 0.008f;
            p.handL += new Vector3(Mathf.PerlinNoise(t * 9f, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, t * 9f) - 0.5f, 0) * (a * 2f) * tremble;
        }
        // 1 匹吸うたびの反動（体が少し押し戻される）
        for (int i = 0; i < 3; i++)
        {
            float e = t - (TEat + 0.8f + i * TEatEvery); // 吸い込まれて届く瞬間
            if (e < 0f || e > 0.45f) continue;
            float k = Mathf.Exp(-e * 9f) * Mathf.Sin(Mathf.Min(1f, e / 0.06f) * Mathf.PI * 0.5f);
            p.pelvis.z -= 0.035f * k; p.spinePitch -= 4f * k; p.handL.z -= 0.05f * k; p.handL.y += 0.03f * k; p.headPitch -= 3f * k;
        }
        // 開いた瞬間の反動
        {
            float e = t - TGrow;
            if (e >= 0f && e < 0.6f)
            {
                float k = Mathf.Exp(-e * 6f) * Mathf.Sin(Mathf.Min(1f, e / 0.08f) * Mathf.PI * 0.5f);
                p.pelvis.z -= 0.06f * k; p.spinePitch -= 6f * k; p.handL.z -= 0.07f * k; p.handL.y += 0.05f * k;
            }
        }
    }

    // ------------------------------------------------------------------ 骨

    internal class Rig
    {
        public Transform root, torso, hips, spine, chest, neck, head, shL, shR, uaL, faL, hL, uaR, faR, hR, thL, snL, ftL, thR, snR, ftR;
        public readonly List<Transform> fingersL = new List<Transform>(), fingersR = new List<Transform>();
        public readonly List<Transform> all = new List<Transform>();
        public readonly Dictionary<Transform, string> path = new Dictionary<Transform, string>();
        public Vector3 handFingerL, handPalmL, handFingerR, handPalmR; // 手の骨の中での指の向き・手のひらの向き
        public Quaternion[] fistL, fistR;
        public Vector3 foot0L, foot0R; public Quaternion footRot0L, footRot0R;
        public Body body;
        public Vector3 corrTL, corrTR, corrPL, corrPR;
        public Hair hair;
    }

    static Rig Resolve(GameObject hero, AnimationClip idle, AnimationClip fistClip)
    {
        var r = new Rig { root = hero.transform };
        var rotPaths = new HashSet<string>();
        foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(idle))
            if (b.propertyName == "m_LocalRotation.x") rotPaths.Add(b.path);
        foreach (Transform t in hero.GetComponentsInChildren<Transform>(true))
        {
            string p = PathOf(hero.transform, t);
            if (rotPaths.Contains(p)) { r.all.Add(t); r.path[t] = p; }
            switch (t.name)
            {
                case "torsoControl": r.torso = t; break;
                case "hipsControl": r.hips = t; break;
                case "spine": r.spine = t; break;
                case "chest": r.chest = t; break;
                case "neck": r.neck = t; break;
                case "head": r.head = t; break;
                case "shoulder.L": r.shL = t; break;
                case "shoulder.R": r.shR = t; break;
                case "upper_arm.L": r.uaL = t; break;
                case "forearm.L": r.faL = t; break;
                case "hand.L": r.hL = t; break;
                case "upper_arm.R": r.uaR = t; break;
                case "forearm.R": r.faR = t; break;
                case "hand.R": r.hR = t; break;
                case "thigh.L": r.thL = t; break;
                case "shin.L": r.snL = t; break;
                case "foot.L": r.ftL = t; break;
                case "thigh.R": r.thR = t; break;
                case "shin.R": r.snR = t; break;
                case "foot.R": r.ftR = t; break;
            }
        }
        foreach (Transform t in r.hL.GetComponentsInChildren<Transform>(true)) if (t != r.hL && r.path.ContainsKey(t)) r.fingersL.Add(t);
        foreach (Transform t in r.hR.GetComponentsInChildren<Transform>(true)) if (t != r.hR && r.path.ContainsKey(t) && !t.name.StartsWith("Cylinder") && t.name != "Empty") r.fingersR.Add(t);

        // 握りこぶし
        // 2026-10-18: punchA の左手はほぼ開いていた（中指の曲がり 4°）。左の握りは guard（60°）、右は punchA（60°）から取る
        fistClip.SampleAnimation(hero, FistTime);
        r.fistR = r.fingersR.ConvertAll(t => t.localRotation).ToArray();
        Vector3 fistTipR = r.hR.InverseTransformPoint(Find(r.hR, "MFC.R").position);
        var guardClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "hero_guard.anim");
        if (guardClip != null) guardClip.SampleAnimation(hero, 0.02f);
        r.fistL = r.fingersL.ConvertAll(t => t.localRotation).ToArray();
        Vector3 fistTipL = r.hL.InverseTransformPoint(Find(r.hL, "MFC.L").position);

        idle.SampleAnimation(hero, 0f);
        Vector3 openTipL = r.hL.InverseTransformPoint(Find(r.hL, "MFC.L").position);
        Vector3 openTipR = r.hR.InverseTransformPoint(Find(r.hR, "MFC.R").position);
        r.handFingerL = r.hL.InverseTransformDirection(Find(r.hL, "MF.L").position - r.hL.position).normalized;
        r.handFingerR = r.hR.InverseTransformDirection(Find(r.hR, "MF.R").position - r.hR.position).normalized;
        r.handPalmL = Vector3.ProjectOnPlane(fistTipL - openTipL, r.handFingerL).normalized;
        r.handPalmR = Vector3.ProjectOnPlane(fistTipR - openTipR, r.handFingerR).normalized;
        r.foot0L = r.ftL.position; r.foot0R = r.ftR.position; r.footRot0L = r.ftL.rotation; r.footRot0R = r.ftR.rotation;
        r.body = Body.Build(hero, r);
        r.hair = Hair.Build(r);
        return r;
    }

    static Transform Find(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return root;
    }

    // ------------------------------------------------------------------ ポーズを骨へ

    static void Rotate(Transform t, float pitch, float yaw, float roll)
    {
        if (t == null) return;
        Quaternion q = Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(pitch, Vector3.right) * Quaternion.AngleAxis(roll, Vector3.forward);
        t.rotation = q * t.rotation;
    }

    // ------------------------------------------------------------------ 手付け・モーキャプのクリップをつなぐ（2026-10-18 v7）
    // 数字で決めたポーズ（v6 まで）は演技にならなかった（ネットで調べても、演技は手付けかモーキャプで作るもの）。
    // そこで体の芯は、アニメーターが作った主人公のクリップと Mixamo のモーキャプ（主人公の骨へ移したもの）をつないで作り、
    // コードは つなぎ・伸ばし・指の握り・めり込み直し・髪 だけを受け持つ。false で v6 の数字のポーズへ戻る。
    public static bool s_useSeq = true;
    const string MixDir = "Assets/_Project/RogueAI/Characters/Player/Mixamo/Hero/";
    internal struct Seg
    {
        public string clip; public float t0, t1, c0, c1, fade, keepXZ;
        public float stance;  // 下半身を主人公の手付けの「足を開いて踏ん張る」立ち方へ寄せる割合（Mixamo の内股・腰のくねりを消す）
        public float tense;   // 指を半分握る（力の入った手。開いた指＋反った手首は なよっと見えた）
        public float wrist;   // 手首の反りを前腕へまっすぐ戻す割合
        public Seg(string clip, float t0, float t1, float c0, float c1, float fade, float keepXZ = 0.5f, float stance = 0f, float tense = 0f, float wrist = 0f)
        { this.clip = clip; this.t0 = t0; this.t1 = t1; this.c0 = c0; this.c1 = c1; this.fade = fade; this.keepXZ = keepXZ; this.stance = stance; this.tense = tense; this.wrist = wrist; }
    }
    static Seg[] Sequence()
    {
        string A = AnimDir, M = MixDir + "hero_mx_";
        return new[]
        {
            new Seg(A + "hero_idle.anim",        0.00f, 0.30f, 0.02f, 0.30f, 0.00f),
            // 手を伸ばして渦に触れる（左手）→ 触れたまま、じわっと乗り出す
            new Seg(A + "hero_spellCastA.anim",  0.30f, TTouch, 0.12f, 0.30f, 0.25f, 0.35f),
            new Seg(A + "hero_spellCastA.anim",  TTouch, TStartle, 0.30f, 0.62f, 0.00f, 0.35f),
            // ドクン→ビクッ（のけぞって身を縮める）
            new Seg(A + "hero_hit.anim",         TStartle, TStartle + 0.4f, 0.04f, 0.26f, 0.08f),
            // 身構える（腰を落として腕で前をかばう。主人公の手付け）
            new Seg(A + "hero_guard.anim",       TStartle + 0.4f, TLunge, 0.10f, 0.90f, 0.30f, 0.5f, 0f, 0.5f, 0f),
            // 飛びかかられる: 腕で顔をかばう → 背中を反らせて呑まれる
            new Seg(A + "hero_spellCastC.anim",  TLunge, TLungeEnd, 0.10f, 0.32f, 0.06f),
            new Seg(A + "hero_backDamage.anim",  TLungeEnd, TEngulfEnd, 0.05f, 0.36f, 0.06f, 0.5f, 1.0f),
            // 全身を覆われて、頭を抱えてもがく → 力が腕へ集まり、顔を上げる（上半身だけ Mixamo、脚は踏ん張る）
            new Seg(M + "Agony.anim",            TEngulfEnd, TConverge, 0.25f, 1.55f, 0.20f, 0.5f, 1.0f, 0.6f, 0.6f),
            new Seg(M + "Agony.anim",            TConverge, TArmUp, 1.55f, 2.70f, 0.00f, 0.5f, 1.0f, 0.6f, 0.6f),
            // 左腕を突き出して、腰を落として吸い続ける（主人公の手付けの構え。腕は演出側で 1 匹ずつ妖精へ振り向ける）
            new Seg(A + "hero_spellCastB.anim",  TArmUp, TShrink, 0.10f, 0.80f, 0.25f, 0.3f, 0f, 0.2f, 0f),
            // 渦が閉じる: 振り払うように腕を下ろし、我に返る
            new Seg(M + "Focus.anim",            TShrink, TGrant, 2.55f, 3.45f, 0.30f, 0.5f, 1.0f, 0.5f, 0.6f),
            // 腕を確かめる（体は待機の立ち方。左腕・右手・頭は ArmCheck で動かす）→ 握る
            new Seg(A + "hero_idle.anim",        TGrant, Length + 0.1f, 0.10f, 2.00f, 0.40f, 0.5f, 0.4f),
        };
    }
    static Seg[] s_segs; static Dictionary<string, AnimationClip> s_clips; static Dictionary<string, Vector3> s_hipRef;
    static Vector3 s_idleHip; static bool s_idleHipOk;

    static AnimationClip SegClip(string path)
    {
        if (s_clips == null) s_clips = new Dictionary<string, AnimationClip>();
        if (!s_clips.TryGetValue(path, out AnimationClip c)) { c = AssetDatabase.LoadAssetAtPath<AnimationClip>(path); s_clips[path] = c; }
        return c;
    }

    /// <summary>1 つの区間を時刻 t で置き、全部の骨の回転と腰の位置を読む。クリップごとの立ち位置のずれは消す。</summary>
    static void SampleSeg(Rig r, GameObject hero, AnimationClip idle, Seg s, float t, Quaternion[] rot, out Vector3 torsoLocal)
    {
        AnimationClip clip = SegClip(s.clip);
        float u = Mathf.Clamp01((t - s.t0) / Mathf.Max(1e-4f, s.t1 - s.t0));
        float ct = Mathf.Lerp(s.c0, s.c1, u);
        if (s_hipRef == null) s_hipRef = new Dictionary<string, Vector3>();
        string key = s.clip + "@" + s.c0;
        idle.SampleAnimation(hero, 0.02f);
        if (!s_idleHipOk)
        {
            s_idleHip = hero.transform.InverseTransformPoint(r.torso.position); s_idleHipOk = true;
            s_anc = new List<(Transform t, Vector3 p, Quaternion q)>();
            for (Transform a = r.torso.parent; a != null && a != hero.transform; a = a.parent) s_anc.Add((a, a.localPosition, a.localRotation));
        }
        if (clip == null) { for (int i = 0; i < r.all.Count; i++) rot[i] = r.all[i].localRotation; torsoLocal = r.torso.localPosition; return; }
        if (!s_hipRef.ContainsKey(key)) { SampleRooted(r, hero, clip, s.c0); s_hipRef[key] = hero.transform.InverseTransformPoint(r.torso.position); idle.SampleAnimation(hero, 0.02f); }
        SampleRooted(r, hero, clip, ct);
        Vector3 hip = hero.transform.InverseTransformPoint(r.torso.position), h0 = s_hipRef[key];
        Vector3 want = new Vector3(s_idleHip.x + (hip.x - h0.x) * s.keepXZ, hip.y, s_idleHip.z + (hip.z - h0.z) * s.keepXZ);
        r.torso.position = hero.transform.TransformPoint(want);
        for (int i = 0; i < r.all.Count; i++) rot[i] = r.all[i].localRotation;
        torsoLocal = r.torso.localPosition;
    }

    static List<(Transform t, Vector3 p, Quaternion q)> s_anc;
    /// <summary>クリップを置き、腰より上の親（hips.002 など。手付けのクリップは立ち位置の移動をここに持つ）を待機の値へ戻す。
    /// 腰の向き・位置は世界で保つので、姿勢は変わらない。</summary>
    static void SampleRooted(Rig r, GameObject hero, AnimationClip clip, float ct)
    {
        clip.SampleAnimation(hero, ct);
        Vector3 wp = r.torso.position; Quaternion wr = r.torso.rotation;
        foreach (var a in s_anc) { a.t.localPosition = a.p; a.t.localRotation = a.q; }
        r.torso.SetPositionAndRotation(wp, wr);
    }

    const string StanceClip = AnimDir + "hero_spellCastB.anim"; const float StanceTime = 0.4f;
    static Quaternion[] s_stance; static bool[] s_lower; static int s_torsoIdx = -1, s_hLIdx = -1, s_hRIdx = -1; static Quaternion s_idleHandL, s_idleHandR;

    /// <summary>区間の姿勢（下半身を踏ん張る立ち方へ寄せ、手首をまっすぐへ寄せたもの）。</summary>
    static void SegPose(Rig r, GameObject hero, AnimationClip idle, Seg s, float t, Quaternion[] rot, out Vector3 pos)
    {
        int n = r.all.Count;
        if (s_lower == null || s_lower.Length != n)
        {
            s_lower = new bool[n]; Transform hc = null;
            foreach (var x in r.all) if (x.name == "hipsControl") hc = x;
            for (int i = 0; i < n; i++)
            {
                for (Transform a = r.all[i]; a != null; a = a.parent) if (a == hc) { s_lower[i] = true; break; }
                if (r.all[i] == r.torso) s_torsoIdx = i; if (r.all[i] == r.hL) s_hLIdx = i; if (r.all[i] == r.hR) s_hRIdx = i;
            }
            var st = new Seg(StanceClip, 0, 1, StanceTime, StanceTime, 0); s_stance = new Quaternion[n];
            SampleSeg(r, hero, idle, st, 0f, s_stance, out _);
            idle.SampleAnimation(hero, 0.02f); s_idleHandL = r.hL.localRotation; s_idleHandR = r.hR.localRotation;
        }
        SampleSeg(r, hero, idle, s, t, rot, out pos);
        if (s.stance > 0f)
        {
            for (int i = 0; i < n; i++) if (s_lower[i]) rot[i] = Quaternion.Slerp(rot[i], s_stance[i], s.stance);
            // 腰のひねり・傾き（くねり）を半分戻す。前かがみ（向き）は残す
            if (s_torsoIdx >= 0) rot[s_torsoIdx] = Quaternion.Slerp(rot[s_torsoIdx], s_stance[s_torsoIdx], s.stance * 0.5f);
        }
        if (s.wrist > 0f)
        {
            // 手首: 待機の手の向き（前腕にまっすぐ）へ寄せる
            if (s_hLIdx >= 0) rot[s_hLIdx] = Quaternion.Slerp(rot[s_hLIdx], s_idleHandL, s.wrist);
            if (s_hRIdx >= 0) rot[s_hRIdx] = Quaternion.Slerp(rot[s_hRIdx], s_idleHandR, s.wrist);
        }
    }

    static Quaternion[] s_rotA, s_rotB;
    static void ApplySeq(Rig r, GameObject hero, AnimationClip idle, float t)
    {
        if (s_segs == null) s_segs = Sequence();
        int n = r.all.Count;
        if (s_rotA == null || s_rotA.Length != n) { s_rotA = new Quaternion[n]; s_rotB = new Quaternion[n]; }
        int k = 0; for (int i = 0; i < s_segs.Length; i++) if (t >= s_segs[i].t0) k = i;
        Seg cur = s_segs[k];
        SegPose(r, hero, idle, cur, t, s_rotA, out Vector3 posA);
        float w = 1f; float tense = cur.tense;
        if (k > 0 && cur.fade > 0f && t < cur.t0 + cur.fade)
        {
            // つなぎ目: 前の区間の最後の姿勢から、なめらかに溶かす
            SegPose(r, hero, idle, s_segs[k - 1], s_segs[k - 1].t1, s_rotB, out Vector3 posB);
            w = Smooth((t - cur.t0) / cur.fade);
            tense = Mathf.Lerp(s_segs[k - 1].tense, cur.tense, w);
            for (int i = 0; i < n; i++) s_rotA[i] = Quaternion.Slerp(s_rotB[i], s_rotA[i], w);
            posA = Vector3.Lerp(posB, posA, w);
        }
        for (int i = 0; i < n; i++) r.all[i].localRotation = s_rotA[i];
        r.torso.localPosition = posA;
        ArmCheck(r, t);
        // 拳を握る
        float fist = Smooth((t - TFist) / 0.35f);
        float cl = Mathf.Max(fist, tense), cr = Mathf.Max(fist * 0.6f, tense);
        if (cl > 0f) Curl(r.fingersL, r.fistL, cl);
        if (cr > 0f) Curl(r.fingersR, r.fistR, cr);
        // めり込み直し（手の位置と向きは保ったまま、肘と手首を体の外へ）
        if (s_fixCollisions)
        {
            FixInPlace(r, true); FixInPlace(r, false);
        }
    }

    /// <summary>
    /// 最後: 力が宿った左腕を確かめる（2026-10-18 本人「探す仕草じゃなくて腕を確認する感じに」）。
    /// 左の前腕を胸の前へ持ち上げて、手の甲 → 掌 とひっくり返して見つめ、拳を握る。右手は左の前腕に添える。頭は手を追う。
    /// </summary>
    static void ArmCheck(Rig r, float t)
    {
        float up = Smooth((t - TGrant) / 0.55f);
        if (up <= 0f) return;
        float turn = Smooth((t - (TGrant + 0.55f)) / 0.6f);           // 手の甲 → 掌
        float fist = Smooth((t - TFist) / 0.35f);
        float lower = Smooth((t - (TFist + 0.5f)) / 0.6f) * 0.35f;     // 握ったら少し下ろして、前を見る
        Vector3 chest = r.chest.position;
        // 左手: 胸の前・あごの高さ。前腕は体の前を横切る（肘は外・下）
        Vector3 hand = chest + new Vector3(0.07f, 0.13f - lower * 0.25f, 0.27f);
        hand += new Vector3(Mathf.Sin(t * 2.1f), Mathf.Sin(t * 2.9f + 1f), 0f) * 0.006f; // 止めない（わずかに揺れる）
        Vector3 pole = r.uaL.position + new Vector3(-0.35f, -0.35f, 0.05f);
        Quaternion uaQ = r.uaL.rotation, faQ = r.faL.rotation, hQ = r.hL.rotation;
        SolveTwoBone(r.uaL, r.faL, r.hL, hand, pole);
        // 指先は右前へ。手の甲を顔へ向けてから、ひっくり返して掌を顔へ
        Vector3 finger = new Vector3(0.75f, 0.35f, 0.25f);
        Vector3 palm = Vector3.Slerp(new Vector3(0, 0.15f, 1f), new Vector3(0, 0.2f, -1f), turn);
        palm = Vector3.Slerp(palm, new Vector3(0.1f, -0.4f, -1f), fist * 0.5f);
        AimHand(r.hL, r.handFingerL, r.handPalmL, finger, palm, 1f);
        // 持ち上がる途中は元の姿勢から溶かす
        r.uaL.rotation = Quaternion.Slerp(uaQ, r.uaL.rotation, up);
        r.faL.rotation = Quaternion.Slerp(faQ, r.faL.rotation, up);
        r.hL.rotation = Quaternion.Slerp(hQ, r.hL.rotation, up);
        // 右手: 左の前腕（肘と手首の間）に添える。握ったら離す
        float grip = up * (1f - Smooth((t - (TFist + 0.2f)) / 0.5f));
        if (grip > 0.001f && r.uaR != null)
        {
            Vector3 onArm = Vector3.Lerp(r.faL.position, r.hL.position, 0.45f) + new Vector3(0.0f, -0.05f, 0.0f);
            Quaternion a = r.uaR.rotation, b = r.faR.rotation, c = r.hR.rotation;
            SolveTwoBone(r.uaR, r.faR, r.hR, onArm, r.uaR.position + new Vector3(0.35f, -0.4f, -0.1f));
            AimHand(r.hR, r.handFingerR, r.handPalmR, new Vector3(-0.9f, 0.1f, 0.3f), new Vector3(0f, 1f, 0f), 1f);
            r.uaR.rotation = Quaternion.Slerp(a, r.uaR.rotation, grip);
            r.faR.rotation = Quaternion.Slerp(b, r.faR.rotation, grip);
            r.hR.rotation = Quaternion.Slerp(c, r.hR.rotation, grip);
        }
        // 頭: 手を見つめる（握った後は前へ）
        if (r.head != null)
        {
            Vector3 look = Vector3.Lerp(r.hL.position, r.head.position + Vector3.forward * 2f, Smooth((t - (TFist + 0.4f)) / 0.6f));
            Vector3 cur = r.head.rotation * Vector3.forward; // 頭の前方向（近似）
            Quaternion q = Quaternion.FromToRotation(Vector3.forward, (look - r.head.position).normalized);
            Quaternion qn = Quaternion.Slerp(Quaternion.identity, q, 0.35f * up);
            if (r.neck != null) r.neck.rotation = qn * r.neck.rotation;
            r.head.rotation = Quaternion.Slerp(Quaternion.identity, q, 0.45f * up) * r.head.rotation;
        }
    }

    static void FixInPlace(Rig r, bool left)
    {
        Transform ua = left ? r.uaL : r.uaR, fa = left ? r.faL : r.faR, hd = left ? r.hL : r.hR;
        if (ua == null || fa == null || hd == null) return;
        Quaternion hr = hd.rotation;
        Vector3 tgt = hd.position, pole = fa.position + (fa.position - Vector3.Lerp(ua.position, hd.position, 0.5f)) * 2f;
        SmoothFix(r, left, ua, fa, hd, tgt, pole, () => hd.rotation = hr);
    }

    static void Apply(Rig r, GameObject hero, AnimationClip idle, AnimationClip fistClip, float t)
    {
        if (s_useSeq) { ApplySeq(r, hero, idle, t); return; }
        Pose p = Simulated(t);
        AddLife(p, t);

        idle.SampleAnimation(hero, Mathf.Repeat(t, idle.length));
        // 待機の腕（肩から手首まで）の向きを先に覚えておく
        Vector3 idleHandL = r.hL.position - r.uaL.position, idleHandR = r.hR.position - r.uaR.position;

        // 腰
        r.torso.position += p.pelvis;
        // ① 腰（骨盤）も回す（2026-10-18 測ると腰の回転がずっと 0 だった＝体の芯が固定されて棒に見えた）。
        //   背骨の曲げ・ひねりの一部を腰が受け持ち、重心を左右へ移すと骨盤が傾く。脚は IK で床に戻す
        float pYaw = p.pelvisYaw + 0.45f * (p.spineYaw + 0.5f * p.chestYaw);
        float pPitch = p.pelvisPitch + 0.3f * p.spinePitch;
        float pRoll = -p.pelvis.x * 110f + 0.4f * p.spineRoll;
        Rotate(r.torso, pPitch, pYaw, pRoll);
        // 背骨・胸・首・頭（腰が受け持ったぶん減らす）
        Rotate(r.spine, p.spinePitch * 0.75f, p.spineYaw * 0.6f, p.spineRoll * 0.6f);
        Rotate(r.chest, p.chestPitch, p.chestYaw, p.chestRoll);
        Rotate(r.neck, p.neckPitch, p.neckYaw, 0);
        Rotate(r.head, p.headPitch, p.headYaw, p.headRoll);
        // 肩をすくめる（鎖骨を上へ）
        if (r.shL != null) r.shL.rotation = Quaternion.AngleAxis(-p.shrugL, Vector3.forward) * r.shL.rotation;
        if (r.shR != null) r.shR.rotation = Quaternion.AngleAxis(p.shrugR, Vector3.forward) * r.shR.rotation;
        // ② 肩（鎖骨）を手に合わせて動かす: 手が前へ出たら肩も前へ（腕を送り出す）、上がったら肩も上がる
        if (r.shL != null && p.armL > 0.001f)
        {
            float prot = Mathf.Clamp((p.handL.z - 0.22f) * 48f, -6f, 16f) * p.armL;
            float elev = Mathf.Clamp((p.handL.y + 0.08f) * 70f, 0f, 20f) * p.armL;
            r.shL.rotation = Quaternion.AngleAxis(prot, Vector3.up) * Quaternion.AngleAxis(-elev, Vector3.forward) * r.shL.rotation;
        }
        if (r.shR != null && p.armR > 0.001f)
        {
            float prot = Mathf.Lerp(Mathf.Clamp((p.handR.z - 0.22f) * 48f, -6f, 16f), 12f, p.gripR) * p.armR;
            float elev = Mathf.Lerp(Mathf.Clamp((p.handR.y + 0.08f) * 70f, 0f, 20f), 4f, p.gripR) * p.armR;
            r.shR.rotation = Quaternion.AngleAxis(-prot, Vector3.up) * Quaternion.AngleAxis(elev, Vector3.forward) * r.shR.rotation;
        }

        // 脚: 足は床に置いたまま（置き場所だけずらす）
        SolveTwoBone(r.thL, r.snL, r.ftL, r.foot0L + p.footL + Vector3.up * p.liftL, r.snL.position + (Vector3.forward + Vector3.left * 0.3f) * 0.4f);
        SolveTwoBone(r.thR, r.snR, r.ftR, r.foot0R + p.footR + Vector3.up * p.liftR, r.snR.position + (Vector3.forward + Vector3.right * 0.3f) * 0.4f);
        r.ftL.rotation = r.footRot0L; r.ftR.rotation = r.footRot0R;

        // 左腕
        if (p.armL > 0.001f)
        {
            Vector3 target = r.uaL.position + p.handL;
            Vector3 idleTarget = r.uaL.position + idleHandL;
            Vector3 tgt = Vector3.Lerp(idleTarget, target, p.armL);
            Vector3 pole = r.faL.position + p.elbowL.normalized * 0.3f;
            SolveTwoBone(r.uaL, r.faL, r.hL, tgt, pole);
            AimHand(r.hL, r.handFingerL, r.handPalmL, p.fingerL, p.palmL, p.armL);
            if (s_fixCollisions) SmoothFix(r, true, r.uaL, r.faL, r.hL, tgt, pole, () => AimHand(r.hL, r.handFingerL, r.handPalmL, p.fingerL, p.palmL, p.armL));
        }
        Curl(r.fingersL, r.fistL, p.curlL);

        // 右腕（つかむときは左の前腕へ）
        if (p.armR > 0.001f)
        {
            Vector3 target = r.uaR.position + p.handR;
            Vector3 fwdHint = r.faR.position + p.elbowR.normalized * 0.3f;
            Vector3 finger = p.fingerR, palm = p.palmR;
            if (p.gripR > 0.001f)
            {
                Vector3 fa = r.faL.position, hd = r.hL.position;
                Vector3 grip = Vector3.Lerp(fa, hd, 0.72f);
                Vector3 axis = (hd - fa).normalized;
                Vector3 under = Vector3.ProjectOnPlane(Vector3.down + Vector3.right * 0.4f, axis).normalized;
                Vector3 gripTarget = grip + under * 0.06f - axis * 0.02f;
                target = Vector3.Lerp(target, gripTarget, p.gripR);
                finger = Vector3.Slerp(finger.normalized, Vector3.Cross(axis, Vector3.up).normalized * -1f + Vector3.up * 0.2f, p.gripR);
                palm = Vector3.Slerp(palm.normalized, -under, p.gripR);
                fwdHint = r.faR.position + (Vector3.down + Vector3.right * 0.8f).normalized * 0.3f;
            }
            Vector3 tgtR = Vector3.Lerp(r.uaR.position + idleHandR, target, p.armR);
            SolveTwoBone(r.uaR, r.faR, r.hR, tgtR, fwdHint);
            AimHand(r.hR, r.handFingerR, r.handPalmR, finger, palm, p.armR);
            if (s_fixCollisions) SmoothFix(r, false, r.uaR, r.faR, r.hR, tgtR, fwdHint, () => AimHand(r.hR, r.handFingerR, r.handPalmR, finger, palm, p.armR));
        }
        Curl(r.fingersR, r.fistR, p.curlR);
    }


    // ------------------------------------------------------------------ 髪（④ 測ると髪が一度も動いていなかった）
    // 頭の回転の速さと、頭の加速度に遅れてついてくる、弱いばね。根元ほど小さく、先ほど大きく揺れる
    internal class Hair
    {
        public List<Transform> bones = new List<Transform>(); public List<int> depth = new List<int>();
        public List<Quaternion> rest = new List<Quaternion>(); public Vector3[] ang, vel; public Quaternion[] applied;
        public Transform head; public Quaternion prevRot; public Vector3 prevPos, prevVel, accF; public bool init;
        internal static Hair Build(Rig r)
        {
            var h = new Hair { head = r.head };
            foreach (Transform c in r.head)
            {
                if (!c.name.StartsWith("hair")) continue;
                int d = 0; Transform x = c;
                while (x != null) { h.bones.Add(x); h.depth.Add(d); h.rest.Add(Quaternion.identity); d++; x = x.childCount > 0 ? x.GetChild(0) : null; if (x != null && !x.name.StartsWith("hair")) break; }
            }
            h.ang = new Vector3[h.bones.Count]; h.vel = new Vector3[h.bones.Count]; h.applied = new Quaternion[h.bones.Count];
            return h;
        }
        public void Step(float dt)
        {
            if (head == null || bones.Count == 0) return;
            Vector3 pos = head.position; Quaternion rot = head.rotation;
            if (!init) { prevRot = rot; prevPos = pos; prevVel = Vector3.zero; init = true; }
            Quaternion dq = rot * Quaternion.Inverse(prevRot); dq.ToAngleAxis(out float a, out Vector3 ax); if (a > 180f) a -= 360f;
            Vector3 angVelW = float.IsNaN(ax.x) ? Vector3.zero : ax * (a / dt);          // 度/秒
            Vector3 v = (pos - prevPos) / dt, acc = (v - prevVel) / dt;
            prevRot = rot; prevPos = pos; prevVel = v;
            Vector3 angL = Quaternion.Inverse(rot) * angVelW;
            accF = Vector3.Lerp(accF, Vector3.ClampMagnitude(acc, 25f), 0.35f); // 震えの細かい加速度は拾わない
            Vector3 accL = Quaternion.Inverse(rot) * accF;
            for (int i = 0; i < bones.Count; i++)
            {
                float k = 0.6f + 0.5f * depth[i];
                // 頭が回ると逆へ遅れ、頭が加速すると反対側へなびく
                Vector3 target = (-angL * 0.045f + Vector3.Cross(accL, Vector3.up) * -1.6f) * k;
                target = Vector3.ClampMagnitude(target, 28f);
                const float w0 = 12f, z = 0.45f;
                Vector3 accA = w0 * w0 * (target - ang[i]) - 2f * z * w0 * vel[i];
                vel[i] += accA * dt; ang[i] += vel[i] * dt;
                // 前のコマで足した揺れを積み重ねない（元の回転が変わっていなければ、元の回転から足し直す）
                Quaternion cur = bones[i].localRotation;
                Quaternion baseR = (applied != null && Quaternion.Angle(cur, applied[i]) < 0.01f) ? rest[i] : cur;
                rest[i] = baseR;
                bones[i].localRotation = Quaternion.Euler(ang[i]) * baseR;
                applied[i] = bones[i].localRotation;
            }
        }
    }

    // ------------------------------------------------------------------ 体との当たり（2026-10-18 本人「腕が体を貫通してる」）
    //
    // 体（胴・頭・太もも）の形を、待機の姿勢のメッシュの頂点から測っておく。
    //   胴: 高さ 4cm ごとの輪切りを楕円で近似（中心と左右・前後の半径）。輪切りごとに、いちばん効いている骨（腰・背骨・胸・首）に付ける
    //   頭: 球、太もも: 円柱
    // 毎コマ、腕の点（上腕の中ほど・肘・前腕・手首・手の中ほど）をそれぞれの骨の「待機の姿勢」へ戻して形と比べ、
    // めり込んでいたら手の位置（と肘の向き）を外へ押し出して IK を解き直す。

    public static bool s_fixCollisions = true;
    const float SkinMargin = 0.025f; // 服の厚みと見た目の余裕

    internal class Body
    {
        public struct Band { public float y, cx, cz, rx, rz; public int bone; }
        public Transform[] bones; public Matrix4x4[] idleW;
        public Band[] bands; public float bandStep = 0.04f, y0;
        public Transform head; public Matrix4x4 headIdle; public Vector3 headC; public float headR;
        public Transform thL, thR, snL, snR; public Matrix4x4 thLIdle, thRIdle; public Vector3 kneeL, kneeR, hipL, hipR; public float thighR;

        internal static Body Build(GameObject hero, Rig r)
        {
            var b = new Body();
            var torsoNames = new[] { "hips", "spine", "chest", "neck" };
            var tb = new List<Transform>();
            foreach (string n in torsoNames) { Transform t = Find(hero.transform, n); if (t != null && t != hero.transform) tb.Add(t); }
            b.bones = tb.ToArray();
            b.idleW = new Matrix4x4[b.bones.Length];
            for (int i = 0; i < b.bones.Length; i++) b.idleW[i] = b.bones[i].localToWorldMatrix;
            b.head = r.head; b.headIdle = r.head.localToWorldMatrix;
            b.thL = r.thL; b.thR = r.thR; b.thLIdle = r.thL.localToWorldMatrix; b.thRIdle = r.thR.localToWorldMatrix;
            b.hipL = r.thL.position; b.hipR = r.thR.position; b.kneeL = r.snL.position; b.kneeR = r.snR.position;

            var torsoPts = new List<(Vector3 p, int bone)>(); var headPts = new List<Vector3>(); var thighPts = new List<Vector3>();
            foreach (var smr in hero.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                var m = new Mesh(); smr.BakeMesh(m, true);
                Vector3[] v = m.vertices; var bw = smr.sharedMesh.boneWeights; var sb = smr.bones;
                Matrix4x4 l2w = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, smr.transform.lossyScale);
                if (bw.Length != v.Length) { Object.DestroyImmediate(m); continue; }
                for (int i = 0; i < v.Length; i++)
                {
                    int bi = bw[i].boneIndex0; if (bi < 0 || bi >= sb.Length || sb[bi] == null) continue;
                    string n = sb[bi].name; Vector3 wp = l2w.MultiplyPoint3x4(v[i]);
                    int ti = System.Array.IndexOf(b.bones, sb[bi]);
                    if (ti >= 0) torsoPts.Add((wp, ti));
                    else if (n == "head" || n.StartsWith("hair") || n == "maxilar") { if (n == "head" || n == "maxilar") headPts.Add(wp); }
                    else if (n == "thigh.L" || n == "thigh.R") thighPts.Add(wp);
                }
                Object.DestroyImmediate(m);
            }
            // 胴の輪切り
            float ymin = float.MaxValue, ymax = float.MinValue;
            foreach (var tp in torsoPts) { ymin = Mathf.Min(ymin, tp.p.y); ymax = Mathf.Max(ymax, tp.p.y); }
            b.y0 = ymin;
            int nb = Mathf.Max(1, Mathf.CeilToInt((ymax - ymin) / b.bandStep));
            var bands = new Band[nb];
            for (int k = 0; k < nb; k++)
            {
                float lo = ymin + k * b.bandStep, hi = lo + b.bandStep;
                float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue; var cnt = new int[b.bones.Length];
                foreach (var tp in torsoPts)
                {
                    if (tp.p.y < lo || tp.p.y >= hi) continue;
                    x0 = Mathf.Min(x0, tp.p.x); x1 = Mathf.Max(x1, tp.p.x); z0 = Mathf.Min(z0, tp.p.z); z1 = Mathf.Max(z1, tp.p.z); cnt[tp.bone]++;
                }
                int best = 0; for (int i = 1; i < cnt.Length; i++) if (cnt[i] > cnt[best]) best = i;
                if (x0 > x1) { bands[k] = k > 0 ? bands[k - 1] : new Band(); bands[k].y = lo + b.bandStep * 0.5f; continue; }
                bands[k] = new Band { y = lo + b.bandStep * 0.5f, cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f, rx = (x1 - x0) * 0.5f, rz = (z1 - z0) * 0.5f, bone = best };
            }
            b.bands = bands;
            // 頭
            Vector3 c = Vector3.zero; foreach (var hp in headPts) c += hp; c = headPts.Count > 0 ? c / headPts.Count : r.head.position;
            var ds = new List<float>(); foreach (var hp in headPts) ds.Add((hp - c).magnitude); ds.Sort();
            b.headC = c; b.headR = ds.Count > 0 ? ds[(int)(ds.Count * 0.8f)] : 0.11f;
            // 太もも（腿の骨から膝までの円柱）
            var td = new List<float>();
            foreach (var p in thighPts)
            {
                bool left = p.x < 0f; Vector3 a = left ? b.hipL : b.hipR, k2 = left ? b.kneeL : b.kneeR;
                td.Add(DistToSeg(p, a, k2));
            }
            td.Sort(); b.thighR = td.Count > 0 ? td[(int)(td.Count * 0.85f)] : 0.08f;
            return b;
        }

        static Transform Find(Transform root, string n) { foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }

        public static float DistToSeg(Vector3 p, Vector3 a, Vector3 c)
        {
            Vector3 ab = c - a; float u = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return (p - (a + ab * u)).magnitude;
        }

        /// <summary>点が体にどれだけめり込んでいるか（m）と、外へ出す向き（今の姿勢の向き）。めり込んでいなければ 0。</summary>
        public float Penetration(Vector3 p, out Vector3 push)
        {
            push = Vector3.zero; float best = 0f;
            // 胴
            for (int i = 0; i < bones.Length; i++)
            {
                Matrix4x4 toIdle = idleW[i] * bones[i].worldToLocalMatrix;
                Vector3 q = toIdle.MultiplyPoint3x4(p);
                int k = Mathf.FloorToInt((q.y - y0) / bandStep);
                if (k < 0 || k >= bands.Length || bands[k].bone != i) continue;
                Band bd = bands[k];
                float rx = bd.rx + SkinMargin, rz = bd.rz + SkinMargin;
                float dx = q.x - bd.cx, dz = q.z - bd.cz;
                float e = Mathf.Sqrt((dx / rx) * (dx / rx) + (dz / rz) * (dz / rz));
                if (e >= 1f) continue;
                Vector2 dir = new Vector2(dx / (rx * rx), dz / (rz * rz)); if (dir.sqrMagnitude < 1e-8f) dir = new Vector2(0, 1);
                dir.Normalize();
                float depth = (1f - e) * Mathf.Min(rx, rz);
                if (depth > best)
                {
                    best = depth;
                    Matrix4x4 back = bones[i].localToWorldMatrix * idleW[i].inverse;
                    push = back.MultiplyVector(new Vector3(dir.x, 0f, dir.y)).normalized;
                }
            }
            // 頭
            {
                Vector3 hc = head.localToWorldMatrix.MultiplyPoint3x4(headIdle.inverse.MultiplyPoint3x4(headC));
                Vector3 d = p - hc; float r0 = headR + SkinMargin;
                if (d.magnitude < r0 && r0 - d.magnitude > best) { best = r0 - d.magnitude; push = d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.forward; }
            }
            // 太もも
            for (int s = 0; s < 2; s++)
            {
                Transform th = s == 0 ? thL : thR; Matrix4x4 idl = s == 0 ? thLIdle : thRIdle;
                Matrix4x4 m = th.localToWorldMatrix * idl.inverse;
                Vector3 a = m.MultiplyPoint3x4(s == 0 ? hipL : hipR), c2 = m.MultiplyPoint3x4(s == 0 ? kneeL : kneeR);
                Vector3 ab = c2 - a; float u = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                Vector3 d = p - (a + ab * u); float r0 = thighR + SkinMargin;
                if (d.magnitude < r0 && r0 - d.magnitude > best) { best = r0 - d.magnitude; push = d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.right; }
            }
            return best;
        }
    }

    /// <summary>腕の点（上腕〜手）のめり込みを測る。最も深いものを返す。</summary>
    static float ArmPenetration(Rig r, Transform ua, Transform fa, Transform hd, out Vector3 pushLower, out Vector3 pushUpper, out float upperDepth)
    {
        pushLower = pushUpper = Vector3.zero; upperDepth = 0f; float lower = 0f;
        Vector3 s = ua.position, e = fa.position, w = hd.position;
        Vector3 tip = w + (hd.rotation * Vector3.up) * 0f;
        foreach (float u in new[] { 0.5f, 0.8f })
        {
            float d = r.body.Penetration(Vector3.Lerp(s, e, u), out Vector3 pu);
            if (d > upperDepth) { upperDepth = d; pushUpper = pu; }
        }
        foreach (float u in new[] { 0f, 0.35f, 0.7f, 1f })
        {
            float d = r.body.Penetration(Vector3.Lerp(e, w, u), out Vector3 pl);
            if (d > lower) { lower = d; pushLower = pl; }
        }
        // 手のひらの中ほど
        Vector3 handMid = w + (w - e).normalized * 0.07f;
        {
            float d = r.body.Penetration(handMid, out Vector3 pl);
            if (d > lower) { lower = d; pushLower = pl; }
        }
        return Mathf.Max(lower, upperDepth);
    }

    // ⑤ めり込みの押し出しは、コマごとに急に変えない（前のコマの押し出しから 45% ずつ寄せる）。
    //   急に変えると、手が 1 コマで飛んで、上腕が 1 秒に 1200° 回るコマ飛びになった
    static void SmoothFix(Rig r, bool left, Transform ua, Transform fa, Transform hd, Vector3 target, Vector3 pole, System.Action reaim)
    {
        Vector3 fixedT = FixArm(r, ua, fa, hd, target, pole, reaim, out Vector3 fixedP);
        Vector3 dT = fixedT - target, dP = fixedP - pole;
        ref Vector3 cT = ref (left ? ref r.corrTL : ref r.corrTR);
        ref Vector3 cP = ref (left ? ref r.corrPL : ref r.corrPR);
        cT = Vector3.Lerp(cT, dT, 0.45f); cP = Vector3.Lerp(cP, dP, 0.45f);
        SolveTwoBone(ua, fa, hd, target + cT, pole + cP);
        reaim?.Invoke();
        FixArm(r, ua, fa, hd, target + cT, pole + cP, reaim, out _); // 寄せきれない残りだけ直す
    }

    static Vector3 FixArm(Rig r, Transform ua, Transform fa, Transform hd, Vector3 target, Vector3 pole, System.Action reaim, out Vector3 poleOut)
    {
        poleOut = pole;
        if (r.body == null) return target;
        for (int it = 0; it < 14; it++)
        {
            float worst = ArmPenetration(r, ua, fa, hd, out Vector3 pl, out Vector3 pu, out float ud);
            if (worst < 0.003f) break;
            float lower = worst > ud ? worst : 0f;
            if (lower > 0f) target += pl * (lower * 1.3f + 0.012f);
            if (ud > 0.003f) { pole += pu * 0.35f; target += pu * (ud * 0.9f + 0.01f); }
            SolveTwoBone(ua, fa, hd, target, pole);
            reaim?.Invoke();
        }
        poleOut = pole;
        return target;
    }

    /// <summary>全コマで、腕がどれだけ体にめり込むかを測る（直す前後の比較用）。</summary>
    public static string MeasurePenetration(bool fix)
    {
        bool keep = s_fixCollisions; s_fixCollisions = fix; s_keys = null; s_sim = null; s_segs = null; s_hipRef = null; s_idleHipOk = false; s_lower = null;
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        var fistClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(FistClipPath);
        GameObject hero = NewHero();
        try
        {
            Rig r = Resolve(hero, idle, fistClip);
            int frames = Mathf.RoundToInt(Length * Fps); float maxD = 0f, maxT = 0f; int bad = 0;
            var worstAt = new System.Text.StringBuilder();
            for (int f = 0; f <= frames; f++)
            {
                float time = f / Fps; Apply(r, hero, idle, fistClip, time);
                float dL = ArmPenetration(r, r.uaL, r.faL, r.hL, out _, out _, out _);
                float dR = ArmPenetration(r, r.uaR, r.faR, r.hR, out _, out _, out _);
                float d = Mathf.Max(dL, dR);
                if (d > 0.01f) { bad++; if (worstAt.Length < 400) worstAt.Append($"{time:F1}:{d * 100f:F0}{(dL > dR ? "L" : "R")} "); }
                if (d > maxD) { maxD = d; maxT = time; }
            }
            return $"fix={fix} 最大 {maxD * 100f:F1}cm（{maxT:F2} 秒）・1cm を超えるコマ {bad}/{frames + 1}・胴の輪切り {r.body.bands.Length}・頭の半径 {r.body.headR * 100f:F1}cm・腿 {r.body.thighR * 100f:F1}cm\n  {worstAt}";
        }
        finally { Object.DestroyImmediate(hero); s_fixCollisions = keep; s_keys = null; s_sim = null; s_segs = null; s_hipRef = null; s_idleHipOk = false; s_lower = null; }
    }

    /// <summary>2 本の骨の IK（肩→肘→手首、または股関節→膝→足首）。pole の方へ曲げる。</summary>
    static void SolveTwoBone(Transform a, Transform b, Transform c, Vector3 target, Vector3 pole)
    {
        if (a == null || b == null || c == null) return;
        Vector3 pa = a.position, pb = b.position, pc = c.position;
        float l1 = (pb - pa).magnitude, l2 = (pc - pb).magnitude;
        Vector3 at = target - pa;
        float d = Mathf.Clamp(at.magnitude, Mathf.Abs(l1 - l2) + 1e-3f, l1 + l2 - 1e-3f);
        Vector3 dir = at.normalized;
        Vector3 toPole = Vector3.ProjectOnPlane(pole - pa, dir);
        if (toPole.sqrMagnitude < 1e-6f) toPole = Vector3.ProjectOnPlane(pb - pa, dir);
        Vector3 bend = toPole.normalized;
        float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
        float sinA = Mathf.Sqrt(1f - cosA * cosA);
        Vector3 wantB = pa + dir * (l1 * cosA) + bend * (l1 * sinA);
        // 待機の向きから反対向き近くへ回すとき（腕を真上へ上げる等）、FromTo のひねりが 1 コマで 80° 跳ぶ。
        // いったん「前寄りの中間の向き」を経由して回すと、ひねりが毎コマ連続になる
        Vector3 from = (pb - pa).normalized, to = (wantB - pa).normalized;
        Vector3 fwd = a.root != null ? a.root.forward : Vector3.forward;
        Vector3 mid = from + to + fwd * 0.35f;
        if (mid.sqrMagnitude < 1e-6f) mid = fwd;
        Quaternion q1 = Quaternion.FromToRotation(from, mid.normalized);
        Quaternion q2 = Quaternion.FromToRotation(q1 * from, to);
        a.rotation = q2 * q1 * a.rotation;
        pb = b.position; pc = c.position;
        Vector3 wantC = pa + dir * d;
        b.rotation = Quaternion.FromToRotation(pc - pb, wantC - pb) * b.rotation;
    }

    static void AimHand(Transform hand, Vector3 localFinger, Vector3 localPalm, Vector3 finger, Vector3 palm, float w)
    {
        if (finger.sqrMagnitude < 1e-6f || palm.sqrMagnitude < 1e-6f) return;
        Vector3 f = finger.normalized;
        Vector3 pl = Vector3.ProjectOnPlane(palm, f);
        if (pl.sqrMagnitude < 1e-6f) return;
        Quaternion want = Quaternion.LookRotation(f, pl.normalized) * Quaternion.Inverse(Quaternion.LookRotation(localFinger, localPalm));
        hand.rotation = Quaternion.Slerp(hand.rotation, want, w);
    }

    static void Curl(List<Transform> fingers, Quaternion[] fist, float curl)
    {
        if (fist == null || curl == 0f) return;
        for (int i = 0; i < fingers.Count && i < fist.Length; i++)
            fingers[i].localRotation = Quaternion.SlerpUnclamped(fingers[i].localRotation, fist[i], curl);
    }

    // ------------------------------------------------------------------ 焼く

    /// <summary>焼いたクリップの動きを測る（骨ごとに、待機からのずれ[度] と 回る速さ[度/秒]）。CSV に書き、区間ごとの平均を返す。</summary>
    /// <summary>クリップの手・頭・腰の位置を時間ごとに返す（どちらの手で何をしているか読む用）。</summary>
    public static string AnalyzeClip(string clipPath, float step)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
        GameObject hero = NewHero(); var o = new System.Text.StringBuilder($"{System.IO.Path.GetFileName(clipPath)} len={clip.length:F2}\n");
        try
        {
            Transform F(string n) { foreach (var t in hero.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }
            Transform hl = F("hand.L"), hr = F("hand.R"), hd = F("head"), to = F("torsoControl");
            for (float t = 0.02f; t <= clip.length + 1e-3f; t += step)
            {
                clip.SampleAnimation(hero, t);
                Vector3 r(Transform x) => hero.transform.InverseTransformPoint(x.position);
                o.Append($"{t:F2} L{r(hl).ToString("F2")} R{r(hr).ToString("F2")} head{r(hd).ToString("F2")} hip{r(to).ToString("F2")}\n");
            }
        }
        finally { Object.DestroyImmediate(hero); }
        return o.ToString();
    }

    public static string DebugArmL(float t0, float t1, bool fix)
    {
        bool keep = s_fixCollisions; s_fixCollisions = fix; s_keys = null; s_sim = null; s_segs = null; s_hipRef = null; s_idleHipOk = false; s_lower = null;
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        var fistClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(FistClipPath);
        GameObject hero = NewHero(); var o = new System.Text.StringBuilder();
        try
        {
            Rig r = Resolve(hero, idle, fistClip);
            int frames = Mathf.RoundToInt(Length * Fps);
            for (int f = 0; f <= frames; f++)
            {
                float time = f / Fps; Apply(r, hero, idle, fistClip, time);
                if (time < t0 || time > t1) continue;
                Pose p = Simulated(time);
                o.Append($"{time:F3} ua={r.uaL.position} el={r.faL.position} hd={r.hL.position} armL={p.armL:F2} handL={p.handL} elbowL={p.elbowL}\n");
            }
        }
        finally { Object.DestroyImmediate(hero); s_fixCollisions = keep; s_keys = null; s_sim = null; s_segs = null; s_hipRef = null; s_idleHipOk = false; s_lower = null; }
        return o.ToString();
    }

    public static string MeasureMotion(string clipPath, string csvPath)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        GameObject hero = NewHero();
        try
        {
            string[] names = { "torsoControl", "spine", "chest", "shoulder.L", "shoulder.R", "upper_arm.L", "upper_arm.R", "forearm.L", "hand.L", "neck", "head", "hair_L.001", "hairB_R" };
            var all = hero.GetComponentsInChildren<Transform>(true);
            var bones = new Transform[names.Length];
            for (int i = 0; i < names.Length; i++) foreach (var t in all) if (t.name == names[i]) { bones[i] = t; break; }
            int frames = Mathf.RoundToInt(clip.length * Fps);
            var prev = new Quaternion[names.Length];
            var sb = new System.Text.StringBuilder("t");
            foreach (var n in names) sb.Append($",{n}_dev,{n}_spd");
            sb.Append('\n');
            float[,] secs = { { 1.0f, 1.8f }, { 1.8f, 2.9f }, { 2.9f, 4.45f }, { 4.45f, 6.15f }, { 6.15f, 8.95f }, { 8.95f, 11.15f }, { 11.15f, 12.5f } };
            var sum = new float[secs.GetLength(0), names.Length]; var cnt = new int[secs.GetLength(0)];
            float maxSpd = 0; string maxAt = "";
            for (int f = 0; f <= frames; f++)
            {
                float time = f / Fps;
                idle.SampleAnimation(hero, Mathf.Repeat(time, idle.length));
                var idleQ = new Quaternion[names.Length];
                for (int i = 0; i < names.Length; i++) if (bones[i] != null) idleQ[i] = Quaternion.Inverse(hero.transform.rotation) * bones[i].rotation;
                clip.SampleAnimation(hero, time);
                sb.Append(time.ToString("F3"));
                int sec = -1; for (int k = 0; k < secs.GetLength(0); k++) if (time >= secs[k, 0] && time < secs[k, 1]) sec = k;
                if (sec >= 0) cnt[sec]++;
                for (int i = 0; i < names.Length; i++)
                {
                    if (bones[i] == null) { sb.Append(",0,0"); continue; }
                    Quaternion q = Quaternion.Inverse(hero.transform.rotation) * bones[i].rotation;
                    float dev = Quaternion.Angle(idleQ[i], q);
                    float spd = f > 0 ? Quaternion.Angle(prev[i], q) * Fps : 0; prev[i] = q;
                    if (sec >= 0) sum[sec, i] += spd;
                    if (spd > maxSpd) { maxSpd = spd; maxAt = $"{names[i]} {time:F2}s"; }
                    sb.Append($",{dev:F1},{spd:F0}");
                }
                sb.Append('\n');
            }
            System.IO.File.WriteAllText(csvPath, sb.ToString());
            var o = new System.Text.StringBuilder($"最大速度 {maxSpd:F0}°/s ({maxAt})\n区間平均[°/s]: ");
            foreach (var n in names) o.Append(n + " ");
            o.Append('\n');
            for (int k = 0; k < secs.GetLength(0); k++)
            {
                o.Append($"{secs[k, 0]:F1}-{secs[k, 1]:F1}: ");
                for (int i = 0; i < names.Length; i++) o.Append($"{(cnt[k] > 0 ? sum[k, i] / cnt[k] : 0):F0} ");
                o.Append('\n');
            }
            return o.ToString();
        }
        finally { Object.DestroyImmediate(hero); }
    }


    [MenuItem("DIMAZE/Animation/Build Drain Ritual Clip")]
    public static void BuildMenu()
    {
        AnimationClip clip = Build();
        Debug.Log("[DrainRitualClipBuilder] " + OutClipPath + " を作り直しました。 len=" + clip.length);
    }

    static GameObject NewHero(Scene scene = default)
    {
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        GameObject hero = Object.Instantiate(player.transform.Find("hero_model").gameObject);
        if (scene.IsValid()) SceneManager.MoveGameObjectToScene(hero, scene);
        else hero.hideFlags = HideFlags.HideAndDontSave;
        hero.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (var a in hero.GetComponentsInChildren<Animator>(true)) a.enabled = false;
        return hero;
    }

    public static AnimationClip Build()
    {
        s_keys = null; s_sim = null; s_segs = null; s_hipRef = null; s_idleHipOk = false; s_lower = null;
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        var fistClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(FistClipPath);
        GameObject hero = NewHero();
        try
        {
            Rig r = Resolve(hero, idle, fistClip);
            int frames = Mathf.RoundToInt(Length * Fps);
            int n = r.all.Count;
            var rk = new List<Keyframe>[n, 4];
            for (int i = 0; i < n; i++) for (int c = 0; c < 4; c++) rk[i, c] = new List<Keyframe>();
            var pk = new List<Keyframe>[3]; for (int c = 0; c < 3; c++) pk[c] = new List<Keyframe>();
            var prev = new Quaternion[n];
            for (int f = 0; f <= frames; f++)
            {
                float time = f / Fps;
                Apply(r, hero, idle, fistClip, time);
                r.hair?.Step(1f / Fps);
                for (int i = 0; i < n; i++)
                {
                    Quaternion q = r.all[i].localRotation;
                    if (f > 0 && Quaternion.Dot(prev[i], q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    prev[i] = q;
                    rk[i, 0].Add(new Keyframe(time, q.x)); rk[i, 1].Add(new Keyframe(time, q.y)); rk[i, 2].Add(new Keyframe(time, q.z)); rk[i, 3].Add(new Keyframe(time, q.w));
                }
                Vector3 lp = r.torso.localPosition;
                pk[0].Add(new Keyframe(time, lp.x)); pk[1].Add(new Keyframe(time, lp.y)); pk[2].Add(new Keyframe(time, lp.z));
            }

            var clip = new AnimationClip { name = "hero_drainRitual", frameRate = Fps };
            // 待機のクリップの位置の曲線（全部の骨に一定値で入っている）は、そのまま写す
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(idle))
            {
                if (!b.propertyName.StartsWith("m_LocalPosition")) continue;
                if (b.path == r.path[r.torso]) continue;
                AnimationCurve src = AnimationUtility.GetEditorCurve(idle, b);
                float v = src.Evaluate(0f);
                AnimationUtility.SetEditorCurve(clip, b, AnimationCurve.Constant(0f, Length, v));
            }
            string[] comps = { "x", "y", "z", "w" };
            for (int i = 0; i < n; i++)
                for (int c = 0; c < 4; c++)
                    AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(r.path[r.all[i]], typeof(Transform), "m_LocalRotation." + comps[c]), Linear(rk[i, c]));
            for (int c = 0; c < 3; c++)
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve(r.path[r.torso], typeof(Transform), "m_LocalPosition." + comps[c]), Linear(pk[c]));

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = false;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            var old = AssetDatabase.LoadAssetAtPath<AnimationClip>(OutClipPath);
            if (old == null) AssetDatabase.CreateAsset(clip, OutClipPath);
            else { EditorUtility.CopySerialized(clip, old); EditorUtility.SetDirty(old); clip = old; }
            AssetDatabase.SaveAssets();
            return clip;
        }
        finally { Object.DestroyImmediate(hero); }
    }

    static AnimationCurve Linear(List<Keyframe> keys)
    {
        var c = new AnimationCurve(keys.ToArray());
        for (int k = 0; k < c.length; k++)
        {
            AnimationUtility.SetKeyLeftTangentMode(c, k, AnimationUtility.TangentMode.Linear);
            AnimationUtility.SetKeyRightTangentMode(c, k, AnimationUtility.TangentMode.Linear);
        }
        return c;
    }

    static string PathOf(Transform root, Transform t)
    {
        if (t == root) return "";
        string p = t.name; Transform x = t.parent;
        while (x != null && x != root) { p = x.name + "/" + p; x = x.parent; }
        return p;
    }

    // ------------------------------------------------------------------ 確認画像

    /// <summary>キーポーズを 2 方向（左斜め前・真横）から撮って 1 枚にする。</summary>
    /// <summary>既存のクリップを 1 行に 1 本、n コマずつ並べた見本帳を描く（土台に使えるクリップを探す用）。</summary>
    public static string RenderClipSheet(string outPath, string[] clipPaths, int n, int size = 220)
    {
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var lg = new GameObject("L"); SceneManager.MoveGameObjectToScene(lg, scene);
            var L = lg.AddComponent<Light>(); L.type = LightType.Directional; L.intensity = 1.3f; lg.transform.rotation = Quaternion.Euler(35, 140, 0);
            var lg2 = new GameObject("L2"); SceneManager.MoveGameObjectToScene(lg2, scene);
            var L2 = lg2.AddComponent<Light>(); L2.type = LightType.Directional; L2.intensity = 0.5f; lg2.transform.rotation = Quaternion.Euler(20, -60, 0);
            GameObject hero = NewHero(scene);
            var smrs = hero.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var baked = new List<(SkinnedMeshRenderer smr, MeshFilter mf, Mesh mesh)>();
            foreach (var smr in smrs)
            {
                var go = new GameObject("B_" + smr.name); SceneManager.MoveGameObjectToScene(go, scene);
                var mf = go.AddComponent<MeshFilter>(); var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = smr.sharedMaterials;
                var mesh = new Mesh(); mf.sharedMesh = mesh; baked.Add((smr, mf, mesh)); smr.enabled = false;
            }
            var camGo = new GameObject("C"); SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>(); cam.scene = scene; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.16f, 0.15f, 0.2f);
            cam.fieldOfView = 42f; cam.nearClipPlane = 0.05f;
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32); rt.Create(); cam.targetTexture = rt;
            var tx = new Texture2D(size, size, TextureFormat.RGB24, false);
            var sheet = new Texture2D(n * size, clipPaths.Length * size, TextureFormat.RGB24, false);
            var info = new System.Text.StringBuilder();
            for (int c = 0; c < clipPaths.Length; c++)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPaths[c]);
                info.Append($"{c}: {System.IO.Path.GetFileName(clipPaths[c])} len={(clip != null ? clip.length : 0):F2}\n");
                for (int i = 0; i < n; i++)
                {
                    if (clip != null) clip.SampleAnimation(hero, clip.length * i / Mathf.Max(1, n - 1));
                    Vector3 root = hero.transform.position;
                    foreach (var bk in baked)
                    {
                        bk.smr.BakeMesh(bk.mesh, true);
                        bk.mf.transform.SetPositionAndRotation(bk.smr.transform.position, bk.smr.transform.rotation); bk.mf.transform.localScale = bk.smr.transform.lossyScale;
                    }
                    Vector3 look = new Vector3(0, 0.95f, 0.1f);
                    cam.transform.position = new Vector3(-1.45f, 1.25f, 1.6f); cam.transform.LookAt(look);
                    cam.Render();
                    RenderTexture.active = rt; tx.ReadPixels(new Rect(0, 0, size, size), 0, 0); tx.Apply(); RenderTexture.active = null;
                    sheet.SetPixels(i * size, (clipPaths.Length - 1 - c) * size, size, size, tx.GetPixels());
                }
            }
            sheet.Apply();
            System.IO.File.WriteAllBytes(outPath, sheet.EncodeToJPG(88));
            rt.Release();
            return info.ToString();
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }

    public static string RenderPoses(string outPath, float[] times, int size = 420)
    {
        s_keys = null; s_sim = null; s_segs = null; s_hipRef = null; s_idleHipOk = false; s_lower = null;
        var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        var fistClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(FistClipPath);
        var scene = EditorSceneManager.NewPreviewScene();
        try
        {
            var lg = new GameObject("L"); SceneManager.MoveGameObjectToScene(lg, scene);
            var L = lg.AddComponent<Light>(); L.type = LightType.Directional; L.intensity = 1.3f; lg.transform.rotation = Quaternion.Euler(35, 140, 0);
            var lg2 = new GameObject("L2"); SceneManager.MoveGameObjectToScene(lg2, scene);
            var L2 = lg2.AddComponent<Light>(); L2.type = LightType.Directional; L2.intensity = 0.5f; lg2.transform.rotation = Quaternion.Euler(20, -60, 0);
            GameObject hero = NewHero(scene);
            Rig r = Resolve(hero, idle, fistClip);
            // 骨を動かした結果を描く（プレビューの場面では、描くたびに骨の行列を計算し直させないと待機の形のまま）
            var smrs = hero.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var baked = new List<(SkinnedMeshRenderer smr, MeshFilter mf, Mesh mesh)>();
            foreach (var smr in smrs)
            {
                var go = new GameObject("B_" + smr.name); SceneManager.MoveGameObjectToScene(go, scene);
                var mf = go.AddComponent<MeshFilter>(); var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = smr.sharedMaterials;
                var mesh = new Mesh(); mf.sharedMesh = mesh; baked.Add((smr, mf, mesh)); smr.enabled = false;
            }
            // 球の目印
            var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere); SceneManager.MoveGameObjectToScene(orb, scene);
            Object.DestroyImmediate(orb.GetComponent<Collider>());
            orb.transform.localScale = Vector3.one * 0.22f;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane); SceneManager.MoveGameObjectToScene(floor, scene);
            floor.transform.localScale = Vector3.one * 0.4f;

            var camGo = new GameObject("C"); SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>(); cam.scene = scene; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.16f, 0.15f, 0.2f);
            cam.fieldOfView = 34f; cam.nearClipPlane = 0.05f;
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32); rt.Create(); cam.targetTexture = rt;
            var tx = new Texture2D(size, size, TextureFormat.RGB24, false);
            int cols = times.Length;
            var sheet = new Texture2D(cols * size, 2 * size, TextureFormat.RGB24, false);
            Vector3 look = new Vector3(0, 0.95f, 0.15f);
            Vector3[] camPos = { new Vector3(-2.2f, 1.3f, 2.0f), new Vector3(-3.0f, 1.05f, 0.1f) };
            for (int i = 0; i < cols; i++)
            {
                Apply(r, hero, idle, fistClip, times[i]);
                foreach (var bk in baked)
                {
                    bk.smr.BakeMesh(bk.mesh, true);
                    bk.mf.transform.SetPositionAndRotation(bk.smr.transform.position, bk.smr.transform.rotation); bk.mf.transform.localScale = bk.smr.transform.lossyScale;
                }
                orb.transform.position = new Vector3(-0.12f, 1.12f, 0.62f);
                orb.SetActive(times[i] < TLunge);
                for (int v = 0; v < 2; v++)
                {
                    cam.transform.position = camPos[v]; cam.transform.LookAt(look);
                    cam.Render();
                    RenderTexture.active = rt; tx.ReadPixels(new Rect(0, 0, size, size), 0, 0); tx.Apply(); RenderTexture.active = null;
                    sheet.SetPixels(i * size, (1 - v) * size, size, size, tx.GetPixels());
                }
            }
            sheet.Apply();
            System.IO.File.WriteAllBytes(outPath, sheet.EncodeToJPG(90));
            rt.Release();
            return outPath;
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }
}
#endif
