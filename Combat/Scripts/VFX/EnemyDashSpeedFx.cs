using UnityEngine;

/// <summary>
/// 突進（回転突進）に「レースゲームのブースト」感を足す VFX 制御。
///
/// 中身は自前で作らず、既存の fujiiVFX プレハブを流用する:
///   トレイル … eff_ran（eff_smoke = 土煙 ＋ eff_parline = 速度線）
///   発進     … Eff_Hit_Fix（ring + 火花）を足元で一発
///
/// <b>向きの約束</b>: eff_ran 系は「ローカル +Z へ粒子を吹き飛ばす」構造なので、
/// トレイルにするにはこのオブジェクトの +Z を<b>進行方向の逆</b>へ向ける。
/// 前へ向けると自分の前に煙が湧いて、突進の先が見えなくなる。
///
/// <b>シミュレーション空間</b>: 元プレハブは Local（本体に貼り付いて動く）。
/// 突進中は World へ切り替えて、通った跡に煙を置き去りにする。
/// これが無いと 14m/s で走っても煙が体と一緒に移動するので、
/// 「速い」ではなく「煙をまとった置物」に見える。
/// </summary>
[DisallowMultipleComponent]
public sealed class EnemyDashSpeedFx : MonoBehaviour
{
    [Header("プレハブ")]
    [Tooltip("突進中ずっと出すトレイル。fujiiVFX の eff_ran を想定（土煙＋速度線）。")]
    [SerializeField] GameObject dashTrailPrefab;
    [Tooltip("発進の瞬間に足元で一発鳴らすブースト。fujiiVFX の Eff_Hit_Fix を想定（リング＋火花）。")]
    [SerializeField] GameObject launchBurstPrefab;

    [Header("トレイルの置き方")]
    [Tooltip("本体からのローカル位置。足元やや後ろが煙の湧き元として自然。")]
    [SerializeField] Vector3 trailLocalOffset = new Vector3(0f, 0.15f, -0.35f);
    [Tooltip("トレイルの大きさ。本体スケール（スライムキノコは 1.9 倍）を打ち消す向きに効く。")]
    [SerializeField, Min(0.01f)] float trailScale = 0.55f;
    [Tooltip("ON: 突進中だけ simulationSpace を World にして、煙を通った跡へ置き去りにする。")]
    [SerializeField] bool detachSmokeToWorld = true;

    [Header("速度線")]
    [Tooltip("名前にこれを含む ParticleSystem を「速度線」として扱う。")]
    [SerializeField] string speedLineNameKeyword = "line";
    [Tooltip("速度線のバースト間隔（秒）。元プレハブは 2 秒周期なので、そのままだと突進中に一度も出ない。")]
    [SerializeField, Range(0.03f, 1f)] float speedLineBurstInterval = 0.08f;
    [Tooltip("速度線の発生量倍率。")]
    [SerializeField, Range(0f, 6f)] float speedLineAmount = 2f;
    [Tooltip("土煙の発生量倍率。")]
    [SerializeField, Range(0f, 6f)] float smokeAmount = 1.6f;

    [Header("発進ブースト")]
    [Tooltip("足元からの高さ。")]
    [SerializeField, Min(0f)] float launchBurstHeight = 0.25f;
    [SerializeField, Min(0.01f)] float launchBurstScale = 1.6f;
    [Tooltip("ブーストの寿命（秒）。過ぎたら破棄する。")]
    [SerializeField, Min(0.1f)] float launchBurstLifetimeSeconds = 1.6f;

    [Header("色")]
    [Tooltip("ON: 予兆と同じ色味へ寄せる。突進が同じ攻撃の続きだと読める。")]
    [SerializeField] bool tintToTelegraphColor = true;
    [SerializeField] Color dashTintColor = new Color(1f, 0.35f, 0.18f, 1f);
    [Tooltip("元の色をどれだけ塗り替えるか。1 で完全に置き換え。")]
    [SerializeField, Range(0f, 1f)] float tintStrength = 0.6f;

    [Header("溜め中のホイールスピン")]
    [Tooltip("ON: 溜め（その場回転）のあいだ、土煙だけ弱めに出す。スタートラインで空転している感じ。")]
    [SerializeField] bool smokeWhileRevving = true;
    [Tooltip("溜め中の土煙の量倍率（1 = 突進中と同じ）。速度線は溜め中は出さない（まだ移動していないため）。")]
    [SerializeField, Range(0f, 1f)] float revSmokeScale = 0.45f;

