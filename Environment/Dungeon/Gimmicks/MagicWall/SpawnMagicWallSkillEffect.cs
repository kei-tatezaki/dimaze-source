using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 奪った技「魔法壁」。<b>狙った場所の床に、自分の方を向いた魔法壁を立てる。</b>
///
/// 置いた壁は落ちている魔法壁と同じ物（同じプレハブ）なので、同じ働きをする:
/// 人も敵も通さず、魔法を跳ね返し、跳ね返った魔法は誰にでも当たる。
/// 吸えば技として戻る（使ったぶんが戻るだけなので、増やせはしない）。
/// </summary>
[CreateAssetMenu(fileName = "SkillEffect_SpawnMagicWall", menuName = "Combat/Skill Effects/Spawn Magic Wall")]
public sealed class SpawnMagicWallSkillEffect : PlayerSkillEffect, IPlayerSkillAimPreviewSource, IPlayerSkillHoldPreview
{
    [Header("置く前の予兆（ボタンを押している間）")]
    [Tooltip("押している間に置き場所へ出す、薄い壁の材質（壁と同じ RogueAI/Gimmick/MagicWall）。")]
    [SerializeField] Material previewMaterial;

    [Tooltip("予兆の濃さ。本物より薄くして『まだ置いていない』と分かるように。")]
    [SerializeField, Range(0.02f, 1f)] float previewAlpha = 0.22f;

    [SerializeField] MagicWall wallPrefab;

    [Tooltip("置く壁の幅と高さ（m）。")]
    [SerializeField] Vector2 wallSize = new Vector2(3.2f, 3f);

    [Tooltip("壁が残る時間（秒）。過ぎると崩れて消える。0 以下なら消えない。")]
    [SerializeField] float lifetimeSeconds = 12f;

    [Tooltip("同時に置ける数。超えたら古い壁から消える。")]
    [SerializeField, Min(1)] int maxConcurrent = 2;

    [Header("置き場所")]
    [Tooltip("照準の先、この距離（m）までに置く。")]
    [SerializeField, Min(1f)] float maxDistance = 12f;

    [Tooltip("自分からこれより近くには置かない（m）。足元に立てて自分が挟まらないように。")]
    [SerializeField, Min(0.5f)] float minDistance = 2.5f;

    [Tooltip("床を探す深さ（m）。照準の先から下へこの距離まで床を探す。")]
    [SerializeField, Min(0.5f)] float floorSearchDepth = 6f;

    [Header("マウスホイールで距離（2026-10-15）")]
    [Tooltip("構えている間、ホイール 1 目盛りで置く距離をこれだけ変える（m）。パッドには割り当てない。")]
    [SerializeField, Min(0.1f)] float scrollStep = 1f;

    [Header("空中に置く（2026-10-15）")]
    [Tooltip("ON: 照準が空中を指していれば、そこに壁を浮かせて置ける。壁は常に縦向き（左右に向きを変えるだけで、前後に倒さない）なので、坂や足場にはならない。")]
    [SerializeField] bool allowAirPlacement = true;
    [Tooltip("壁の下端と床の隙間がこれより小さければ、床に下ろして立てる（m）。")]
    [SerializeField, Min(0f)] float groundSnapGap = 1.2f;
    [Tooltip("床からこれ以上浮かせた壁は、敵の経路を塞がない（下を歩いて通れる）（m）。")]
    [SerializeField, Min(0f)] float navigationClearance = 1.6f;
    [Tooltip("空中に置ける高さの上限（壁の下端が床からこの高さまで）（m）。")]
    [SerializeField, Min(0f)] float maxAirHeight = 6f;

