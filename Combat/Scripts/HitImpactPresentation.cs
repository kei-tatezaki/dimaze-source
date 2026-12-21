using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 攻撃が当たった瞬間の「重さ」の演出をまとめる（2026-10-25 ヒットストップ全部入り）。
///
/// 止める長さだけ伸ばすとテンポが落ちるので、止まっている間に起きることで強くする:
/// ・<b>敵だけ長く止めて震わせる</b>（<see cref="EnemyHitFreeze"/>）。世界の止めは短いまま
/// ・<b>カメラを敵へ一瞬突っ込ませる</b>（ズームパンチ）
/// ・<b>インパクトフレーム</b>: フィニッシュ・撃破で 1〜2 コマ、画面を白 → 黒に光らせる
/// ・<b>音を一瞬引く</b>: 世界の音を落として、当たった音だけを立たせる
/// 数値は <see cref="ActionSpeedTuning"/>。
/// </summary>
public static class HitImpactPresentation
{
    public enum Weight { Normal, Finisher, Kill, Down }

    public static void Play(Weight weight, Transform victim, Vector3 hitPoint)
    {
        if (!ActionSpeedTuning.ImpactPresentationEnabled)
            return;
        bool heavy = weight != Weight.Normal;

        // 時間が変わる重い一撃は、色と集中線で「わざと止めた」と分かるようにする（ラグに見えないように）
        if (heavy)
        {
            HitTimeFeedback.Kind kind = weight == Weight.Finisher ? HitTimeFeedback.Kind.Finisher
                : weight == Weight.Kill ? HitTimeFeedback.Kind.Kill : HitTimeFeedback.Kind.Down;
            float seconds = weight == Weight.Finisher
                ? ActionSpeedTuning.FinisherFreezeSeconds + ActionSpeedTuning.FinisherSlowSeconds
                : weight == Weight.Kill
                    ? ActionSpeedTuning.KillFinisherFreezeSeconds + ActionSpeedTuning.KillSlowSeconds
                    : ActionSpeedTuning.DownFreezeSeconds + ActionSpeedTuning.DownSlowSeconds;
            HitTimeFeedback.Play(kind, hitPoint, seconds + ActionSpeedTuning.SlowRecoverSeconds);
        }

        // 敵だけ長く止めて震わせる（撃破は消えていく・ダウンは倒れるので止めない）
        if (victim != null && weight == Weight.Normal || victim != null && weight == Weight.Finisher)
        {
            EnemyHitFreeze.Play(victim,
                heavy ? ActionSpeedTuning.EnemyFreezeFinisherSeconds : ActionSpeedTuning.EnemyFreezeSeconds,
                heavy ? ActionSpeedTuning.EnemyShakeFinisherMeters : ActionSpeedTuning.EnemyShakeMeters);
        }

        // ズームパンチ: カメラから当たった点へ向けて一瞬突っ込む
        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 toHit = hitPoint - cam.transform.position;
            float dist = heavy ? ActionSpeedTuning.ZoomPunchHeavyMeters : ActionSpeedTuning.ZoomPunchMeters;
            GameplayCameraShake.Kick(toHit, dist, heavy ? 0.26f : 0.16f);
        }

        // インパクトフレーム（重い一撃だけ。普通の当たりで出すと目が疲れる）
        if (heavy && ActionSpeedTuning.ImpactFrameEnabled)
            ImpactFrameFlash.Play(weight == Weight.Kill);

        // 音を一瞬引く（当たった音は残る程度に）
        float hold = heavy ? 0.14f : 0.06f;
        CombatSlowdownAudioDuck.Punch(heavy ? 0.45f : 0.7f, heavy ? 0.2f : 0.5f, hold, 0.22f);
    }
}

/// <summary>
/// 当たった敵だけを止めて、左右に震わせる（スマブラの「食らった側だけ震える」）。
/// 世界のヒットストップが終わったあとも少しだけ固まり続けるので、プレイヤーは動けるのに敵は「効いて」見える。
/// 震えは骨（腰）に掛けるので、敵の位置・当たり判定・AI は動かさない。
/// </summary>
[DefaultExecutionOrder(20000)]
public sealed class EnemyHitFreeze : MonoBehaviour
{
    Animator[] _animators;
    float[] _savedSpeeds;
    Transform _shakeBone;
    float _remaining;
    float _duration;
    float _amplitude;
    int _sign = 1;
    bool _frozen;
    Vector3 _lastOffset;
    Vector3 _lastWritten;

    public static void Play(Transform victim, float seconds, float amplitude)
    {
        if (victim == null || seconds <= 0f)
            return;
        Health h = victim.GetComponentInParent<Health>();
        if (h != null && h.IsDead)
            return;
        Transform root = h != null ? h.transform : victim;
        var f = root.GetComponentOrNull<EnemyHitFreeze>() ?? root.gameObject.AddComponent<EnemyHitFreeze>();
        f.Begin(seconds, amplitude);
    }

