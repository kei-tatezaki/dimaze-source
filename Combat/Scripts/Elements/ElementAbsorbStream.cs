using UnityEngine;

/// <summary>
/// 砕けた鉱石から、属性の光の粒がプレイヤーへ吸い込まれる演出。
/// 効果（バフ）は鉱石が壊れた瞬間にもう付いている ―― これは「どこから来たか」「身にまとった」を見せるだけ。
/// <para>
/// 2026-10-12 太郎「もっとまとわりつく感じで入手エフェクト」: 粒は胸へ一直線に入らず、体に近づいたら
/// 体の周りをらせん状に巻きつきながら（尾を引いて帯になる）上下から胸へ寄っていき、最後に一斉に吸い込まれて弾ける。
/// 巻きついている間、雷は粒どうしの間に小さな稲妻が走る。
/// </para>
/// 流れ: 散る（0.16 秒）→ 体へ飛ぶ → 体に着いた粒から巻きつく（0.9 秒）→ 全部巻き終わったら胸で弾ける。
/// </summary>
public sealed class ElementAbsorbStream : MonoBehaviour
{
    const int Count = 32;
    const float ScatterTime = 0.16f;
    const float WrapTime = 1.1f;
    const float CatchRadius = 0.95f;   // 体の軸からこの距離に入ったら巻きつき始める

    Transform _target;
    ElementKind _kind;
    ElementCatalog.Entry _entry;
    ParticleSystem _ps;
    ParticleSystem.Particle[] _buf;
    float _age;
    bool _arrived;
    float _nextCrackle;
    bool _auraStarted;

    // 粒ごとの状態（粒は最後まで消さないので、並び順は変わらない）
    readonly bool[] _wrapping = new bool[Count];
    readonly float[] _wrapT = new float[Count];
    readonly float[] _phase = new float[Count];
    readonly float[] _h0 = new float[Count];
    readonly float[] _spin = new float[Count];

    public static void Spawn(Vector3 from, Transform player, ElementCatalog.Entry entry)
    {
        if (player == null || entry == null)
            return;

        var go = new GameObject("ElementAbsorb_" + entry.kind);
        go.transform.position = from;
        var stream = go.AddComponent<ElementAbsorbStream>();
        stream.Init(player, entry);
    }

    void Init(Transform player, ElementCatalog.Entry entry)
    {
        _target = player;
        _entry = entry;
        _kind = entry.kind;

        ElementFx.Recipe r = ElementFx.Defaults;
        r.rate = 0f;
        r.life = new Vector2(4f, 4f);
        r.speed = new Vector2(2.5f, 4.5f);
        r.size = new Vector2(0.09f, 0.15f);
        r.colorA = entry.color;
        r.colorB = entry.accentColor;
        r.radius = 0.25f;
        r.fadeIn = 0.01f;
        r.fadeOut = 0.01f;
        r.max = Count;
        _ps = ElementFx.Build("Orbs", transform, Vector3.zero, r);
        _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = _ps.main;
        main.loop = false;
        main.duration = 0.1f;

        // 尾を長めにして、巻きつく粒が体の周りに帯を描くようにする
        var trails = _ps.trails;
        trails.enabled = true;
        trails.ratio = 1f;
        trails.lifetime = new ParticleSystem.MinMaxCurve(0.42f);
        trails.minVertexDistance = 0.03f;
        trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
        trails.inheritParticleColor = true;
        trails.dieWithParticles = true;
        var renderer = _ps.GetComponent<ParticleSystemRenderer>();
        renderer.trailMaterial = ElementCatalog.Instance.particleAdditive;

        for (int i = 0; i < Count; i++)
        {
            _h0[i] = Mathf.Lerp(0.1f, 1.8f, (i + Random.value) / Count);
            _spin[i] = Random.Range(1.3f, 2.1f) * (Random.value < 0.5f ? 1f : -1f) * (Random.value < 0.8f ? 1f : -1f);
        }

        _ps.Play(true);
        _ps.Emit(Count);
        _buf = new ParticleSystem.Particle[Count];
    }