    [Header("手のひらから押し出す（2026-11-04）")]
    [Tooltip("ON: 構えている間、左の手のひらの前に小さな魔法壁を出し、撃つと正面へ押し出して置き場所で本物になる。OFF で前の動き（その場に立つ）。")]
    [SerializeField] bool launchFromPalm = true;
    [Tooltip("手のひらの壁の大きさ（本物に対する割合）。")]
    [SerializeField, Range(0.05f, 0.5f)] float palmWallScale = 0.16f;
    [Tooltip("手のひらの壁を、手のひらから腕の向きへ離す距離（m）。")]
    [SerializeField, Min(0f)] float palmWallForward = 0.14f;
    [Tooltip("手のひらの壁と、飛んでいく壁の濃さ。")]
    [SerializeField, Range(0.05f, 1f)] float palmWallAlpha = 0.6f;
    [Tooltip("手のひらから置き場所まで飛ぶ時間（秒）。")]
    [SerializeField, Min(0f)] float launchSeconds = 0.16f;

    public override void Execute(in PlayerSkillEffectContext context)
    {
        if (wallPrefab == null)
        {
            Debug.LogError($"[SpawnMagicWallSkillEffect] '{name}' に壁プレハブが未設定です。", this);
            return;
        }

        if (!TryResolvePlacement(context.casterTransform, context.aimCamera, context.fireDirection, out Vector3 point, out Quaternion rotation, out float floorGap))
            return;

        HideHoldPreview();
        s_scrollDistance = -1f;
        Transform caster = context.casterTransform;
        Vector3 wallPoint = point;
        Quaternion wallRotation = rotation;
        float gap = floorGap;
        System.Action place = () =>
        {
            MagicWall wall = Instantiate(wallPrefab, wallPoint, wallRotation);
            wall.name = gap > 0.05f ? "MagicWall (Player, Air)" : "MagicWall (Player)";
            wall.ConfigureAsPlayerWall(wallSize, lifetimeSeconds, maxConcurrent);
            // 下を歩いて通れる高さに浮かせた壁は、敵の経路を塞がない。
            if (gap >= navigationClearance)
                wall.SetBlocksNavigation(false);
            if (caster != null)
                MagicCircleController.TryGet(caster)?.Pulse(1f);
        };

        // 手のひらの前の小さな壁を、正面へ押し出して置き場所で本物にする。
        if (launchFromPalm && launchSeconds > 0f && TryResolvePalmWall(caster, rotation, out Vector3 palmCenter, out Quaternion palmRot))
        {
            MagicWallLaunch.Begin(previewMaterial, palmCenter, palmRot, wallSize * palmWallScale,
                point + rotation * new Vector3(0f, wallSize.y * 0.5f, 0f), rotation, wallSize,
                launchSeconds, palmWallAlpha, place);
            return;
        }

        place();
    }

    /// <summary>
    /// 手のひらの前の小さな壁の中心と向き。向きは置き場所の壁と同じ（正面を自分へ）。
    /// 手のひらが取れなければ false（構えのアニメが流れていない等）。
    /// </summary>
    bool TryResolvePalmWall(Transform caster, Quaternion wallRotation, out Vector3 center, out Quaternion rot)
    {
        center = default;
        rot = wallRotation;
        if (caster == null)
            return false;
        SkillPlayablePlayer player = caster.GetComponentInChildren<SkillPlayablePlayer>();
        if (player == null || !player.TryGetCastPalm(out Vector3 palm, out Vector3 armDirection))
            return false;
        // 手のひらから少し前（置き場所の向き）へ離す。腕の向きが下を向いていても、壁は正面に立てる。
        Vector3 forward = wallRotation * Vector3.back;
        center = palm + forward * palmWallForward + armDirection * 0.02f;
        return true;
    }

    static GameObject s_palmPreview;
    static MeshRenderer s_palmRenderer;