    GameObject _trail;
    ParticleSystem[] _trailSystems;
    bool[] _isSpeedLine;
    float[] _burstBaseAfterAmount;
    float[] _baseBurstCount;
    int[] _burstOwner;
    ParticleSystemSimulationSpace[] _baseSpace;
    bool _dashing;
    bool _revving;

    void OnDisable() => EndDash();

    void OnDestroy()
    {
        if (_trail != null)
            Destroy(_trail);
    }

    /// <summary>
    /// 溜め（その場回転）中のホイールスピン。土煙だけを弱めに、Local 空間で足元に出す。
    ///
    /// まだ移動していないので速度線は出さないし、World へ逃がす必要もない。
    /// ここで煙が立つことで「空転して溜めている → 弾ける」という一連が読める。
    /// </summary>
    public void BeginRev(Vector3 facing)
    {
        if (!smokeWhileRevving || dashTrailPrefab == null)
            return;

        EnsureTrail();
        if (_trail == null)
            return;

        _dashing = false;
        _revving = true;
        AimTrail(facing);
        _trail.SetActive(true);

        for (int i = 0; i < _trailSystems.Length; i++)
        {
            ParticleSystem ps = _trailSystems[i];
            if (ps == null || _isSpeedLine[i])
                continue;

            ParticleSystem.MainModule main = ps.main;
            main.simulationSpace = _baseSpace[i];
            ScaleBursts(i, revSmokeScale);
            ps.Clear(false);
            ps.Play(false);
        }
    }

    /// <summary>発進の瞬間。ニトロ一発＋トレイル開始。</summary>
    public void PlayLaunch(Vector3 dashDirection)
    {
        SpawnLaunchBurst(dashDirection);
        BeginDash(dashDirection);
    }

    public void BeginDash(Vector3 dashDirection)
    {
        if (dashTrailPrefab == null)
            return;

        EnsureTrail();
        if (_trail == null)
            return;

        _dashing = true;
        _revving = false;
        AimTrail(dashDirection);
        _trail.SetActive(true);

        for (int i = 0; i < _trailSystems.Length; i++)
        {
            ParticleSystem ps = _trailSystems[i];
            if (ps == null)
                continue;

            ParticleSystem.MainModule main = ps.main;
            // 通った跡へ煙を置き去りにする。Local のままだと体に貼り付いて速度感が出ない。
            main.simulationSpace = detachSmokeToWorld
                ? ParticleSystemSimulationSpace.World
                : _baseSpace[i];

            // 溜め中に絞っていた煙を全開へ戻す。ここが「発進した」の量的な合図になる。
            ScaleBursts(i, 1f);
            ps.Clear(false);
            ps.Play(false);
        }
    }

    /// <summary>その ParticleSystem のバースト量を、設定済みの基準値に対する倍率で書き換える。</summary>
    void ScaleBursts(int systemIndex, float scale)
    {
        if (_trailSystems == null || _burstOwner == null)
            return;

        ParticleSystem ps = _trailSystems[systemIndex];
        if (ps == null)
            return;

        ParticleSystem.EmissionModule emission = ps.emission;
        int b = 0;
        for (int k = 0; k < _burstOwner.Length; k++)
        {
            if (_burstOwner[k] != systemIndex)
                continue;
            if (b >= emission.burstCount)
                break;

            ParticleSystem.Burst burst = emission.GetBurst(b);
            burst.count = new ParticleSystem.MinMaxCurve(
                Mathf.Max(1f, _burstBaseAfterAmount[k] * Mathf.Max(0f, scale)));
            emission.SetBurst(b, burst);
            b++;
        }
    }

