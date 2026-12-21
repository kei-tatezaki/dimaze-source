using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 静寂の番人の魔法（2026-10-19）。
/// 魔法壁でプレイヤーの左右と背中を囲んで足止めし、その間に火球を溜めて撃つ。
///
/// 壁はダンジョンの魔法壁と同じ（魔法陣つき）なので、ドレインホールで魔法陣を吸えば割れて技「魔法壁」が手に入る。
/// 剣で 4 回叩いても割れる。火球も吸える（奪える）。＝「吸う理由」を番人戦に作るための魔法。
///
/// SilentWarden.useSpells が付ける。OFF なら前のまま（剣だけ）。
/// </summary>
public sealed class WardenSpellcaster : MonoBehaviour
{
    [Header("いつ使うか")]
    [Tooltip("この距離の間にプレイヤーがいて、見えているときだけ使う。")]
    public Vector2 castRange = new(4.5f, 13f);
    [Tooltip("戦い始めてから最初に使うまでの秒数。")]
    public float firstCastDelay = 4f;
    public float cooldownSeconds = 14f;

    [Header("檻（魔法壁）")]
    public bool useCage = true;
    public Vector2 wallSize = new(3.4f, 2.6f);
    [Tooltip("プレイヤーから壁までの距離。")]
    public float cageRadius = 2.0f;
    [Tooltip("手を掲げてから壁が立つまで（この間、立つ場所に薄い壁が脈打つ＝予兆。ここで出れば囲まれない）。")]
    public float cageWindupSeconds = 1.0f;
    [Range(0.02f, 1f)] public float previewAlpha = 0.28f;
    public float castSfxVolume = 0.8f;
    [Tooltip("壁が残る秒数（吸う・割るが無ければ、この後に崩れて消える）。")]
    public float cageSeconds = 7f;
    [Tooltip("番人の側（正面）も塞ぐか。OFF: 番人の側だけ開いている＝火球の通り道。")]
    public bool closeFront;

    [Header("溜め火球")]
    public bool useFireball = true;
    [Tooltip("壁が立ってから溜め始めるまで。")]
    public float fireballDelaySeconds = 0.25f;
    [Tooltip("檻を立てたあと、この距離になるまで後ろへ跳んでから溜める（吸う・割る暇を作る）。0 で跳ばない。")]
    public float retreatToDistance = 6.5f;
    [Min(0)] public int maxRetreatSteps = 2;

    BanjaCombatAI _ai;
    MagicWall _wallPrefab;
    Material _previewMaterial;
    AudioClip _castSfx;
    readonly List<GameObject> _ghosts = new();
    static readonly int TilingId = Shader.PropertyToID("_Tiling");
    static readonly int AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int PulseId = Shader.PropertyToID("_Pulse");
    static readonly int PullId = Shader.PropertyToID("_Pull");
    WizardAttackBase _fire;
    WizardAttackContext _ctx;
    float _nextCast = -1f;
    bool _running;
    readonly List<MagicWall> _walls = new();

    public bool IsBusy => _running;

    public void SetTelegraph(Material previewMaterial, AudioClip castSfx)
    {
        _previewMaterial = previewMaterial;
        _castSfx = castSfx;
    }

    public void Init(MagicWall wallPrefab, GameObject fireModulePrefab, PlayerSkillDefinition fireSkill)
    {
        _ai = GetComponent<BanjaCombatAI>();
        _wallPrefab = wallPrefab;
        if (fireModulePrefab != null && _fire == null)
        {
            GameObject m = Instantiate(fireModulePrefab, transform);
            m.transform.localPosition = Vector3.zero;
            m.transform.localRotation = Quaternion.identity;
            _fire = m.GetComponentInChildren<WizardAttackBase>(true);
        }
        _ctx = new WizardAttackContext
        {
            Self = transform,
            Agent = GetComponent<NavMeshAgent>(),
            Health = GetComponent<Health>(),
            Vitality = GetComponent<EnemyCombatVitality>(),
            Animator = GetComponentInChildren<Animator>(),
            CastOrigin = MagicCastAnchor.EnsureAnchor(transform),
            AngularSpeed = 540f,
        };
        if (_fire != null && fireSkill != null)
            EnemySkillRewardOnDeath.FindOn(transform)?.RegisterStealSkill(_fire.AttackId, fireSkill);
    }

    /// <summary>戦っている間、毎フレーム呼ぶ。</summary>
    public void Tick(Transform player)
    {
        if (_running || player == null || _ai == null) return;
        if (_nextCast < 0f) { _nextCast = Time.time + firstCastDelay; return; }
        if (Time.time < _nextCast) return;
        if (!useCage && !useFireball) return;
        if (!_ai.IsNeutral && !_ai.IsInRecoverWindow) return;
        if (_ctx.IsInterrupted) return;

        float dist = Vector3.Distance(player.position, transform.position);
        if (dist < castRange.x || dist > castRange.y) return;
        Vector3 eye = transform.position + Vector3.up * 1.6f;
        if (!CombatLineOfSightUtility.HasClearLineOfSight(eye, player.position + Vector3.up * 1.0f, transform, player, ~0, true))
            return;

        StartCoroutine(CoCast(player));
    }

