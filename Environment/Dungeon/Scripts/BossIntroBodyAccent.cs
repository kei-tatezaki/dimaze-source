using System.Collections.Generic;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// 登場演出のあいだだけ、ボスのアニメの「上に」体の動きを足す（2026-10-17）。
    /// 大まかな動きはクリップのまま、重心・溜め・遅れ・震えだけを書き足す。
    ///
    /// <list type="bullet">
    /// <item>落下: 胸を反らし、腕を上へ遅らせる（空気を受けている）。</item>
    /// <item>着地: 胸と頭が前へ潰れてから戻る（重さを受け止める）。肩と腕が細かく震える。</item>
    /// <item>立ち上がり: 胸を少し丸めたまま持ち上げる（重い体を起こす）。</item>
    /// <item>咆哮: 胸と頭を引いて溜める → 前へ突き出す → 腕が遅れてついてくる。</item>
    /// </list>
    ///
    /// <para>骨は名前で拾う（Majak: spine / chest / neck / head / upper_arm.L/R）。回転はワールドの軸で足すので、骨の向きに依らない。</para>
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(200)]
    public sealed class BossIntroBodyAccent : MonoBehaviour
    {
        public enum Phase { None, Fall, Impact, Rise, Roar, PlayerFlinch, PlayerBrace, PlayerTwitch, PlayerStruggle, PlayerSway, PlayerShield }

        Transform spine, chest, neck, head, armL, armR, forearmL, forearmR;
        Transform thighL, thighR, shinL, shinR;
        Phase phase = Phase.None;
        float phaseStart;
        float scale = 1f;
        Vector3 facing = Vector3.forward;

        /// <summary>ゲートの面より上を描かないマスク。描画の前に毎フレーム打ち直す。</summary>
        public GateRevealMask Mask;

        /// <summary>v3 のアニメの作り込み（落下・立ち上がり）を使う。</summary>
        public bool v3;

        /// <summary>顔をかばうときの腕の上げ方（度）。符号は骨の向きで変わるので、見て合わせる。</summary>
        public static float shieldArmLift = 75f;
        public static float shieldForearmBend = 70f;

        /// <summary>寄りの間だけ、頭の炎の光を抑える（顔が白く飛ばないように）。</summary>
        public Light ClampLight;
        public float ClampMax = 12f;
        float clampOriginal = -1f;

        public static BossIntroBodyAccent Attach(GameObject boss, Vector3 front, float strength)
        {
            if (boss == null)
                return null;
            var a = boss.GetComponent<BossIntroBodyAccent>();
            if (a == null)
                a = boss.AddComponent<BossIntroBodyAccent>();
            a.scale = strength;
            a.facing = front.sqrMagnitude > 1e-4f ? front.normalized : boss.transform.forward;
            a.Collect();
            return a;
        }

        void Collect()
        {
            var map = new Dictionary<string, Transform>();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (!map.ContainsKey(t.name))
                    map[t.name] = t;
            map.TryGetValue("spine", out spine);
            map.TryGetValue("chest", out chest);
            map.TryGetValue("neck", out neck);
            map.TryGetValue("head", out head);
            map.TryGetValue("upper_arm.L", out armL);
            map.TryGetValue("upper_arm.R", out armR);
            map.TryGetValue("forearm.L", out forearmL);
            map.TryGetValue("forearm.R", out forearmR);
            map.TryGetValue("thigh.L", out thighL);
            map.TryGetValue("thigh.R", out thighR);
            map.TryGetValue("shin.L", out shinL);
            map.TryGetValue("shin.R", out shinR);
        }

        readonly float[] cur = new float[12], from = new float[12], last = new float[12];
        float blendSeconds;

        /// <summary>段を切り替える。<paramref name="blend"/> 秒かけて、前の段の値から移る（負なら段ごとの既定）。</summary>
        public void SetPhase(Phase p, float blend = -1f)
        {
            System.Array.Copy(last, from, last.Length);
            phase = p;
            phaseStart = Time.time;
            if (blend < 0f)
                blend = !v3 ? 0f : p == Phase.Impact ? 0.07f : p == Phase.Fall ? 0.15f : 0.3f;
            blendSeconds = blend;
        }

        public void Release()
        {
            if (ClampLight != null && clampOriginal >= 0f)
                ClampLight.intensity = Mathf.Max(ClampLight.intensity, clampOriginal);
            ClampLight = null;
            phase = Phase.None;
            Destroy(this);
        }

        void LegRoll(Transform thigh, float deg, Vector3 fwd)
        {
            // 前後の軸で回す: 正で右へ、負で左へ開く
            if (thigh != null && deg != 0f) thigh.rotation = Quaternion.AngleAxis(deg * scale, fwd) * thigh.rotation;
        }

        void LegBend(Transform thigh, Transform shin, float thighDeg, float shinDeg, Vector3 right)
        {
            // thighDeg が負: 膝が前へ上がる。shinDeg が正: 膝が曲がって足先が後ろへ
            if (thigh != null && thighDeg != 0f) thigh.rotation = Quaternion.AngleAxis(thighDeg * scale, right) * thigh.rotation;
            if (shin != null && shinDeg != 0f) shin.rotation = Quaternion.AngleAxis(shinDeg * scale, right) * shin.rotation;
        }

        static float Bump(float t, float a, float peak, float b)
        {
            // a で 0 → peak で 1 → b で 0（なめらか）
            if (t <= a || t >= b) return 0f;
            if (t < peak) { float u = (t - a) / (peak - a); return u * u * (3f - 2f * u); }
            float v = (t - peak) / (b - peak); return 1f - v * v * (3f - 2f * v);
        }

        void LateUpdate()
        {
            if (Mask != null)
                Mask.Reapply();
            if (ClampLight != null)
            {
                if (clampOriginal < 0f)
                    clampOriginal = ClampLight.intensity;
                if (ClampLight.intensity > ClampMax)
                    ClampLight.intensity = ClampMax;
            }

            if (phase == Phase.None || scale <= 0f)
                return;

            float t = Time.time - phaseStart;
            Vector3 fwd = facing; fwd.y = 0f; if (fwd.sqrMagnitude < 1e-4f) fwd = transform.forward; fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            float chestPitch = 0f, headPitch = 0f, spinePitch = 0f, armLift = 0f, shiver = 0f, armLag = 0f;
            float lThigh = 0f, lShin = 0f, rThigh = 0f, rShin = 0f, lRoll = 0f, rRoll = 0f;

            switch (phase)
            {
                case Phase.Fall:
                    if (!v3)
                    {
                        // 空気を受けて胸が反り、腕が上へ遅れる
                        chestPitch = -10f;
                        headPitch = -6f;
                        armLift = 28f;
                        break;
                    }
                    {
                        // v3（2026-10-17）: 落ち始めに一瞬丸まり → 速くなるほど空気を受けて胸が開き、腕が上へ遅れて煽られる。
                        // 頭は落ちる先（床と主人公）を見る。固まったポーズで運ばれているように見せない
                        float curl = Bump(t, 0f, 0.12f, 0.42f);
                        float open = Mathf.Clamp01((t - 0.18f) / 0.7f);
                        open = open * open * (3f - 2f * open);
                        float flutter = Mathf.Sin(t * 11f) * open;
                        chestPitch = 12f * curl - 13f * open;
                        spinePitch = 6f * curl - 5f * open;
                        headPitch = 10f * curl; // 落ちる先（下）は見ない。視線は BossIdleLife が主人公へ向ける
                        armLift = -10f * curl + 34f * open + 5f * flutter;
                        armLag = 6f * Mathf.Sin(t * 7f + 1f) * open;
                        shiver = 0.25f * open;
                        // 脚: かかしのように固めない。膝を左右ちがう量で引き上げ、空中で少しもがく（片脚が先行）
                        float kick = Mathf.Sin(t * 6f);
                        lThigh = -(26f * open + 7f * kick * open + 6f * curl); lShin = 42f * open + 8f * curl;
                        rThigh = -(12f * open - 6f * kick * open + 6f * curl); rShin = 26f * open + 8f * curl;
                        // 正面のカメラからも分かるよう、脚を左右へ開き、片脚ずつ違う速さでもがく
                        float kick2 = Mathf.Sin(t * 4.3f + 1.7f);
                        lRoll = -(12f * open + 6f * kick * open);
                        rRoll = 9f * open + 7f * kick2 * open;
                    }
                    break;
                case Phase.Impact:
                    // 接地 0.08 秒で一気に潰れて、0.7 秒かけて戻る。直後 0.6 秒は細かく震える
                    // 一気に上体が潰れ、そのまま低く溜める（戻りは立ち上がりの段に任せる）
                    float squash = Mathf.Clamp01(t / 0.07f);
                    squash = 1f - (1f - squash) * (1f - squash);
                    float settle = Bump(t, 0.05f, 0.12f, 0.45f) * 0.25f; // 底で少し跳ね返る
                    spinePitch = 17f * squash - 4f * settle;
                    chestPitch = 21f * squash - 5f * settle;
                    headPitch = 15f * Mathf.Clamp01((t - 0.03f) / 0.12f) - 18f * Bump(t, 0.35f, 0.6f, 0.9f); // 遅れて落ち、顔だけ上げて睨む
                    armLift = -16f * squash;
                    shiver = Mathf.Clamp01(1f - t / 0.9f);
                    break;
                case Phase.Rise when v3:
                    {
                        // v3（2026-10-17）: 一律のスローをやめる。
                        // 沈んだまま重い息をつく（0〜0.75 秒、顔だけ上げて睨む）→ 一気に押し上げる（0.75〜1.35 秒、少し行き過ぎる）→ 揺り戻して収まる
                        const float hold = 0.75f, drive = 0.6f;
                        float breath = Mathf.Sin(t * Mathf.PI * 2f * 1.1f);
                        float up = Mathf.Clamp01((t - hold) / drive);
                        float upE = 1f - Mathf.Pow(1f - up, 3f);
                        float overR = Bump(t, hold + drive * 0.7f, hold + drive + 0.12f, hold + drive + 0.75f);
                        chestPitch = Mathf.Lerp(21f + 2.5f * breath, 0f, upE) - 4f * overR;
                        spinePitch = Mathf.Lerp(17f + 1.5f * breath, 0f, upE) - 2.5f * overR;
                        armLift = Mathf.Lerp(-16f, 0f, upE) + 3f * overR;
                        headPitch = -16f * Bump(t, 0.25f, 0.55f, hold + 0.3f) * (1f - upE) - 5f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - hold - 0.35f) / 0.6f));
                        shiver = Mathf.Lerp(0.45f, 0.05f, upE);
                    }
                    break;
                case Phase.Rise:
                    // 重い体を起こす: 胸を丸めたまま、だんだん起きる。最後に頭が上がる
                    float k = Mathf.Clamp01(t / 2.2f);
                    float ks = k * k * (3f - 2f * k);
                    chestPitch = Mathf.Lerp(21f, 0f, ks);
                    spinePitch = Mathf.Lerp(17f, 0f, Mathf.Clamp01(t / 1.8f));
                    armLift = Mathf.Lerp(-16f, 0f, ks);
                    headPitch = Mathf.Lerp(-3f, -6f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.9f) / 1.0f)));
                    shiver = 0.25f * (1f - k);
                    break;
                case Phase.Roar:
                    // 溜め（0.2〜1.05 秒）→ 突き出し（1.05〜1.35）→ ゆっくり戻る
                    float back = Bump(t, 0.15f, 0.95f, 1.12f);
                    float thrust = Bump(t, 1.0f, 1.3f, 3.0f);
                    chestPitch = -13f * back + 15f * thrust;
                    spinePitch = -6f * back + 7f * thrust;
                    headPitch = -16f * back + 12f * thrust;
                    // 腕は遅れてついてくる（胸より 0.15 秒遅い）
                    armLag = -10f * Bump(t, 0.3f, 1.1f, 1.3f) + 16f * Bump(t, 1.15f, 1.5f, 2.6f);
                    shiver = 0.5f * Bump(t, 1.25f, 1.4f, 2.8f);
                    break;
                case Phase.PlayerFlinch:
                    // 主人公: 衝撃で上体がのけぞり、頭がすくむ → 戻る
                    float f = Bump(t, 0f, 0.09f, 0.7f);
                    chestPitch = -12f * f;
                    spinePitch = -6f * f;
                    headPitch = 10f * Bump(t, 0.02f, 0.12f, 0.75f);
                    armLift = -10f * f;
                    shiver = 0.4f * Mathf.Clamp01(1f - t / 0.6f);
                    break;
                case Phase.PlayerTwitch:
                    // 倒れたまま、指先（前腕）がぴくっと 2 回動く。最初の命
                    float tw = Bump(t, 0.05f, 0.1f, 0.3f) + 0.55f * Bump(t, 0.55f, 0.6f, 0.8f);
                    if (forearmR != null) forearmR.rotation = Quaternion.AngleAxis(16f * tw * scale, right) * forearmR.rotation;
                    if (forearmL != null) forearmL.rotation = Quaternion.AngleAxis(6f * tw * scale, right) * forearmL.rotation;
                    headPitch = -4f * Bump(t, 0.6f, 0.9f, 1.6f);
                    break;
                case Phase.PlayerStruggle:
                    // 体を起こそうとして、腕が震える
                    shiver = 0.75f;
                    break;
                case Phase.PlayerSway:
                    // 立ち上がった直後のふらつき: 上体がゆっくり左右に揺れ、だんだん収まる
                    float damp = Mathf.Clamp01(1f - t / 3.2f);
                    float sw = Mathf.Sin(t * 2.6f) * 5f * damp;
                    if (spine != null) spine.rotation = Quaternion.AngleAxis(sw * scale, fwd) * spine.rotation;
                    if (head != null) head.rotation = Quaternion.AngleAxis(-sw * 0.6f * scale, fwd) * head.rotation;
                    chestPitch = 4f * damp;
                    break;
                case Phase.PlayerShield:
                    {
                        // 主人公: 咆哮の圧を受けて、上体をのけぞらせ、右腕を上げて顔をかばう（2026-10-17）
                        float up = Mathf.Clamp01(t / 0.16f);
                        up = 1f - (1f - up) * (1f - up);
                        float hold = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 1.6f) / 0.7f));
                        float s1 = up * hold;
                        spinePitch = -9f * s1;
                        chestPitch = -8f * s1;
                        headPitch = 14f * s1; // 顎を引いて顔をそむける
                        if (armR != null) armR.rotation = Quaternion.AngleAxis(-shieldArmLift * s1 * scale, right) * armR.rotation;
                        if (forearmR != null) forearmR.rotation = Quaternion.AngleAxis(-shieldForearmBend * s1 * scale, right) * forearmR.rotation;
                        if (armL != null) armL.rotation = Quaternion.AngleAxis(-25f * s1 * scale, right) * armL.rotation;
                        shiver = 0.55f * s1;
                    }
                    break;
                case Phase.PlayerBrace:
                    // 主人公: 重心を前へ落とし、顎を上げてボスを見据える。少し行き過ぎてから落ち着く
                    float u = Mathf.Clamp01(t / 0.28f);
                    float b = 1f - Mathf.Pow(1f - u, 3f);
                    float over = Bump(t, 0.15f, 0.3f, 0.6f) * 0.18f;
                    spinePitch = 11f * (b + over);
                    chestPitch = 5f * (b + over);
                    headPitch = -9f * b;
                    armLift = 9f * b;
                    shiver = 0.08f;
                    break;
            }

            chestPitch *= scale; headPitch *= scale; spinePitch *= scale; armLift *= scale; armLag *= scale; shiver *= scale;

            // 段が変わった瞬間に値が跳ばないよう、前の段の最後の値から新しい段の値へ移る（2026-10-17 本人「切り替わったのが素人でも分かる」）
            cur[0] = chestPitch; cur[1] = headPitch; cur[2] = spinePitch; cur[3] = armLift; cur[4] = armLag; cur[5] = shiver;
            cur[6] = lThigh; cur[7] = lShin; cur[8] = rThigh; cur[9] = rShin; cur[10] = lRoll; cur[11] = rRoll;
            float bk = blendSeconds > 0.001f ? Mathf.Clamp01((Time.time - phaseStart) / blendSeconds) : 1f;
            bk = bk * bk * (3f - 2f * bk);
            for (int i = 0; i < cur.Length; i++)
            {
                float v = Mathf.Lerp(from[i], cur[i], bk);
                last[i] = v;
                cur[i] = v;
            }
            chestPitch = cur[0]; headPitch = cur[1]; spinePitch = cur[2]; armLift = cur[3]; armLag = cur[4]; shiver = cur[5];
            if (cur[6] != 0f || cur[7] != 0f) LegBend(thighL, shinL, cur[6], cur[7], right);
            if (cur[8] != 0f || cur[9] != 0f) LegBend(thighR, shinR, cur[8], cur[9], right);
            if (cur[10] != 0f) LegRoll(thighL, cur[10], fwd);
            if (cur[11] != 0f) LegRoll(thighR, cur[11], fwd);

            if (spine != null && spinePitch != 0f)
                spine.rotation = Quaternion.AngleAxis(spinePitch, right) * spine.rotation;
            if (chest != null && chestPitch != 0f)
                chest.rotation = Quaternion.AngleAxis(chestPitch, right) * chest.rotation;
            if (head != null && headPitch != 0f)
                head.rotation = Quaternion.AngleAxis(headPitch, right) * head.rotation;

            float lift = armLift + armLag;
            if (lift != 0f)
            {
                // 腕を前後方向の軸で開く（上げる）。左右で逆回り。
                if (armL != null) armL.rotation = Quaternion.AngleAxis(-lift, fwd) * armL.rotation;
                if (armR != null) armR.rotation = Quaternion.AngleAxis(lift, fwd) * armR.rotation;
            }

            if (shiver > 0.001f)
            {
                float n1 = (Mathf.PerlinNoise(Time.time * 23f, 0.3f) - 0.5f) * 2f;
                float n2 = (Mathf.PerlinNoise(0.7f, Time.time * 27f) - 0.5f) * 2f;
                if (chest != null) chest.rotation = Quaternion.AngleAxis(n1 * 2.2f * shiver, fwd) * chest.rotation;
                if (forearmL != null) forearmL.rotation = Quaternion.AngleAxis(n2 * 3f * shiver, right) * forearmL.rotation;
                if (forearmR != null) forearmR.rotation = Quaternion.AngleAxis(-n1 * 3f * shiver, right) * forearmR.rotation;
            }
        }
    }
}
