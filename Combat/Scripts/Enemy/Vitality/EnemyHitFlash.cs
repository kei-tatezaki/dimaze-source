using UnityEngine;

/// <summary>
/// 被弾した瞬間に敵を白く光らせる。
///
/// 打撃感はプレイヤー側より敵側の反応で決まる。ヒットストップ・カメラ・音を足しても、
/// 殴られた相手が無反応だと「当たった」ことが画面から読めない。
///
/// 実装:
///   ・マテリアルは複製しない。<see cref="MaterialPropertyBlock"/> で _BaseColor を白へ寄せるだけ
///   ・時計は unscaled。ヒットストップで時間が止まっている最中こそ光っていてほしい
///   ・死亡したら即座に消す（EnemyAshDissolveEffect がマテリアルを触るので取り合わない）
///
/// 敵のプレハブに付けて使う。Health / EnemyCombatVitality と同じ GameObject に置く。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(120)]
public sealed class EnemyHitFlash : MonoBehaviour
{
    [Header("色")]
    [Tooltip("寄せる色。白が基本。属性で変えたいときだけ触る。")]
    [SerializeField] Color flashColor = Color.white;

    [Tooltip("元の色から flashColor へどれだけ寄せるか。1 で完全に flashColor になる。")]
    [SerializeField, Range(0f, 1f)] float flashStrength = 0.85f;

    [Tooltip("3段目（フィニッシャー）のときの寄せ具合。")]
    [SerializeField, Range(0f, 1f)] float finisherFlashStrength = 1f;

    [Header("時間（すべて unscaled 秒）")]
    [Tooltip("光り切るまでの時間。ほぼ0でよい。")]
    [SerializeField, Min(0f)] float attackSeconds = 0.02f;

    [Tooltip("光が引くまでの時間。")]
    [SerializeField, Min(0.01f)] float releaseSeconds = 0.10f;

    [Tooltip("3段目のときの引き時間。")]
    [SerializeField, Min(0.01f)] float finisherReleaseSeconds = 0.16f;

    [Header("対象")]
    [Tooltip("未設定なら子階層の Renderer をすべて自動収集する。")]
    [SerializeField] Renderer[] targetRenderers;

    [Tooltip("名前にこの語を含む Renderer は対象から外す（VFX 等）。空欄で無効。")]
    [SerializeField] string[] excludeNameKeywords = { "VFX", "Effect", "Trail", "Particle" };

    [Header("デバッグ")]
    [SerializeField] bool masterEnable = true;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    struct Slot
    {
        public Renderer Renderer;
        public int MaterialIndex;
        public int PropertyId;
        public Color OriginalColor;
        public bool NoTint;   // 属性の鎧の色を乗せない（顔など）
    }

    Slot[] _slots;
    readonly System.Collections.Generic.HashSet<long> _noTint = new System.Collections.Generic.HashSet<long>();

    static long SlotKey(Renderer r, int materialIndex) => ((long)r.GetInstanceID() << 8) | (uint)materialIndex;

    /// <summary>
    /// 地の色（SetBaseTint）を乗せない番号を指定する（2026-10-22 属性の鎧: 顔には色を付けない）。
    /// 番号（マテリアル）が増えた後に呼ぶと、対象を集め直す。
    /// </summary>
    public void SetTintExcluded(Renderer r, int materialIndex, bool excluded)
    {
        if (r == null) return;
        if (excluded) _noTint.Add(SlotKey(r, materialIndex));
        else _noTint.Remove(SlotKey(r, materialIndex));
        CollectSlots();
        if (_timer < 0f) ApplyBase();
    }

    Color TintOf(Slot slot) => slot.NoTint ? Color.white : _baseTint;
    MaterialPropertyBlock _block;
    Health _health;

    float _timer = -1f;
    Color _baseTint = Color.white;
    float _strength;
    float _release;
    bool _applied;

    void Awake()
    {
        _block = new MaterialPropertyBlock();
        CollectSlots();

        _health = GetComponent<Health>();
        if (_health == null)
        {
            _health = GetComponentInParent<Health>();
        }
    }

    void OnEnable()
    {
        if (_health != null)
        {
            _health.DamageApplied += OnDamageApplied;
        }
    }

    void OnDisable()
    {
        if (_health != null)
        {
            _health.DamageApplied -= OnDamageApplied;
        }

        ClearFlash();
    }