    void UpdatePalmPreview(Transform caster, Quaternion wallRotation)
    {
        if (!launchFromPalm || !TryResolvePalmWall(caster, wallRotation, out Vector3 center, out Quaternion rot))
        {
            if (s_palmPreview != null && s_palmPreview.activeSelf)
                s_palmPreview.SetActive(false);
            return;
        }
        if (s_palmPreview == null)
        {
            if (previewMaterial == null)
                return;
            s_palmPreview = new GameObject("MagicWallPalmPreview");
            s_palmPreview.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            s_palmRenderer = s_palmPreview.AddComponent<MeshRenderer>();
            s_palmRenderer.sharedMaterial = previewMaterial;
            s_palmRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            s_palmRenderer.receiveShadows = false;
        }
        if (!s_palmPreview.activeSelf)
            s_palmPreview.SetActive(true);
        Vector2 size = wallSize * palmWallScale;
        s_palmPreview.transform.SetPositionAndRotation(center, rot);
        s_palmPreview.transform.localScale = new Vector3(size.x, size.y, 1f);
        if (s_previewBlock == null)
            s_previewBlock = new MaterialPropertyBlock();
        float breath = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
        s_palmRenderer.GetPropertyBlock(s_previewBlock);
        s_previewBlock.SetVector(TilingId, new Vector4(size.x, size.y, 0f, 0f));
        s_previewBlock.SetFloat(AlphaId, palmWallAlpha * (0.85f + 0.3f * breath));
        s_previewBlock.SetFloat(PulseId, 2f);
        s_previewBlock.SetFloat(PullId, 0f);
        s_palmRenderer.SetPropertyBlock(s_previewBlock);
    }

    // ── 押している間の予兆 ─────────────────────────

    static GameObject s_preview;
    static MeshRenderer s_previewRenderer;
    static MaterialPropertyBlock s_previewBlock;
    static readonly int TilingId = Shader.PropertyToID("_Tiling");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int PulseId = Shader.PropertyToID("_Pulse");
    static readonly int PullId = Shader.PropertyToID("_Pull");

    // ホイールで決めた水平距離（m）。-1 なら照準の距離のまま。長押しごとに戻す。
    static float s_scrollDistance = -1f;
    static float s_lastFlatDistance = -1f;
    static float s_lastPreviewAt = -999f;

