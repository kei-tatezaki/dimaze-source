using UnityEngine;

/// <summary>
/// 「奪われた側」を見せる演出。敵の体全体を一瞬だけ灰白へ抜く。
///
/// 粒子が空間を飛ぶのを主役にすると、三人称では小さく・速く・プレイヤーに隠れて読めない。
/// 画面上で一番大きいのは敵の体そのものなので、そこを変色させる方が確実に伝わる。
/// カービィの帽子やロックマンのパレット変更と同じで、「転送の過程」ではなく
/// 「状態が変わったこと」を見せる。
///
/// 色の上書きは MaterialPropertyBlock で行う。material を触るとレンダラ毎に
/// マテリアルが複製されて解放漏れになるため。解除は SetPropertyBlock(null)。
/// </summary>
public static class EnemyDrainFlash
{
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    /// <summary>抜けきったときの色。彩度を落として明るくする。</summary>
    public static Color DrainColor { get; set; } = new(0.86f, 0.84f, 0.78f, 1f);

    /// <summary>抜けるまでの時間（実時間）。速いほど「持っていかれた」感じになる。</summary>
    public static float RiseSecondsUnscaled { get; set; } = 0.06f;

    /// <summary>抜けきった状態を保つ時間（実時間）。</summary>
    public static float HoldSecondsUnscaled { get; set; } = 0.05f;

    /// <summary>元の色へ戻るまでの時間（実時間）。</summary>
    public static float FallSecondsUnscaled { get; set; } = 0.22f;

    public static void Play(Transform enemyRoot)
    {
        if (enemyRoot == null)
            return;

        EnemyDrainFlashRunner runner = enemyRoot.GetComponent<EnemyDrainFlashRunner>();
        if (runner == null)
            runner = enemyRoot.gameObject.AddComponent<EnemyDrainFlashRunner>();

        runner.Begin(DrainColor, RiseSecondsUnscaled, HoldSecondsUnscaled, FallSecondsUnscaled);
    }

    internal static int BaseColorProperty => BaseColorId;
    internal static int ColorProperty => ColorId;
}

[DisallowMultipleComponent]
sealed class EnemyDrainFlashRunner : MonoBehaviour
{
    Renderer[] _renderers;
    Color[] _sourceColors;
    MaterialPropertyBlock _block;

    Color _drainColor;
    float _rise;
    float _hold;
    float _fall;
    float _startedUnscaled;
    bool _active;

    public void Begin(Color drainColor, float rise, float hold, float fall)
    {
        _drainColor = drainColor;
        _rise = Mathf.Max(0.01f, rise);
        _hold = Mathf.Max(0f, hold);
        _fall = Mathf.Max(0.01f, fall);
        _startedUnscaled = Time.unscaledTime;

        if (!_active)
            CacheRenderers();

        _active = true;
    }

    void CacheRenderers()
    {
        Renderer[] all = GetComponentsInChildren<Renderer>(true);
        var kept = new System.Collections.Generic.List<Renderer>(all.Length);
        var colors = new System.Collections.Generic.List<Color>(all.Length);

        for (int i = 0; i < all.Length; i++)
        {
            Renderer r = all[i];
            if (r == null || r is ParticleSystemRenderer or TrailRenderer or LineRenderer)
                continue;
            if (r.GetComponentInParent<Canvas>(true) != null)
                continue;

            Material shared = r.sharedMaterial;
            if (shared == null)
                continue;

            Color source = Color.white;
            if (shared.HasProperty(EnemyDrainFlash.BaseColorProperty))
                source = shared.GetColor(EnemyDrainFlash.BaseColorProperty);
            else if (shared.HasProperty(EnemyDrainFlash.ColorProperty))
                source = shared.GetColor(EnemyDrainFlash.ColorProperty);

            kept.Add(r);
            colors.Add(source);
        }

        _renderers = kept.ToArray();
        _sourceColors = colors.ToArray();
        _block ??= new MaterialPropertyBlock();
    }

    void LateUpdate()
    {
        if (!_active || _renderers == null)
            return;

        float elapsed = Time.unscaledTime - _startedUnscaled;
        float total = _rise + _hold + _fall;

        if (elapsed >= total)
        {
            ClearOverrides();
            _active = false;
            return;
        }

        float amount;
        if (elapsed < _rise)
            amount = elapsed / _rise;
        else if (elapsed < _rise + _hold)
            amount = 1f;
        else
            amount = 1f - ((elapsed - _rise - _hold) / _fall);

        amount = Mathf.Clamp01(amount);
        amount = amount * amount * (3f - 2f * amount);

        Apply(amount);
    }

    void Apply(float amount)
    {
        for (int i = 0; i < _renderers.Length; i++)
        {
            Renderer r = _renderers[i];
            if (r == null)
                continue;

            Color c = Color.Lerp(_sourceColors[i], _drainColor, amount);

            r.GetPropertyBlock(_block);
            _block.SetColor(EnemyDrainFlash.BaseColorProperty, c);
            _block.SetColor(EnemyDrainFlash.ColorProperty, c);
            r.SetPropertyBlock(_block);
        }
    }

    void ClearOverrides()
    {
        if (_renderers == null)
            return;

        for (int i = 0; i < _renderers.Length; i++)
        {
            Renderer r = _renderers[i];
            if (r != null)
                r.SetPropertyBlock(null);
        }
    }

    void OnDisable()
    {
        if (!_active)
            return;

        ClearOverrides();
        _active = false;
    }
}
