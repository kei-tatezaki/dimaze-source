using UnityEngine;

/// <summary>
/// 敵の <see cref="Health.DamageApplied"/> を受け、フローティングダメージ数字を出す。
/// <see cref="EnemyCombatVitality"/> 付き敵には実行時に自動追加される。
/// </summary>
[DisallowMultipleComponent]
public class EnemyDamagePopupListener : MonoBehaviour
{
    [SerializeField] Health health;
    [SerializeField] Vector3 fallbackOffset = new Vector3(0f, 1.6f, 0f);
    [SerializeField] bool randomizeHorizontalOffset = false;
    [SerializeField, Min(0f)] float horizontalSpreadRadius = 0.28f;
    [SerializeField, Min(0f)] float liftAboveColliderTop = 0.45f;
    [SerializeField, Min(1f)] float finisherDisplayScale = 1.15f;
    [SerializeField, Min(0.1f)] float baseDisplayScale = 1f;
    [SerializeField] Color finisherFillColor = new Color(1f, 0.78f, 0.35f, 1f);

    [Header("会心（ダウン中の一撃・雷纏い。2026-10-12 から同じ見た目）")]
    [Tooltip("会心（ダウン中の敵への一撃・雷纏いの武器攻撃）は、ダメージ数字の後ろにこの色のプレートを敷く（2倍ダメージの合図）。")]
    [SerializeField] bool plateWhenDowned = true;
    [SerializeField] Color downedPlateColor = new Color(0.34f, 0.03f, 0.07f, 0.95f);
    [SerializeField, Min(1f)] float downedDisplayScale = 1.12f;
    [Tooltip("ダウン中の数字の色（白）。爆発の色は DamagePopup 側で決める。")]
    [SerializeField] Color downedFillColor = new Color(1f, 0.98f, 0.88f, 1f);

    void Awake()
    {
        if (health == null)
            health = GetComponent<Health>();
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

    /// <summary>
    /// 実行時追加でも購読先を確実に敵本体の Health へ揃える。
    /// </summary>
    public void Bind(Health source)
    {
        if (health != null)
            health.DamageApplied -= OnDamageApplied;

        health = source;
        if (isActiveAndEnabled && health != null)
        {
            health.DamageApplied -= OnDamageApplied;
            health.DamageApplied += OnDamageApplied;
        }
    }

    void OnDamageApplied(float actualDamage, DamageHitContext context)
    {
        if (context.SuppressFloatingNumber)
            return;
        // 0 ダメージ（殻に止められた拳など）も「0」を出す（2026-11-14）。効いていない一撃と同じ灰色の小さい数字
        bool zero = actualDamage <= 0f;

        Vector3 pos = ResolvePopupWorldPosition(in context);
        if (randomizeHorizontalOffset && horizontalSpreadRadius > 0f)
        {
            Vector2 r = Random.insideUnitCircle * horizontalSpreadRadius;
            pos += new Vector3(r.x, 0f, r.y);
        }

        // 小数第1位まで見せるため、ここでは丸めない。
        float displayAmount = zero ? 0f : Mathf.Max(0.1f, actualDamage);
        bool isFinisher = context.ComboStageIndex >= 2;
        float popupScale = baseDisplayScale * (isFinisher ? finisherDisplayScale : 1f);
        Color? fillOverride = isFinisher ? finisherFillColor : null;
        // 会心（＝2倍ダメージ。ダウン中の一撃も雷の会心も同じ）は背景プレートで目立たせる。
        // Health が会心の印を付けて流してくる。
        Color? plate = null;
        // 効いていない一撃（固さで大きく減った・DamageResistMark）: 小さい灰色の数字が下へ沈む（2026-11-11）
        bool resisted = zero || DamageResistMark.IsResisted(health);
        if (resisted)
        {
            popupScale *= 0.62f;
            fillOverride = new Color(0.62f, 0.64f, 0.68f, 1f);
            DamageResistMark.RequestSink();
        }
        if (plateWhenDowned && !resisted)
        {
            // 2026-11-18 会心の印は Health が必ず付ける（確率・ダウン中・殻・弱点属性）ので、印だけ見る
            if (context.IsCritical)
            {
                plate = downedPlateColor;
                fillOverride = downedFillColor;
                popupScale *= downedDisplayScale;
            }
        }

        DamagePopupSpawner spawner = DamagePopupSpawner.Ensure();
        bool spawned = spawner != null && spawner.TrySpawn(displayAmount, pos, popupScale, fillOverride, plate);

        if (spawned)
            return;

        Debug.LogWarning(
            $"[{nameof(EnemyDamagePopupListener)}] {name}: ダメージ数字の生成に失敗しました。",
            this);
    }

    /// <summary>
    /// ヒット点をこの敵の体の範囲へ収める。
    /// Collider.ClosestPoint は点がコライダー内部だとその点をそのまま返すため、
    /// やられ判定が大きい敵では攻撃側（プレイヤー）の足元がヒット点になってしまう。
    /// </summary>
    Vector3 ResolvePopupWorldPosition(in DamageHitContext context)
    {
        Transform root = health != null ? health.transform : transform;
        Bounds body = ResolveEnemyBodyBounds(root, out bool hasBody);

        if (!hasBody)
        {
            return context.WorldHitPoint
                ?? root.position + fallbackOffset;
        }

        Vector3 pos = context.WorldHitPoint ?? body.center;

        Vector3 center = body.center;
        float maxHorizontal = Mathf.Max(0.05f, Mathf.Min(body.extents.x, body.extents.z));
        Vector3 horizontal = new(pos.x - center.x, 0f, pos.z - center.z);
        if (horizontal.sqrMagnitude > maxHorizontal * maxHorizontal)
            horizontal = horizontal.normalized * maxHorizontal;

        float minY = center.y;
        float maxY = body.max.y + liftAboveColliderTop;
        return new Vector3(
            center.x + horizontal.x,
            Mathf.Clamp(pos.y, minY, maxY),
            center.z + horizontal.z);
    }

    Bounds ResolveEnemyBodyBounds(Transform root, out bool resolved)
    {
        resolved = false;
        var bounds = new Bounds(root.position + fallbackOffset, Vector3.zero);

        EnemyHurtVolume hurt = root.GetComponentInChildren<EnemyHurtVolume>(true);
        if (hurt != null && hurt.HurtCollider != null)
        {
            bounds = hurt.HurtCollider.bounds;
            resolved = true;
        }

        EnemySolidBody solid = root.GetComponentInChildren<EnemySolidBody>(true);
        if (solid != null && solid.BodyCollider != null)
        {
            if (resolved)
                bounds.Encapsulate(solid.BodyCollider.bounds);
            else
                bounds = solid.BodyCollider.bounds;
            resolved = true;
        }

        return bounds;
    }
}
