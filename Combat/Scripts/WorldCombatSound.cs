using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ワールド上の戦闘音（足音・武器音など）を短時間記録し、敵の聴覚判定に使う。
/// </summary>
public static class WorldCombatSound
{
    public enum Kind
    {
        Generic = 0,
        Footstep = 1,
        WeaponSwing = 2,
        WeaponHit = 3,
    }

    struct Event
    {
        public Vector3 position;
        public float hearRadius;
        public float time;
        public Kind kind;
        public Transform source;
    }

    static readonly List<Event> Recent = new();
    const int MaxEvents = 48;
    const float DefaultMaxAgeSeconds = 2.5f;

    public static void Emit(Vector3 position, float hearRadius, Kind kind = Kind.Generic, Transform source = null)
    {
        if (hearRadius <= 0.01f)
            return;

        Prune(DefaultMaxAgeSeconds);
        Recent.Add(new Event
        {
            position = position,
            hearRadius = hearRadius,
            time = Time.time,
            kind = kind,
            source = source,
        });

        while (Recent.Count > MaxEvents)
            Recent.RemoveAt(0);
    }

    public static bool HasAudibleSoundAt(
        Vector3 listenerPosition,
        float listenerHearingRange,
        float maxAgeSeconds,
        out Vector3 nearestSoundPosition)
    {
        return HasAudibleSoundAt(
            listenerPosition,
            listenerHearingRange,
            maxAgeSeconds,
            out nearestSoundPosition,
            out _);
    }

    public static bool HasAudibleSoundAt(
        Vector3 listenerPosition,
        float listenerHearingRange,
        float maxAgeSeconds,
        out Vector3 nearestSoundPosition,
        out Transform nearestSource)
    {
        nearestSoundPosition = default;
        nearestSource = null;
        Prune(maxAgeSeconds);

        float bestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < Recent.Count; i++)
        {
            Event e = Recent[i];
            float effectiveRange = Mathf.Min(listenerHearingRange, e.hearRadius);
            float dist = Vector3.Distance(listenerPosition, e.position);
            if (dist > effectiveRange + 0.01f)
                continue;

            if (dist < bestDist)
            {
                bestDist = dist;
                nearestSoundPosition = e.position;
                nearestSource = e.source;
                found = true;
            }
        }

        return found;
    }

    static void Prune(float maxAgeSeconds)
    {
        if (Recent.Count == 0)
            return;

        float cutoff = Time.time - Mathf.Max(0.05f, maxAgeSeconds);
        for (int i = Recent.Count - 1; i >= 0; i--)
        {
            if (Recent[i].time < cutoff)
                Recent.RemoveAt(i);
        }
    }
}