    IEnumerator CoCast(Transform player)
    {
        _running = true;
        _ai.PauseCombat(30f, false, false);
        _ctx.StopForAttack();
        try
        {
            if (useCage && _wallPrefab != null)
            {
                Animator an = _ctx.Animator;
                if (an != null && HasTrigger(an, "Skill")) an.SetTrigger("Skill");
                if (_castSfx != null)
                    CombatOneShotAudio.PlayAtPoint(_castSfx, transform.position + Vector3.up * 1.5f, castSfxVolume, 0.8f, 0.86f);
                // 立つ場所は詠唱の頭で決める。予兆の間に出れば囲まれない（逃げ道）
                List<(Vector3 pos, Quaternion rot)> spots = ResolveCageSpots(player);
                BuildGhosts(spots);
                float t = 0f;
                while (t < cageWindupSeconds)
                {
                    if (_ctx.IsInterrupted || player == null) { ClearGhosts(); yield break; }
                    _ctx.FaceTarget(player.position);
                    t += Time.deltaTime;
                    TickGhosts(t / Mathf.Max(0.01f, cageWindupSeconds));
                    yield return null;
                }
                ClearGhosts();
                RaiseCage(spots);
                Debug.Log($"[WardenSpellcaster] {name}: 魔法壁の檻（{_walls.Count} 枚）", this);
                t = 0f;
                while (t < fireballDelaySeconds) { t += Time.deltaTime; yield return null; }
            }

            // 後ろへ跳んで距離を取る（近いままだと、壁が立ってから火球まで対応する暇がない）
            EnemyStepDodge step = GetComponent<EnemyStepDodge>();
            for (int i = 0; step != null && i < maxRetreatSteps && retreatToDistance > 0f && player != null; i++)
            {
                if (Vector3.Distance(player.position, transform.position) >= retreatToDistance) break;
                _ctx.FaceTargetImmediate(player.position);
                // 番人は自分では避けない（ステップの部品は切ってある）。この跳びの間だけ入れる。
                bool wasEnabled = step.enabled;
                step.enabled = true;
                bool stepped = step.ForceStep(EnemyStepDodge.StepDirection.Back);
                if (stepped)
                {
                    yield return null;
                    float guard = 0f;
                    while (step.IsStepping && guard < 1.5f) { guard += Time.deltaTime; yield return null; }
                }
                step.enabled = wasEnabled;
                _ctx.StopForAttack();
                if (!stepped) break;
            }

            if (useFireball && _fire != null && !_ctx.IsInterrupted && player != null)
            {
                EnemySkillRewardOnDeath reward = EnemySkillRewardOnDeath.FindOn(transform);
                reward?.BeginAttack(_fire.AttackId);
                try { yield return _fire.Execute(_ctx, player); }
                finally { reward?.EndAttack(_fire.AttackId); }
                if (_fire.RecoverySeconds > 0f) yield return new WaitForSeconds(_fire.RecoverySeconds);
            }
        }
        finally
        {
            _ai.ResumeCombat();
            _running = false;
            _nextCast = Time.time + cooldownSeconds;
        }
    }

    void BuildGhosts(List<(Vector3 pos, Quaternion rot)> spots)
    {
        ClearGhosts();
        if (_previewMaterial == null || SpellEaterMinimalRules.NoMagicWalls) return;   // 魔法壁を出さないので予兆の壁も出さない
        foreach (var s in spots)
        {
            var g = new GameObject("WardenCageGhost");
            g.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var r = g.AddComponent<MeshRenderer>();
            r.sharedMaterial = _previewMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            g.transform.SetPositionAndRotation(s.pos + s.rot * new Vector3(0f, wallSize.y * 0.5f, 0f), s.rot);
            g.transform.localScale = new Vector3(wallSize.x, wallSize.y, 1f);
            _ghosts.Add(g);
        }
    }

    MaterialPropertyBlock _mpb;   // フィールド初期化子で作ると Unity が例外を出す

