using UnityEngine;

/// <summary>
/// 回避中だけ細いトレイルを引く。
///
/// トレイルは実行時に生成せず、あらかじめプレイヤーの子として配置しておいた TrailRenderer を
/// emitting の ON/OFF で制御するだけ。位置・太さ・色・残り時間は各 TrailRenderer 側で調整する。
/// Scene ビューで掴んで動かせばそれが最終的な引き出し位置になる。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerDodgeTrailVfx : MonoBehaviour
{
    [Header("配置済みトレイル")]
    [Tooltip("プレイヤーの子に置いた TrailRenderer。太さ・色・残り時間は各 TrailRenderer 側で設定する。")]
    [SerializeField] TrailRenderer[] trails;

    [Header("タイミング")]
    [Tooltip("回避が終わってからも、この秒数だけ線を引き続ける。0 で即停止。")]
    [SerializeField, Min(0f)] float extraTailSeconds = 0.06f;

    [Header("デバッグ")]
    [Tooltip("ON: 回避していなくても常に線を引く（位置合わせ用）。")]
    [SerializeField] bool previewAlwaysOn;

    bool _emitting;
    float _stopAt = -1f;

    void Awake() => Prepare();

    /// <summary>配置済みトレイルを「呼ばれるまで引かない」状態に揃える。</summary>
    void Prepare()
    {
        if (trails == null)
            return;

        for (int i = 0; i < trails.Length; i++)
        {
            TrailRenderer t = trails[i];
            if (t == null)
                continue;

            if (!t.gameObject.activeSelf)
                t.gameObject.SetActive(true);

            t.autodestruct = false;
            t.enabled = true;
            t.emitting = false;
            t.Clear();
        }
    }

    void OnDisable() => SetEmitting(false, clear: true);

    void LateUpdate()
    {
        bool wantEmit = previewAlwaysOn || PlayerDodgeController.IsDodging;

        if (wantEmit)
        {
            _stopAt = -1f;
            if (!_emitting)
                SetEmitting(true, clear: true);
            return;
        }

        if (!_emitting)
            return;

        // 回避が切れた瞬間にプツンと止めず、少しだけ引き伸ばす。
        if (_stopAt < 0f)
            _stopAt = Time.unscaledTime + extraTailSeconds;

        if (Time.unscaledTime >= _stopAt)
        {
            SetEmitting(false, clear: false);
            _stopAt = -1f;
        }
    }

    void SetEmitting(bool on, bool clear)
    {
        _emitting = on;
        if (trails == null)
            return;

        for (int i = 0; i < trails.Length; i++)
        {
            TrailRenderer t = trails[i];
            if (t == null)
                continue;

            // 消すときは Clear しない。残った線は time の分だけ自然に消える。
            if (clear)
                t.Clear();
            t.emitting = on;
        }
    }
}
