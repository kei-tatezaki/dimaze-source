using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 止め・スローの最中に「今わざと時間を変えている」と分かる合図を出す（2026-10-25）。
///
/// 合図なしで止めたり遅くしたりすると、プレイヤーには演出ではなくラグに見える。
///
/// <b>見た目は DIMAZE のグレーディング（DIMAZE_MasterGrade）の中で作る。</b>
/// 最初は集中線・色の上塗り・白黒フラッシュを画面の上に UI として貼っていたが、
/// 様式化リアル（Hades / Darkest Dungeon 寄り。Shader_Look_Design.md）の絵の中でそれだけアニメ調に浮き、安っぽく見えた。
/// なので Volume で、マスターグレードと同じ部品（ブルーム・露出・色収差・ビネット）を一瞬だけ強める。
/// 「光が弾けて、画面が締まる」。色で種類を分けず、強さで差をつける（撃破 &gt; ダウン &gt; 3 段目）。
/// </summary>
public sealed class HitTimeFeedback : MonoBehaviour
{
    public enum Kind { Finisher, Kill, Down }

    /// <summary>種類ごとの強さ（0〜1）。</summary>
    public static float FinisherStrength = 0.6f;
    public static float DownStrength = 0.85f;
    public static float KillStrength = 1f;

    static HitTimeFeedback s_instance;

    Volume _volume;
    float _remaining;
    float _duration;
    float _strength;

    /// <summary>seconds 秒のあいだ合図を出す（止め＋スロー＋戻りの合計を渡す）。</summary>
    public static void Play(Kind kind, Vector3 worldCenter, float seconds)
    {
        Ensure();
        if (s_instance == null || seconds <= 0f)
            return;
        float s = kind == Kind.Finisher ? FinisherStrength : kind == Kind.Kill ? KillStrength : DownStrength;
        // 重なったら強い方・長い方
        if (s_instance._remaining > 0f)
            s = Mathf.Max(s, s_instance._strength);
        s_instance._strength = s;
        s_instance._remaining = Mathf.Max(s_instance._remaining, seconds);
        s_instance._duration = Mathf.Max(s_instance._remaining, 0.01f);
        s_instance.enabled = true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Prewarm() => Ensure();   // 初めて出す瞬間に作ると引っかかるので先に作る

    static void Ensure()
    {
        if (s_instance != null)
            return;
        var go = new GameObject("[HitTimeFeedback]");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<HitTimeFeedback>();
        s_instance.Build();
        s_instance.enabled = false;
    }

    void Build()
    {
        _volume = gameObject.AddComponent<Volume>();
        _volume.isGlobal = true;
        _volume.priority = 950f;
        _volume.weight = 0f;
        var prof = ScriptableObject.CreateInstance<VolumeProfile>();

        // マスターグレードの値（Shader_Look_Design.md §2-1）を「一瞬だけ」強めた値。weight で混ぜる。
        var bloom = prof.Add<Bloom>(true);
        bloom.intensity.Override(2.2f);      // 0.7 → 光が弾ける
        bloom.threshold.Override(0.85f);     // 1.05 → 刃・ヒット光が滲む

        var color = prof.Add<ColorAdjustments>(true);
        color.postExposure.Override(0.5f);   // 0.15 → 一瞬明るく
        color.contrast.Override(24f);        // 12 → 締まる
        color.saturation.Override(-18f);     // +6 → 少しだけ色が引く（時間が変わった感じ）

        var ca = prof.Add<ChromaticAberration>(true);
        ca.intensity.Override(0.5f);         // 0.06 → レンズが衝撃でぶれる

        var vig = prof.Add<Vignette>(true);
        vig.intensity.Override(0.46f);       // 0.28 → 視線を中央へ
        vig.smoothness.Override(0.45f);
        vig.color.Override(new Color(0.02f, 0.02f, 0.04f));

        _volume.sharedProfile = prof;
    }

    void LateUpdate()
    {
        if (_remaining <= 0f)
        {
            Hide();
            return;
        }

        _remaining -= HitStopClock.Delta;
        float p = 1f - Mathf.Clamp01(_remaining / _duration);   // 0 → 1
        // 当たった瞬間が最大（止め）→ スロー中は 6 割で保つ → 戻りに合わせて消える
        float w = p < 0.2f ? 1f
            : p < 0.6f ? Mathf.Lerp(1f, 0.6f, (p - 0.2f) / 0.4f)
            : Mathf.Lerp(0.6f, 0f, (p - 0.6f) / 0.4f);
        _volume.weight = Mathf.Clamp01(w * _strength);

        if (_remaining <= 0f)
            Hide();
    }

    void Hide()
    {
        if (_volume != null) _volume.weight = 0f;
        _remaining = 0f;
        enabled = false;
    }
}
