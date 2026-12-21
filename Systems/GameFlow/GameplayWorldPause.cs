using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// メニュー（持ち物・システムメニュー・技の入れ替え）を開いている間、世界の音と動きを止める。
///
/// 2026-10-17 本人「メニュー画面開いた時に音とかエフェクトが停止してなかったりするから、しっかり直して欲しい」
///
/// <see cref="GameplayMenuPause"/> は timeScale を 0 にするだけだったので、次の物が動き続けていた。
/// <list type="bullet">
/// <item>音（AudioSource は timeScale で止まらない）</item>
/// <item>実時間で動く粒子（useUnscaledTime。ヒットストップ中も動かすために多くの効果が使っている）</item>
/// <item>実時間で動くアニメーター（UnscaledTime）</item>
/// <item>実時間（Time.unscaledDeltaTime）で動かしている見た目のスクリプト（渦・妖精・魔法壁など）</item>
/// </list>
/// 音・粒子・アニメーターはここでまとめて一時停止し、閉じたら同じ物だけ戻す。
/// スクリプトは <see cref="DeltaTime"/>（メニュー中は 0）を使うように直した。
///
/// UI（Canvas の下・UI レイヤー）、BGM（<see cref="GameBgmController"/> の Bgm 音源。環境音は止める）、
/// ignoreListenerPause を立てた音（UI の効果音）は止めない。
/// </summary>
public static class GameplayWorldPause
{
    public static bool IsPaused { get; private set; }

    /// <summary>
    /// 世界の見た目を実時間で動かすときの経過時間。メニュー中は 0。
    /// ヒットストップ中（timeScale が小さい）でも動かしたい物は、Time.unscaledDeltaTime の代わりにこれを使う。
    /// </summary>
    public static float DeltaTime => IsPaused ? 0f : Time.unscaledDeltaTime;

    static readonly List<AudioSource> s_audio = new();
    static readonly List<ParticleSystem> s_particles = new();
    static readonly List<Animator> s_animators = new();
    static readonly List<float> s_animatorSpeeds = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        IsPaused = false;
        s_audio.Clear();
        s_particles.Clear();
        s_animators.Clear();
        s_animatorSpeeds.Clear();
    }

    public static void Pause()
    {
        if (IsPaused)
            return;
        IsPaused = true;

        int uiLayer = LayerMask.NameToLayer("UI");

        foreach (AudioSource a in Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (a == null || !a.isActiveAndEnabled || !a.isPlaying || a.ignoreListenerPause)
                continue;
            if (IsUi(a, uiLayer) || IsBgm(a))
                continue;
            a.Pause();
            s_audio.Add(a);
        }

        foreach (ParticleSystem ps in Object.FindObjectsByType<ParticleSystem>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (ps == null || !ps.isPlaying || IsUi(ps, uiLayer))
                continue;
            // 子の粒子は親と一緒に止まるので、子を個別に止めない（戻すときに二重に Play しない）
            Transform p = ps.transform.parent;
            ParticleSystem parentPs = p != null ? p.GetComponentInParent<ParticleSystem>() : null;
            if (parentPs != null && parentPs.isPlaying)
                continue;
            ps.Pause(true);
            s_particles.Add(ps);
        }

        foreach (Animator an in Object.FindObjectsByType<Animator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (an == null || !an.isActiveAndEnabled || an.updateMode != AnimatorUpdateMode.UnscaledTime || IsUi(an, uiLayer))
                continue;
            s_animators.Add(an);
            s_animatorSpeeds.Add(an.speed);
            an.speed = 0f;
        }
    }

    public static void Resume()
    {
        if (!IsPaused)
            return;
        IsPaused = false;

        foreach (AudioSource a in s_audio)
            if (a != null)
                a.UnPause();
        foreach (ParticleSystem ps in s_particles)
            if (ps != null && ps.isPaused)
                ps.Play(true);
        for (int i = 0; i < s_animators.Count; i++)
            if (s_animators[i] != null && s_animators[i].speed == 0f)
                s_animators[i].speed = s_animatorSpeeds[i];

        s_audio.Clear();
        s_particles.Clear();
        s_animators.Clear();
        s_animatorSpeeds.Clear();
    }

    /// <summary>BGM の音源だけ（同じ所に付いている環境音は止める）。</summary>
    static bool IsBgm(AudioSource a) =>
        a.GetComponentInParent<GameBgmController>(true) != null
        && a.name.IndexOf("Bgm", System.StringComparison.OrdinalIgnoreCase) >= 0;

    static bool IsUi(Component c, int uiLayer)
    {
        if (uiLayer >= 0 && c.gameObject.layer == uiLayer)
            return true;
        return c.GetComponentInParent<Canvas>(true) != null;
    }
}
