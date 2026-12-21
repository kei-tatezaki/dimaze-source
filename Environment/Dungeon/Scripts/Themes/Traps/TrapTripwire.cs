using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 糸（トリップワイヤー）（2026-10-18・3 層）。
/// 足首の高さに張った細い光の糸。誰か（プレイヤー・地面を歩く敵）が触れて切れると、
/// つながった陣へ赤い稲妻が走って起動する。<see cref="rearmSeconds"/> 秒たつと張り直る。
/// 設計: design/3層_魔法仕掛けの層_罠と敵の配分.md
/// </summary>
[DisallowMultipleComponent]
public sealed class TrapTripwire : MonoBehaviour
{
    [SerializeField] Vector3 localA = new Vector3(-2f, 0.25f, 0f);
    [SerializeField] Vector3 localB = new Vector3(2f, 0.25f, 0f);
    [SerializeField, Min(0.1f)] float touchRadius = 0.35f;
    [SerializeField, Min(0.2f)] float touchHeight = 0.7f;
    [SerializeField, Min(1f)] float rearmSeconds = 6f;
    [SerializeField] Color threadColor = new Color(2.2f, 1.4f, 0.5f, 0.9f);
    [SerializeField] AudioClip snapClip;
    [SerializeField, Range(0f, 1f)] float volume = 0.8f;
    [SerializeField, Min(5f)] float wakeDistance = 30f;

    readonly List<ISwitchableSigil> _links = new List<ISwitchableSigil>();
    LineRenderer _thread;
    Material _mat;
    float _rearmAt = -1f;
    float _nextEnemyCheck;
    AudioSource _audio;
    static readonly Collider[] s_overlap = new Collider[24];

    Vector3 A => transform.TransformPoint(localA);
    Vector3 B => transform.TransformPoint(localB);
    public bool IsArmed => _rearmAt < 0f;

    public void SetSound(AudioClip clip) => snapClip = clip;

    /// <summary>両端（世界座標）とつながる陣を設定する。</summary>
    public void Configure(Vector3 worldA, Vector3 worldB, IEnumerable<ISwitchableSigil> links)
    {
        localA = transform.InverseTransformPoint(worldA);
        localB = transform.InverseTransformPoint(worldB);
        _links.Clear();
        if (links != null) _links.AddRange(links);
        Rebuild();
    }

    void Awake()
    {
        _audio = gameObject.AddComponent<AudioSource>();
        _audio.playOnAwake = false;
        _audio.spatialBlend = 1f;
        _audio.maxDistance = 25f;
        _audio.rolloffMode = AudioRolloffMode.Linear;
        _mat = TrapRefs.MakeAdditiveMaterial(threadColor);
        var go = new GameObject("Thread");
        go.transform.SetParent(transform, false);
        _thread = go.AddComponent<LineRenderer>();
        _thread.useWorldSpace = true;
        _thread.widthMultiplier = 0.022f;
        _thread.sharedMaterial = _mat;
        _thread.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Rebuild();
    }

    void Rebuild()
    {
        if (_thread == null) return;
        _thread.positionCount = 2;
        _thread.SetPosition(0, A);
        _thread.SetPosition(1, B);
        BuildPost("PostA", A);
        BuildPost("PostB", B);
    }

    void BuildPost(string n, Vector3 top)
    {
        Transform old = transform.Find(n);
        if (old != null) Destroy(old.gameObject);
        var p = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        p.name = n;
        Destroy(p.GetComponent<Collider>());
        p.transform.SetParent(transform, true);
        float floorY = transform.position.y;
        float h = Mathf.Max(0.1f, top.y - floorY + 0.04f);
        p.transform.position = new Vector3(top.x, floorY + h * 0.5f, top.z);
        p.transform.rotation = Quaternion.identity;
        p.transform.localScale = new Vector3(0.06f, h * 0.5f, 0.06f);
        var r = p.GetComponent<Renderer>();
        r.sharedMaterial = TrapRefs.MakeAdditiveMaterial(threadColor * 0.6f);
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    void Update()
    {
        if (!IsArmed)
        {
            if (Time.time >= _rearmAt)
            {
                _rearmAt = -1f;
                _thread.enabled = true;
            }
            return;
        }
        if (!TrapRefs.TryPlayer(out Transform player, out Health hp)) return;
        if ((player.position - transform.position).sqrMagnitude > wakeDistance * wakeDistance) return;

        _mat.SetColor("_BaseColor", threadColor * (0.75f + 0.25f * Mathf.Sin(Time.time * 3.1f)));

        if (Touches(player.position)) { Snap("player"); return; }
        if (Time.time < _nextEnemyCheck) return;
        _nextEnemyCheck = Time.time + 0.15f;
        Vector3 mid = (A + B) * 0.5f;
        int n = Physics.OverlapSphereNonAlloc(mid, Vector3.Distance(A, B) * 0.5f + 0.6f, s_overlap, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            Health eh = s_overlap[i].GetComponentInParent<Health>();
            if (TrapRefs.IsEnemy(eh) && !eh.IsDead && eh.GetComponent<BeholderWatcherAI>() == null && Touches(eh.transform.position))
            {
                Snap("enemy");
                return;
            }
        }
    }

    bool Touches(Vector3 feet)
    {
        Vector3 a = A, b = B;
        if (feet.y > Mathf.Max(a.y, b.y) + 0.1f || feet.y < Mathf.Min(a.y, b.y) - touchHeight) return false;
        Vector3 fa = new Vector3(a.x, 0f, a.z), fb = new Vector3(b.x, 0f, b.z), fp = new Vector3(feet.x, 0f, feet.z);
        return MagicImpactSignal.DistancePointSegment(fp, fa, fb) <= touchRadius;
    }

    void Snap(string who)
    {
        _rearmAt = Time.time + rearmSeconds;
        _thread.enabled = false;
        if (snapClip != null) _audio.PlayOneShot(snapClip, volume);
        Debug.Log("[Tripwire] 糸が切れた (" + who + "): " + name, this);
        Vector3 from = (A + B) * 0.5f;
        RedLightningBolt.Spawn(A, B, 0.25f, 0.05f, 1, 0f, null, false);
        for (int i = 0; i < _links.Count; i++)
        {
            ISwitchableSigil s = _links[i];
            if (s == null || (s as Object) == null) continue;
            Vector3 to = s.SigilCenter + s.SigilNormal * 0.1f;
            ISwitchableSigil target = s;
            RedLightningBolt.Spawn(from, to, 0.35f, 0.07f, 1, Vector3.Distance(from, to) * 0.035f, null, true, () =>
            {
                if (target != null && (target as Object) != null) target.ActivateBySignal();
            });
        }
    }
}
