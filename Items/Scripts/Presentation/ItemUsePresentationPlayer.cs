using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>演出再生中に生成した VFX の追跡と中断フラグ。</summary>
public sealed class ItemUsePresentationSession
{
    public bool CancelRequested;
    public readonly List<GameObject> SpawnedInstances = new();
}

/// <summary>ItemUsePresentationDefinition を順再生する。</summary>
public sealed class ItemUsePresentationRunner : MonoBehaviour
{
    static ItemUsePresentationRunner _instance;

    public static bool IsPlaying =>
        _instance != null && _instance._running;

    bool _running;
    Coroutine _activeRoutine;
    ItemUsePresentationSession _activeSession;

    public static ItemUsePresentationRunner EnsureInstance()
    {
        if (_instance != null)
            return _instance;

        var go = new GameObject(nameof(ItemUsePresentationRunner));
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<ItemUsePresentationRunner>();
        return _instance;
    }

    public void Play(ItemUsePresentationDefinition presentation, Transform user, Action onComplete)
    {
        if (_running)
        {
            onComplete?.Invoke();
            return;
        }

        _activeRoutine = StartCoroutine(CoPlayInstant(presentation, user, onComplete));
    }

    public void PlayChanneled(
        ItemUsePresentationDefinition presentation,
        Transform user,
        bool interruptOnKnockback,
        Action onComplete,
        Action onCancelled)
    {
        if (_running)
        {
            onCancelled?.Invoke();
            return;
        }

        _activeRoutine = StartCoroutine(
            CoPlayChanneled(presentation, user, interruptOnKnockback, onComplete, onCancelled));
    }

    IEnumerator CoPlayInstant(ItemUsePresentationDefinition presentation, Transform user, Action onComplete)
    {
        _running = true;
        yield return CoPlaySteps(presentation, user, session: null);
        _running = false;
        _activeRoutine = null;
        onComplete?.Invoke();
    }

    IEnumerator CoPlayChanneled(
        ItemUsePresentationDefinition presentation,
        Transform user,
        bool interruptOnKnockback,
        Action onComplete,
        Action onCancelled)
    {
        _running = true;
        var session = new ItemUsePresentationSession();
        _activeSession = session;

        UnitCombatActionGate combatGate = UnitCombatActionGate.FindFor(user);
        combatGate?.TryBeginSkill();
        PlayerSkillLocomotionLock.SetLocked(this, true);

        Action knockbackHandler = null;
        if (interruptOnKnockback)
        {
            knockbackHandler = () => session.CancelRequested = true;
            PlayerKnockbackController.KnockbackStarted += knockbackHandler;
        }

        yield return CoPlaySteps(presentation, user, session);

        if (knockbackHandler != null)
            PlayerKnockbackController.KnockbackStarted -= knockbackHandler;

        PlayerSkillLocomotionLock.SetLocked(this, false);
        combatGate?.EndSkill();

        bool cancelled = session.CancelRequested;
        ItemUsePresentationPlayer.DestroyTrackedInstances(session);

        _running = false;
        _activeRoutine = null;
        _activeSession = null;

        if (cancelled)
            onCancelled?.Invoke();
        else
            onComplete?.Invoke();
    }

    IEnumerator CoPlaySteps(
        ItemUsePresentationDefinition presentation,
        Transform user,
        ItemUsePresentationSession session)
    {
        if (presentation == null || presentation.Steps.Length == 0 || user == null)
            yield break;

        ItemUsePresentationStep[] steps = presentation.Steps;
        for (int i = 0; i < steps.Length; i++)
        {
            if (session != null && session.CancelRequested)
                yield break;

            ItemUsePresentationStep step = steps[i];
            if (step == null)
                continue;

            if (step.delayBeforeStep > 0f)
            {
                yield return CoWaitSeconds(step.delayBeforeStep, session);
                if (session != null && session.CancelRequested)
                    yield break;
            }

            ItemUsePresentationCue[] cues = step.cues;
            if (cues == null || cues.Length == 0)
                continue;

            float stepWait = 0f;
            for (int c = 0; c < cues.Length; c++)
            {
                if (session != null && session.CancelRequested)
                    yield break;

                ItemUsePresentationCue cue = cues[c];
                if (cue == null)
                    continue;

                if (cue.delay > 0f)
                {
                    yield return CoWaitSeconds(cue.delay, session);
                    if (session != null && session.CancelRequested)
                        yield break;
                }

                if (cue.kind == ItemUsePresentationCue.CueKind.ScreenFadeOut)
                {
                    yield return CoScreenFadeOut(session);
                    continue;
                }

                if (cue.kind == ItemUsePresentationCue.CueKind.PlayCastPrefab)
                {
                    yield return CoPlayCastPrefab(cue, user, session);
                    continue;
                }

                float wait = ItemUsePresentationPlayer.ExecuteCue(cue, user, session);
                if (wait > stepWait)
                    stepWait = wait;
            }

            if (stepWait > 0f)
            {
                yield return CoWaitSeconds(stepWait, session);
                if (session != null && session.CancelRequested)
                    yield break;
            }
        }
    }

