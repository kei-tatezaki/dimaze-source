using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 吸収スキル奪取の演出。FX-1: スロー延長 / FX-2: アイコン飛行。着弾パンチは FX-3。
/// </summary>
public static class PlayerStolenSkillAcquireFx
{
    /// <summary>Placed / Stacked 時にジャストスローへ足す実時間秒。</summary>
    public static float StealSlowdownExtendUnscaled { get; set; } = 0.9f;

    /// <summary>奪取成立の瞬間に挟む完全停止の長さ（実時間秒）。</summary>
    public static float StealHitStopDurationUnscaled { get; set; } = 0.07f;

    /// <summary>停止中の時間倍率。CombatHitStop 側で 0.01 未満はクランプされる。</summary>
    public static float StealHitStopTimeScale { get; set; } = 0.02f;

    /// <summary>アイコン飛行の実時間秒。</summary>
    public static float IconFlightDurationUnscaled { get; set; } = 0.95f;

    /// <summary>飛行アイコンの一辺（px）。</summary>
    public static float IconFlightSize { get; set; } = 72f;

    /// <summary>敵側に目／頭が無いときの足元からの高さ（m）。</summary>
    public static float DealerWorldYOffset { get; set; } = 1.6f;

    /// <summary>プレイヤー目付近の Impact スケール。</summary>
    public static Vector3 PlayerEyeImpactScale { get; set; } = new Vector3(0.85f, 0.85f, 0.85f);

    /// <summary>Impact 寿命（秒）。</summary>
    public static float PlayerEyeImpactLifetimeSeconds { get; set; } = 1.4f;

    /// <summary>
    /// 奪取成立の演出。戻り値は「アイコン飛行を予約したか」。
    /// Reserved（ホイール満杯 → 控え）のときも Placed と同じ演出を出し、
    /// アイコンの行き先だけホイールの枠ではなくバックパックのアイコンにする（2026-10-25）。
    /// 以前は Reserved だと何も出ず、文字の通知だけだったので「手に入ったのか分からない」になっていた。
    /// </summary>
    public static bool Play(
        StolenSkillOfferResult result,
        PlayerSkillDefinition skill,
        Transform dealer,
        int slotIndex,
        bool firstLearnCinematic = false)
    {
        bool toBackpack = result == StolenSkillOfferResult.Reserved;
        if (result != StolenSkillOfferResult.Placed && result != StolenSkillOfferResult.Stacked && !toBackpack)
            return false;

        if (skill == null || !skill.HasValidId)
            return false;

        // 演出の順番。粒子は主役ではなく最後の添え物にしている。
        //
        //   1. 完全停止   … 「取った」の句読点。SEKIRO の忍殺と同じ構造
        //   2. 敵が灰へ抜ける … 画面上で一番大きい敵の体そのものを変色させる。
        //                       粒と違い、プレイヤーにも地形にも隠れない
        //   3. スロー     … 既存
        //   4. 粒         … 添え物
        //   5. アイコン飛行 → スロットが金に光る（既存）

        CombatHitStop.Request(StealHitStopDurationUnscaled, StealHitStopTimeScale);
        EnemyDrainFlash.Play(dealer);
        StolenSkillStealSfx.Play();

        // 初めて覚える演出（FirstSpellLearnCinematic）が世界を止めてアイコンを運ぶときは、スローとアイコン飛行を出さない
        if (!firstLearnCinematic)
            PlayerAbsorbState.ExtendSlowdownUnscaled(StealSlowdownExtendUnscaled);

        Transform player = ResolvePlayerTransform();
        StolenSkillAbsorbVfx.Play(dealer, player);

        Vector3 originWorld = ResolveDealerEyeWorld(dealer);
        bool flyIcon = skill.icon != null && !firstLearnCinematic && (toBackpack || slotIndex >= 0);

        // 目の衝撃とアイコン飛行は、ドレインホールの粒が手元に届いてから（2026-10-21）。
        // ゴクンと同時に出すと、渦の上に大きく重なって「体を伝って手元へ」が見えなくなる。
        PlayerStolenSkillAcquireFxHost.Ensure().PlayAfterDrainArrival(() =>
        {
            PlayPlayerEyeImpact(player);
            if (flyIcon)
                PlayerStolenSkillAcquireFxHost.Ensure().PlayIconFlight(skill, originWorld, slotIndex, toBackpack);
        });
        return flyIcon;
    }

