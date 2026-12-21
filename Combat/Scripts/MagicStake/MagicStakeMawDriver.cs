using UnityEngine;

/// <summary>
/// 杭に食いつく瞬間、本物のスペルイーター（左手の触手で編んだ口）を杭まで伸ばして噛ませる（2026-11-09 朝）。
/// 前は仮の「光る顎」と光の綱だった。
///
/// 口の形と動きは <see cref="SpellEaterVisual.BuildMawExternal"/>（取得演出と同じ外から組み立てる口）。
/// スペルイーターは毎コマ前のコマの口を消してから描くので、それより後（実行順 32200）に組み立てる。
///   伸びる: 手首から杭へ口が飛ぶ（引っ張りの溜め＝pullWindupSeconds の間）
///   噛む:   杭に噛みついたまま、首（触手）が縮んで体を杭へ引き寄せる
///   しまう: 着いたら口を手首へしまう
/// スペルイーターの見た目が無い・切ってあるときは使わない（呼ぶ側が仮の顎と綱に戻す）。
/// </summary>
[DefaultExecutionOrder(32200)]
[DisallowMultipleComponent]
public sealed class MagicStakeMawDriver : MonoBehaviour
{
    const float RetractSeconds = 0.2f;
    const float BittenT = 0.40f;   // 噛んだ直後（花びらは開いたまま触手が掴んでいる）

    SpellEaterVisual _vis;
    Transform _hand;
    enum Phase { Off, Lunge, Hold, Retract }
    Phase _phase;
    float _phaseT;
    float _lungeSeconds;
    Vector3 _target;
    bool _bitten;
    DrainMawConcept.Frame _biteFrame;
    float _biteLen;
    Vector3 _bitePoint;

    public static MagicStakeMawDriver For(Transform player)
    {
        if (player == null) return null;
        var vis = player.GetComponent<SpellEaterVisual>();
        if (vis == null || !vis.IsActive) return null;
        var d = player.GetComponent<MagicStakeMawDriver>();
        if (d == null) d = player.gameObject.AddComponent<MagicStakeMawDriver>();
        d._vis = vis;
        return d;
    }

    public bool Active => _phase != Phase.Off;
    /// <summary>口の先（噛んでいる所）。</summary>
    public Vector3 MouthPoint => DrainMawAnim.LastMouth;

    /// <summary>口を杭へ伸ばし始める。lungeSeconds で噛みつく。</summary>
    public void Begin(Vector3 target, float lungeSeconds)
    {
        _target = target;
        _lungeSeconds = Mathf.Max(0.05f, lungeSeconds);
        _phase = Phase.Lunge;
        _phaseT = 0f;
        _bitten = false;
        if (_hand == null) _hand = _vis != null ? _vis.HandBone : null;
        if (_vis != null) _vis.ExternalDrive = true;
    }

    /// <summary>着いた（または切れた）。口をしまう。</summary>
    public void Release()
    {
        if (_phase == Phase.Off) return;
        _phase = Phase.Retract;
        _phaseT = 0f;
    }

    void OnDisable() => Stop();

    void Stop()
    {
        _phase = Phase.Off;
        if (_vis != null) _vis.ExternalDrive = false;
    }

    void LateUpdate()
    {
        if (_phase == Phase.Off || _vis == null)
            return;
        if (_hand == null) _hand = _vis.HandBone;
        if (_hand == null) { Stop(); return; }

        _phaseT += Time.deltaTime;
        Vector3 wrist = _hand.position;
        Vector3 toT = _target - wrist;
        float dist = Mathf.Max(0.8f, toT.magnitude);
        Color c = MagicStake.GlowColor;
        float mt;

        switch (_phase)
        {
            case Phase.Lunge:
            {
                float k = Mathf.Clamp01(_phaseT / _lungeSeconds);
                mt = Mathf.Lerp(0f, DrainMawAnim.tBite, k);
                if (k >= 1f)
                {
                    BiteNow(wrist);
                    _phase = Phase.Hold;
                    _phaseT = 0f;
                    mt = BittenT;
                }
                break;
            }
            case Phase.Hold:
                // 体が杭へ寄るぶん、首の長さを今の手首からの距離に合わせ直す（口は杭に噛みついたまま）
                BiteNow(wrist);
                mt = BittenT;
                break;
            default:
            {
                float k = Mathf.Clamp01(_phaseT / RetractSeconds);
                mt = Mathf.Lerp(DrainMawAnim.tRetract0, DrainMawAnim.tRetract1, k);
                if (k >= 1f) { Stop(); return; }
                break;
            }
        }

        float rest = _bitten ? _biteLen : Mathf.Lerp(0.3f, dist * 0.9f, Mathf.Clamp01(mt / DrainMawAnim.tBite));
        _vis.BuildMawExternal(mt, wrist, _bitten ? _bitePoint : _target, rest, _bitten ? _biteLen : dist - 0.1f, c, _biteFrame, _bitePoint, false);
    }

    void BiteNow(Vector3 wrist)
    {
        Vector3 d = _target - wrist;
        float len = Mathf.Max(0.3f, d.magnitude - 0.05f);
        Vector3 f = d.sqrMagnitude > 1e-4f ? d.normalized : transform.forward;
        Vector3 r = Vector3.Cross(Vector3.up, f);
        if (r.sqrMagnitude < 1e-4f) r = Vector3.right;
        r.Normalize();
        _biteFrame = new DrainMawConcept.Frame { o = wrist, f = f, r = r, u = Vector3.Cross(f, r) };
        _biteLen = len;
        _bitePoint = wrist + f * len;
        _bitten = true;
    }
}