    static IEnumerator CoWaitSeconds(float seconds, ItemUsePresentationSession session)
    {
        if (seconds <= 0f)
            yield break;

        float endAt = Time.time + seconds;
        while (Time.time < endAt)
        {
            if (session != null && session.CancelRequested)
                yield break;
            yield return null;
        }
    }

    static IEnumerator CoScreenFadeOut(ItemUsePresentationSession session)
    {
        SceneTransitionScreenFade fade = SceneTransitionScreenFade.Resolve();
        if (fade == null)
            yield break;

        yield return fade.CoFadeOut();

        if (session != null && session.CancelRequested)
            yield break;
    }

    static IEnumerator CoPlayCastPrefab(
        ItemUsePresentationCue cue,
        Transform user,
        ItemUsePresentationSession session)
    {
        GameObject instance = ItemUsePresentationPlayer.SpawnCastPrefab(cue, user, session);
        if (instance == null)
            yield break;

        ItemUseCastPresentation castPresentation = ItemUseCastPresentation.FindOn(instance);
        if (castPresentation != null)
        {
            yield return castPresentation.CoWaitUntilComplete(
                () => session != null && session.CancelRequested);
            castPresentation.FinishPresentationImmediate();
            ReleaseCastInstance(instance, session);
            yield break;
        }

        yield return CoWaitSeconds(ItemUsePresentationPlayer.ResolveCueDuration(cue), session);
        ReleaseCastInstance(instance, session);
    }

    static void ReleaseCastInstance(GameObject instance, ItemUsePresentationSession session)
    {
        if (instance == null)
            return;

        session?.SpawnedInstances.Remove(instance);
        instance.transform.SetParent(null, true);
        instance.SetActive(false);
        UnityEngine.Object.Destroy(instance);
    }
}

/// <summary>演出キュー 1 件の実行。</summary>
public static class ItemUsePresentationPlayer
{
    public static void Play(ItemUsePresentationDefinition presentation, Transform user, Action onComplete)
    {
        if (presentation == null || presentation.Steps.Length == 0 || user == null)
        {
            onComplete?.Invoke();
            return;
        }

        ItemUsePresentationRunner.EnsureInstance().Play(presentation, user, onComplete);
    }

    public static void PlayChanneled(
        ItemUsePresentationDefinition presentation,
        Transform user,
        bool interruptOnKnockback,
        Action onComplete,
        Action onCancelled)
    {
        if (presentation == null || presentation.Steps.Length == 0 || user == null)
        {
            onComplete?.Invoke();
            return;
        }

        ItemUsePresentationRunner.EnsureInstance().PlayChanneled(
            presentation,
            user,
            interruptOnKnockback,
            onComplete,
            onCancelled);
    }

    public static float ExecuteCue(
        ItemUsePresentationCue cue,
        Transform user,
        ItemUsePresentationSession session = null)
    {
        if (cue == null || user == null)
            return 0f;

        switch (cue.kind)
        {
            case ItemUsePresentationCue.CueKind.Wait:
                return Mathf.Max(0f, cue.duration);

            case ItemUsePresentationCue.CueKind.PlaySfx:
                PlayCueSfx(cue, user);
                return 0f;

            case ItemUsePresentationCue.CueKind.SpawnAttachedVfx:
            case ItemUsePresentationCue.CueKind.SpawnWorldVfx:
                SpawnCueVfx(cue, user, session);
                return ResolveCueDuration(cue);
        }

        return 0f;
    }

