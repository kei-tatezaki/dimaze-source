using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボスを「生きて見せる」ための、アニメの上に足す小さな動き（2026-10-17）。
    ///
    /// <list type="bullet">
    /// <item>呼吸: 胸がゆっくり膨らんで縮む。大きい体ほどゆっくり（既定 10 回/分）。肩も吸気で少し上がる。</item>
    /// <item>体重移動: 上体が左右の足へゆっくり重心を移す（既定 7 秒周期）。左右対称に固まらない。</item>
    /// <item>視線: 首と頭が主人公を追う。遅れてついていき、真後ろまでは回らない。</item>
    /// <item>重なり（オーバーラップ）: 胸が動いたあと、腕と髪が少し遅れてついてくる。</item>
    /// </list>
    ///
    /// <para>呼吸・体重移動・視線は、待機と歩きのクリップのあいだだけ効かせる（攻撃や咆哮の形を崩さない）。
    /// 重なりは常に効かせる。調査: claude/majak_anim_diagnosis_1017.md</para>
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(210)]
    public sealed class BossIdleLife : MonoBehaviour
    {
        [Header("呼吸")]
        public bool breathing = true;
        [Tooltip("1 分あたりの呼吸。人は 15〜20 回。巨体はゆっくり。")]
        public float breathsPerMinute = 10f;
        [Tooltip("胸の反り（度）。")]
        public float breathChestDeg = 2.5f;
        public float breathShoulderDeg = 2f;

        [Header("体重移動")]
        public bool weightShift = true;
        public float shiftPeriodSeconds = 7f;
        public float shiftDeg = 2.2f;

        [Header("視線")]
        public bool lookAtTarget = true;
        public Transform target;
        [Tooltip("首と頭で合わせて回せる最大角（度）。")]
        public float lookMaxDeg = 55f;
        [Tooltip("視線が追いつく速さ（秒）。大きいほど重い。")]
        public float lookSmoothSeconds = 0.45f;
        [Range(0f, 1f)] public float lookNeckShare = 0.4f;

        [Header("重なり（親の骨が動いたあと、子の骨が順に遅れてついてくる）")]
        public bool overlap = true;
        [Range(0f, 1f)] public float overlapStrength = 0.65f;
        [Tooltip("遅れの長さ（秒）。先の骨ほど長くなる。")]
        public float overlapLagSeconds = 0.12f;

        [Header("狙う（顔を前へ突き出して主人公を睨む）")]
        [Tooltip("ON のあいだは、どのクリップでも視線を主人公から外さず、首を前へ出して顔を突き出す。演出の落下〜構えで使う。")]
        public bool glare;
        [Tooltip("首を前へ出す量（度）。頭は逆に起こして目線を保つ。")]
        public float jutDeg = 18f;
        [Tooltip("狙っているあいだの視線の最大角（度）。")]
        public float glareLookMaxDeg = 75f;

        [Header("いつ効かせるか")]
        [Tooltip("この名前を含むクリップが流れているあいだ、呼吸・体重移動・視線を効かせる。")]
        public string[] lifeClipKeywords = { "idle", "walk", "run" };
        [Tooltip("演出の途中など、クリップに関係なく効かせたいとき。")]
        public bool forceLife;

        Transform spine, chest, neck, head, armL, armR, hair;
        Transform forearmL, forearmR, handL, handR;
        Transform thighL, thighR, shinL, shinR;
        [Header("脚（体重移動に合わせて膝を緩める）")]
        public bool legs = true;
        public float kneeDeg = 5f;
        float jutWeight;

        struct Link { public Transform bone; public float strength; public float lag; public Quaternion smoothed; public bool init; }
        Link[] chain;
        Animator animator;
        float lifeWeight;
        Quaternion lookOffset = Quaternion.identity;
        Quaternion chestSmoothed;
        bool chestInit;
        float phase;

        public static BossIdleLife Ensure(GameObject boss)
        {
            if (boss == null) return null;
            var c = boss.GetComponent<BossIdleLife>();
            if (c == null) c = boss.AddComponent<BossIdleLife>();
            return c;
        }

        void Awake()
        {
            animator = GetComponentInChildren<Animator>(true);
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                switch (t.name)
                {
                    case "spine": if (spine == null) spine = t; break;
                    case "chest": if (chest == null) chest = t; break;
                    case "neck": if (neck == null) neck = t; break;
                    case "head": if (head == null) head = t; break;
                    case "upper_arm.L": if (armL == null) armL = t; break;
                    case "upper_arm.R": if (armR == null) armR = t; break;
                    case "hair": if (hair == null) hair = t; break;
                    case "forearm.L": if (forearmL == null) forearmL = t; break;
                    case "forearm.R": if (forearmR == null) forearmR = t; break;
                    case "hand.L": if (handL == null) handL = t; break;
                    case "hand.R": if (handR == null) handR = t; break;
                    case "thigh.L": if (thighL == null) thighL = t; break;
                    case "thigh.R": if (thighR == null) thighR = t; break;
                    case "shin.L": if (shinL == null) shinL = t; break;
                    case "shin.R": if (shinR == null) shinR = t; break;
                }
            }
            phase = Random.value * 10f;

            // 根元から先へ。先の骨ほど遅れを長く、強く（しなり）
            var list = new System.Collections.Generic.List<Link>();
            void Add(Transform b, float str, float lagMul) { if (b != null && b.parent != null) list.Add(new Link { bone = b, strength = str, lag = lagMul }); }
            Add(chest, 0.35f, 0.7f);
            Add(neck, 0.5f, 0.9f);
            Add(head, 0.55f, 1.1f);
            Add(armL, 0.55f, 0.9f); Add(armR, 0.55f, 0.9f);
            Add(forearmL, 0.6f, 1.1f); Add(forearmR, 0.6f, 1.1f);
            Add(handL, 0.6f, 1.3f); Add(handR, 0.6f, 1.3f);
            Add(hair, 0.8f, 1.6f);
            Add(shinL, 0.35f, 1.0f); Add(shinR, 0.35f, 1.0f);
            chain = list.ToArray();
            MeasureFace();
        }

        bool LifeClipPlaying()
        {
            if (forceLife) return true;
            if (animator == null || !animator.isActiveAndEnabled) return false;
            var infos = animator.GetCurrentAnimatorClipInfo(0);
            float w = 0f;
            foreach (var ci in infos)
            {
                if (ci.clip == null) continue;
                string n = ci.clip.name.ToLowerInvariant();
                foreach (string k in lifeClipKeywords)
                    if (!string.IsNullOrEmpty(k) && n.Contains(k)) { w += ci.weight; break; }
            }
            return w > 0.5f;
        }

        void LateUpdate()
        {
            float dt = Mathf.Max(0f, Time.deltaTime);
            float t = Time.time + phase;
            lifeWeight = Mathf.MoveTowards(lifeWeight, LifeClipPlaying() ? 1f : 0f, dt * 2.5f);

            Vector3 fwd = transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);

            // ---- 重なり: それぞれの骨が「親の向き」を遅れて追い、その差を自分に足す。
            // 根元から順に処理するので、遅れが先へ行くほど積み重なる（腰 → 胸 → 首 → 頭、肩 → 肘 → 手 → 髪）
            if (overlap && chain != null)
            {
                for (int i = 0; i < chain.Length; i++)
                {
                    Transform b = chain[i].bone;
                    if (b == null) continue;
                    Quaternion pr = b.parent.rotation;
                    if (!chain[i].init) { chain[i].smoothed = pr; chain[i].init = true; }
                    float lagS = Mathf.Max(0.01f, overlapLagSeconds * chain[i].lag);
                    float k = 1f - Mathf.Exp(-dt / lagS);
                    chain[i].smoothed = Quaternion.Slerp(chain[i].smoothed, pr, k);
                    Quaternion lag = chain[i].smoothed * Quaternion.Inverse(pr);
                    b.rotation = Quaternion.Slerp(Quaternion.identity, lag, Mathf.Clamp01(overlapStrength * chain[i].strength / 0.65f)) * b.rotation;
                }
            }

            jutWeight = Mathf.MoveTowards(jutWeight, glare ? 1f : 0f, dt * 3f);
            if (lifeWeight <= 0.001f && jutWeight <= 0.001f)
            {
                lookOffset = Quaternion.Slerp(lookOffset, Quaternion.identity, 1f - Mathf.Exp(-dt / 0.3f));
                ApplyLook();
                return;
            }

            // ---- 呼吸（吸う: ゆっくり、吐く: 少し速く）
            if (breathing && lifeWeight > 0.001f)
            {
                float f = breathsPerMinute / 60f;
                float s = Mathf.Sin(t * Mathf.PI * 2f * f);
                float b = (s >= 0f ? s : s * 0.8f) * lifeWeight;
                if (chest != null) chest.rotation = Quaternion.AngleAxis(-breathChestDeg * b, right) * chest.rotation;
                if (armL != null) armL.rotation = Quaternion.AngleAxis(-breathShoulderDeg * b, fwd) * armL.rotation;
                if (armR != null) armR.rotation = Quaternion.AngleAxis(breathShoulderDeg * b, fwd) * armR.rotation;
                if (head != null) head.rotation = Quaternion.AngleAxis(breathChestDeg * 0.5f * b, right) * head.rotation;
            }

            // ---- 体重移動（左右の足へゆっくり）
            if (weightShift && spine != null && lifeWeight > 0.001f)
            {
                float w = Mathf.Sin(t * Mathf.PI * 2f / Mathf.Max(1f, shiftPeriodSeconds));
                w = w * Mathf.Abs(w); // 片足に乗っている時間を長く
                spine.rotation = Quaternion.AngleAxis(shiftDeg * w * lifeWeight, fwd) * spine.rotation;
                if (legs)
                {
                    // 体重が乗っている脚は伸び、抜けている脚は膝が緩む（左右で交互）。息を吸うとわずかに伸びる
                    float l = Mathf.Max(0f, w) * lifeWeight, r = Mathf.Max(0f, -w) * lifeWeight;
                    Bend(thighL, shinL, kneeDeg * (0.4f + r), right);
                    Bend(thighR, shinR, kneeDeg * (0.4f + l), right);
                }
                if (chest != null) chest.rotation = Quaternion.AngleAxis(-shiftDeg * 0.6f * w * lifeWeight, fwd) * chest.rotation;
            }

            // ---- 視線
            Quaternion want = Quaternion.identity;
            float lookW = Mathf.Max(lifeWeight, jutWeight);
            if (lookAtTarget && target != null && head != null && lookW > 0.001f)
            {
                Vector3 to = target.position - head.position;
                // いま顔が向いている先（アニメの結果）から主人公へ向け直す。下を向くアニメでも顔を主人公へ戻す
                Vector3 faceDir = head.rotation * headFaceLocal;
                if (faceDir.sqrMagnitude < 1e-4f) faceDir = fwd;
                if (to.sqrMagnitude > 0.01f)
                {
                    Quaternion full = Quaternion.FromToRotation(faceDir.normalized, to.normalized);
                    full.ToAngleAxis(out float ang, out Vector3 axis);
                    if (ang > 180f) ang -= 360f;
                    float maxA = Mathf.Lerp(lookMaxDeg, glareLookMaxDeg, jutWeight);
                    ang = Mathf.Clamp(ang, -maxA, maxA);
                    want = Quaternion.AngleAxis(ang * lookW, axis);
                }
            }
            // 首を前へ出し、頭は起こす（顔だけが前へ突き出る。「お前を狙っている」）
            if (jutWeight > 0.001f && neck != null && head != null)
            {
                float j = jutDeg * jutWeight;
                if (chest != null) chest.rotation = Quaternion.AngleAxis(j * 0.35f, right) * chest.rotation;
                neck.rotation = Quaternion.AngleAxis(j, right) * neck.rotation;
                head.rotation = Quaternion.AngleAxis(-j * 0.9f, right) * head.rotation;
            }
            float lk = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, lookSmoothSeconds));
            lookOffset = Quaternion.Slerp(lookOffset, want, lk);
            ApplyLook();
        }

        // 頭の骨のローカル空間で「顔の正面」を指す向き。起動時に体の正面から求める
        Vector3 headFaceLocal = Vector3.forward;
        bool faceInit;

        // 付けた瞬間（待機の姿勢のとき）に測る。演出は落下の直前に付ける
        void MeasureFace()
        {
            if (head != null)
            {
                Vector3 f = transform.forward; f.y = 0f;
                headFaceLocal = Quaternion.Inverse(head.rotation) * (f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward);
                faceInit = true;
            }
        }

        static void Bend(Transform thigh, Transform shin, float deg, Vector3 right)
        {
            if (thigh != null) thigh.rotation = Quaternion.AngleAxis(-deg, right) * thigh.rotation;
            if (shin != null) shin.rotation = Quaternion.AngleAxis(deg * 1.8f, right) * shin.rotation;
        }

        void ApplyLook()
        {
            if (head == null) return;
            if (neck != null)
            {
                neck.rotation = Quaternion.Slerp(Quaternion.identity, lookOffset, lookNeckShare) * neck.rotation;
                head.rotation = Quaternion.Slerp(Quaternion.identity, lookOffset, 1f - lookNeckShare) * head.rotation;
            }
            else
            {
                head.rotation = lookOffset * head.rotation;
            }
        }
    }
}
