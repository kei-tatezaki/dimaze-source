using UnityEngine;

/// <summary>
/// 敵の被弾ボイスと断末魔。
///
/// 被弾音は 1 戦闘で何十回も鳴る。同じ波形を鳴らし続けると数回で「音」として意識から消え、
/// そこから先はダメージが通ったことを耳では判断できなくなる。だから
///   ・複数クリップからランダム
///   ・直前と同じものは引き直す
///   ・さらにピッチを毎回わずかに散らす
/// の3段で誤魔化す。3本 × ピッチ散らしで、体感の重複はほぼ気にならなくなる。
///
/// 軽い被弾と重い被弾を分けているのは、変化を増やすためではなく情報を増やすため。
/// 「今のは効いた」がボイスの長さと重さで分かると、プレイヤーは HP バーを見ずに戦える。
///
/// とどめの一撃では被弾ボイスを鳴らさない。断末魔と重なると両方が濁って、
/// 一番聞かせたい音である死亡ボイスが埋まる。
///
/// 敵プレハブの <see cref="Health"/> と同じ GameObject に付けて使う。
///
/// 注意: <see cref="EnemyCombatVitality"/> にも独自の被弾ボイス欄
/// （「被弾ボイス（プレイヤー剣ヒット）」）がある。両方に AudioClip を入れると二重に鳴るので、
/// このコンポーネントを使うなら向こうの配列は空にしておくこと。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(120)]
public sealed class EnemyDamageVoice : MonoBehaviour
{
    [Header("軽い被弾")]
    [Tooltip("通常ダメージで再生。短くて刺さるものを3本以上。空なら無音。")]
    [SerializeField] AudioClip[] lightHitClips;

    [Header("重い被弾（のけぞり）")]
    [Tooltip("大ダメージ時に再生。余韻のある長めのものを。空なら軽い被弾で代用する。")]
    [SerializeField] AudioClip[] heavyHitClips;

    [Tooltip("最大 HP に対してこの割合以上のダメージなら重い被弾を鳴らす。")]
    [SerializeField, Range(0.01f, 1f)] float heavyDamageRatio = 0.18f;

    [Tooltip("コンボ3段目（フィニッシャー）はダメージ量に関わらず重い被弾にする。")]
    [SerializeField] bool finisherIsAlwaysHeavy = true;

    [Header("死亡")]
    [Tooltip("HP が 0 になったときに再生する断末魔。")]
    [SerializeField] AudioClip[] deathClips;

    [Tooltip("断末魔を周囲の敵に聞こえる音として発する（索敵のきっかけになる）。")]
    [SerializeField] bool deathVoiceAlertsOthers = true;

    [Header("音量・ピッチ")]
    [SerializeField, Range(0f, 1f)] float hitVolume = 0.85f;
    [SerializeField, Range(0f, 1f)] float deathVolume = 1f;

    [Tooltip("再生ごとのピッチ揺らぎ。クリップ本数を実質的に水増しする。")]
    [SerializeField, Range(0.7f, 1f)] float pitchMin = 0.95f;
    [SerializeField, Range(1f, 1.3f)] float pitchMax = 1.05f;

    [Header("間引き")]
    [Tooltip("被弾ボイスの最短間隔（実時間秒）。多段ヒットで団子にならないための下限。")]
    [SerializeField, Min(0f)] float hitCooldownSeconds = 0.18f;

    [Tooltip("同じクリップを2回続けて引かない。ランダムの偏りは耳につきやすい。")]
    [SerializeField] bool avoidImmediateRepeat = true;

    [Header("位置")]
    [Tooltip("ヒット位置が取れなかったときに音を出す、足元からのオフセット。口の高さに置く。")]
    [SerializeField] Vector3 mouthOffset = new Vector3(0f, 1.4f, 0f);

    [Header("デバッグ")]
    [SerializeField] bool masterEnable = true;

    Health _health;
    float _nextHitVoiceAt;
    AudioClip _lastLightClip;
    AudioClip _lastHeavyClip;

