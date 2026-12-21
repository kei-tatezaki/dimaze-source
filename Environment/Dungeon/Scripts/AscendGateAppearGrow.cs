using System;
using System.Collections;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ゲートが「無」から原寸まで育つ出現演出。
    ///
    /// 生成された瞬間はスケール 0（＝見えない）で、<see cref="growDuration"/> 秒かけて
    /// Prefab 本来の localScale まで膨らむ。育ち切るまでインタラクトは受け付けない。
    /// </summary>
    /// <remarks>
    /// <see cref="DungeonBossRoomDirector"/> がボス撃破後にゲート Prefab を生成し、
    /// このコンポーネントが自動で演出を始める想定。
    /// インタラクト本体（<see cref="FloorAscendGateInteractable"/> など）は
    /// Prefab 側で「無効」にしておくこと。育ち切った時点でここが有効化する。
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class AscendGateAppearGrow : MonoBehaviour
    {
        [Header("成長")]
        [Tooltip("原寸まで育ち切るのにかける秒数。")]
        [SerializeField, Min(0.05f)] float growDuration = 3f;

        [Tooltip("時間 0..1 に対する大きさ 0..1。末尾で 1 を少し超えると「ぐっと開いて落ち着く」感じになる。")]
        [SerializeField] AnimationCurve growCurve = new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 1.4f),
            new Keyframe(0.7f, 1.07f, 0.5f, 0.5f),
            new Keyframe(1f, 1f, 0f, 0f));

        [Tooltip("開始時の大きさ（原寸比）。0 なら完全な無から生える。")]
        [SerializeField, Range(0f, 1f)] float startScale01 = 0f;

        [Header("添え物の動き")]
        [Tooltip("育つ間に Y 軸で回る角度。0 なら回さない。")]
        [SerializeField] float spinDegrees = 120f;

        [Tooltip("育ち始めの沈み込み（m）。床から せり上がって見える。0 なら真上に伸びるだけ。")]
        [SerializeField] float riseFromOffset = 0.6f;

        [Header("完成時に有効化する")]
        [Tooltip("育ち切った瞬間に enabled = true にするコンポーネント。インタラクトをここへ入れる。")]
        [SerializeField] MonoBehaviour[] enableWhenGrown = Array.Empty<MonoBehaviour>();

        [Tooltip("空なら同じ階層の FloorAscendGateInteractable を自動で拾う。")]
        [SerializeField] bool autoCollectInteractables = true;

        [Header("演出")]
        [Tooltip("出現の瞬間に鳴らす音。")]
        [SerializeField] AudioSource appearSource;
        [SerializeField] AudioClip appearClip;

        [Tooltip("出現の瞬間に Play する ParticleSystem。")]
        [SerializeField] ParticleSystem[] burstOnAppear = Array.Empty<ParticleSystem>();

        [Tooltip("育つ間だけ強くなるライト。未設定なら何もしない。")]
        [SerializeField] Light growLight;
        [SerializeField, Min(0f)] float growLightIntensity = 6f;

        [Header("動作")]
        [Tooltip("ON なら生成された時点で自動的に演出を始める。"
            + " 手置きのゲートにこの Prefab を使い回すので、既定は OFF（Play() を呼ばれるまで何もしない）。")]
        [SerializeField] bool playOnStart;

        [SerializeField] bool logStateChanges;

        Vector3 targetScale = Vector3.one;
        Vector3 targetLocalPosition;
        Quaternion targetLocalRotation = Quaternion.identity;
        Coroutine growRoutine;
        bool armed;
        bool grown;

        /// <summary>育ち切っていれば true。</summary>
        public bool IsGrown => grown;

        /// <summary>育ち切った瞬間に発火。</summary>
        public event Action OnGrown;

        void Awake()
        {
            targetScale = transform.localScale;
            targetLocalPosition = transform.localPosition;
            targetLocalRotation = transform.localRotation;

            // 手置きのゲートを壊さないため、演出を使う時だけ潰す。
            if (playOnStart)
                Arm();
        }

        void Start()
        {
            if (playOnStart)
                Play();
        }

        /// <summary>出現演出を始める。二度目以降は無視される。</summary>
        public void Play()
        {
            if (grown || growRoutine != null)
                return;

            Arm();
            growRoutine = StartCoroutine(CoGrow());
        }

        /// <summary>
        /// 演出の初期状態（極小・インタラクト無効）へ落とす。
        /// 生成直後の 1 フレームで原寸が見えるのを防ぐため、<see cref="Play"/> より先に呼んでもよい。
        /// </summary>
        public void Arm()
        {
            if (armed || grown)
                return;

            armed = true;

            if (autoCollectInteractables)
                CollectInteractables();

            SetInteractablesEnabled(false);
            ApplyProgress(Mathf.Clamp01(startScale01));
        }

        /// <summary>
        /// 出現演出の途中でこのオブジェクトが落ちた場合の保険。
        ///
        /// <see cref="Arm"/> がインタラクトを <c>enabled = false</c> にしており、
        /// 戻すのは <see cref="CoGrow"/> 完走時の <see cref="Finish"/> だけ。
        /// コルーチンが止まると <see cref="growRoutine"/> が非 null のまま残り、
        /// <see cref="Play"/> はそれを見て弾くので二度と復帰できない。
        /// 結果、E を押しても反応しない出口ゲートだけが残って層から出られなくなる。
        /// 演出は諦めて完成状態へ畳む。
        /// </summary>
        void OnDisable()
        {
            if (grown || growRoutine == null)
                return;

            growRoutine = null;
            ApplyProgress(1f);
            Finish();
        }

        /// <summary>演出を飛ばして即座に完成状態にする。</summary>
        public void SnapToGrown()
        {
            if (growRoutine != null)
            {
                StopCoroutine(growRoutine);
                growRoutine = null;
            }

            Arm();
            ApplyProgress(1f);
            Finish();
        }

        IEnumerator CoGrow()
        {
            PlayAppearEffects();

            float elapsed = 0f;
            while (elapsed < growDuration)
            {
                elapsed += Time.deltaTime;
                ApplyProgress(growCurve.Evaluate(Mathf.Clamp01(elapsed / growDuration)));
                yield return null;
            }

            ApplyProgress(1f);
            growRoutine = null;
            Finish();
        }

        void ApplyProgress(float t)
        {
            // 完全な 0 スケールは Collider 側が嫌がるので、極小値で止める。
            transform.localScale = targetScale * Mathf.Max(t, 0.0005f);

            if (spinDegrees != 0f)
            {
                float spin = spinDegrees * (1f - Mathf.Clamp01(t));
                transform.localRotation = targetLocalRotation * Quaternion.Euler(0f, spin, 0f);
            }

            if (riseFromOffset != 0f)
            {
                Vector3 p = targetLocalPosition;
                p.y -= riseFromOffset * (1f - Mathf.Clamp01(t));
                transform.localPosition = p;
            }

            if (growLight != null)
            {
                // 生えている最中がいちばん眩しく、落ち着くと収まる。
                float bell = Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI);
                growLight.intensity = growLightIntensity * bell;
                bool on = growLight.intensity > 0.01f;
                if (growLight.enabled != on)
                    growLight.enabled = on;
            }
        }

        void PlayAppearEffects()
        {
            if (appearClip != null)
            {
                if (appearSource != null)
                    appearSource.PlayOneShot(appearClip);
                else
                    GameSfx.PlayAtPoint(appearClip, transform.position);
            }

            for (int i = 0; i < burstOnAppear.Length; i++)
            {
                ParticleSystem ps = burstOnAppear[i];
                if (ps != null)
                    ps.Play(true);
            }
        }

        void Finish()
        {
            if (grown)
                return;

            grown = true;
            transform.localRotation = targetLocalRotation;
            transform.localPosition = targetLocalPosition;
            SetInteractablesEnabled(true);

            if (logStateChanges)
                Debug.Log($"[{nameof(AscendGateAppearGrow)}] ゲートが開き切りました。", this);

            OnGrown?.Invoke();
        }

        void CollectInteractables()
        {
            var found = GetComponentsInChildren<FloorAscendGateInteractable>(true);
            if (found.Length == 0)
                return;

            int keep = enableWhenGrown != null ? enableWhenGrown.Length : 0;
            var merged = new MonoBehaviour[keep + found.Length];
            for (int i = 0; i < keep; i++)
                merged[i] = enableWhenGrown[i];
            for (int i = 0; i < found.Length; i++)
                merged[keep + i] = found[i];

            enableWhenGrown = merged;
        }

        void SetInteractablesEnabled(bool value)
        {
            if (enableWhenGrown == null)
                return;

            for (int i = 0; i < enableWhenGrown.Length; i++)
            {
                MonoBehaviour behaviour = enableWhenGrown[i];
                if (behaviour != null && behaviour.enabled != value)
                    behaviour.enabled = value;
            }
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (growDuration < 0.05f)
                growDuration = 0.05f;
        }
#endif
    }
}