    public static GameObject SpawnCastPrefab(
        ItemUsePresentationCue cue,
        Transform user,
        ItemUsePresentationSession session)
    {
        if (cue == null || cue.prefab == null || user == null)
            return null;

        ResolvePose(cue, user, out Vector3 position, out Quaternion rotation);

        bool attachToUser = cue.anchor == ItemUsePresentationCue.AnchorKind.UserRoot;

        GameObject instance = attachToUser
            ? VfxPrefabUtility.Instantiate(cue.prefab, user)
            : VfxPrefabUtility.Instantiate(cue.prefab, position, rotation);

        if (instance == null)
            return null;

        if (attachToUser)
        {
            instance.transform.localPosition = cue.localOffset;
            instance.transform.localRotation = Quaternion.Euler(cue.localEuler);
        }

        session?.SpawnedInstances.Add(instance);
        return instance;
    }

    public static float ResolveCueDuration(ItemUsePresentationCue cue) =>
        cue.duration > 0f ? cue.duration : 2f;

    public static void DestroyTrackedInstances(ItemUsePresentationSession session)
    {
        if (session?.SpawnedInstances == null)
            return;

        for (int i = 0; i < session.SpawnedInstances.Count; i++)
        {
            GameObject instance = session.SpawnedInstances[i];
            if (instance != null)
                UnityEngine.Object.Destroy(instance);
        }

        session.SpawnedInstances.Clear();
    }

    static void PlayCueSfx(ItemUsePresentationCue cue, Transform user)
    {
        AudioClip clip = CombatOneShotAudio.PickRandom(cue.sfxClip, cue.sfxClipVariants);
        if (clip == null)
            return;

        Vector3 point = user != null ? user.position : Vector3.zero;
        CombatOneShotAudio.PlayAtPoint(
            clip,
            point,
            cue.sfxVolume,
            cue.sfxPitchMin,
            cue.sfxPitchMax);
    }

    static void SpawnCueVfx(
        ItemUsePresentationCue cue,
        Transform user,
        ItemUsePresentationSession session)
    {
        if (cue.prefab == null)
            return;

        ResolvePose(cue, user, out Vector3 position, out Quaternion rotation);

        GameObject instance = cue.kind == ItemUsePresentationCue.CueKind.SpawnAttachedVfx
            ? VfxPrefabUtility.Instantiate(cue.prefab, user)
            : VfxPrefabUtility.Instantiate(cue.prefab, position, rotation);

        if (instance == null)
            return;

        if (cue.kind == ItemUsePresentationCue.CueKind.SpawnAttachedVfx)
        {
            instance.transform.localPosition = cue.localOffset;
            instance.transform.localRotation = Quaternion.Euler(cue.localEuler);
        }

        session?.SpawnedInstances.Add(instance);

        float lifetime = ResolveCueDuration(cue);
        if (lifetime > 0f)
            UnityEngine.Object.Destroy(instance, lifetime);
    }

    static void ResolvePose(
        ItemUsePresentationCue cue,
        Transform user,
        out Vector3 position,
        out Quaternion rotation)
    {
        switch (cue.anchor)
        {
            case ItemUsePresentationCue.AnchorKind.UserFacingOffset:
            {
                Vector3 forward = user.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 1e-6f)
                    forward = Vector3.forward;
                forward.Normalize();
                position = user.position + forward * cue.localOffset.z + Vector3.up * cue.localOffset.y
                    + user.right * cue.localOffset.x;
                rotation = Quaternion.Euler(cue.localEuler) * Quaternion.LookRotation(forward, Vector3.up);
                return;
            }
            case ItemUsePresentationCue.AnchorKind.WorldAtUser:
                position = user.position + cue.localOffset;
                rotation = Quaternion.Euler(cue.localEuler);
                return;
            default:
                position = user.position + cue.localOffset;
                rotation = user.rotation * Quaternion.Euler(cue.localEuler);
                return;
        }
    }
}