    /// <summary>もう覚えている魔法の陣を吸ったときの停止（実時間秒）。初めて覚えたとき（0.07＋スロー）より短い停止だけ。</summary>
    public static float KnownCircleHitStopUnscaled { get; set; } = 0.12f;

    /// <summary>もう覚えている魔法の陣を吸ったときのアイコン飛行（実時間秒）。初めての 0.95 秒より速く。</summary>
    public static float KnownCircleIconFlightUnscaled { get; set; } = 0.55f;

    /// <summary>
    /// もう覚えている魔法の魔法陣を吸ったときの軽い「取れた」（2026-11-05）。
    /// 本人「魔法陣を吸ったとき、吸い終わるまで早すぎて、取れたかわからない」。
    /// 以前は魔力が増えるだけで、目にも耳にも何も起きていなかった。
    ///   1. 一瞬止める … 掴んだ句読点
    ///   2. 掴んだ音   … 奪取音の最初の一音（ふつうの吸収では鳴らない音）
    ///   3. アイコンが敵から枠へ飛ぶ → 着いたら枠が跳ねて光り、着地の音
    /// スローと敵の灰化は初めて覚えたときだけ（毎回やると戦闘が止まりすぎる）。
    /// </summary>
    public static void PlayKnownCircleAbsorb(PlayerSkillDefinition skill, Transform dealer, int slotIndex)
    {
        if (skill == null)
            return;

        CombatHitStop.Request(KnownCircleHitStopUnscaled, StealHitStopTimeScale);
        StolenSkillStealSfx.PlayCatchOnly(1f);

        // 1 回目の作り（敵の頭から小さいアイコンを右下の渦へ直行）は、戦闘の光に埋もれて見えなかった（本人 21:00「全然変わったように見えない」）。
        // 口（陣を食べた所）＝画面のほぼ真ん中で、アイコンを大きく弾けさせ、粒が口に届くまで見せてから枠へ飛ばす。
        System.Func<Vector3> originWorld = () => ResolveMouthWorld(dealer);
        var host = PlayerStolenSkillAcquireFxHost.Ensure();
        System.Action land = () =>
        {
            if (slotIndex >= 0)
                PlayerSkillHotbarHud.BeginStolenSkillGlow(slotIndex);
            StolenSkillStealSfx.PlayLandOnly(1f);
        };
        if (skill.icon != null)
            host.PlayIconPopThenFly(skill.icon, originWorld, slotIndex, land);
        else
            land();
    }

    static PlayerDrainHoleSkill s_hole;

    /// <summary>ドレインホールの口（いま開いていれば）。無ければ敵の頭。</summary>
    static Vector3 ResolveMouthWorld(Transform dealer)
    {
        if (s_hole == null)
            s_hole = Object.FindFirstObjectByType<PlayerDrainHoleSkill>();
        if (s_hole != null && s_hole.isActiveAndEnabled)
            return s_hole.ResolveCircleCarryPoint();   // 魔法陣を運んできて砕く所（口の前）
        return ResolveDealerEyeWorld(dealer);
    }

    static Transform ResolvePlayerTransform()
    {
        GameObject player = GameObject.FindGameObjectWithTag("Player");
        return player != null ? player.transform : null;
    }

    /// <summary>プレイヤーの目アンカー（Eye → Socket_Head → player）。</summary>
    /// <summary>溜め撃ちで注いだストックのアイコンを、枠から手元の魔法へ飛ばす。着いたら onArrive。</summary>
    public static void PlayStockIntoCharge(PlayerSkillDefinition skill, int slotIndex, System.Func<Vector3> targetWorld, float duration, System.Action onArrive)
    {
        if (skill == null || skill.icon == null || slotIndex < 0)
        {
            onArrive?.Invoke();
            return;
        }
        PlayerStolenSkillAcquireFxHost.Ensure().PlayIconIntoWorld(skill.icon, slotIndex, targetWorld, duration, onArrive);
    }