    void CollectSlots()
    {
        Renderer[] source = targetRenderers != null && targetRenderers.Length > 0
            ? targetRenderers
            : GetComponentsInChildren<Renderer>(true);

        var list = new System.Collections.Generic.List<Slot>(source.Length);

        for (int i = 0; i < source.Length; i++)
        {
            Renderer r = source[i];
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
            {
                continue;
            }

            if (IsExcluded(r.name))
            {
                continue;
            }

            Material[] mats = r.sharedMaterials;
            for (int m = 0; m < mats.Length; m++)
            {
                Material mat = mats[m];
                if (mat == null)
                {
                    continue;
                }

                int propertyId;
                if (mat.HasProperty(BaseColorId))
                {
                    propertyId = BaseColorId;
                }
                else if (mat.HasProperty(ColorId))
                {
                    propertyId = ColorId;
                }
                else
                {
                    continue;
                }

                list.Add(new Slot
                {
                    Renderer = r,
                    MaterialIndex = m,
                    PropertyId = propertyId,
                    OriginalColor = mat.GetColor(propertyId),
                    NoTint = _noTint.Contains(SlotKey(r, m)),
                });
            }
        }

        _slots = list.ToArray();
    }

    bool IsExcluded(string rendererName)
    {
        if (excludeNameKeywords == null)
        {
            return false;
        }

        for (int i = 0; i < excludeNameKeywords.Length; i++)
        {
            string keyword = excludeNameKeywords[i];
            if (!string.IsNullOrEmpty(keyword)
                && rendererName.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    void OnDamageApplied(float actualDamage, DamageHitContext context)
    {
        if (!masterEnable || actualDamage <= 0f)
        {
            return;
        }

        bool finisher = context.ComboStageIndex >= 2;
        Flash(finisher ? finisherFlashStrength : flashStrength,
              finisher ? finisherReleaseSeconds : releaseSeconds);
    }

    /// <summary>
    /// 体の色に掛ける色（2026-10-21 属性の鎧: 炎なら赤く）。点滅はこの色から白へ寄り、戻るのもこの色。
    /// 同じ _BaseColor を別のスクリプトが触ると点滅と食い合うので、色はここ 1 か所で書く。
    /// </summary>
    public void SetBaseTint(Color tint)
    {
        if (Mathf.Abs(tint.r - _baseTint.r) + Mathf.Abs(tint.g - _baseTint.g) + Mathf.Abs(tint.b - _baseTint.b) < 0.004f)
            return;
        _baseTint = tint;
        if (_timer < 0f)
            ApplyBase();
    }

    void ApplyBase()
    {
        if (_slots == null)
            return;
        if (_block == null)
            _block = new MaterialPropertyBlock();
        for (int i = 0; i < _slots.Length; i++)
        {
            Slot slot = _slots[i];
            if (slot.Renderer == null)
                continue;
            slot.Renderer.GetPropertyBlock(_block, slot.MaterialIndex);
            _block.SetColor(slot.PropertyId, slot.OriginalColor * TintOf(slot));
            slot.Renderer.SetPropertyBlock(_block, slot.MaterialIndex);
        }
    }

    /// <summary>外部から任意の強さで光らせる。</summary>
    public void Flash(float strength01, float releaseSecondsUnscaled)
    {
        if (!masterEnable || _slots == null || _slots.Length == 0)
        {
            return;
        }

        _strength = Mathf.Clamp01(strength01);
        _release = Mathf.Max(0.01f, releaseSecondsUnscaled);
        _timer = 0f;
    }

    void LateUpdate()
    {
        if (_timer < 0f)
        {
            return;
        }

        if (_health != null && _health.IsDead)
        {
            ClearFlash();
            return;
        }

        _timer += GameplayWorldPause.DeltaTime;

        float total = attackSeconds + _release;
        if (_timer >= total)
        {
            ClearFlash();
            return;
        }

        float weight;
        if (_timer <= attackSeconds && attackSeconds > 0.0001f)
        {
            weight = Mathf.Clamp01(_timer / attackSeconds);
        }
        else
        {
            float t = Mathf.Clamp01((_timer - attackSeconds) / _release);
            // 立ち下がりは速く始めて尾を引く
            weight = 1f - (t * t);
        }

        ApplyFlash(weight * _strength);
    }

    void ApplyFlash(float amount)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            Slot slot = _slots[i];
            if (slot.Renderer == null)
            {
                continue;
            }

            slot.Renderer.GetPropertyBlock(_block, slot.MaterialIndex);
            _block.SetColor(slot.PropertyId, Color.Lerp(slot.OriginalColor * TintOf(slot), flashColor, amount));
            slot.Renderer.SetPropertyBlock(_block, slot.MaterialIndex);
        }

        _applied = true;
    }

    void ClearFlash()
    {
        _timer = -1f;

        if (!_applied || _slots == null)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            Slot slot = _slots[i];
            if (slot.Renderer == null)
            {
                continue;
            }

            slot.Renderer.GetPropertyBlock(_block, slot.MaterialIndex);
            _block.SetColor(slot.PropertyId, slot.OriginalColor * TintOf(slot));
            slot.Renderer.SetPropertyBlock(_block, slot.MaterialIndex);
        }

        _applied = false;
    }
}
