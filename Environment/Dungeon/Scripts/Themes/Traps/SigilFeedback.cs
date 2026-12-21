using UnityEngine;

/// <summary>
/// 設置陣の「置いてある／狙われている／起動された」の見た目（2026-10-18・3 層）。
/// どれも敵の詠唱と同じ魔法陣（<see cref="MagicCircleStyle"/>）で出す。ただの線の輪は使わない。
///  ・置いてあるだけ → <b>黒い</b>魔法陣（光らない。床や壁に刻まれた陣）。何かを感知して起動したときだけ光る
///  ・スイッチ魔法のクロスヘアが狙っている間 → <b>白い魔法陣が点滅</b>
///  ・スイッチの信号で起動された瞬間 → <b>赤い魔法陣がパッと光って</b>、そのまま陣の色の予兆へつながる
/// 各項目は Inspector で切れる。
/// </summary>
[DisallowMultipleComponent]
public sealed class SigilFeedback : MonoBehaviour
{
    [SerializeField] bool idleCircle = true;
    [SerializeField] bool aimBlink = true;
    [SerializeField] bool activateFlash = true;
    [Tooltip("起動していない陣の色（光らない。普通の透過で塗る・照明の影響を受けない）。a が濃さ。" +
             "真っ黒だと暗い部屋で完全に消えるので、黒に近い炭色にしてある（暗い床では灰の線、明るい床では黒い刻みに見える）。")]
    [SerializeField] Color idleColor = new Color(0.10f, 0.095f, 0.09f, 0.9f);
    [ColorUsage(true, true)] [SerializeField] Color aimColor = new Color(2.4f, 2.4f, 2.6f, 1f);
    [ColorUsage(true, true)] [SerializeField] Color activateColor = new Color(4.5f, 0.25f, 0.18f, 1f);
    [SerializeField, Min(0.5f)] float aimBlinkHz = 4.5f;
    [SerializeField, Min(0.02f)] float redSeconds = 0.18f;
    [SerializeField, Min(5f)] float showDistance = 30f;

    MagicCircleStyle _style, _dark, _white, _red;
    float _radius = 1f;
    ISwitchableSigil _sigil;
    MagicCircleController _idle, _aim, _act;
    float _aimedUntil = -1f;
    float _actUntil = -1f;

    /// <summary>陣に付ける（何度呼んでもよい。設定が変われば作り直す）。</summary>
    public static SigilFeedback For(Component sigil, MagicCircleStyle style, float radius)
    {
        var f = sigil.GetComponentOrNull<SigilFeedback>() ?? sigil.gameObject.AddComponent<SigilFeedback>();
        f._sigil = sigil as ISwitchableSigil;
        f._radius = radius;
        if (style != null && style != f._style)
        {
            f._style = style;
            f._dark = SigilCircles.Dark(style, f.idleColor);
            f._white = SigilCircles.Variant(style, "aim", f.aimColor, Color.white);
            f._red = SigilCircles.Variant(style, "act", f.activateColor, new Color(1f, 0.12f, 0.08f, 1f));
        }
        if (f._idle == null)
        {
            f._idle = SigilCircles.Make(f.transform, "IdleCircle");
            f._aim = SigilCircles.Make(f.transform, "AimCircle");
            f._act = SigilCircles.Make(f.transform, "ActivateCircle");
        }
        return f;
    }

    /// <summary>今狙われている（毎フレーム呼ぶ。呼ばれなくなると止まる）。</summary>
    public void MarkAimed() { if (aimBlink) _aimedUntil = Time.time + 0.12f; }

    /// <summary>スイッチの信号で起動された。</summary>
    public void FlashActivated()
    {
        if (!activateFlash || _red == null) return;
        _actUntil = Time.time + redSeconds;
        Hold(_act, _red, _radius * 1.08f, 1.4f, 1f);
        _act.Pulse(1f);
    }

    Vector3 Center => transform.position + transform.up * 0.06f;

    void Hold(MagicCircleController c, MagicCircleStyle s, float r, float bright, float charge)
        => SigilCircles.Hold(c, s, Center, transform.up, r, bright, charge);

    void LateUpdate()
    {
        if (_style == null || _sigil == null) return;
        bool near = TrapRefs.TryPlayer(out Transform player, out _) &&
                    (player.position - transform.position).sqrMagnitude <= showDistance * showDistance;
        bool ready = _sigil.CanBeSwitched;

        // 起動していない陣は黒（光らない）。起動して光る魔法陣（予兆）は、この黒の上に重なって出る
        if (idleCircle && near && _dark != null)
            Hold(_idle, _dark, _radius, 1f, 0f);
        else SigilCircles.Release(_idle, fadeNow: false);

        // 狙われている: 白い魔法陣の点滅
        if (Time.time < _aimedUntil && ready)
        {
            float b = 0.5f + 0.5f * Mathf.Cos(Time.time * aimBlinkHz * Mathf.PI * 2f);
            Hold(_aim, _white, _radius * 1.04f, Mathf.Lerp(0.25f, 1.25f, b), 1f);
        }
        else SigilCircles.Release(_aim, fadeNow: true);

        // 起動された: 赤い魔法陣（短く）
        if (Time.time < _actUntil)
            Hold(_act, _red, _radius * 1.08f, 1.4f, 1f);
        else SigilCircles.Release(_act, fadeNow: false);
    }
}