    public void EndDash()
    {
        _dashing = false;
        _revving = false;
        if (_trailSystems == null)
            return;

        for (int i = 0; i < _trailSystems.Length; i++)
        {
            ParticleSystem ps = _trailSystems[i];
            if (ps == null)
                continue;
            // 出ている粒子は消さずに、発生だけ止める。ぶつ切りにすると煙が瞬間消滅する。
            ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    /// <summary>溜め中・突進中に毎フレーム呼ぶ。狙いを振り直す敵でもトレイルが後ろを向き続ける。</summary>
    public void TickDash(Vector3 dashDirection)
    {
        if ((!_dashing && !_revving) || _trail == null)
            return;
        AimTrail(dashDirection);
    }

    void AimTrail(Vector3 dashDirection)
    {
        if (_trail == null)
            return;

        Vector3 dir = dashDirection;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            dir = transform.forward;
        dir.Normalize();

        // 粒子は +Z へ飛ぶ。トレイルなので進行方向の逆を向ける。
        _trail.transform.position = transform.TransformPoint(trailLocalOffset);
        _trail.transform.rotation = Quaternion.LookRotation(-dir, Vector3.up);
    }

    void EnsureTrail()
    {
        if (_trail != null)
            return;

        _trail = Instantiate(dashTrailPrefab);
        _trail.name = dashTrailPrefab.name + "_EnemyDash";
        // 親には付けない。World シミュレーションで置き去りにする粒子が、
        // 親のスケール（本体 1.9 倍）で引き伸ばされるのを避けるため。
        _trail.transform.localScale = Vector3.one * trailScale;

        _trailSystems = _trail.GetComponentsInChildren<ParticleSystem>(true);
        _baseSpace = new ParticleSystemSimulationSpace[_trailSystems.Length];
        _isSpeedLine = new bool[_trailSystems.Length];

        int totalBursts = 0;
        for (int i = 0; i < _trailSystems.Length; i++)
            totalBursts += _trailSystems[i] != null ? _trailSystems[i].emission.burstCount : 0;

        _baseBurstCount = new float[totalBursts];
        _burstBaseAfterAmount = new float[totalBursts];
        _burstOwner = new int[totalBursts];

        int cursor = 0;
        for (int i = 0; i < _trailSystems.Length; i++)
        {
            ParticleSystem ps = _trailSystems[i];
            if (ps == null)
                continue;

            // 再生中に duration を変えると Unity が警告を出すので、先に完全停止しておく。
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            _baseSpace[i] = main.simulationSpace;

            bool isSpeedLine = !string.IsNullOrEmpty(speedLineNameKeyword)
                && ps.name.IndexOf(speedLineNameKeyword, System.StringComparison.OrdinalIgnoreCase) >= 0;
            _isSpeedLine[i] = isSpeedLine;

            // 速度線は元 duration が 2 秒。突進は 0.6 秒程度なので、詰めないと一度も出ない。
            if (isSpeedLine)
                main.duration = Mathf.Max(0.03f, speedLineBurstInterval);

            float amount = isSpeedLine ? speedLineAmount : smokeAmount;
            ParticleSystem.EmissionModule emission = ps.emission;
            for (int b = 0; b < emission.burstCount; b++)
            {
                ParticleSystem.Burst burst = emission.GetBurst(b);
                _baseBurstCount[cursor] = burst.count.constant;
                _burstOwner[cursor] = i;
                float scaled = Mathf.Max(1f, burst.count.constant * amount);
                _burstBaseAfterAmount[cursor] = scaled;
                burst.count = new ParticleSystem.MinMaxCurve(scaled);
                emission.SetBurst(b, burst);
                cursor++;
            }

            if (tintToTelegraphColor)
                TintSystem(ps);

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        _trail.SetActive(false);
    }

    void TintSystem(ParticleSystem ps)
    {
        ParticleSystem.MainModule main = ps.main;
        Color baseColor = main.startColor.color;
        main.startColor = Color.Lerp(baseColor, dashTintColor, Mathf.Clamp01(tintStrength));
    }

    void SpawnLaunchBurst(Vector3 dashDirection)
    {
        if (launchBurstPrefab == null)
            return;

        Vector3 dir = dashDirection;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f)
            dir = transform.forward;

        var burst = Instantiate(
            launchBurstPrefab,
            transform.position + Vector3.up * launchBurstHeight,
            Quaternion.LookRotation(dir.normalized, Vector3.up));
        burst.transform.localScale = Vector3.one * launchBurstScale;

        if (tintToTelegraphColor)
            foreach (ParticleSystem ps in burst.GetComponentsInChildren<ParticleSystem>(true))
                TintSystem(ps);

        Destroy(burst, launchBurstLifetimeSeconds);
    }
}
