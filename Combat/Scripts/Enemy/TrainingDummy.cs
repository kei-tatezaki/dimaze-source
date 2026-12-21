using UnityEngine;

/// <summary>
/// 練習用かかし。Health（EnemyCombatVitality）と同じ GameObject に付ける。
/// ・倒れない：HP が 0 になる一撃を受けたら、その場で満タンに戻す（死亡処理より前に戻すので死なない）
/// ・しばらく殴られなければ HP を満タンに戻す
/// ・殴られた方向と逆へ揺れる
/// ・頭上に「最後の一撃 / 連続の合計 / DPS」を表示する
/// </summary>
[DisallowMultipleComponent]
public class TrainingDummy : MonoBehaviour
{
    [SerializeField] Health health;

    [Header("倒れない設定")]
    [Tooltip("この秒数だけ攻撃が来なければ HP を満タンに戻す")]
    [SerializeField, Min(0.1f)] float idleRefillSeconds = 2.5f;

    [Header("揺れ")]
    [SerializeField] Transform wobbleRoot;
    [SerializeField, Min(0f)] float wobbleDegreesPerHit = 14f;
    [SerializeField, Min(0f)] float wobbleMaxDegrees = 28f;
    [SerializeField, Min(0.1f)] float wobbleStiffness = 70f;
    [SerializeField, Min(0f)] float wobbleDamping = 7f;

    [Header("ダウン（倒れる見た目）")]
    [Tooltip("ダウン中に後ろへ倒れる角度。0なら倒れない（既定）。ダウン自体（2倍ダメージ・演出）は倒れなくても働く。")]
    [SerializeField, Range(0f, 90f)] float downFallDegrees = 0f;
    [SerializeField, Min(0.05f)] float downFallSeconds = 0.22f;
    [SerializeField, Min(0.05f)] float downRiseSeconds = 0.45f;
    [SerializeField] EnemyDownStateController downState;

    [Header("数値表示")]
    [SerializeField] bool showStats = true;
    [SerializeField] TextMesh statsText;
    [Tooltip("この秒数だけ攻撃が来なければ、合計と DPS の計測をリセットする")]
    [SerializeField, Min(0.1f)] float comboResetSeconds = 2.5f;

    float lastHitTime = -999f;
    float burstStartTime;
    float burstTotal;
    float lastHit;
    int burstHits;

    Vector3 wobbleAxis = Vector3.right;
    float wobbleAngle;
    float wobbleVelocity;
    Quaternion wobbleRestRotation = Quaternion.identity;

    Vector3 downAxis = Vector3.right;
    float downAngle;
    bool wasDowned;

    void Awake()
    {
        if (health == null)
            health = GetComponent<Health>();
        if (downState == null)
            downState = GetComponent<EnemyDownStateController>();
        if (wobbleRoot != null)
            wobbleRestRotation = wobbleRoot.localRotation;
        RefreshText();
    }

    void OnEnable()
    {
        if (health != null)
        {
            health.DamageApplied -= OnDamageApplied;
            health.DamageApplied += OnDamageApplied;
        }
    }

    void OnDisable()
    {
        if (health != null)
            health.DamageApplied -= OnDamageApplied;
    }

    void OnDamageApplied(float damage, DamageHitContext context)
    {
        float now = Time.time;

        if (now - lastHitTime > comboResetSeconds)
        {
            burstStartTime = now;
            burstTotal = 0f;
            burstHits = 0;
        }

        lastHitTime = now;
        lastHit = damage;
        burstTotal += damage;
        burstHits++;

        // 死亡判定より前に呼ばれるので、ここで戻せば倒れない
        if (health != null && health.CurrentHealth <= 0.5f)
            health.ResetHealthToMax();

        Kick();
        RefreshText();
    }

    void Kick()
    {
        if (wobbleRoot == null)
            return;

        Vector3 away = transform.forward;
        Transform src = health != null ? health.LastDamageSource : null;
        if (src != null)
        {
            Vector3 d = transform.position - src.position;
            d.y = 0f;
            if (d.sqrMagnitude > 0.0001f)
                away = d.normalized;
        }

        // 「離れる方向」へ倒す回転軸（ワールド）を、親ローカルに直して持つ
        Vector3 worldAxis = Vector3.Cross(Vector3.up, away);
        Transform parent = wobbleRoot.parent;
        wobbleAxis = parent != null ? parent.InverseTransformDirection(worldAxis) : worldAxis;
        if (wobbleAxis.sqrMagnitude < 0.0001f)
            wobbleAxis = Vector3.right;
        wobbleAxis.Normalize();

        wobbleVelocity += wobbleDegreesPerHit * wobbleStiffness * 0.12f;
    }

    void Update()
    {
        if (health != null && !health.IsDead && Time.time - lastHitTime > idleRefillSeconds
            && health.HealthRatio01 < 0.999f)
            health.ResetHealthToMax();

        // 万一ほかの経路で死亡扱いになっても起き上がらせる
        if (health != null && health.IsDead)
            health.ResetHealthToMax();

        UpdateDownPose();

        if (wobbleRoot != null)
        {
            float dt = Time.deltaTime;
            float accel = -wobbleStiffness * wobbleAngle - wobbleDamping * wobbleVelocity;
            wobbleVelocity += accel * dt;
            wobbleAngle += wobbleVelocity * dt;
            wobbleAngle = Mathf.Clamp(wobbleAngle, -wobbleMaxDegrees, wobbleMaxDegrees);
            wobbleRoot.localRotation = Quaternion.AngleAxis(downAngle, downAxis)
                * Quaternion.AngleAxis(wobbleAngle, wobbleAxis) * wobbleRestRotation;
        }

        if (showStats && statsText != null)
        {
            Camera cam = Camera.main;
            if (cam != null)
                statsText.transform.rotation = Quaternion.LookRotation(statsText.transform.position - cam.transform.position);

            if (burstHits > 0 && Time.time - lastHitTime > comboResetSeconds)
            {
                burstHits = 0;
                RefreshText();
            }
        }
    }

    /// <summary>ダウン中は「殴られた方向と逆」へ倒れ、終わったら起き上がる。</summary>
    void UpdateDownPose()
    {
        bool downed = downState != null && downState.IsDowned;
        if (downed && !wasDowned)
            downAxis = wobbleAxis; // ダウンを起こした一撃の「離れる方向」
        wasDowned = downed;

        float target = downed ? downFallDegrees : 0f;
        float seconds = downed ? downFallSeconds : downRiseSeconds;
        float speed = downFallDegrees / Mathf.Max(0.05f, seconds);
        downAngle = Mathf.MoveTowards(downAngle, target, speed * Time.deltaTime);
    }

    void RefreshText()
    {
        if (statsText == null)
            return;

        statsText.gameObject.SetActive(showStats);
        if (!showStats)
            return;

        if (burstHits <= 0)
        {
            statsText.text = lastHit > 0f
                ? string.Format("LAST {0:0.#}\nTOTAL {1:0.#}", lastHit, burstTotal)
                : "TRAINING DUMMY";
            return;
        }

        float span = Mathf.Max(0.5f, lastHitTime - burstStartTime);
        float dps = burstHits > 1 ? burstTotal / span : burstTotal;
        statsText.text = string.Format("LAST {0:0.#}\nTOTAL {1:0.#}  ({2} hits)\nDPS {3:0.#}",
            lastHit, burstTotal, burstHits, dps);
    }
}