    public static Transform ResolvePlayerEyeAnchor(Transform player, out Vector3 localOffset)
    {
        localOffset = Vector3.zero;
        if (player == null)
            return null;

        Transform eye = FindDescendantByNameHint(player, "eye");
        if (eye != null)
            return eye;

        Transform head = FindDescendantExactOrContains(player, "Socket_Head")
            ?? FindDescendantByNameHint(player, "head");
        if (head != null)
        {
            localOffset = new Vector3(0f, 0.06f, 0.12f);
            return head;
        }

        localOffset = new Vector3(0f, 1.55f, 0f);
        return player;
    }

    static void PlayPlayerEyeImpact(Transform player)
    {
        GameObject prefab = FreeSlashVfxUtility.ResolveImpactPrefab(player);
        if (prefab == null)
            return;

        Transform anchor = ResolvePlayerEyeAnchor(player, out Vector3 localOffset);
        if (anchor == null)
            return;

        FreeSlashVfxUtility.SpawnSlashEffectAttached(
            prefab,
            anchor,
            localOffset,
            Quaternion.identity,
            PlayerEyeImpactScale,
            PlayerEyeImpactLifetimeSeconds);
    }

    /// <summary>敵の目（なければ頭／上半身）ワールド座標。アイコン飛行の始点。</summary>
    public static Vector3 ResolveDealerEyeWorld(Transform dealer)
    {
        if (dealer == null)
        {
            Camera cam = Camera.main;
            return cam != null
                ? cam.transform.position + cam.transform.forward * 3f
                : Vector3.zero;
        }

        Transform bone = FindDescendantByNameHint(dealer, "eye")
            ?? FindDescendantByNameHint(dealer, "head")
            ?? FindDescendantByNameHint(dealer, "spine");
        if (bone != null)
            return bone.position;

        Renderer[] renderers = dealer.GetComponentsInChildren<Renderer>(true);
        if (renderers != null && renderers.Length > 0)
        {
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    b.Encapsulate(renderers[i].bounds);
            }

            return new Vector3(b.center.x, Mathf.Lerp(b.center.y, b.max.y, 0.72f), b.center.z);
        }

        return dealer.position + Vector3.up * DealerWorldYOffset;
    }

    static Transform FindDescendantExactOrContains(Transform root, string exactName)
    {
        if (root == null || string.IsNullOrEmpty(exactName))
            return null;

        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].name == exactName)
                return all[i];
        }

        return null;
    }

    static Transform FindDescendantByNameHint(Transform root, string hintLower)
    {
        if (root == null || string.IsNullOrEmpty(hintLower))
            return null;

        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        Transform best = null;
        int bestScore = int.MinValue;
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            if (t == null || t == root)
                continue;

            string name = t.name;
            if (string.IsNullOrEmpty(name))
                continue;

            string lower = name.ToLowerInvariant();
            if (!lower.Contains(hintLower))
                continue;

            int score = lower.Contains("lefteye") || lower.Contains("righteye") || lower == hintLower
                ? 2
                : 1;
            if (score > bestScore)
            {
                bestScore = score;
                best = t;
            }
        }

        return best;
    }
}

/// <summary>飛行コルーチン用ホスト（Main Canvas 配下）。</summary>
[DisallowMultipleComponent]
sealed class PlayerStolenSkillAcquireFxHost : MonoBehaviour
{
    static PlayerStolenSkillAcquireFxHost _instance;

    public static PlayerStolenSkillAcquireFxHost Ensure()
    {
        if (_instance != null)
            return _instance;

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        Transform parent = canvasRoot != null ? canvasRoot.transform : null;

        var go = new GameObject("StolenSkillAcquireFx", typeof(RectTransform));
        if (parent != null)
            go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);