    void Begin(float seconds, float amplitude)
    {
        if (_animators == null)
        {
            _animators = GetComponentsInChildren<Animator>(true);
            _savedSpeeds = new float[_animators.Length];
            _shakeBone = ResolveShakeBone();
        }

        if (!_frozen)
        {
            for (int i = 0; i < _animators.Length; i++)
            {
                if (_animators[i] == null) continue;
                _savedSpeeds[i] = _animators[i].speed;
                _animators[i].speed = 0f;
            }
            _frozen = true;
        }

        _remaining = Mathf.Max(_remaining, seconds);
        _duration = _remaining;
        _amplitude = Mathf.Max(amplitude, _amplitude * 0.5f);
        enabled = true;
    }

    Transform ResolveShakeBone()
    {
        foreach (var a in _animators)
        {
            if (a != null && a.isHuman)
            {
                Transform hips = a.GetBoneTransform(HumanBodyBones.Hips);
                if (hips != null) return hips;
            }
        }
        var smr = GetComponentInChildren<SkinnedMeshRenderer>();
        if (smr != null && smr.rootBone != null && smr.rootBone != transform)
            return smr.rootBone;
        foreach (var a in _animators)
            if (a != null && a.transform != transform)
                return a.transform;
        return null;
    }

    void LateUpdate()
    {
        if (!_frozen)
        {
            enabled = false;
            return;
        }

        _remaining -= HitStopClock.Delta;
        Health h = GetComponent<Health>();
        if (_remaining <= 0f || (h != null && h.IsDead))
        {
            End();
            return;
        }

        if (_shakeBone != null && _amplitude > 0f)
        {
            // アニメが書き直していなければ（止めている間はあり得る）前の揺れを差し引いてから足す
            Vector3 basePos = _shakeBone.position;
            if ((basePos - _lastWritten).sqrMagnitude < 1e-10f)
                basePos -= _lastOffset;

            Camera cam = Camera.main;
            Vector3 side = cam != null ? cam.transform.right : transform.right;
            side.y = 0f;
            side = side.sqrMagnitude > 1e-6f ? side.normalized : Vector3.right;

            float k = Mathf.Clamp01(_remaining / Mathf.Max(0.01f, _duration));   // 最初が大きく、だんだん小さく
            _sign = -_sign;   // 1 コマごとに左右へ
            _lastOffset = side * (_amplitude * k * _sign);
            _lastWritten = basePos + _lastOffset;
            _shakeBone.position = _lastWritten;
        }
    }

    void End()
    {
        if (_frozen && _animators != null)
        {
            for (int i = 0; i < _animators.Length; i++)
            {
                // 止めている間に他の誰かが速さを変えていたら、そちらを尊重する
                if (_animators[i] != null && Mathf.Approximately(_animators[i].speed, 0f))
                    _animators[i].speed = _savedSpeeds[i];
            }
        }
        _frozen = false;
        _remaining = 0f;
        _amplitude = 0f;
        _lastOffset = Vector3.zero;
        enabled = false;
    }

    void OnDisable()
    {
        if (_frozen)
            End();
    }
}

/// <summary>
/// インパクトフレーム: 1 コマ目を白、2 コマ目を黒で画面に重ねて、すぐ消す。
/// コマ数で数えるので、ヒットストップ中（時間が止まっていても）・録画中でも同じ見え方になる。
/// </summary>
public sealed class ImpactFrameFlash : MonoBehaviour
{
    static ImpactFrameFlash s_instance;
    Image _image;
    int _frame = -1;
    bool _strong;

    /// <summary>
    /// 起動時に作っておく。初めて出すときに作ると、その瞬間に 0.5 秒ほど引っかかった（3 段目で固まる原因の一つ 2026-10-25）。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Prewarm()
    {
        EnsureInstance();
        s_instance._image.color = new Color(1f, 1f, 1f, 0f);
    }

    public static void Play(bool strong)
    {
        EnsureInstance();
        s_instance._frame = 0;
        s_instance._strong = strong;
        s_instance.Apply();
    }

    static void EnsureInstance()
    {
        if (s_instance == null)
        {
            var go = new GameObject("[ImpactFrameFlash]");
            DontDestroyOnLoad(go);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var imgGo = new GameObject("Flash", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            imgGo.transform.SetParent(go.transform, false);
            var rt = (RectTransform)imgGo.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            s_instance = go.AddComponent<ImpactFrameFlash>();
            s_instance._image = imgGo.GetComponent<Image>();
            s_instance._image.raycastTarget = false;
            s_instance._image.enabled = false;
        }
    }

    void LateUpdate()
    {
        if (_frame < 0)
            return;
        _frame++;
        Apply();
    }

    void Apply()
    {
        float a = ActionSpeedTuning.ImpactFrameAlpha * (_strong ? 1f : 0.8f);
        switch (_frame)
        {
            case 0:
                _image.enabled = true;
                _image.color = new Color(1f, 1f, 1f, a);
                break;
            case 1:
                _image.enabled = true;
                _image.color = new Color(0f, 0f, 0f, a * 0.65f);
                break;
            default:
                _image.enabled = false;
                _frame = -1;
                break;
        }
    }
}
