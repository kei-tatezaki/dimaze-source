using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ドレインバイト: 前方を噛みつき、**実際に与えたダメージ分だけ自分を回復する**。
///
/// 回復量は「与えようとしたダメージ」ではなく **相手の HP が実際に減った量**で出す。
/// 防御で減衰した分やトドメで余った分まで吸うと、硬い敵に噛みつくほど得をする
/// 逆転した挙動になる。
///
/// 吸えたときだけ吸収エフェクトを出す。空振りや無効化で光ると、
/// 「効いてないのに効いた顔をする」ことになって手応えが嘘になる。
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_DrainBite", menuName = "Combat/Skill Effects/Drain Bite")]
public class DrainBiteSkillEffect : PlayerSkillEffect
{
    [Header("噛みつく範囲（前方の箱）")]
    [Tooltip("自分の足元から見た、判定の手前端と奥端（m）。")]
    [SerializeField, Min(0f)] float reachNear = 0.55f;
    [SerializeField, Min(0.2f)] float reachFar = 2.85f;
    [SerializeField, Min(0.2f)] float width = 2.3f;
    [SerializeField, Min(0.2f)] float height = 2.1f;
    [SerializeField] float centerHeightOffset = 1.05f;

    [Header("噛みつき")]
    [Tooltip("発動から噛みつくまで。牙エフェクトの閉じ切りと合わせる。")]
    [SerializeField, Min(0f)] float biteDelaySeconds = 0.18f;
    [Tooltip("与えたダメージのうち、何割を回復に回すか。1 で全部。")]
    [SerializeField, Range(0f, 2f)] float drainRatio = 1f;
    [Tooltip("1回の噛みつきで回復できる上限。0 で無制限。")]
    [SerializeField, Min(0f)] float maxHealPerBite;

    [Header("エフェクト")]
    [Tooltip("噛みつきの牙。判定と同じ瞬間に出る。")]
    [SerializeField] BiteFangsVfx biteVfxPrefab;
    [SerializeField, Min(0.05f)] float biteVfxScale = 0.75f;
    [Tooltip("吸収エフェクト。**吸えたときだけ**出る。")]
    [SerializeField] DrainAbsorbVfx absorbVfxPrefab;
    [Tooltip("吸収の始点の高さ（相手の足元から）。")]
    [SerializeField] float absorbFromHeight = 1.1f;
    [Tooltip("吸収の終点の高さ（自分の足元から）。")]
    [SerializeField] float absorbToHeight = 1.2f;

    public float ReachNear => reachNear;
    public float ReachFar => reachFar;
    public float Width => width;
    public float Height => height;
    public float CenterHeightOffset => centerHeightOffset;
    public float BiteDelaySeconds => biteDelaySeconds;
    public float DrainRatio => drainRatio;
    public float MaxHealPerBite => maxHealPerBite;
    public BiteFangsVfx BiteVfxPrefab => biteVfxPrefab;
    public float BiteVfxScale => biteVfxScale;
    public DrainAbsorbVfx AbsorbVfxPrefab => absorbVfxPrefab;
    public float AbsorbFromHeight => absorbFromHeight;
    public float AbsorbToHeight => absorbToHeight;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        if (context.casterTransform == null)
            return;

        DrainBiteRunner runner =
            context.casterTransform.GetComponentOrNull<DrainBiteRunner>()
            ?? context.casterTransform.gameObject.AddComponent<DrainBiteRunner>();

        runner.Begin(this, in context);
    }
}

/// <summary>
/// ドレインバイトの実行。<see cref="DrainBiteSkillEffect"/> から起動される。
/// </summary>
[DisallowMultipleComponent]
public class DrainBiteRunner : MonoBehaviour
{
    // 判定箱が 2.3×2.1×2.3 と大きいので、地形や小物ですぐ埋まる。
    // 32 だと敵が入る前に打ち切られて「たまに当たらない」が起きた
    readonly Collider[] _overlap = new Collider[128];
    readonly List<Vector3> _drainedFrom = new();
    Coroutine _routine;

    public void Begin(DrainBiteSkillEffect effect, in PlayerSkillEffectContext context)
    {
        if (effect == null || context.casterTransform == null)
            return;

        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }

        _routine = StartCoroutine(CoBite(effect, context));
    }

    IEnumerator CoBite(DrainBiteSkillEffect effect, PlayerSkillEffectContext context)
    {
        if (effect.BiteDelaySeconds > 0f)
            yield return new WaitForSeconds(effect.BiteDelaySeconds);

        Transform caster = context.casterTransform;
        if (caster == null)
        {
            _routine = null;
            yield break;
        }

        // 牙は判定と同時。ずらすと「噛む音がしてから当たる」になる
        if (effect.BiteVfxPrefab != null)
        {
            Vector3 mouth = caster.position
                            + caster.forward * (effect.ReachNear + effect.ReachFar) * 0.5f
                            + Vector3.up * effect.CenterHeightOffset;
            BiteFangsVfx.Play(effect.BiteVfxPrefab, mouth, caster.rotation, effect.BiteVfxScale);
        }

        _drainedFrom.Clear();
        float drained = ApplyBite(effect, context, caster);

        if (drained > 0f)
        {
            // context.health が未設定のプレイヤー構成があるので、自分の階層からも探す。
            // ここで諦めると「敵は減るのに自分は回復しない」になる
            Health self = context.health
                          ?? caster.GetComponentOrNull<Health>()
                          ?? caster.GetComponentInChildren<Health>(true)
                          ?? caster.GetComponentInParent<Health>();

            if (self != null && !self.IsDead)
            {
                float heal = drained * effect.DrainRatio;
                if (effect.MaxHealPerBite > 0f)
                    heal = Mathf.Min(heal, effect.MaxHealPerBite);
                self.Heal(heal);
            }
            else
            {
                Debug.LogWarning("[DrainBite] 回復先の Health が見つからない: " + caster.name, caster);
            }

            // 回復を済ませてから演出を出す
            SpawnAbsorbEffects(effect, caster);
        }

        _routine = null;
    }

    /// <summary>実際に減った HP の合計を返す。</summary>
    float ApplyBite(DrainBiteSkillEffect effect, in PlayerSkillEffectContext context, Transform caster)
    {
        float mid = (effect.ReachNear + effect.ReachFar) * 0.5f;
        Vector3 center = caster.position
                         + caster.forward * mid
                         + Vector3.up * effect.CenterHeightOffset;
        var halfExtents = new Vector3(
            effect.Width * 0.5f,
            effect.Height * 0.5f,
            (effect.ReachFar - effect.ReachNear) * 0.5f);

        int count = Physics.OverlapBoxNonAlloc(
            center, halfExtents, _overlap, caster.rotation, ~0, QueryTriggerInteraction.Collide);

        if (count >= _overlap.Length)
        {
            // バッファ満杯＝取りこぼしが出ている。物が多い場所で「たまに当たらない」の原因になる
            Debug.LogWarning(
                $"[DrainBite] 範囲内のコライダーが多すぎて打ち切られた（{_overlap.Length} 個）。"
                + "取りこぼしの可能性あり", caster);
        }

        var hitHealthIds = new HashSet<int>();
        float totalDrained = 0f;

        for (int i = 0; i < count; i++)
        {
            Collider col = _overlap[i];
            if (col == null || col.transform.root == caster.root)
                continue;

            Health health = col.GetComponentInParent<Health>();
            int id = health != null ? health.GetInstanceID() : col.GetInstanceID();

            // **既に「当たった」相手だけ弾く。**
            // ここで先に登録してしまうと、同じ敵の SolidBody（ダメージを通さない側）を
            // 先に引いたときに本体の HurtBody まで捨てられ、当たったり当たらなかったりする。
            // OverlapBox の返す順序は保証されないので、順序に依存させない
            if (hitHealthIds.Contains(id))
                continue;

            // 「与えたダメージ」＝ 相手の HP が実際に減った量。
            // 防御で減った分やオーバーキル分まで吸わない
            float before = health != null ? health.CurrentHealth : 0f;
            bool hit = PlayerSkillCombatDamage.TryApplyToCollider(col, context.resolvedDamage, caster);
            if (!hit)
                continue;

            hitHealthIds.Add(id);

            // 実測が取れればそれを使う。取れないときは要求値で数える。
            // BodyPart 経由や壺のように、ここで掴んだ Health の値が即座に動かない相手がいる。
            // 実測 0 のまま切り捨てると「当たったのに吸えない」になる
            float measured = health != null ? Mathf.Max(0f, before - health.CurrentHealth) : 0f;
            float dealt = measured > 0.001f ? measured : context.resolvedDamage;

            if (dealt <= 0f)
                continue;

            totalDrained += dealt;

            // 吸えた相手の位置だけ控える。**演出はここでは出さない。**
            // 以前ここで VFX を出していて、その中の例外で回復まで巻き添えになった。
            // 数値（回復）と演出は切り離す
            Transform victim = health != null ? health.transform : col.transform;
            _drainedFrom.Add(victim.position);
        }

        return totalDrained;
    }

    /// <summary>吸えた相手から自分へ、吸収エフェクトを飛ばす。失敗しても回復は済んでいる。</summary>
    void SpawnAbsorbEffects(DrainBiteSkillEffect effect, Transform caster)
    {
        if (effect.AbsorbVfxPrefab == null || caster == null)
            return;

        for (int i = 0; i < _drainedFrom.Count; i++)
        {
            try
            {
                DrainAbsorbVfx.Play(
                    effect.AbsorbVfxPrefab,
                    _drainedFrom[i] + Vector3.up * effect.AbsorbFromHeight,
                    caster,
                    Vector3.up * effect.AbsorbToHeight);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[DrainBite] 吸収エフェクトの生成に失敗: " + e.Message, caster);
            }
        }
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        // 実行時の噛みつき範囲を確認する用（値はインスペクタの効果アセット側）
        Gizmos.color = new Color(0.6f, 0.15f, 0.9f, 0.8f);
        Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
        Gizmos.DrawWireCube(new Vector3(0f, 1.05f, 1.7f), new Vector3(2.3f, 2.1f, 2.3f));
        Gizmos.matrix = Matrix4x4.identity;
    }
#endif
}
