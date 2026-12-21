using System.Collections;
using System.Collections.Generic;
using DungeonGen;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 層の性格（<see cref="DungeonFloorTheme"/>）に合わせて、層に物を置く（2026-10-15）。
///
///   魔法仕掛けの層: 部屋ごとに床の魔法陣の罠（<see cref="MagicSigilTrap"/>）。
///                   祭壇の鍵を取ると、その部屋の罠が一斉に起き、ゲート（予兆の輪）から敵が湧く
///   静寂の層      : 普通の敵は出さず、番人（<see cref="SilentWarden"/>）を 1 体だけ置く
///
/// 呼び出し元は <see cref="DungeonRunController"/>。NavMesh を焼いた後に呼ぶこと。
/// </summary>
public static class DungeonFloorThemePlacer
{
    const string FireStylePath = "Assets/_Project/RogueAI/Combat/VFX/MagicCircle/Styles/MagicCircle_Fire.asset";

    // 実行時は Resources を通らない参照が要るので、最初に一度だけ探しておく（エディタ外では Resources 版を使う）
    const string SettingsResource = "Dungeon/DungeonFloorThemeSettings";

    static readonly List<MagicSigilTrap> s_traps = new List<MagicSigilTrap>();
    static int s_trapDepth = -1;
    static Transform s_enemyRoot;
    static DungeonFloorThemeSettings s_settings;

    static DungeonFloorThemeSettings Settings
    {
        get
        {
            if (s_settings == null)
                s_settings = Resources.Load<DungeonFloorThemeSettings>(SettingsResource);
            return s_settings;
        }
    }

    // ---------------------------------------------------------------- 罠（魔法仕掛けの層）

    public static void PlaceForLayer(int depth, IReadOnlyList<DungeonModule> modules, Transform layerRoot, DungeonModule entryStair)
    {
        s_traps.Clear();
        s_trapDepth = depth;
        if (modules == null || DungeonFloorTheme.For(depth) != DungeonFloorTheme.Theme.Rigged)
            return;

        DungeonFloorThemeSettings set = Settings;
        if (set == null)
        {
            Debug.LogWarning("[FloorTheme] DungeonFloorThemeSettings が Resources に無い。罠を置かない");
            return;
        }

        if (set.useInstalledTraps)
        {
            RiggedFloorTrapPlacer.Counts c = RiggedFloorTrapPlacer.Place(modules, layerRoot, entryStair, set);
            Debug.Log($"[FloorTheme] depth={depth} 魔法仕掛けの層: 設置罠 床の爆裂 {c.flameFloor}・壁の爆裂 {c.flameWall}・麻痺 {c.paralysis}・スイッチ {c.switches}・糸 {c.wires} 部屋の型: {c.Log}");
            return;
        }

        int placed = 0;
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule m = modules[i];
            if (m == null || m == entryStair)
                continue;
            if (m.kind != ModuleKind.Room)
                continue;

            int count = Random.Range(set.sigilsPerRoom.x, set.sigilsPerRoom.y + 1);
            var used = new List<Vector3>();
            Bounds b = m.WorldBounds();
            for (int n = 0; n < count; n++)
            {
                if (!TrySampleFloor(m, b, used, set.sigilSpacing, out Vector3 pos))
                    continue;
                used.Add(pos);
                var go = new GameObject("MagicSigilTrap");
                go.transform.SetParent(layerRoot, true);
                go.transform.position = pos;
                var trap = go.AddComponent<MagicSigilTrap>();
                trap.Configure(set.sigilStyle, set.sigilStolenSkill, set.sigilEruptVfx, Random.value);
                s_traps.Add(trap);
                placed++;
            }
        }

