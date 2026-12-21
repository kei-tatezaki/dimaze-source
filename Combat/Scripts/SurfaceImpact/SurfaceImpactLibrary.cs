using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>ヒットの強さ。コンボ段数や落下速度から決まる。</summary>
public enum SurfaceImpactStrength
{
    /// <summary>掠った・弱い当たり。</summary>
    Light = 0,
    /// <summary>通常。</summary>
    Normal = 1,
    /// <summary>3段目・落下攻撃など強い当たり。</summary>
    Heavy = 2,
}

/// <summary>
/// 材質ごとのヒットエフェクト設定表。
/// <c>Resources/SurfaceImpactLibrary.asset</c> として置いておけば自動で読み込まれる。
/// （メニュー: Assets → Create → RogueAI → Combat → Surface Impact Library）
/// </summary>
[CreateAssetMenu(
    fileName = "SurfaceImpactLibrary",
    menuName = "RogueAI/Combat/Surface Impact Library (材質ヒット表)",
    order = 100)]
public class SurfaceImpactLibrary : ScriptableObject
{
    /// <summary>Resources から自動ロードするときのファイル名。</summary>
    public const string ResourcesFileName = "SurfaceImpactLibrary";

    [Serializable]
    public class Entry
    {
        [Tooltip("この設定が対応する材質。")]
        public SurfaceKind kind = SurfaceKind.Default;

        [Header("エフェクト")]
        [Tooltip("通常ヒットで出すプレハブ。未設定ならエフェクトなし。")]
        public GameObject effectPrefab;
        [Tooltip("強ヒット（3段目・落下攻撃など）用。未設定なら effectPrefab を大きめに出す。")]
        public GameObject heavyEffectPrefab;
        [Tooltip("踏ん張り・ずり足用。地面に沿って横に広がる専用エフェクト。未設定なら通常の effectPrefab で代用する。")]
        public GameObject braceEffectPrefab;
        [Tooltip("エフェクトの基本スケール。")]
        [Min(0f)] public float effectScale = 1f;
        [Tooltip("強ヒット時のスケール倍率。")]
        [Min(0f)] public float heavyScaleMultiplier = 1.45f;
        [Tooltip("生成したエフェクトを消すまでの秒数。0 で自動破棄しない（プレハブ側で消す場合）。")]
        [Min(0f)] public float lifetimeSeconds = 3f;
        [Tooltip("面にめり込まないよう、法線方向へ押し出す距離（m）。")]
        [Min(0f)] public float surfaceOffset = 0.02f;

        [Header("SE")]
        [Tooltip("通常ヒットで鳴らす音。複数入れるとランダムに選ばれる。")]
        public AudioClip[] impactClips = Array.Empty<AudioClip>();
        [Tooltip("弱ヒット（掠り・1段目）用。空なら通常クリップで代用する。")]
        public AudioClip[] lightClips = Array.Empty<AudioClip>();
        [Tooltip("強ヒット（3段目・落下攻撃など）用。空なら通常クリップで代用する。")]
        public AudioClip[] heavyClips = Array.Empty<AudioClip>();
        [Min(0f)] public float volume = 0.7f;
        [Min(0f)] public float pitchMin = 0.92f;
        [Min(0f)] public float pitchMax = 1.08f;

        /// <summary>ヒット強度に対応するクリップ配列を返す。専用枠が空なら通常クリップ。</summary>
        public AudioClip[] ResolveClips(SurfaceImpactStrength strength)
        {
            AudioClip[] pool = strength switch
            {
                SurfaceImpactStrength.Light => lightClips,
                SurfaceImpactStrength.Heavy => heavyClips,
                _ => impactClips,
            };

            return pool != null && pool.Length > 0 ? pool : impactClips;
        }
    }

    [Header("材質ごとの設定")]
    [SerializeField] List<Entry> entries = new();

    [Header("どれを『壁』とみなすか")]
    [Tooltip("エフェクトを出す対象レイヤー。ここに含まれないレイヤーのコライダーは無視される。")]
    [SerializeField] LayerMask environmentLayers = ~0;
    [Tooltip("ON のとき、トリガーコライダー（警戒範囲などの見えない判定）は無視する。基本 ON。")]
    [SerializeField] bool ignoreTriggerColliders = true;
    [Tooltip("SurfaceType が付いていないオブジェクトにも Default 設定でエフェクトを出す。")]
    [SerializeField] bool spawnOnUntaggedSurfaces = true;
    [Tooltip("ON のとき、物理で転がっている破片や落とし物（非キネマティック Rigidbody）は無視する。"
             + "壺の破片を斬るたびに大量に鳴るのを防ぐ。基本 ON。")]
    [SerializeField] bool ignoreLoosePhysicsDebris = true;

    [Header("出しすぎ防止")]
    [Tooltip("同じコライダーに連続で当たったとき、次にエフェクトを出せるまでの最短間隔（秒）。")]
    [SerializeField, Min(0f)] float sameColliderCooldownSeconds = 0.12f;
    [Tooltip("直前のエフェクトからこの距離以内なら、同じ当たりとみなして出さない（m）。")]
    [SerializeField, Min(0f)] float sameColliderMinDistance = 0.35f;
    [Tooltip("同時に存在できるヒットエフェクトの上限。超えると古いものから消える。")]
    [SerializeField, Min(1)] int maxConcurrentEffects = 24;

    public LayerMask EnvironmentLayers => environmentLayers;
    public bool IgnoreTriggerColliders => ignoreTriggerColliders;
    public bool SpawnOnUntaggedSurfaces => spawnOnUntaggedSurfaces;
    public bool IgnoreLoosePhysicsDebris => ignoreLoosePhysicsDebris;
    public float SameColliderCooldownSeconds => sameColliderCooldownSeconds;
    public float SameColliderMinDistance => sameColliderMinDistance;
    public int MaxConcurrentEffects => Mathf.Max(1, maxConcurrentEffects);

    public IReadOnlyList<Entry> Entries => entries;

    /// <summary>材質に対応する設定を返す。無ければ Default 設定、それも無ければ null。</summary>
    public Entry Resolve(SurfaceKind kind)
    {
        Entry fallback = null;
        for (int i = 0; i < entries.Count; i++)
        {
            Entry e = entries[i];
            if (e == null)
                continue;
            if (e.kind == kind)
                return e;
            if (e.kind == SurfaceKind.Default)
                fallback = e;
        }

        return fallback;
    }

    /// <summary>全 <see cref="SurfaceKind"/> ぶんの空エントリを用意する（エディタ用）。</summary>
    public void EnsureAllKindEntries()
    {
        foreach (SurfaceKind kind in Enum.GetValues(typeof(SurfaceKind)))
        {
            bool found = false;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] != null && entries[i].kind == kind)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
                entries.Add(new Entry { kind = kind });
        }
    }

    /// <summary>指定材質のエントリを取得（無ければ作成）。エディタのセットアップ用。</summary>
    public Entry GetOrCreateEntry(SurfaceKind kind)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            if (entries[i] != null && entries[i].kind == kind)
                return entries[i];
        }

        var created = new Entry { kind = kind };
        entries.Add(created);
        return created;
    }
}