    void LateUpdate()
    {
        if (_ps == null)
        {
            Destroy(gameObject);
            return;
        }

        float dt = Time.deltaTime;
        _age += dt;

        Vector3 feet = _target != null ? _target.position : transform.position;
        Vector3 chest = _target != null ? ElementBodyAnchors.ChestPosition(_target) : transform.position;
        float chestH = chest.y - feet.y;
        int n = _ps.GetParticles(_buf);
        int done = 0;

        for (int i = 0; i < n && i < Count; i++)
        {
            ParticleSystem.Particle p = _buf[i];

            if (_age <= ScatterTime)
            {
                // 最初の一瞬は外へ散る。すぐ吸い込むと「砕けた」が見えない。
                p.velocity *= 1f - Mathf.Clamp01(dt * 3f);
            }
            else if (!_wrapping[i])
            {
                // 体へ飛ぶ（狙いは体の軸の、その粒の高さ）
                Vector3 aim = feet + Vector3.up * _h0[i];
                Vector3 to = aim - p.position;
                Vector3 flat = p.position - feet; flat.y = 0f;
                if (flat.magnitude < CatchRadius || to.magnitude < 0.3f)
                {
                    // 最初の粒が体に着いたら、属性の斬撃が体の周りを巻く（2026-10-12）
                    if (!_auraStarted)
                    {
                        _auraStarted = true;
                        ElementSlashFx fx = _target != null ? _target.GetComponentInChildren<ElementSlashFx>() : null;
                        if (fx == null) fx = ElementSlashFx.Instance;
                        if (fx != null) fx.SpawnAura(_kind);
                    }
                    _wrapping[i] = true;
                    _wrapT[i] = 0f;
                    _phase[i] = Mathf.Atan2(flat.z, flat.x);
                    // 高さは粒ごとに足元〜頭へ散らしてある（_h0）。体の全体に巻きつくように
                }
                else
                {
                    float k = Mathf.Clamp01((_age - ScatterTime) * 2f);
                    float speed = Mathf.Lerp(7f, 15f, k);
                    float steer = Mathf.Lerp(5f, 14f, k);
                    p.velocity = Vector3.Lerp(p.velocity, to.normalized * speed, 1f - Mathf.Exp(-steer * dt));
                }
            }

            if (_wrapping[i])
            {
                // 体の周りをらせん状に巻きつきながら、高さは胸へ、半径は細く
                _wrapT[i] += dt;
                float w = Mathf.Clamp01(_wrapT[i] / WrapTime);
                float e = w * w * (3f - 2f * w);
                float ang = _phase[i] + _wrapT[i] * Mathf.PI * 2f * _spin[i];
                float radius = Mathf.Lerp(0.62f, 0.1f, e);
                float h = Mathf.Lerp(_h0[i], chestH, e);
                Vector3 want = feet + Vector3.up * h + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * radius;
                p.position = Vector3.Lerp(p.position, want, 1f - Mathf.Exp(-22f * dt));
                p.velocity = Vector3.zero;
                // 巻き終わりに向けて少し大きく明るく
                p.startSize = Mathf.Lerp(p.startSize, 0.13f + 0.05f * e, dt * 4f);
                if (w >= 1f) done++;
            }

            _buf[i] = p;
        }

        // 雷: 巻きついている粒どうしの間に小さな稲妻
        if (_kind == ElementKind.Thunder && Time.time >= _nextCrackle)
        {
            _nextCrackle = Time.time + 0.07f;
            int a = Random.Range(0, n), b = Random.Range(0, n);
            if (a < Count && b < Count && a != b && _wrapping[a] && _wrapping[b])
            {
                float d = Vector3.Distance(_buf[a].position, _buf[b].position);
                if (d > 0.15f && d < 0.9f)
                    ElementLightning.SpawnBoltTinted(_buf[a].position, _buf[b].position, 0.025f, 0.1f, 0.05f,
                        new Color(0.55f, 0.7f, 1f, 0.9f), new Color(1f, 0.95f, 0.8f, 1f));
            }
        }

        bool allDone = done >= Mathf.Min(n, Count) && n > 0;
        if (allDone || _age > 3.2f)
        {
            for (int i = 0; i < n; i++) _buf[i].remainingLifetime = 0f;
            _ps.SetParticles(_buf, n);
            OnArrive(chest);
            Destroy(gameObject, 0.4f);
            enabled = false;
            return;
        }

        _ps.SetParticles(_buf, n);
    }

    void OnArrive(Vector3 at)
    {
        if (_arrived)
            return;
        _arrived = true;

        // 身にまとった瞬間: 胸で弾けて、足元に光の輪
        ElementHitVfx.SpawnElementBurst(_kind, at, 1f);
        if (_target != null)
            ElementShockRing.Spawn(_target.position + Vector3.up * 0.04f, _entry.glowColor, 1.4f, 0.35f);
        if (_entry.gainClip != null)
            CombatOneShotAudio.PlayAtPoint(_entry.gainClip, at, _entry.gainVolume, 0.97f, 1.03f);

        ElementCatalog cat = ElementCatalog.Instance;
        if (cat.absorbClips != null && cat.absorbClips.Length > 0)
        {
            AudioClip c = cat.absorbClips[Random.Range(0, cat.absorbClips.Length)];
            if (c != null)
                CombatOneShotAudio.PlayAtPoint(c, at, 0.55f, 1.05f, 1.15f);
        }
    }
}
