using UnityEngine;

/// <summary>
/// 魔法を撃つと、自動で浅い右肩越しの構えになるカメラ。<b>ボタンは増やさない</b> ―― 撃つこと自体が構えの合図。
///
/// 使い方: 魔法の撃ち手が、構えていたいあいだ <see cref="Hold"/> を呼び続ける（溜め中・撃った瞬間・連射中）。
/// 最後に呼ばれてから <see cref="ReleaseSeconds"/> たつと、元の距離へ戻る。
///
/// <b>酔いにくさのための決まりごと</b>
/// ・動かすのは<b>距離と横ずらしだけ</b>。向きと画角は触らない（視界が勝手に回るのが一番酔う）。
/// ・浅く取る（ドレインホールの構えの半分程度）。
/// ・入りは直線で強さを上げ、さらに追従カメラ側の指数カーブで追わせる ―― 動き出しが急にならず、行き過ぎもしない。
/// ・ぽつぽつ撃つ程度では出入りを繰り返さない（戻るまで 0.8 秒待つ）。
/// ・プレイヤーが設定で弱められる（<see cref="GameSettings.CastStanceCameraStrength"/>、0 で無効）。
///
/// 見下ろしカメラでは何もしない（ドレインホールの構えと同じ扱い）。
/// </summary>
public sealed class SpellCastStanceCamera : MonoBehaviour
{
    /// <summary>追従距離から寄せる量（m）。ドレインホールの構えは 1.8。</summary>
    public const float PushInMeters = 0.8f;

    /// <summary>右肩越しへずらす量（m）。正で右。キャラが画面の左へ寄り、中央の照準が空く。ドレインホールは 1.15。</summary>
    public const float ShoulderMeters = 0.6f;

    /// <summary>最後に撃ってから、構えを解くまでの秒数（実時間）。</summary>
    public const float ReleaseSeconds = 0.8f;

    /// <summary>構えの強さを 0→1 へ上げる秒数。追従カメラの追い（約 0.5 秒で 9 割）の手前に、動き出しの緩みを足す。</summary>
    const float RampInSeconds = 0.15f;

    /// <summary>構えの強さを 1→0 へ下げる秒数。戻りは入りよりゆっくり。</summary>
    const float RampOutSeconds = 0.3f;

    static SpellCastStanceCamera s_instance;
    static float s_holdUntilUnscaled;

    /// <summary>いまの構えの横ずらし（m、正で右肩・負で左肩）。最後に頼んだ技の値。</summary>
    static float s_shoulderMeters = ShoulderMeters;

    float _weight;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_instance = null;
        s_holdUntilUnscaled = 0f;
    }

    /// <summary>いまの構えの強さ（0〜1、設定の倍率を掛ける前）。</summary>
    public static float Weight => s_instance != null ? s_instance._weight : 0f;

    /// <summary>
    /// 構えていたい。いまから <paramref name="seconds"/> 秒は構えを保つ（呼び続ければ延びる）。
    /// </summary>
    public static void Hold(float seconds = ReleaseSeconds) => Hold(seconds, ShoulderMeters);

    /// <summary>
    /// 肩を選んで構える。<paramref name="shoulderMeters"/> が負なら左肩越し ―― 左手で撃つ技は、右肩越しだと手が体に隠れる。
    /// </summary>
    public static void Hold(float seconds, float shoulderMeters)
    {
        s_shoulderMeters = shoulderMeters;
        if (!Application.isPlaying)
            return;

        s_holdUntilUnscaled = Mathf.Max(s_holdUntilUnscaled, Time.unscaledTime + Mathf.Max(0f, seconds));
        EnsureInstance();
    }

    /// <summary>すぐ構えを解き始める（死亡・シーン遷移など）。</summary>
    public static void Release() => s_holdUntilUnscaled = 0f;

    static void EnsureInstance()
    {
        if (s_instance != null)
            return;

        var go = new GameObject("SpellCastStanceCamera");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<SpellCastStanceCamera>();
    }

    // 追従カメラ（LateUpdate）より前に要求を出す必要があるので Update で動く。要求は毎フレーム消費される。
    void Update() => Tick(Time.unscaledDeltaTime, Time.unscaledTime);

    /// <summary>1 フレーム進める。検証で時間を手動で送れるよう、時刻は引数で受け取る。</summary>
    public void Tick(float dt, float now)
    {
        bool wanted = now < s_holdUntilUnscaled;
        float step = wanted
            ? dt / RampInSeconds
            : -dt / RampOutSeconds;
        _weight = Mathf.Clamp01(_weight + step);

        if (_weight <= 0f)
            return;

        float strength = GameSettings.CastStanceCameraStrength;
        if (strength <= 0f)
            return;

        Camera cam = Camera.main;
        if (cam == null)
            return;

        var follow = cam.GetComponent<ThirdPersonFollowCamera>();
        if (follow == null || follow.UsesTopDownGameplayCamera)
            return;

        // 強さの上げ下げも、ゆっくり始まってゆっくり止まる曲線にする（直線のままだと、入りと戻りの端でカクッとする）。
        float eased = _weight * _weight * (3f - 2f * _weight);
        float amount = eased * strength;

        follow.RequestCloserDistance(PushInMeters * amount);
        follow.RequestShoulderOffset(s_shoulderMeters * amount);
    }
}