    /// <summary>u: 0→1。終わりに近いほど速く・濃く脈打ち、下から伸びる。</summary>
    void TickGhosts(float u)
    {
        float hz = Mathf.Lerp(3f, 14f, u * u);
        float beat = 0.5f + 0.5f * Mathf.Sin(Time.time * hz * Mathf.PI * 2f);
        float alpha = previewAlpha * Mathf.Lerp(0.6f, 1.6f, u) * (0.55f + 0.45f * beat);
        float rise = Mathf.Lerp(0.35f, 1f, Mathf.SmoothStep(0f, 1f, u));
        _mpb ??= new MaterialPropertyBlock();
        foreach (GameObject g in _ghosts)
        {
            if (g == null) continue;
            Vector3 baseAt = g.transform.position - g.transform.up * (g.transform.localScale.y * 0.5f);
            float h = wallSize.y * rise;
            g.transform.localScale = new Vector3(wallSize.x, h, 1f);
            g.transform.position = baseAt + g.transform.up * (h * 0.5f);
            var r = g.GetComponent<MeshRenderer>();
            r.GetPropertyBlock(_mpb);
            _mpb.SetVector(TilingId, new Vector4(wallSize.x, h, 0f, 0f));
            _mpb.SetFloat(AlphaId, alpha);
            _mpb.SetFloat(PulseId, Mathf.Lerp(1f, 2.4f, u));
            _mpb.SetFloat(PullId, 0f);
            r.SetPropertyBlock(_mpb);
        }
    }

    void ClearGhosts()
    {
        foreach (GameObject g in _ghosts) if (g != null) Destroy(g);
        _ghosts.Clear();
    }

    void RaiseCage(List<(Vector3 pos, Quaternion rot)> spots)
    {
        if (SpellEaterMinimalRules.NoMagicWalls) return;   // 2026-11-14 魔法壁を出さない
        foreach (var s in spots)
        {
            MagicWall w = Instantiate(_wallPrefab, s.pos, s.rot);
            w.name = "WardenCageWall";
            w.ConfigureAsDungeonWall(wallSize);
            _walls.Add(w);
            StartCoroutine(CoDissolveLater(w, cageSeconds));
        }
    }

    List<(Vector3 pos, Quaternion rot)> ResolveCageSpots(Transform player)
    {
        var list = new List<(Vector3, Quaternion)>();
        Vector3 p = player.position;
        Vector3 toWarden = transform.position - p; toWarden.y = 0f;
        if (toWarden.sqrMagnitude < 0.01f) toWarden = -player.forward;
        toWarden.Normalize();
        float[] angles = closeFront ? new[] { 0f, 90f, 180f, 270f } : new[] { 90f, 180f, 270f };
        foreach (float a in angles)
        {
            Vector3 dir = Quaternion.Euler(0f, a, 0f) * toWarden;
            Vector3 pos = p + dir * cageRadius;
            // 床の高さ合わせ。番人の NavMesh（エージェントの種類が既定と違う）で探し、無ければ下へ線を飛ばす。
            NavMeshAgent ag = _ctx.Agent;
            var filter = new NavMeshQueryFilter { agentTypeID = ag != null ? ag.agentTypeID : 0, areaMask = NavMesh.AllAreas };
            if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 1.2f, filter)) pos = hit.position;
            else if (Physics.Raycast(pos + Vector3.up * 1.5f, Vector3.down, out RaycastHit gr, 4f, ~0, QueryTriggerInteraction.Ignore)) pos = gr.point;
            else continue;
            Quaternion rot = Quaternion.LookRotation(-dir, Vector3.up);   // 正面（魔法陣）がプレイヤーの方
            // 壁に埋まる所には立てない
            Vector3 half = new(wallSize.x * 0.4f, wallSize.y * 0.4f, 0.15f);
            if (Physics.CheckBox(pos + Vector3.up * (wallSize.y * 0.5f + 0.1f), half, rot, ~0, QueryTriggerInteraction.Ignore)
                && HitsStaticGeometry(pos + Vector3.up * (wallSize.y * 0.5f + 0.1f), half, rot, player))
                continue;
            list.Add((pos, rot));
        }
        return list;
    }

    bool HitsStaticGeometry(Vector3 center, Vector3 half, Quaternion rot, Transform player)
    {
        foreach (Collider c in Physics.OverlapBox(center, half, rot, ~0, QueryTriggerInteraction.Ignore))
        {
            if (c == null) continue;
            if (c.transform.IsChildOf(player) || c.transform.IsChildOf(transform)) continue;
            if (c.attachedRigidbody != null && !c.attachedRigidbody.isKinematic) continue;
            if (c.GetComponentInParent<NavMeshAgent>() != null) continue;
            return true;
        }
        return false;
    }

    IEnumerator CoDissolveLater(MagicWall w, float seconds)
    {
        yield return new WaitForSeconds(seconds);
        if (w != null && w.IsSolid) w.BeginDissolve();
        _walls.Remove(w);
    }

    void OnDestroy()
    {
        ClearGhosts();
        foreach (MagicWall w in _walls)
            if (w != null && w.IsSolid) w.BeginDissolve();
        _walls.Clear();
    }

    static bool HasTrigger(Animator an, string n)
    {
        foreach (var p in an.parameters)
            if (p.type == AnimatorControllerParameterType.Trigger && p.name == n) return true;
        return false;
    }
}
