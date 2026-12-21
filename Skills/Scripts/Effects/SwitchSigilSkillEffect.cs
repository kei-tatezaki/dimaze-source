using UnityEngine;

/// <summary>
/// スイッチ魔法（2026-10-18・3 層のスイッチの陣を吸うと覚える）。
///
/// ・手の先に紅い魔法陣が開き、そこから紅い稲妻が流れて、<b>クロスヘアに合わせた 1 つの陣</b>を起動する
///   （罠の陣・スイッチの陣。<see cref="ISwitchableSigil"/>）
/// ・見えていない陣・壁の向こうの陣は狙えない
/// ・狙いに陣が無ければ、稲妻は狙った所まで飛んで消える（何も起きない）
/// ・敵の詠唱中の魔法陣を起動して「魔力暴走」を起こすのは後で（設計 §1-10）
/// 設計: design/3層_魔法仕掛けの層_罠と敵の配分.md
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_SwitchSigil", menuName = "Combat/Skill Effects/Switch Sigil")]
public class SwitchSigilSkillEffect : PlayerSkillEffect
{
    [Header("狙い")]
    [SerializeField] PlayerProjectileAimSettings aim = new()
    {
        muzzleMode = PlayerSkillMuzzleMode.Auto,
        aimMaxDistance = 45f,
        minAimDistance = 1.5f,
        maxPitchDegrees = 82f,
    };
    [Tooltip("届く距離（m）。")]
    [SerializeField, Min(2f)] float maxRange = 32f;
    [Tooltip("狙いの線から陣まで、どれだけ外れても拾うか（陣の半径に足す m）。")]
    [SerializeField, Min(0f)] float aimForgiveness = 0.7f;

    [Header("見た目")]
    [Tooltip("手の先に開く魔法陣。")]
    [SerializeField] MagicCircleStyle handCircleStyle;
    [SerializeField, Min(0.1f)] float handCircleSize = 0.42f;
    [SerializeField, Min(0.05f)] float handCircleSeconds = 0.45f;
    [Tooltip("稲妻が陣まで届く秒数。")]
    [SerializeField, Min(0f)] float boltTravelSeconds = 0.07f;
    [SerializeField, Min(0.02f)] float boltWidth = 0.12f;

    [Header("音")]
    [SerializeField] AudioClip castClip;
    [SerializeField, Range(0f, 1f)] float castVolume = 0.9f;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        PlayerAimPreviewContext aimContext = context.ToAimPreviewContext();
        if (!PlayerProjectileAim.TrySolve(aimContext.aimCamera, aimContext.casterTransform, aimContext.launchAnchor,
                aim, aimContext.ResolveFallbackDirection(), out PlayerProjectileAimSolution solution))
            return;
        solution = context.ApplyMuzzleOverride(in solution);

        Vector3 muzzle = solution.muzzle;
        Vector3 rayOrigin = context.aimCamera != null ? context.aimCamera.transform.position : muzzle;
        Vector3 rayDir = context.aimCamera != null ? context.aimCamera.transform.forward : solution.direction;
        Transform ownerRoot = context.casterTransform != null ? context.casterTransform.root : null;

        ISwitchableSigil target = FindTarget(rayOrigin, rayDir, muzzle, ownerRoot, maxRange, aimForgiveness);

        Vector3 end = target != null
            ? target.SigilCenter + target.SigilNormal * 0.12f
            : solution.targetPoint;
        Vector3 toEnd = end - muzzle;
        Vector3 dir = toEnd.sqrMagnitude > 1e-4f ? toEnd.normalized : solution.direction;

        SpawnHandCircle(muzzle, dir);
        if (castClip != null)
            GameSfx.PlayAtPoint(castClip, muzzle, castVolume);

        ISwitchableSigil hit = target;
        RedLightningBolt.Spawn(muzzle + dir * 0.05f, end, 0.3f, boltWidth, 3, boltTravelSeconds, null, true, () =>
        {
            if (hit == null || (hit as Object) == null)
                return;
            RedLightningBolt.SpawnLockRing(hit.SigilCenter, hit.SigilNormal, hit.SigilRadius);
            if (hit.CanBeSwitched)
                hit.ActivateBySignal();
        });

        // 魔法としても通った（スイッチの陣は「魔法が当たる」でも起きる）
        MagicImpactSignal.ReportSegment(muzzle, end, 0.15f, context.casterTransform);
    }

    public float MaxRange => maxRange;
    public float AimForgiveness => aimForgiveness;

    /// <summary>
    /// クロスヘアの線で狙う陣を探す（撃つときと、狙っている陣を白く点滅させる <see cref="SwitchSigilAimHighlighter"/> で同じ判定）。
    /// </summary>
    public static ISwitchableSigil FindTarget(Vector3 rayOrigin, Vector3 rayDir, Vector3 muzzle, Transform ownerRoot,
        float maxRange, float aimForgiveness)
    {
        ISwitchableSigil target = SigilRegistry.FindAlongRay(rayOrigin, rayDir, maxRange + 6f, aimForgiveness,
            (a, b) => Blocked(a, b, ownerRoot));
        if (target != null && Vector3.Distance(muzzle, target.SigilCenter) > maxRange)
            target = null;
        return target;
    }

    static bool Blocked(Vector3 a, Vector3 b, Transform ownerRoot)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < 0.05f)
            return false;
        RaycastHit[] hits = Physics.RaycastAll(a, d / len, len - 0.1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || (ownerRoot != null && c.transform.IsChildOf(ownerRoot)))
                continue;
            if (CombatLineOfSightUtility.IsEnvironmentOccluder(c))
                return true;
        }
        return false;
    }

    void SpawnHandCircle(Vector3 pos, Vector3 dir)
    {
        if (handCircleStyle == null)
            return;
        var go = new GameObject("SwitchHandCircle");
        go.transform.position = pos;
        var ctl = go.AddComponent<MagicCircleController>();
        ctl.FadeNearCrosshair = false;
        ctl.Show(handCircleStyle, null, null, charging: true, minVisibleSeconds: handCircleSeconds);
        ctl.SetSizeMultiplier(handCircleSize, immediate: true);
        ctl.SetFixedPose(pos, dir);
        ctl.SetCharge(1f);
        ctl.Pulse(1f);
        go.AddComponent<HandCircleHold>().Init(ctl, pos, dir, handCircleSeconds);
    }

    sealed class HandCircleHold : MonoBehaviour
    {
        MagicCircleController _c;
        Vector3 _p, _d;
        float _t, _life;
        bool _ended;

        public void Init(MagicCircleController c, Vector3 p, Vector3 d, float life)
        {
            _c = c; _p = p; _d = d; _life = life;
        }

        void Update()
        {
            _t += Time.deltaTime;
            if (_c != null && !_ended)
            {
                _c.SetFixedPose(_p, _d);
                _c.Sustain(0.1f);
                if (_t >= _life)
                {
                    _ended = true;
                    _c.EndCharge(fadeNow: false);
                }
            }
            if (_t >= _life + 1.2f)
                Destroy(gameObject);
        }
    }
}
