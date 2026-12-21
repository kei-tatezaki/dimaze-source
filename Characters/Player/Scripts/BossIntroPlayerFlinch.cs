using System.Collections;
using UnityEngine;

namespace DungeonGen
{
    /// <summary>
    /// ボスの咆哮を浴びた主人公をひるませる。
    ///
    /// <para>
    /// 咆哮でカメラが揺れ、画面が歪み、部屋が鳴っても、声を浴びている当人だけが
    /// 棒立ちだと「音が鳴っただけ」に見える。わずかに後ずさらせるだけで、
    /// あの声が<b>誰かに届いている</b>という事実が画面に出る。
    /// </para>
    ///
    /// <para>
    /// 演出中はプレイヤー入力が塞がれていて誰も主人公を動かさないので、
    /// ここで <see cref="CharacterController.Move"/> を回しても取り合いにならない。
    /// 実行時に付いて、終わったら自分を消す。
    /// </para>
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BossIntroPlayerFlinch : MonoBehaviour
    {
        CharacterController controller;
        Animator animator;

        /// <summary>
        /// 主人公をひるませる。既に走っていれば上書きせず無視する。
        /// </summary>
        /// <param name="player">主人公の GameObject。</param>
        /// <param name="bossPosition">ボスの位置。ここから遠ざかる向きへ下がる。</param>
        public static void Play(GameObject player, Vector3 bossPosition, BossIntroStagingProfile profile)
        {
            if (player == null || profile == null || !profile.playerFlinchOnRoar)
                return;

            if (player.GetComponent<BossIntroPlayerFlinch>() != null)
                return;

            var flinch = player.AddComponent<BossIntroPlayerFlinch>();
            flinch.Begin(bossPosition, profile);
        }

        void Begin(Vector3 bossPosition, BossIntroStagingProfile profile)
        {
            controller = GetComponent<CharacterController>();
            animator = GetComponent<Animator>();
            if (animator == null)
                animator = GetComponentInChildren<Animator>(true);

            StartCoroutine(CoFlinch(bossPosition, profile));
        }

        IEnumerator CoFlinch(Vector3 bossPosition, BossIntroStagingProfile profile)
        {
            if (profile.playerFlinchDelaySeconds > 0f)
                yield return new WaitForSeconds(profile.playerFlinchDelaySeconds);

            Vector3 away = transform.position - bossPosition;
            away.y = 0f;

            if (away.sqrMagnitude < 1e-4f)
                away = -transform.forward;
            away.Normalize();

            // 目は逸らさない。ボスを向いたまま下がるほうが、逃げではなく気圧された絵になる。
            if (profile.playerFacesBossWhileFlinching)
            {
                Vector3 toBoss = -away;
                if (toBoss.sqrMagnitude > 1e-6f)
                    transform.rotation = Quaternion.LookRotation(toBoss, Vector3.up);
            }

            TryTriggerAnimator(profile.playerFlinchTriggerName);

            float distance = Mathf.Max(0f, profile.playerFlinchBackDistance);
            float duration = Mathf.Max(0.05f, profile.playerFlinchSeconds);

            if (distance > 0.001f && controller != null && controller.enabled)
            {
                float elapsed = 0f;
                float moved = 0f;

                while (elapsed < duration)
                {
                    elapsed += Time.deltaTime;
                    float t = Mathf.Clamp01(elapsed / duration);

                    // 押されて下がる形なので、最初が速く最後で止まる。
                    // 等速だと自分の意思で歩いて下がったように見える。
                    float eased = 1f - (1f - t) * (1f - t);
                    float target = distance * eased;
                    float step = target - moved;
                    moved = target;

                    // 地面に貼り付けたまま下がる。重力ぶんを混ぜないと、
                    // 段差の上で下がったときに空中で止まる。
                    controller.Move((away * step) + (Vector3.down * 0.02f));

                    yield return null;
                }
            }
            else if (distance > 0.001f)
            {
                // CharacterController が無い（あるいは切られている）構成でも、
                // 向きとアニメーションだけは出しておく。
                yield return new WaitForSeconds(duration);
            }

            Destroy(this);
        }

        void TryTriggerAnimator(string triggerName)
        {
            if (animator == null || animator.runtimeAnimatorController == null
                || string.IsNullOrEmpty(triggerName))
                return;

            foreach (AnimatorControllerParameter p in animator.parameters)
            {
                if (p.type == AnimatorControllerParameterType.Trigger && p.name == triggerName)
                {
                    animator.SetTrigger(triggerName);
                    return;
                }
            }

            // トリガーが無いのは想定内。後ずさりだけで演出は成立する。
            // 気づけるようにはしておく（Animator に足せば絵がもう一段良くなる）。
            Debug.Log(
                $"[{nameof(BossIntroPlayerFlinch)}] 主人公の Animator にトリガー '{triggerName}' が無いので、"
                + " 後ずさりだけでひるませます。",
                this);
        }
    }
}