    void Awake()
    {
        _health = this.GetComponentOrNull<Health>() ?? GetComponentInParent<Health>();
    }

    void OnEnable()
    {
        if (_health == null)
            return;

        _health.DamageApplied += OnDamageApplied;
        _health.OnDeath.AddListener(OnDied);
    }

    void OnDisable()
    {
        if (_health == null)
            return;

        _health.DamageApplied -= OnDamageApplied;
        _health.OnDeath.RemoveListener(OnDied);
    }

    void OnDamageApplied(float actualDamage, DamageHitContext context)
    {
        if (!masterEnable || actualDamage <= 0f)
            return;

        // Health.TakeDamage は dead を立てる前に DamageApplied を投げるので IsDead はまだ false。
        // 残 HP で「この一撃が致命傷か」を判定する。ここで弾かないと断末魔と重なる。
        if (_health != null && _health.CurrentHealth <= 0f)
            return;

        if (Time.unscaledTime < _nextHitVoiceAt)
            return;

        bool heavy = IsHeavyHit(actualDamage, context);
        AudioClip clip = heavy
            ? PickClip(heavyHitClips, ref _lastHeavyClip) ?? PickClip(lightHitClips, ref _lastLightClip)
            : PickClip(lightHitClips, ref _lastLightClip);

        if (clip == null)
            return;

        _nextHitVoiceAt = Time.unscaledTime + hitCooldownSeconds;

        // 周囲への発音は Health 側が既に WorldCombatSound で行っている。ここで重ねると
        // 「殴られた敵が二重に音を立てる」ことになり、索敵半径が実質広がってしまう。
        CombatOneShotAudio.PlayAtPoint(
            clip,
            ResolveVoicePosition(context),
            hitVolume,
            pitchMin,
            pitchMax,
            GameSfxBus.Sfx,
            emitWorldSound: false);
    }

    bool IsHeavyHit(float actualDamage, in DamageHitContext context)
    {
        if (finisherIsAlwaysHeavy && context.ComboStageIndex >= 2)
            return true;

        float maxHp = _health != null ? Mathf.Max(1f, _health.maxHealth) : 100f;
        return actualDamage / maxHp >= heavyDamageRatio;
    }

    void OnDied()
    {
        if (!masterEnable)
            return;

        AudioClip clip = PickClip(deathClips, ref _lastLightClip);
        if (clip == null)
            return;

        // 死体はこの直後に破棄されうるので、自分の AudioSource では鳴らし切れない。
        // PlayAtPoint は独立した使い捨てオブジェクトを立てるので、消えても最後まで鳴る。
        CombatOneShotAudio.PlayAtPoint(
            clip,
            transform.position + mouthOffset,
            deathVolume,
            pitchMin,
            pitchMax,
            GameSfxBus.Sfx,
            emitWorldSound: deathVoiceAlertsOthers);
    }

    Vector3 ResolveVoicePosition(in DamageHitContext context)
    {
        // ヒット位置ではなく口の高さから鳴らす。斬られた足が悲鳴を上げるのは妙なので、
        // 水平位置だけヒット点に寄せて、高さは体の上のほうへ戻す。
        if (context.WorldHitPoint.HasValue)
        {
            Vector3 point = context.WorldHitPoint.Value;
            point.y = transform.position.y + mouthOffset.y;
            return point;
        }

        return transform.position + mouthOffset;
    }

    AudioClip PickClip(AudioClip[] clips, ref AudioClip lastPicked)
    {
        if (clips == null || clips.Length == 0)
            return null;

        if (clips.Length == 1)
        {
            lastPicked = clips[0];
            return clips[0];
        }

        // 直前と同じものを引いたら1回だけ引き直す。ループで潰し切らないのは、
        // 有効なクリップが実質1本しか入っていないときに無限に回らないため。
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (avoidImmediateRepeat && clip == lastPicked)
            clip = clips[Random.Range(0, clips.Length)];

        if (clip != null)
            lastPicked = clip;

        return clip;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (pitchMin > pitchMax)
            pitchMin = pitchMax;
    }
#endif
}