    /// <summary>
    /// 構えている間、マウスホイールで置く距離を変える（奥へ回すと遠く、手前で近く）。
    /// パッドには割り当てない（パッドは照準の距離のまま）。
    /// </summary>
    void TickScrollDistance()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null)
            return;
        float y = mouse.scroll.ReadValue().y;
        if (Mathf.Abs(y) < 0.01f)
            return;
        if (s_scrollDistance < 0f)
            s_scrollDistance = s_lastFlatDistance > 0f ? s_lastFlatDistance : (minDistance + maxDistance) * 0.5f;
        s_scrollDistance = Mathf.Clamp(s_scrollDistance + Mathf.Sign(y) * scrollStep, minDistance, maxDistance);
    }

    public void UpdateHoldPreview(in PlayerAimPreviewContext context)
    {
        // 前の長押しから間が空いていたら、新しい構え。ホイールの距離を戻す。
        if (Time.unscaledTime - s_lastPreviewAt > 0.35f)
            s_scrollDistance = -1f;
        s_lastPreviewAt = Time.unscaledTime;
        TickScrollDistance();

        if (!TryResolvePlacement(context.casterTransform, context.aimCamera, context.ResolveFallbackDirection(), out Vector3 point, out Quaternion rotation, out _))
        {
            HideHoldPreview();
            return;
        }

        if (s_preview == null)
            BuildPreview();
        if (s_preview == null)
            return;

        if (!s_preview.activeSelf)
            s_preview.SetActive(true);
        UpdatePalmPreview(context.casterTransform, rotation);

        // 本物と同じ足元原点・同じ大きさ。板は中心が原点なので高さの半分だけ上げる。
        s_preview.transform.SetPositionAndRotation(point + rotation * new Vector3(0f, wallSize.y * 0.5f, 0f), rotation);
        s_preview.transform.localScale = new Vector3(wallSize.x, wallSize.y, 1f);

        float breath = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f);
        s_previewRenderer.GetPropertyBlock(s_previewBlock);
        s_previewBlock.SetVector(TilingId, new Vector4(wallSize.x, wallSize.y, 0f, 0f));
        s_previewBlock.SetFloat(AlphaId, previewAlpha * (0.75f + 0.5f * breath));
        s_previewBlock.SetFloat(PulseId, 1.4f);
        s_previewBlock.SetFloat(PullId, 0f);
        s_previewRenderer.SetPropertyBlock(s_previewBlock);
    }

    public void HideHoldPreview()
    {
        if (s_preview != null && s_preview.activeSelf)
            s_preview.SetActive(false);
        if (s_palmPreview != null && s_palmPreview.activeSelf)
            s_palmPreview.SetActive(false);
    }

    void BuildPreview()
    {
        Material material = previewMaterial;
        if (material == null)
            return;

        s_preview = new GameObject("MagicWallPreview");
        var filter = s_preview.AddComponent<MeshFilter>();
        filter.sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        s_previewRenderer = s_preview.AddComponent<MeshRenderer>();
        s_previewRenderer.sharedMaterial = material;
        s_previewRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        s_previewRenderer.receiveShadows = false;
        s_previewBlock = new MaterialPropertyBlock();
        s_preview.SetActive(false);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetPreviewStatics()
    {
        s_preview = null;
        s_previewRenderer = null;
        s_palmPreview = null;
        s_palmRenderer = null;
        s_previewBlock = null;
        s_scrollDistance = -1f;
        s_lastFlatDistance = -1f;
        s_lastPreviewAt = -999f;
    }

    public bool TryBuildAimPreview(in PlayerAimPreviewContext context, out PlayerSkillAimPreview preview)
    {
        preview = default;
        if (!TryResolvePlacement(context.casterTransform, context.aimCamera, context.ResolveFallbackDirection(), out Vector3 point, out Quaternion rot, out _))
            return false;
        // 予兆の線は壁の真ん中へ（空中に浮かせたときも狙った所に向く）。
        point += rot * new Vector3(0f, wallSize.y * 0.5f, 0f);

        Vector3 muzzle = context.casterTransform != null ? context.casterTransform.position + Vector3.up * 1.2f : point;
        Vector3 toPoint = point - muzzle;
        preview = new PlayerSkillAimPreview(
            PlayerSkillAimPreviewKind.Straight,
            muzzle,
            point,
            toPoint.sqrMagnitude > 1e-6f ? toPoint.normalized * 30f : Vector3.forward,
            0f,
            Mathf.Max(0.05f, toPoint.magnitude / 30f),
            wallSize.x * 0.5f);
        return true;
    }

    /// <summary>
    /// 置く位置（壁の下端の中心）と向き。照準の先の 3D の点を壁の真ん中にする。
    /// 床が近ければ床に下ろして立て、遠ければ空中に浮かせる（floorGap = 下端と床の隙間）。
    /// <b>向きは常に縦。</b>自分の方へ左右に向けるだけで、前後・左右に傾けない ―― 傾けると坂になって登れてしまう（2026-10-15 自分）。
    /// </summary>
    bool TryResolvePlacement(Transform caster, Camera aimCamera, Vector3 fallbackDirection, out Vector3 point, out Quaternion rotation, out float floorGap)
    {
        point = default;
        rotation = Quaternion.identity;
        floorGap = 0f;
        if (caster == null)
            return false;

        Vector3 origin = caster.position;
        Vector3 eye = origin + Vector3.up * 1.2f;
        Camera camera = PlayerAimUtility.ResolveAimCamera(aimCamera);
        Vector3 aimPoint;
        if (camera != null)
        {
            Ray ray = camera.ScreenPointToRay(PlayerAimUtility.ResolveAimScreenPoint());
            aimPoint = PlayerAimUtility.ResolveRayWorldPoint(ray, caster, 60f, Physics.DefaultRaycastLayers);
        }
        else
        {
            Vector3 f = fallbackDirection.sqrMagnitude > 1e-6f ? fallbackDirection : caster.forward;
            aimPoint = eye + f.normalized * maxDistance;
        }

        // 左右の向き（自分 → 置き場所）。真上・真下を狙っても前へ置く。
        Vector3 flat = aimPoint - origin;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-4f)
        {
            flat = caster.forward;
            flat.y = 0f;
        }
        Vector3 dir = flat.normalized;

        // 照準の向き（3D）。空中に置かないなら水平に寝かせる。
        Vector3 toAim = aimPoint - eye;
        if (!allowAirPlacement || toAim.sqrMagnitude < 1e-4f)
            toAim = dir * Mathf.Max(minDistance, flat.magnitude);
        float flatLen = new Vector2(toAim.x, toAim.z).magnitude;
        float distance3 = toAim.magnitude;

        // 水平距離を [min, max] に収める（上を向いても足元に立たない・遠すぎない）。
        // ホイールで距離を決めていれば、そちらを使う（高さは照準の角度のまま伸び縮みする）。
        float flatTarget = s_scrollDistance > 0f
            ? Mathf.Clamp(s_scrollDistance, minDistance, maxDistance)
            : Mathf.Clamp(flatLen, minDistance, maxDistance);
        float scale = flatLen > 1e-3f ? flatTarget / flatLen : 1f;
        Vector3 center = eye + new Vector3(dir.x * flatTarget, toAim.y * scale, dir.z * flatTarget);
        if (s_scrollDistance <= 0f && distance3 > maxDistance)
            center = eye + (center - eye).normalized * maxDistance;
        // 下を狙ったまま遠くへ伸ばしても、床より下へは潜らせない。
        center.y = Mathf.Max(center.y, origin.y);
        s_lastFlatDistance = flatTarget;

        // 自分と置き場所の間に壁があれば、その手前で止める（壁の向こうへ立てない）。
        Vector3 toCenter = center - eye;
        float reach = toCenter.magnitude;
        if (reach > 1e-3f && Physics.SphereCast(eye, 0.3f, toCenter / reach, out RaycastHit block, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && CombatLineOfSightUtility.IsEnvironmentOccluder(block.collider))
        {
            center = eye + toCenter / reach * Mathf.Max(minDistance * 0.6f, block.distance - 0.4f);
        }

        float half = wallSize.y * 0.5f;
        Vector3 bottom = center - Vector3.up * half;

        // 床: 下端の近くに床があれば床へ下ろす。無ければ浮かせたまま（上限の高さまで）。
        if (Physics.Raycast(center + Vector3.up * 0.1f, Vector3.down, out RaycastHit floor, half + maxAirHeight + floorSearchDepth, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && CombatLineOfSightUtility.IsEnvironmentOccluder(floor.collider))
        {
            float gap = bottom.y - floor.point.y;
            if (gap <= groundSnapGap)
                bottom.y = floor.point.y;
            else if (gap > maxAirHeight)
                bottom.y = floor.point.y + maxAirHeight;
            floorGap = Mathf.Max(0f, bottom.y - floor.point.y);
        }
        else if (!Physics.Raycast(center, Vector3.down, out _, half + floorSearchDepth, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            // 足元が奈落: 自分の床の高さに立てる。
            bottom.y = origin.y;
        }

        // 天井: 上端が天井にめり込むなら下げる（床より下へは下げない）。
        if (Physics.Raycast(bottom + Vector3.up * 0.1f, Vector3.up, out RaycastHit ceiling, wallSize.y + 1f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && CombatLineOfSightUtility.IsEnvironmentOccluder(ceiling.collider))
        {
            float over = (bottom.y + wallSize.y) - (ceiling.point.y - 0.05f);
            if (over > 0f)
            {
                float lowered = Mathf.Min(over, floorGap);
                bottom.y -= lowered;
                floorGap -= lowered;
            }
        }

        point = bottom;
        // 壁の正面（+Z）を自分の方へ向ける。縦の軸でだけ回す。
        rotation = Quaternion.LookRotation(-dir, Vector3.up);
        return true;
    }
}