        Debug.Log($"[FloorTheme] depth={depth} 魔法仕掛けの層: 罠の魔法陣を {placed} 個置いた");
    }

    static bool TrySampleFloor(DungeonModule room, Bounds b, List<Vector3> used, float spacing, out Vector3 pos)
    {
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Vector3 c = new Vector3(
                Random.Range(b.min.x + b.size.x * 0.18f, b.max.x - b.size.x * 0.18f),
                b.min.y + 0.5f,
                Random.Range(b.min.z + b.size.z * 0.18f, b.max.z - b.size.z * 0.18f));
            if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                continue;
            if (!room.ContainsWorldPositionXZ(hit.position))
                continue;
            // 部屋の真ん中（祭壇が来るかもしれない所）は空ける
            Vector3 fromCenter = hit.position - b.center;
            fromCenter.y = 0f;
            if (fromCenter.sqrMagnitude < 3.5f * 3.5f)
                continue;
            bool tooClose = false;
            for (int i = 0; i < used.Count; i++)
            {
                if ((used[i] - hit.position).sqrMagnitude < spacing * spacing)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose)
                continue;
            pos = hit.position;
            return true;
        }

        pos = default;
        return false;
    }

    // ---------------------------------------------------------------- 祭壇の待ち伏せ

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        DungeonKeyAltar.Taken -= HandleAltarTaken;
        DungeonKeyAltar.Taken += HandleAltarTaken;
        DungeonKeyAltar.Placed -= HandleAltarPlaced;
        DungeonKeyAltar.Placed += HandleAltarPlaced;
    }

    /// <summary>
    /// 祭壇を置いた。待ち伏せのある層なら、祭壇から出入口へ魔力の通っていないケーブルを先に敷いておく。
    /// 鍵を取る前から「取ったらここが塞がれる」と読めるようにするため（10/16）。
    /// </summary>
    static void HandleAltarPlaced(DungeonKeyAltar altar)
    {
        if (altar == null || !DungeonFloorTheme.AltarTriggersAmbush(altar.Depth))
            return;
        DungeonFloorThemeSettings set = Settings;
        if (set == null || !set.altarLockdown || set.ambushEnemies == null || set.ambushEnemies.Length == 0)
            return;
        AltarLockdown.Prepare(altar, set, altar.transform.parent);
    }

    static void HandleAltarTaken(DungeonKeyAltar altar)
    {
        if (altar == null || !DungeonFloorTheme.AltarTriggersAmbush(altar.Depth))
            return;

        // 祭壇の近くの罠を一斉に起こす
        int woke = 0;
        // 次の層を先に作る都合で s_traps は上書きされることがあるので、場面から直接探す
        MagicSigilTrap[] traps = Object.FindObjectsByType<MagicSigilTrap>(FindObjectsSortMode.None);
        for (int i = 0; i < traps.Length; i++)
        {
            MagicSigilTrap t = traps[i];
            if (t == null)
                continue;
            if ((t.transform.position - altar.transform.position).sqrMagnitude <= 18f * 18f)
            {
                t.TriggerNow();
                woke++;
            }
        }

        // 設置罠（10/18）: 祭壇の近くの陣へ赤い稲妻を走らせて起こす
        IReadOnlyList<ISwitchableSigil> sigils = SigilRegistry.All;
        Vector3 ap = altar.transform.position + Vector3.up * 0.3f;
        for (int i = 0; i < sigils.Count; i++)
        {
            ISwitchableSigil s = sigils[i];
            if (s == null || (s as Object) == null || s is SwitchSigil || !s.CanBeSwitched)
                continue;
            if ((s.SigilCenter - altar.transform.position).sqrMagnitude > 18f * 18f)
                continue;
            ISwitchableSigil target = s;
            Vector3 to = s.SigilCenter + s.SigilNormal * 0.1f;
            RedLightningBolt.Spawn(ap, to, 0.35f, 0.07f, 1, Vector3.Distance(ap, to) * 0.035f, null, true, () =>
            {
                if (target != null && (target as Object) != null) target.ActivateBySignal();
            });
            woke++;
        }

        DungeonFloorThemeSettings set = Settings;
        if (set == null || set.ambushEnemies == null || set.ambushEnemies.Length == 0)
            return;

        // 祭壇に付けると、祭壇が消えたとき一緒に止まる。層の敵の親の下に専用の置き場を作る
        // （層ごと捨てられたらゲートも道連れになる）。
        var host = new GameObject("AltarAmbushGates");
        if (s_enemyRoot != null)
            host.transform.SetParent(s_enemyRoot, false);
        // 部屋の出入口を魔法壁で塞ぎ、祭壇からケーブルを走らせる。待ち伏せを全滅させると解ける
        AltarLockdown lockdown = null;
        if (set.altarLockdown)
        {
            lockdown = AltarLockdown.FindFor(altar) ?? AltarLockdown.Prepare(altar, set, altar.transform.parent);
            if (lockdown != null)
                lockdown.Activate();
        }
        var runner = host.AddComponent<AmbushRunner>();
        runner.Run(altar.transform.position, set, s_enemyRoot, lockdown);
        Debug.Log($"[FloorTheme] 祭壇の鍵を取った → 罠 {woke} 個が起き、敵 {set.ambushCount} 体がゲートから来る");
    }

    /// <summary>
    /// 祭壇のまわりにゲートを立て、そこから敵を歩み出させる（2026-10-16）。
    /// 以前は床に紫の円を出して、時間が来たらその上に敵をいきなり置いていた。
    ///
    /// 1. 予兆: 祭壇を囲むようにゲートが開く（1 つずつ少しずらす）。予兆の長さは従来と同じ ambushTelegraphSeconds。
    /// 2. 出現: ゲートの奥に敵を置き、面を抜けながら姿が見えるように歩み出させる（<see cref="EnemyGateEmergence"/>）。
    /// 3. 後始末: 出切ったらゲートを閉じて消す。
    /// </summary>
    sealed class AmbushRunner : MonoBehaviour
    {
        static readonly AnimationCurve s_openCurve = new AnimationCurve(
            new Keyframe(0f, 0f, 0f, 1.6f), new Keyframe(0.68f, 1.08f, 0.4f, 0.4f), new Keyframe(1f, 1f, 0f, 0f));
        static readonly AnimationCurve s_closeCurve = new AnimationCurve(
            new Keyframe(0f, 1f, 0f, -0.4f), new Keyframe(0.35f, 0.92f, -0.4f, -1.2f), new Keyframe(1f, 0f, -2.2f, 0f));

        // ゲートの奥に体を置くときの余白、出切ったあと面から離す距離
        const float BehindMargin = 0.05f;
        const float ClearMargin = 0.2f;
        // ゲートの輪の下端を床にどれだけ沈めるか
        const float GateSink = 0.25f;

        struct BodySize
        {
            public float front;   // 根元から体の前端まで（+Z）
            public float back;    // 根元から体の後端まで（-Z）
            public float height;  // 足元から頭の上まで
            public float width;
        }

        static readonly Dictionary<GameObject, BodySize> s_sizeCache = new Dictionary<GameObject, BodySize>();

        sealed class Slot
        {
            public GameObject prefab;
            public Vector3 end;       // 出切った位置（NavMesh 上）
            public Vector3 start;     // ゲートの奥
            public Vector3 plane;     // ゲートの面の上の点
            public Vector3 outward;   // ゲートから出てくる向き
            public float delay;
            public float emergeSeconds;
            public Transform gate;    // 開閉で拡縮する親（輪の中心に置く）
            public float gateScale;
            public bool opened;
            public bool closing;
            public EnemyGateEmergence emergence;
            public float spawnedAt;
        }

        AltarLockdown _lockdown;

        public void Run(Vector3 center, DungeonFloorThemeSettings set, Transform parent, AltarLockdown lockdown)
        {
            _lockdown = lockdown;
            StartCoroutine(CoRun(center, set, parent));
        }

        IEnumerator CoRun(Vector3 center, DungeonFloorThemeSettings set, Transform parent)
        {
            var slots = new List<Slot>();
            float startAngle = Random.Range(0f, 360f);
            for (int i = 0; i < set.ambushCount; i++)
            {
                float a = (startAngle + 360f * i / Mathf.Max(1, set.ambushCount)) * Mathf.Deg2Rad;
                Vector3 c = center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * set.ambushRadius;
                if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                    continue;

                GameObject prefab = set.ambushEnemies[Random.Range(0, set.ambushEnemies.Length)];
                if (prefab == null)
                    continue;

                Slot slot = PlanSlot(prefab, hit.position, center);
                slot.delay = set.ambushGateStaggerSeconds * slots.Count;
                slot.gate = SpawnGate(set, slot, MeasureBody(prefab));
                slots.Add(slot);
            }

            if (slots.Count == 0)
            {
                if (_lockdown != null)
                    _lockdown.MarkSpawningDone();
                yield break;
            }

            DungeonAscentAudioBank bank = DungeonAscentAudioBank.Load();
            float telegraph = Mathf.Max(0.3f, set.ambushTelegraphSeconds);
            float openSeconds = Mathf.Min(set.ambushGateOpenSeconds, telegraph);
            float elapsed = 0f;

            while (true)
            {
                elapsed += Time.deltaTime;
                bool anyAlive = false;

                for (int i = 0; i < slots.Count; i++)
                {
                    Slot s = slots[i];
                    if (s.gate == null)
                        continue;
                    anyAlive = true;
                    float local = elapsed - s.delay;
                    if (local < 0f)
                        continue;

                    // 開く
                    if (!s.opened)
                    {
                        s.opened = true;
                        PlaySfx(bank != null ? bank.portalOpen : null, s.plane, set.ambushGateVolume);
                    }
                    if (!s.closing)
                    {
                        float openT = Mathf.Clamp01(local / Mathf.Max(0.01f, openSeconds));
                        s.gate.localScale = Vector3.one * (s.gateScale * Mathf.Max(0.0005f, s_openCurve.Evaluate(openT)));
                    }

                    // 予兆の時間が来たら、ゲートの奥に敵を置いて歩み出させる
                    if (s.prefab != null && local >= telegraph)
                    {
                        GameObject prefab = s.prefab;
                        s.prefab = null;
                        // NavMeshAgent は NavMesh 上で起こす必要があるので、出切った位置で生成してから奥へ下げる
                        GameObject e = EnemyPrefabInstantiate.Instantiate(prefab, s.end, Quaternion.LookRotation(s.outward, Vector3.up));
                        if (e != null)
                        {
                            if (parent != null)
                                e.transform.SetParent(parent, true);
                            s.emergence = EnemyGateEmergence.Begin(e, s.start, s.end, s.plane, s.outward, s.emergeSeconds);
                            if (_lockdown != null)
                                _lockdown.TrackEnemy(e);
                        }
                        s.spawnedAt = elapsed;
                        if (_lockdown != null && AllSpawned(slots))
                            _lockdown.MarkSpawningDone();
                    }

                    // 出切ったら（倒された・生成に失敗したときも）閉じる
                    if (!s.closing && s.prefab == null
                        && (s.emergence == null || !s.emergence.IsEmerging || elapsed - s.spawnedAt > s.emergeSeconds + 2f))
                    {
                        s.closing = true;
                        PlaySfx(bank != null ? bank.portalClose : null, s.plane, set.ambushGateVolume);
                        StartCoroutine(CoCloseGate(s.gate, s.gate.localScale.x, set.ambushGateCloseSeconds));
                    }
                }

                if (!anyAlive)
                    yield break;
                bool allClosing = true;
                for (int i = 0; i < slots.Count; i++)
                {
                    if (slots[i].gate != null && !slots[i].closing)
                    {
                        allClosing = false;
                        break;
                    }
                }
                if (allClosing)
                    break;

                yield return null;
            }

            // 閉じ切るのを待ってから自分を片付ける
            if (_lockdown != null)
                _lockdown.MarkSpawningDone();
            yield return new WaitForSeconds(set.ambushGateCloseSeconds + 0.1f);
            // 封鎖も同じ置き場の子なので、置き場ごとは消さない（封鎖は自分で片付く）
            Destroy(this);
        }

        static bool AllSpawned(List<Slot> slots)
        {
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].prefab != null && slots[i].gate != null)
                    return false;
            return true;
        }

        Slot PlanSlot(GameObject prefab, Vector3 end, Vector3 center)
        {
            BodySize body = MeasureBody(prefab);

            // 祭壇（＝鍵を取ったプレイヤー）の方を向いて出てくる
            Vector3 outward = center - end;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.01f)
                outward = Vector3.forward;
            outward.Normalize();

            // 出切ったとき体の後端が面から少し離れる位置に面を置く
            float planeBack = body.back + ClearMargin;
            Vector3 plane = end - outward * planeBack;

            // 面までのあいだに NavMesh の縁（壁）があれば、出切る位置を内側へずらす。
            // 面そのものは壁際でも構わない（奥は描かれないので、壁にめり込んでいても見えない）。
            if (NavMesh.Raycast(end, plane, out NavMeshHit edge, NavMesh.AllAreas))
            {
                Vector3 shifted = edge.position + outward * planeBack;
                if (NavMesh.SamplePosition(shifted, out NavMeshHit onMesh, 1.2f, NavMesh.AllAreas))
                {
                    end = onMesh.position;
                    plane = end - outward * planeBack;
                }
            }

            Vector3 start = plane - outward * (body.front + BehindMargin);
            start.y = end.y;
            float travel = Vector3.Distance(start, end);

            return new Slot
            {
                prefab = prefab,
                end = end,
                start = start,
                plane = plane,
                outward = outward,
                emergeSeconds = Mathf.Clamp(travel / Mathf.Max(0.3f, Settings != null ? Settings.ambushEmergeSpeed : 2.2f), 0.7f, 1.8f),
            };
        }

        Transform SpawnGate(DungeonFloorThemeSettings set, Slot slot, BodySize body)
        {
            GameObject prefab = set.ambushGatePrefab != null
                ? set.ambushGatePrefab
                : CinematicGateUtility.ResolveGatePrefab(null);
            if (prefab == null)
            {
                // ゲートが無い環境でも出現の予兆だけは残す
                DungeonEnemySpawnTelegraph.Play(slot.end + Vector3.up * 0.05f, set.ambushTelegraphSeconds, 1.1f,
                    new Color(0.6f, 0.35f, 1f, 0.65f));
                return null;
            }

            // 輪の中心に置いた親を拡縮する（Prefab の原点は輪の中心とずれているので、そのまま拡縮すると開きながら動く）
            var pivot = new GameObject("AmbushGate").transform;
            pivot.SetParent(transform, false);
            pivot.SetPositionAndRotation(slot.plane, Quaternion.identity);
            pivot.localScale = Vector3.one;

            GameObject gate = Instantiate(prefab, pivot);
            gate.name = prefab.name + "(Ambush)";
            CinematicGateUtility.NeutralizePortalInstance(gate);
            gate.transform.localPosition = Vector3.zero;
            gate.transform.localRotation = Quaternion.identity;

            // 向きを付ける前（＝輪が XY 面に立っている状態）で大きさと中心を測る
            Bounds b = default;
            bool has = false;
            foreach (Renderer r in gate.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer)
                    continue;
                if (!has) { b = r.bounds; has = true; }
                else b.Encapsulate(r.bounds);
            }

            float natural = has ? Mathf.Max(b.size.x, b.size.y) : 1f;
            if (has)
                gate.transform.localPosition = -pivot.InverseTransformPoint(b.center);

            float diameter = Mathf.Clamp(
                Mathf.Max(set.ambushGateMinDiameter, body.height * 1.2f, body.width * 1.4f),
                set.ambushGateMinDiameter,
                Mathf.Max(set.ambushGateMinDiameter, set.ambushGateMaxDiameter));

            slot.gateScale = diameter / Mathf.Max(0.01f, natural);
            Vector3 centerPos = slot.plane;
            centerPos.y = slot.end.y + diameter * 0.5f - GateSink;
            pivot.SetPositionAndRotation(centerPos, Quaternion.LookRotation(slot.outward, Vector3.up));
            pivot.localScale = Vector3.one * 0.0005f;
            return pivot;
        }

        IEnumerator CoCloseGate(Transform gate, float fromScale, float seconds)
        {
            float t = 0f;
            float duration = Mathf.Max(0.05f, seconds);
            while (t < duration && gate != null)
            {
                t += Time.deltaTime;
                float k = s_closeCurve.Evaluate(Mathf.Clamp01(t / duration));
                gate.localScale = Vector3.one * (fromScale * Mathf.Max(0.0005f, k));
                yield return null;
            }
            if (gate != null)
                Destroy(gate.gameObject);
        }

        static void PlaySfx(AudioClip clip, Vector3 at, float volume)
        {
            if (clip != null)
                GameSfx.PlayAtPoint(clip, at, volume);
        }

        /// <summary>Prefab の体の寸法（根元基準）。粒子と UI は数えない。</summary>
        static BodySize MeasureBody(GameObject prefab)
        {
            if (s_sizeCache.TryGetValue(prefab, out BodySize cached))
                return cached;

            var size = new BodySize { front = 0.8f, back = 0.8f, height = 2f, width = 1.2f };
            Transform root = prefab.transform;
            bool has = false;
            Vector3 min = Vector3.zero, max = Vector3.zero;
            foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r.GetComponentInParent<Canvas>() != null)
                    continue;
                Bounds wb = r.bounds;
                if (wb.size.sqrMagnitude < 1e-6f)
                    continue;
                Vector3 lmin = root.InverseTransformPoint(wb.min);
                Vector3 lmax = root.InverseTransformPoint(wb.max);
                Vector3 a = Vector3.Min(lmin, lmax);
                Vector3 c = Vector3.Max(lmin, lmax);
                if (!has) { min = a; max = c; has = true; }
                else { min = Vector3.Min(min, a); max = Vector3.Max(max, c); }
            }

            if (has)
            {
                size.front = Mathf.Clamp(max.z, 0.3f, 2.5f);
                size.back = Mathf.Clamp(-min.z, 0.3f, 2.5f);
                size.height = Mathf.Clamp(max.y, 1f, 5f);
                size.width = Mathf.Clamp(max.x - min.x, 0.6f, 4f);
            }

            s_sizeCache[prefab] = size;
            return size;
        }
    }

    // ---------------------------------------------------------------- 番人（静寂の層）

    /// <summary>普通の敵の代わりに番人を置く。置けたら true。</summary>
    public static bool SpawnSilentWarden(int depth, IReadOnlyList<DungeonModule> modules, Transform enemyRoot, DungeonModule entryStair)
    {
        s_enemyRoot = enemyRoot;
        DungeonFloorThemeSettings set = Settings;
        if (set == null || set.wardenPrefab == null || modules == null)
            return false;

        Vector3 origin = entryStair != null ? entryStair.WorldBounds().center : Vector3.zero;
        var rooms = new List<DungeonModule>();
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule m = modules[i];
            if (m == null || m == entryStair || m.kind != ModuleKind.Room || DungeonAthleticRooms.IsQuiet(m))   // アスレの部屋には出さない（2026-11-12）
                continue;
            rooms.Add(m);
        }
        if (rooms.Count == 0)
            return false;

        // 巡回する部屋の中心
        var patrol = new List<Vector3>();
        for (int i = 0; i < rooms.Count; i++)
        {
            Bounds b = rooms[i].WorldBounds();
            if (NavMesh.SamplePosition(new Vector3(b.center.x, b.min.y + 0.5f, b.center.z), out NavMeshHit hit, 6f, NavMesh.AllAreas))
                patrol.Add(hit.position);
        }
        if (patrol.Count == 0)
            return false;

        // 入口から遠すぎず近すぎない部屋から始める（いきなり目の前にはいない）
        patrol.Sort((a, b) => (a - origin).sqrMagnitude.CompareTo((b - origin).sqrMagnitude));
        Vector3 start = patrol[Mathf.Clamp(patrol.Count / 2, 0, patrol.Count - 1)];

        GameObject warden = EnemyPrefabInstantiate.Instantiate(set.wardenPrefab, start, Quaternion.identity);
        if (warden == null)
            return false;
        if (enemyRoot != null)
            warden.transform.SetParent(enemyRoot, true);
        warden.name = "SilentWarden_" + set.wardenPrefab.name;
        if (warden.GetComponent<EnemyHearingSensor>() == null)
            warden.AddComponent<EnemyHearingSensor>();
        var w = warden.AddComponent<SilentWarden>();
        w.Setup(patrol);
        Debug.Log($"[FloorTheme] depth={depth} 静寂の層: 番人を置いた（巡回 {patrol.Count} 部屋）", warden);
        return true;
    }

    public static void RememberEnemyRoot(Transform enemyRoot) => s_enemyRoot = enemyRoot;

    // ---------------------------------------------------------------- 魔法仕掛けの層の徘徊する敵（2026-10-18）

    /// <summary>魔法仕掛けの層で、普通の敵の代わりに徘徊する敵だけを出すか。</summary>
    public static bool RiggedUsesRoamers(int depth)
    {
        if (DungeonFloorTheme.For(depth) != DungeonFloorTheme.Theme.Rigged)
            return false;
        DungeonFloorThemeSettings set = Settings;
        return set != null && set.riggedOnlyRoamers && set.roamerPrefab != null && set.roamerCount > 0;
    }

    /// <summary>徘徊する敵（ウォッチャー）を入口以外の部屋に 1 体ずつ置き、部屋から部屋へ巡回させる。</summary>
    public static bool SpawnRiggedRoamers(int depth, IReadOnlyList<DungeonModule> modules, Transform enemyRoot, DungeonModule entryStair)
    {
        s_enemyRoot = enemyRoot;
        DungeonFloorThemeSettings set = Settings;
        if (set == null || set.roamerPrefab == null || modules == null)
            return false;

        var centers = new List<Vector3>();
        var bounds = new List<Bounds>();
        for (int i = 0; i < modules.Count; i++)
        {
            DungeonModule m = modules[i];
            if (m == null || m == entryStair || m.kind != ModuleKind.Room || DungeonAthleticRooms.IsQuiet(m))   // アスレの部屋には出さない（2026-11-12）
                continue;
            Bounds b = m.WorldBounds();
            if (!NavMesh.SamplePosition(new Vector3(b.center.x, b.min.y + 0.5f, b.center.z), out NavMeshHit hit, 6f, NavMesh.AllAreas))
                continue;
            centers.Add(hit.position);
            bounds.Add(b);
        }
        if (centers.Count == 0)
            return false;

        // 入口から遠い順に置く（いきなり目の前にはいない）
        Vector3 origin = entryStair != null ? entryStair.WorldBounds().center : Vector3.zero;
        var order = new List<int>();
        for (int i = 0; i < centers.Count; i++) order.Add(i);
        order.Sort((a, b) => (centers[b] - origin).sqrMagnitude.CompareTo((centers[a] - origin).sqrMagnitude));

        int n = Mathf.Min(set.roamerCount, centers.Count);
        for (int k = 0; k < n; k++)
        {
            int idx = order[k];
            GameObject e = EnemyPrefabInstantiate.Instantiate(set.roamerPrefab, centers[idx], Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            if (e == null)
                continue;
            if (enemyRoot != null)
                e.transform.SetParent(enemyRoot, true);
            e.name = "Roamer_" + set.roamerPrefab.name + "_" + k;
            var patrol = e.GetComponentOrNull<WatcherRoomPatrol>() ?? e.AddComponent<WatcherRoomPatrol>();
            patrol.Setup(centers, bounds, idx);
        }
        Debug.Log($"[FloorTheme] depth={depth} 魔法仕掛けの層: 徘徊する敵 {n} 体（巡回 {centers.Count} 部屋）");
        return n > 0;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_traps.Clear();
        s_trapDepth = -1;
        s_enemyRoot = null;
        s_settings = null;
    }
}