        _instance = go.AddComponent<PlayerStolenSkillAcquireFxHost>();
        return _instance;
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    /// <summary>
    /// 溜め撃ちでストックを 1 つ注いだ（2026-10-14）。枠のアイコンが、手元で育っている魔法の中へ吸い込まれる。
    /// 着いた瞬間に <paramref name="onArrive"/> を呼ぶ（魔法がファンッと大きくなるのはそこ）。
    /// 行き先は動く（腕を上げる・歩く）ので、毎フレーム <paramref name="targetWorld"/> を読み直す。
    /// </summary>
    public void PlayIconIntoWorld(Sprite icon, int slotIndex, System.Func<Vector3> targetWorld, float duration, System.Action onArrive)
    {
        if (icon == null || targetWorld == null)
        {
            onArrive?.Invoke();
            return;
        }
        StartCoroutine(CoIconIntoWorld(icon, slotIndex, targetWorld, duration, onArrive));
    }

    IEnumerator CoIconIntoWorld(Sprite icon, int slotIndex, System.Func<Vector3> targetWorld, float duration, System.Action onArrive)
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        RectTransform canvasRect = canvas != null ? canvas.transform as RectTransform : transform as RectTransform;
        Camera uiCam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        if (canvasRect == null || !TryResolveEndScreen(slotIndex, out Vector2 startScreen)
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, startScreen, uiCam, out Vector2 startLocal))
        {
            onArrive?.Invoke();
            yield break;
        }

        var iconGo = new GameObject("ChargeStockIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGo.transform.SetParent(transform, false);
        iconGo.transform.SetAsLastSibling();
        var iconRect = iconGo.GetComponent<RectTransform>();
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0.5f, 0.5f);
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        float size = Mathf.Max(24f, PlayerStolenSkillAcquireFx.IconFlightSize);
        iconRect.sizeDelta = new Vector2(size, size);
        iconRect.anchoredPosition = startLocal;
        var image = iconGo.GetComponent<Image>();
        image.sprite = icon;
        image.preserveAspect = true;
        image.raycastTarget = false;

        float total = Mathf.Max(0.08f, duration);
        float elapsed = 0f;
        Vector2 endLocal = startLocal;
        while (elapsed < total)
        {
            elapsed += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(elapsed / total);
            if (TryWorldToScreen(targetWorld(), out Vector2 endScreen))
                RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, endScreen, uiCam, out endLocal);

            // 枠から少し上へ膨らんで飛び、終盤で加速して吸い込まれる（等速だと「置きに行った」に見える）。
            float eased = u * u * u;
            Vector2 mid = Vector2.Lerp(startLocal, endLocal, 0.35f) + new Vector2(0f, 90f);
            Vector2 a = Vector2.Lerp(startLocal, mid, eased);
            Vector2 b = Vector2.Lerp(mid, endLocal, eased);
            iconRect.anchoredPosition = Vector2.Lerp(a, b, eased);
            iconRect.localScale = Vector3.one * Mathf.Lerp(1.1f, 0.15f, eased);
            iconRect.localRotation = Quaternion.Euler(0f, 0f, -420f * eased);
            Color c = Color.white;
            c.a = Mathf.Lerp(1f, 0.6f, eased);
            image.color = c;
            yield return null;
        }

        Destroy(iconGo);
        onArrive?.Invoke();
    }

    /// <summary>ドレインホールのゴクン（粒が流れ始める）を最大 GulpWaitMax 秒待ち、粒が手元に届いたら action。来なければそのまま。</summary>
    public void PlayAfterDrainArrival(System.Action action)
    {
        StartCoroutine(CoAfterDrainArrival(action));
    }

    const float GulpWaitMax = 0.8f;

    IEnumerator CoAfterDrainArrival(System.Action action)
    {
        float called = Time.unscaledTime;
        // ゴクンがまだなら待つ（奪取はつかんだ瞬間、ゴクンは少し後）
        while (PlayerDrainHoleSkill.AbsorbArriveUnscaled < called && Time.unscaledTime - called < GulpWaitMax)
            yield return null;
        while (PlayerDrainHoleSkill.AbsorbArriveUnscaled >= called && Time.unscaledTime < PlayerDrainHoleSkill.AbsorbArriveUnscaled
               && Time.unscaledTime - called < 2f)
            yield return null;
        action?.Invoke();
    }

    /// <summary>
    /// 覚えている魔法の陣を吸ったとき（2026-11-05）: 口の所でアイコンが大きく弾けて（輪が広がる）、
    /// 粒が口に届くまで脈打って見せ、それから枠（無ければバックパック）へ飛んで着く。着いたら onArrive。
    /// </summary>
    public void PlayIconPopThenFly(Sprite icon, System.Func<Vector3> originWorld, int slotIndex, System.Action onArrive)
    {
        StartCoroutine(CoIconPopThenFly(icon, originWorld, slotIndex, onArrive));
    }

    public static float PopSize = 150f;          // 弾けたときの一辺（px）
    public static float PopMinSeconds = 0.38f;   // 最低これだけ真ん中で見せる
    public static float PopMaxSeconds = 0.75f;   // 粒の到着を待つ上限
    public static float PopFlySeconds = 0.42f;   // 枠まで
    public static float PopWaitMaxSeconds = 2f; // 陣が運ばれてくるのを待つ上限
    public static float PopLeadSeconds = 0.3f;    // 粒が届く何秒前に弾けるか

    static Sprite s_ring;
    static Sprite RingSprite()
    {
        if (s_ring != null) return s_ring;
        const int N = 128;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ring = Mathf.Exp(-Mathf.Pow((r - 0.82f) / 0.07f, 2f));
                float glow = Mathf.Clamp01(1f - r) * 0.35f;
                float a = Mathf.Clamp01(ring + glow * glow);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        s_ring = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f));
        s_ring.hideFlags = HideFlags.DontSave;
        return s_ring;
    }

    static Image MakeImage(Transform parent, string name, Sprite sprite, float size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        go.transform.SetAsLastSibling();
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(size, size);
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.preserveAspect = true;
        img.raycastTarget = false;
        return img;
    }

    IEnumerator CoIconPopThenFly(Sprite icon, System.Func<Vector3> originFn, int slotIndex, System.Action onArrive)
    {
        // 魔法陣が口の前まで運ばれてくる間は待つ（口に着いて砕ける頃に弾ける）
        // 奪取（ここ）はドレインホールが陣を運び始めるより先に呼ばれるので、1 コマ待ってから「まだ届いていない」を読む
        float waitFrom = Time.unscaledTime;
        yield return null;
        while (Time.unscaledTime - waitFrom < PopWaitMaxSeconds)
        {
            float arrive = PlayerDrainHoleSkill.AbsorbArriveUnscaled;
            if (arrive < waitFrom || Time.unscaledTime >= arrive - PopLeadSeconds)
                break;
            yield return null;
        }
        Vector3 originWorld = originFn != null ? originFn() : Vector3.zero;
        float called = Time.unscaledTime;
        Canvas canvas = GetComponentInParent<Canvas>();
        RectTransform canvasRect = canvas != null ? canvas.transform as RectTransform : transform as RectTransform;
        Camera uiCam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        if (canvasRect == null) { onArrive?.Invoke(); yield break; }

        // 口が画面外なら画面の真ん中から
        if (!TryWorldToScreen(originWorld, out Vector2 startScreen))
            startScreen = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        startScreen.x = Mathf.Clamp(startScreen.x, Screen.width * 0.15f, Screen.width * 0.85f);
        startScreen.y = Mathf.Clamp(startScreen.y, Screen.height * 0.2f, Screen.height * 0.85f);
        Vector2 endScreen = startScreen + new Vector2(0f, -40f);
        bool toSlot = slotIndex >= 0 && TryResolveEndScreen(slotIndex, out endScreen);
        if (!toSlot && !TryResolveBackpackEndScreen(out endScreen))
            endScreen = startScreen + new Vector2(0f, -40f);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, startScreen, uiCam, out Vector2 startLocal);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, endScreen, uiCam, out Vector2 endLocal);

        Color glowC = UiTheme.BrassLight;
        Image ring = MakeImage(transform, "KnownCirclePopRing", RingSprite(), PopSize * 1.2f);
        Image ring2 = MakeImage(transform, "KnownCirclePopRing2", RingSprite(), PopSize * 1.2f);
        Image back = MakeImage(transform, "KnownCirclePopBack", RingSprite(), PopSize * 1.05f);
        Image img = MakeImage(transform, "KnownCirclePopIcon", icon, PopSize);
        foreach (var im in new[] { ring, ring2, back, img })
            im.rectTransform.anchoredPosition = startLocal;
        back.color = new Color(glowC.r, glowC.g, glowC.b, 0f);

        // 1. 弾ける（0→1.25→1）＋輪が 2 重に広がって消える。粒が口に届くまで脈打つ
        float t = 0f;
        while (true)
        {
            t = Time.unscaledTime - called;
            bool arrived = Time.unscaledTime >= PlayerDrainHoleSkill.AbsorbArriveUnscaled;
            if (t >= PopMaxSeconds || (t >= PopMinSeconds && arrived))
                break;
            float pop = t < 0.1f ? Mathf.Lerp(0f, 1.25f, t / 0.1f) : Mathf.Lerp(1.25f, 1f, Mathf.Clamp01((t - 0.1f) / 0.12f));
            float pulse = 1f + 0.05f * Mathf.Sin(t * 30f);
            img.rectTransform.localScale = Vector3.one * pop * pulse;
            img.color = Color.Lerp(Color.white * 2f, Color.white, Mathf.Clamp01(t / 0.2f));
            back.rectTransform.localScale = Vector3.one * pop;
            back.color = new Color(glowC.r, glowC.g, glowC.b, 0.55f * Mathf.Clamp01(pop));
            float u1 = Mathf.Clamp01(t / 0.35f), u2 = Mathf.Clamp01((t - 0.08f) / 0.4f);
            ring.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.4f, 2.1f, 1f - (1f - u1) * (1f - u1));
            ring.color = new Color(1f, 1f, 1f, 1f - u1);
            ring2.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.4f, 2.6f, 1f - (1f - u2) * (1f - u2));
            ring2.color = new Color(glowC.r, glowC.g, glowC.b, 0.8f * (1f - u2));
            yield return null;
        }
        Destroy(ring.gameObject);
        Destroy(ring2.gameObject);

        // 2. 枠へ飛ぶ（少し弧を描いて、小さくなりながら）
        Vector2 mid = Vector2.Lerp(startLocal, endLocal, 0.4f) + new Vector2(0f, 60f);
        float e = 0f;
        float dur = Mathf.Max(0.12f, PopFlySeconds);
        while (e < dur)
        {
            e += Time.unscaledDeltaTime;
            float u = Mathf.Clamp01(e / dur);
            float k = u * u * (3f - 2f * u);
            Vector2 p = Vector2.Lerp(Vector2.Lerp(startLocal, mid, k), Vector2.Lerp(mid, endLocal, k), k);
            img.rectTransform.anchoredPosition = p;
            back.rectTransform.anchoredPosition = p;
            float sc = Mathf.Lerp(1f, 0.45f, k);
            img.rectTransform.localScale = Vector3.one * sc;
            back.rectTransform.localScale = Vector3.one * sc;
            back.color = new Color(glowC.r, glowC.g, glowC.b, 0.55f * (1f - k));
            yield return null;
        }
        Destroy(img.gameObject);
        Destroy(back.gameObject);
        onArrive?.Invoke();
    }

    public void PlayIconFlight(PlayerSkillDefinition skill, Vector3 originWorld, int slotIndex, bool toBackpack = false,
        float durationOverride = -1f, System.Action onArrive = null)
    {
        if (skill == null || skill.icon == null)
            return;

        StartCoroutine(CoFlyIcon(skill.icon, originWorld, slotIndex, toBackpack, durationOverride, onArrive));
    }

    IEnumerator CoFlyIcon(Sprite icon, Vector3 originWorld, int slotIndex, bool toBackpack,
        float durationOverride = -1f, System.Action onArrive = null)
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        RectTransform canvasRect = canvas != null
            ? canvas.transform as RectTransform
            : transform as RectTransform;
        if (canvasRect == null)
            { onArrive?.Invoke(); yield break; }

        Camera uiCam = null;
        if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
            uiCam = canvas.worldCamera;

        if (!TryWorldToScreen(originWorld, out Vector2 startScreen))
            { onArrive?.Invoke(); yield break; }

        Vector2 endScreen;
        bool endResolved = toBackpack
            ? TryResolveBackpackEndScreen(out endScreen)
            : TryResolveEndScreen(slotIndex, out endScreen);
        if (!endResolved)
            endScreen = startScreen + new Vector2(180f, -220f);

        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, startScreen, uiCam, out Vector2 startLocal)
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                canvasRect, endScreen, uiCam, out Vector2 endLocal))
        {
            { onArrive?.Invoke(); yield break; }
        }

        var iconGo = new GameObject("StolenSkillFlightIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGo.transform.SetParent(transform, false);
        iconGo.transform.SetAsLastSibling();

        var iconRect = iconGo.GetComponent<RectTransform>();
        iconRect.anchorMin = iconRect.anchorMax = new Vector2(0.5f, 0.5f);
        iconRect.pivot = new Vector2(0.5f, 0.5f);
        float size = Mathf.Max(24f, PlayerStolenSkillAcquireFx.IconFlightSize);
        iconRect.sizeDelta = new Vector2(size, size);
        iconRect.anchoredPosition = startLocal;
        iconRect.localScale = Vector3.one * 1.15f;

        var image = iconGo.GetComponent<Image>();
        image.sprite = icon;
        image.preserveAspect = true;
        image.raycastTarget = false;
        image.color = Color.white;

        float duration = durationOverride > 0f
            ? Mathf.Max(0.12f, durationOverride)
            : Mathf.Max(0.12f, PlayerStolenSkillAcquireFx.IconFlightDurationUnscaled);
        float elapsed = 0f;

        // ホイールの軸にドレインホールがあるなら、いったん渦へ落としてから枠へ出す。
        // 「吸ったから手に入った」を飛び方で見せる ―― 渦を素通りして枠へ直行すると、
        // 奪取とドレインホールが別々の仕組みに見える。
        if (TryResolveHubLocal(canvasRect, uiCam, out Vector2 hubLocal))
        {
            // 控え行きは渦からバックパックまでが枠より遠い（画面の端から端）ので、
            // 吐き出しの区間を長く取る（全体 1.3 倍・渦までの割合 0.7 → 0.5）。目で追える速さにする。
            float hubDuration = toBackpack ? duration * 1.3f : duration;
            float swallowShare = toBackpack ? 0.5f : 0.7f;
            yield return CoFlyViaHub(iconRect, image, startLocal, hubLocal, endLocal, hubDuration, swallowShare);
            Destroy(iconGo);
            if (toBackpack)
                OnBackpackArrival();
            onArrive?.Invoke();
            yield break;
        }

        Vector2 midLocal = Vector2.Lerp(startLocal, endLocal, 0.45f)
            + new Vector2(0f, Mathf.Abs(endLocal.y - startLocal.y) * 0.18f + 40f);

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = t * t * (3f - 2f * t);

            Vector2 a = Vector2.Lerp(startLocal, midLocal, eased);
            Vector2 b = Vector2.Lerp(midLocal, endLocal, eased);
            iconRect.anchoredPosition = Vector2.Lerp(a, b, eased);
            iconRect.localScale = Vector3.one * Mathf.Lerp(1.15f, 0.72f, eased);

            Color c = image.color;
            c.a = Mathf.Lerp(1f, 0.92f, eased);
            image.color = c;

            yield return null;
        }

        iconRect.anchoredPosition = endLocal;
        // FX-3: 着弾パンチは別段。
        Destroy(iconGo);
        if (toBackpack)
            OnBackpackArrival();
        onArrive?.Invoke();
    }

    /// <summary>
    /// 控え行きの着弾: バックパックのリングを金に光らせ、未読バッジを増やす。
    /// バッジはここで増やす（NotifySkillReserved 側では増やさない）。飛んでいる最中に
    /// バッジだけ先に跳ねると「まだ届いていないのに数が増えた」になるため。
    /// </summary>
    static void OnBackpackArrival()
    {
        BackpackNewBadge.AddSkill();
        BackpackCapacityRingUI.PlayReceiveGlowIfAvailable();
    }

    /// <summary>
    /// 敵 → 渦（ホイールの軸）→ 枠。全体の 7 割で渦へ吸い込まれ（縮む）、
    /// 残りで渦から枠へ吐き出される（戻る）。渦は通り抜けた瞬間に一度跳ねる。
    /// </summary>
    static IEnumerator CoFlyViaHub(
        RectTransform iconRect, Image image,
        Vector2 startLocal, Vector2 hubLocal, Vector2 endLocal, float duration, float swallowShare = 0.7f)
    {
        float SwallowShare = Mathf.Clamp(swallowShare, 0.2f, 0.9f);
        Vector2 midLocal = Vector2.Lerp(startLocal, hubLocal, 0.45f)
            + new Vector2(0f, Mathf.Abs(hubLocal.y - startLocal.y) * 0.18f + 40f);

        bool popped = false;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            if (t < SwallowShare)
            {
                float u = t / SwallowShare;
                // 終盤で加速させる。等速だと「置きに行った」、加速だと「吸い込まれた」。
                float eased = Mathf.Lerp(u * u * (3f - 2f * u), u * u * u, 0.45f);
                Vector2 a = Vector2.Lerp(startLocal, midLocal, eased);
                Vector2 b = Vector2.Lerp(midLocal, hubLocal, eased);
                iconRect.anchoredPosition = Vector2.Lerp(a, b, eased);
                iconRect.localScale = Vector3.one * Mathf.Lerp(1.15f, 0.35f, eased);
                iconRect.localRotation = Quaternion.Euler(0f, 0f, -300f * eased);
            }
            else
            {
                if (!popped)
                {
                    popped = true;
                    PlayerDimDecoyCooldownHud hud = PlayerDimDecoyCooldownHud.FindActiveInstance();
                    if (hud != null)
                        hud.PlayPassThroughPop();
                }

                float u = (t - SwallowShare) / (1f - SwallowShare);
                float eased = 1f - (1f - u) * (1f - u);
                iconRect.anchoredPosition = Vector2.Lerp(hubLocal, endLocal, eased);
                iconRect.localScale = Vector3.one * Mathf.Lerp(0.35f, 0.72f, eased);
                iconRect.localRotation = Quaternion.identity;
            }

            yield return null;
        }

        iconRect.anchoredPosition = endLocal;
    }

    static bool TryResolveHubLocal(RectTransform canvasRect, Camera uiCam, out Vector2 hubLocal)
    {
        hubLocal = default;
        PlayerSkillHotbarHud hotbar = PlayerSkillHotbarHud.FindActiveInstance();
        if (hotbar == null || !hotbar.TryGetHubScreenCenter(out Vector2 hubScreen))
            return false;

        return RectTransformUtility.ScreenPointToLocalPointInRectangle(
            canvasRect, hubScreen, uiCam, out hubLocal);
    }

    static bool TryWorldToScreen(Vector3 world, out Vector2 screen)
    {
        screen = default;
        Camera worldCam = Camera.main;
        if (worldCam == null)
            return false;

        screen = RectTransformUtility.WorldToScreenPoint(worldCam, world);
        return true;
    }

    static bool TryResolveEndScreen(int slotIndex, out Vector2 screen)
    {
        screen = default;
        PlayerSkillHotbarHud hotbar = PlayerSkillHotbarHud.FindActiveInstance();
        return hotbar != null && hotbar.TryGetSkillSlotScreenCenter(slotIndex, out screen);
    }

    /// <summary>控え行き: HUD のバックパックアイコンの中心。</summary>
    static bool TryResolveBackpackEndScreen(out Vector2 screen)
    {
        screen = default;
        BackpackCapacityRingUI ring = BackpackCapacityRingUI.Instance;
        return ring != null && ring.TryGetIconScreenCenter(out screen);
    }
}
