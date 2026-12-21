using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 今戦っている敵の HP を画面上部に大きく出す（2026-10-12 太郎「攻撃している・ターゲットになっている敵の HP を画面上部に大きく。
/// 出ている間は所持金 UI を下げる」）。
/// <para>
/// 対象: プレイヤーが最後にダメージを与えた敵、またはプレイヤーの近接の自動ターゲット（<see cref="PlayerMeleeAutoTarget"/>）。
/// 最後に当ててから <see cref="HideAfterSeconds"/> 秒たつか、倒して少したつと消える。
/// ボス（<see cref="BossScreenHealthBar"/> 付き）は自分の大きなバーがあるので出さない。
/// </para>
/// <para>
/// 2026-10-12 作り直し（太郎「敵の体力バーが Player の体力バーに近くて、低クオリティ」）:
/// 以前は幅 700・高さ 22 のただの赤い帯で、プレイヤーの HP バー（右端 x≈610）と同じ高さに並び、
/// プレイヤーのバーの続きに見えていた。→ 幅を 540 に詰めて間を空け、名前を中央に置いて
/// 真鍮の縁・菱形の飾り・グラデーションの帯・削れ跡・被弾の白い閃き・揺れで「敵の札」として別物に見せる。
/// </para>
/// <para>
/// バーは Main Canvas の上部中央に実行時に作る（シーンには置かない）。
/// 出ている間は所持金（PlayerWalletGoldHud、画面上部中央）を <see cref="WalletShift"/> だけ下へずらし、消えたら戻す。
/// </para>
/// </summary>
[DefaultExecutionOrder(200)]
public sealed class EnemyTargetScreenHealthBar : MonoBehaviour
{
    const float HideAfterSeconds = 6f;
    const float AfterDeathSeconds = 1.2f;

    // 寸法（1920x1080 基準）。プレイヤーの HP バーの右端（x≈610）から 90px 以上離す。
    const float BarWidth = 540f, FrameHeight = 26f, FillInset = 5f, TopMargin = 24f, NameHeight = 34f;
    const float DownHeight = 7f, DownGap = 5f;   // ダウンゲージ（HP の下の細い帯）
    const float WalletShift = 92f;
    const float RuleLength = 150f;               // 名前の左右に伸びる真鍮の線

    const string CanvasName = "Main Canvas";
    const string WalletName = "PlayerWalletGoldHud";

    static EnemyTargetScreenHealthBar s_instance;

    Health _target;
    // 壊せる置物（属性鉱石・魔法壁）を叩いているときは、こちらを出す（2026-10-15 自分「耐久値を敵の体力みたいに上に」）。
    IOreHittable _breakable;
    Object _breakableObject;
    string _breakableName;
    float _lastHitTime = -999f;
    float _deathTime = -1f;
    float _residue = 1f;
    float _residueHoldUntil;
    float _shown;          // 0〜1 の出方（フェード）
    float _lastRatio = 1f;
    float _flashUntil, _shakeUntil, _shakeAmp;

    RectTransform _canvas, _root, _content, _wallet;
    CanvasGroup _group;
    Image _fill, _residueImg, _downFill, _flash, _edge;
    RectTransform _fillArea, _downBar, _ruleLeft, _ruleRight, _diamondLeft, _diamondRight;
    TextMeshProUGUI _downLabel;
    EnemyDownGauge _gauge;
    EnemyDownStateController _downState;
    TextMeshProUGUI _name, _numbers;
    Vector2 _walletBase;
    bool _walletBaseKnown;
    Transform _player;
    bool _name_dirty;
    GameLanguage _language = (GameLanguage)(-1);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null)
            return;
        var go = new GameObject("EnemyTargetScreenHealthBar");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<EnemyTargetScreenHealthBar>();
    }

    void OnEnable() => Health.AnyDamageApplied += OnAnyDamage;
    void OnDisable() => Health.AnyDamageApplied -= OnAnyDamage;

    void OnAnyDamage(Health victim, float damage, DamageHitContext context)
    {
        if (victim == null || victim.CompareTag("Player") || !IsDealtByPlayer(context))
            return;
        if (victim.GetComponent<BossScreenHealthBar>() != null)
            return;
        ClearBreakable();
        SetTarget(victim);
        _lastHitTime = Time.unscaledTime;
    }

    static bool IsDealtByPlayer(DamageHitContext context)
    {
        for (Transform t = context.DamageSource; t != null; t = t.parent)
            if (t.CompareTag("Player"))
                return true;
        return false;
    }

    void SetTarget(Health h)
    {
        if (h == _target)
            return;
        _target = h;
        _deathTime = -1f;
        float r = Ratio(h);
        _residue = r;
        _lastRatio = r;
        _name_dirty = true;
        _gauge = h != null ? h.GetComponent<EnemyDownGauge>() : null;
        _downState = h != null ? h.GetComponent<EnemyDownStateController>() : null;
    }

    /// <summary>
    /// 壊せる置物（属性鉱石・魔法壁）をプレイヤーが叩いた。<b>削る前に</b>呼ぶ（削れた分が白く光る）。
    /// 敵を叩くか、近接の自動ターゲットに敵が入るまで、こちらを出す。
    /// </summary>
    public static void NotifyBreakableHit(IOreHittable target, string displayName)
    {
        if (s_instance == null || target == null)
            return;
        s_instance.SetBreakable(target, displayName);
    }

    void SetBreakable(IOreHittable target, string displayName)
    {
        if (!ReferenceEquals(_breakable, target))
        {
            _breakable = target;
            _breakableObject = target as Object;
            _deathTime = -1f;
            float r = BreakableRatio();
            _residue = r;
            _lastRatio = r;
        }
        _breakableName = displayName;
        _name_dirty = true;
        _target = null;
        _gauge = null;
        _downState = null;
        _lastHitTime = Time.unscaledTime;
    }

    void ClearBreakable()
    {
        if (_breakable == null)
            return;
        _breakable = null;
        _breakableObject = null;
        _name_dirty = true;
    }

    bool HasBreakable => _breakable != null && _breakableObject != null;

    float BreakableRatio() => _breakable != null ? Mathf.Clamp01((float)_breakable.Remaining / Mathf.Max(1, _breakable.MaxDurability)) : 0f;

    static float Ratio(Health h) => h != null ? Mathf.Clamp01(h.CurrentHealth / Mathf.Max(1f, h.maxHealth)) : 0f;

    void Update()
    {
        float now = Time.unscaledTime;

        // 近接の自動ターゲット（攻撃を振った相手）も対象にする
        if (_player == null)
        {
            GameObject p = GameObject.FindWithTag("Player");
            _player = p != null ? p.transform : null;
        }
        if (_player != null)
        {
            Transform auto = PlayerMeleeAutoTarget.GetCurrentTarget(_player);
            Health h = auto != null ? auto.GetComponentInParent<Health>() : null;
            bool breakableRecent = HasBreakable && now - _lastHitTime <= 1.5f;
            if (!breakableRecent && h != null && !h.IsDead && !h.CompareTag("Player") && h.GetComponent<BossScreenHealthBar>() == null)
            {
                ClearBreakable();
                SetTarget(h);
                _lastHitTime = Mathf.Max(_lastHitTime, now - HideAfterSeconds + 1f);   // 狙っている間は消さない
            }
        }

        bool visible = false;
        if (_breakable != null && _breakableObject == null)
            ClearBreakable();
        if (HasBreakable)
        {
            if (_breakable.IsBroken)
            {
                if (_deathTime < 0f) _deathTime = now;
                visible = now - _deathTime <= AfterDeathSeconds;
            }
            else
            {
                visible = now - _lastHitTime <= HideAfterSeconds;
            }
        }
        else if (_target != null && _target.isActiveAndEnabled)
        {
            if (_target.IsDead)
            {
                if (_deathTime < 0f) _deathTime = now;
                visible = now - _deathTime <= AfterDeathSeconds;
            }
            else
            {
                visible = now - _lastHitTime <= HideAfterSeconds;
            }
        }
        else
        {
            _target = null;
        }

        if (!EnsureUi())
            return;

        // 言語を切り替えたら名前と「ダウン」を引き直す
        if (_language != GameSettings.CurrentLanguage)
        {
            _language = GameSettings.CurrentLanguage;
            _downLabel.text = GameStrings.Get("enemy.bar.down");
            _name_dirty = true;
        }

        _shown = Mathf.MoveTowards(_shown, visible ? 1f : 0f, Time.unscaledDeltaTime * 6f);
        _group.alpha = Smooth(_shown);
        _root.gameObject.SetActive(_shown > 0.001f);

        if (_target != null || HasBreakable)
        {
            bool breakable = HasBreakable;
            float ratio = breakable ? BreakableRatio() : Ratio(_target);

            // 削れた瞬間: 帯を白く光らせ、札ごと少し揺らす（削った割合が大きいほど強く）
            if (ratio < _lastRatio - 0.0001f)
            {
                float chunk = _lastRatio - ratio;
                _flashUntil = now + 0.14f;
                _shakeUntil = now + 0.22f;
                _shakeAmp = Mathf.Clamp(4f + chunk * 60f, 4f, 12f);
            }
            _lastRatio = ratio;

            _fill.fillAmount = ratio;
            // 減った分は 0.4 秒待ってから縮む（どれだけ削ったか見える）
            if (ratio < _residue - 0.0001f)
            {
                if (now > _residueHoldUntil + 0.6f) _residueHoldUntil = now + 0.4f;
                if (now >= _residueHoldUntil) _residue = Mathf.MoveTowards(_residue, ratio, Time.unscaledDeltaTime * 0.8f);
            }
            else
            {
                _residue = ratio;
            }
            _residueImg.fillAmount = _residue;

            // 帯の先端の明るい線
            float innerW = BarWidth - FillInset * 2f;
            _edge.rectTransform.anchoredPosition = new Vector2(innerW * ratio, 0f);
            _edge.enabled = ratio > 0.002f && ratio < 0.998f;

            // 残り 25% を切ったら赤が脈打つ
            Color baseTint = Color.white;
            if (ratio <= 0.25f && ratio > 0f)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(now * 9f);
                baseTint = Color.Lerp(Color.white, new Color(1f, 0.82f, 0.78f), pulse);
            }
            _fill.color = baseTint;

            float flash = Mathf.Clamp01((_flashUntil - now) / 0.14f);
            _flash.fillAmount = Mathf.Max(ratio, _residue);
            _flash.color = new Color(1f, 1f, 1f, 0.7f * flash);

            UpdateDownGauge(now);
            _numbers.text = breakable
                ? _breakable.Remaining + " / " + _breakable.MaxDurability
                : Mathf.CeilToInt(_target.CurrentHealth) + " / " + Mathf.CeilToInt(_target.maxHealth);
            if (_name_dirty)
            {
                _name.text = breakable ? _breakableName : DisplayName(_target) + WeakSuffix(_target);
                _name.ForceMeshUpdate();
                PlaceOrnaments();
                _name_dirty = false;
            }
        }

        // 出るときは上から少し降りてくる。被弾で横に揺れる。
        float shake = 0f;
        if (now < _shakeUntil)
        {
            float k = (_shakeUntil - now) / 0.22f;
            shake = Mathf.Sin(now * 90f) * _shakeAmp * k * k;
        }
        _content.anchoredPosition = new Vector2(shake, (1f - Smooth(_shown)) * 10f);

        // 所持金を下げる（出方に合わせてなめらかに）
        if (_wallet == null && _canvas != null)
        {
            Transform w = _canvas.Find(WalletName);
            if (w != null)
            {
                _wallet = (RectTransform)w;
                _walletBase = _wallet.anchoredPosition;
                _walletBaseKnown = true;
            }
        }
        if (_wallet != null && _walletBaseKnown)
            _wallet.anchoredPosition = _walletBase + new Vector2(0f, -WalletShift * Smooth(_shown));
    }

    static float Smooth(float t) => t * t * (3f - 2f * t);

    /// <summary>
    /// ダウンゲージ: 溜まり具合を琥珀の細い帯で。満タンに近いほど明るく脈打つ。ダウン中は「ダウン」の文字が出て、帯は満タンで光る。
    /// ダウンゲージを持たない敵は帯ごと隠す。
    /// </summary>
    void UpdateDownGauge(float now)
    {
        bool has = _gauge != null;
        _downBar.gameObject.SetActive(has);
        // 魔力切れ（止まっているだけで会心の付かない状態）は「ダウン」と出さない。文字だけ「魔力切れ」にして、帯は普段どおり（2026-11-18）
        bool manaOut = _downState != null && _downState.IsStaggerOnly;
        bool downed = _downState != null && _downState.IsDowned && !manaOut;
        _downLabel.gameObject.SetActive(downed || manaOut);
        if (downed || manaOut)
            _downLabel.text = GameStrings.Get(manaOut ? "enemy.bar.manaout" : "enemy.bar.down");   // 同じ文字なら TMP は作り直さない
        if (manaOut)
            _downLabel.alpha = 0.9f;
        if (!has)
            return;
        float ratio = downed ? 1f : _gauge.FillRatio;
        _downFill.fillAmount = ratio;
        Color baseCol = EnemyHpBarSkin.DownFill;
        if (downed)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(now * 10f);
            _downFill.color = Color.Lerp(baseCol, Color.white, 0.35f + 0.35f * pulse);
            _downLabel.alpha = 0.75f + 0.25f * pulse;
        }
        else
        {
            float pulse = ratio > 0.8f ? (0.5f + 0.5f * Mathf.Sin(now * 8f)) * (ratio - 0.8f) / 0.2f : 0f;
            _downFill.color = Color.Lerp(baseCol, Color.white, 0.4f * pulse);
        }
    }

    /// <summary>名前の幅に合わせて、左右の菱形と真鍮の線を名前のすぐ外へ置く。</summary>
    void PlaceOrnaments()
    {
        float half = Mathf.Min(_name.preferredWidth, BarWidth - 2f * (RuleLength * 0.5f + 30f)) * 0.5f;
        float d = half + 16f;
        _diamondLeft.anchoredPosition = new Vector2(-d, 0f);
        _diamondRight.anchoredPosition = new Vector2(d, 0f);
        _ruleLeft.anchoredPosition = new Vector2(-d - 10f, 0f);
        _ruleRight.anchoredPosition = new Vector2(d + 10f, 0f);
    }

    void OnDestroy()
    {
        if (_wallet != null && _walletBaseKnown)
            _wallet.anchoredPosition = _walletBase;
        if (_root != null)
            Destroy(_root.gameObject);
    }

    /// <summary>
    /// 表示名は言語設定に合わせる（2026-10-12「ちゃんと言語対応も」）。
    /// 敵のルートの <see cref="CombatDisplayName"/>（GameStrings のキー）から引き、無ければ GameObject 名で代用。
    /// </summary>
    static string DisplayName(Health h)
    {
        CombatDisplayName named = h.GetComponentInParent<CombatDisplayName>();
        if (named == null) named = h.GetComponentInChildren<CombatDisplayName>(true);
        string resolved = named != null ? named.Resolve() : null;
        return !string.IsNullOrEmpty(resolved) ? resolved : CombatDisplayName.CleanObjectName(h.name) ?? h.name;
    }

    /// <summary>
    /// 2026-11-18 夜 名前の後ろに弱点を小さく足す（例「  弱点: 氷」）。名前は対象と言語が変わった時にしか作り直さないので毎フレームは作らない。
    /// </summary>
    internal static string WeakSuffix(Health h)
    {
        ElementMask m = EnemyWeaknessRules.WeaknessOf(h);
        string key, color;
        if ((m & ElementMask.Fire) != 0) { key = "enemy.bar.elem.fire"; color = "FF8A4C"; }
        else if ((m & ElementMask.Ice) != 0) { key = "enemy.bar.elem.ice"; color = "7FD4FF"; }
        else if ((m & ElementMask.Grass) != 0) { key = "enemy.bar.elem.grass"; color = "8FE07A"; }
        else if ((m & ElementMask.Wind) != 0) { key = "enemy.bar.elem.wind"; color = "B8F0D0"; }
        else return "";
        return "  <size=70%><color=#" + color + ">" + GameStrings.Get("enemy.bar.weak") + ": " + GameStrings.Get(key) + "</color></size>";
    }

    // ── UI を作る ──────────────────────────────────────

    bool EnsureUi()
    {
        if (_root != null)
            return true;
        if (_canvas == null)
        {
            GameObject c = GameObject.Find(CanvasName);
            if (c == null)
                return false;
            _canvas = (RectTransform)c.transform;
        }

        float totalH = NameHeight + FrameHeight + DownGap + DownHeight;

        var rootGo = new GameObject("TargetEnemyHpBar", typeof(RectTransform));
        rootGo.layer = _canvas.gameObject.layer;
        _root = (RectTransform)rootGo.transform;
        _root.SetParent(_canvas, false);
        _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 1f);
        _root.pivot = new Vector2(0.5f, 1f);
        _root.sizeDelta = new Vector2(BarWidth, totalH);
        _root.anchoredPosition = new Vector2(0f, -TopMargin);
        _group = rootGo.AddComponent<CanvasGroup>();
        _group.interactable = false;
        _group.blocksRaycasts = false;
        _group.alpha = 0f;

        // 揺れ・降りてくる動きはこの中身だけに掛ける（root の位置は所持金の計算に使わない）
        _content = NewRect("Content", _root);
        Stretch(_content, 0f);

        // ── 名前の行: ◆──── 名前 ────◆ ──
        RectTransform nameRow = NewRect("NameRow", _content);
        nameRow.anchorMin = new Vector2(0f, 1f);
        nameRow.anchorMax = new Vector2(1f, 1f);
        nameRow.pivot = new Vector2(0.5f, 1f);
        nameRow.sizeDelta = new Vector2(0f, NameHeight);
        nameRow.anchoredPosition = Vector2.zero;

        _name = NewText(nameRow, "Name", TextAlignmentOptions.Center, 25f, UiTheme.TextStrong);
        _name.characterSpacing = 6f;

        _ruleLeft = NewRule(nameRow, "RuleLeft", true);
        _ruleRight = NewRule(nameRow, "RuleRight", false);
        _diamondLeft = NewDiamond(nameRow, "DiamondLeft");
        _diamondRight = NewDiamond(nameRow, "DiamondRight");

        // ダウン中の文字（名前の行の右端）
        _downLabel = NewText(nameRow, "DownLabel", TextAlignmentOptions.Right, 22f, EnemyHpBarSkin.DownFill);
        _downLabel.text = GameStrings.Get("enemy.bar.down");
        _downLabel.gameObject.SetActive(false);

        // ── HP バー: 真鍮の縁 → 下地 → 削れ跡 → HP（グラデーション）→ ツヤ → 先端の線 → 被弾の閃き → 目盛り ──
        RectTransform bar = NewRect("Bar", _content);
        bar.anchorMin = new Vector2(0f, 1f);
        bar.anchorMax = new Vector2(1f, 1f);
        bar.pivot = new Vector2(0.5f, 1f);
        bar.sizeDelta = new Vector2(0f, FrameHeight);
        bar.anchoredPosition = new Vector2(0f, -NameHeight);

        Image shadow = NewImage(bar, "Shadow", new Color(0f, 0f, 0f, 0.45f));
        Stretch(shadow.rectTransform, -3f);
        shadow.rectTransform.anchoredPosition = new Vector2(0f, -3f);

        Image plate = NewImage(bar, "Plate", UiTheme.Ink);
        Stretch(plate.rectTransform, 0f);
        if (UiTheme.PlateCham != null)
        {
            plate.sprite = UiTheme.PlateCham;
            plate.type = Image.Type.Sliced;
            plate.pixelsPerUnitMultiplier = 2f;
            plate.color = new Color(0.16f, 0.13f, 0.11f, 1f);
        }

        _fillArea = NewRect("FillArea", bar);
        Stretch(_fillArea, FillInset);

        Image track = NewImage(_fillArea, "Track", UiTheme.GaugeTrack);
        Stretch(track.rectTransform, 0f);

        _residueImg = NewFilled(_fillArea, "Residue", UiTheme.HpResidue);
        _fill = NewFilled(_fillArea, "Fill", Color.white);
        _fill.sprite = HpGradientSprite();

        Image shine = NewImage(_fillArea, "Shine", new Color(1f, 1f, 1f, 0.13f));
        shine.rectTransform.anchorMin = new Vector2(0f, 0.55f);
        shine.rectTransform.anchorMax = Vector2.one;
        shine.rectTransform.offsetMin = shine.rectTransform.offsetMax = Vector2.zero;

        // 25% ごとの目盛り（どのくらい残っているかを数字なしで読める）
        for (int i = 1; i < 4; i++)
        {
            Image tick = NewImage(_fillArea, "Tick" + i, new Color(0f, 0f, 0f, 0.38f));
            RectTransform tr = tick.rectTransform;
            tr.anchorMin = new Vector2(i * 0.25f, 0f);
            tr.anchorMax = new Vector2(i * 0.25f, 1f);
            tr.pivot = new Vector2(0.5f, 0.5f);
            tr.sizeDelta = new Vector2(2f, 0f);
            tr.anchoredPosition = Vector2.zero;
        }

        _edge = NewImage(_fillArea, "Edge", new Color(1f, 0.92f, 0.82f, 0.9f));
        RectTransform er = _edge.rectTransform;
        er.anchorMin = new Vector2(0f, 0f);
        er.anchorMax = new Vector2(0f, 1f);
        er.pivot = new Vector2(0.5f, 0.5f);
        er.sizeDelta = new Vector2(2f, 0f);

        _flash = NewFilled(_fillArea, "Flash", new Color(1f, 1f, 1f, 0f));

        Image frame = NewImage(bar, "Frame", UiTheme.Brass);
        Stretch(frame.rectTransform, 0f);
        if (UiTheme.FrameCham != null)
        {
            frame.sprite = UiTheme.FrameCham;
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = 2f;
            frame.fillCenter = false;
            frame.color = Color.white;
        }
        else
        {
            frame.enabled = false;
        }

        // 数字はバーの中の右端に小さく（名前の行を広く使うため）
        _numbers = NewText(bar, "Numbers", TextAlignmentOptions.Right, 15f, UiTheme.TextStrong);
        Stretch(_numbers.rectTransform, 0f);
        _numbers.rectTransform.offsetMax = new Vector2(-12f, 0f);
        _numbers.outlineWidth = 0.28f;

        // ── ダウンゲージ（HP の下、少し短く） ──
        _downBar = NewRect("DownBar", _content);
        _downBar.anchorMin = new Vector2(0.08f, 1f);
        _downBar.anchorMax = new Vector2(0.92f, 1f);
        _downBar.pivot = new Vector2(0.5f, 1f);
        _downBar.sizeDelta = new Vector2(0f, DownHeight);
        _downBar.anchoredPosition = new Vector2(0f, -(NameHeight + FrameHeight + DownGap));
        Image downFrame = NewImage(_downBar, "Frame", UiTheme.Ink);
        Stretch(downFrame.rectTransform, 0f);
        Image downTrack = NewImage(_downBar, "Track", EnemyHpBarSkin.DownTrack);
        Stretch(downTrack.rectTransform, 1.5f);
        _downFill = NewFilled(_downBar, "Fill", EnemyHpBarSkin.DownFill);
        Stretch(_downFill.rectTransform, 1.5f);
        _downFill.fillAmount = 0f;

        rootGo.SetActive(false);
        return true;
    }

    RectTransform NewRule(RectTransform parent, string name, bool left)
    {
        Image img = NewImage(parent, name, UiTheme.WithAlpha(UiTheme.Brass, 0.85f));
        if (UiTheme.FadeRight != null)
            img.sprite = UiTheme.FadeRight;   // 名前側が濃く、外へ向かって消える
        RectTransform r = img.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.pivot = new Vector2(0f, 0.5f);
        r.sizeDelta = new Vector2(RuleLength, 2f);
        if (left)
            r.localScale = new Vector3(-1f, 1f, 1f);
        return r;
    }

    RectTransform NewDiamond(RectTransform parent, string name)
    {
        Image img = NewImage(parent, name, UiTheme.Brass);
        if (UiTheme.Diamond != null)
            img.sprite = UiTheme.Diamond;
        else
            img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        RectTransform r = img.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.pivot = new Vector2(0.5f, 0.5f);
        r.sizeDelta = new Vector2(11f, 11f);
        return r;
    }

    TextMeshProUGUI NewText(RectTransform parent, string name, TextAlignmentOptions align, float size, Color color)
    {
        RectTransform r = NewRect(name, parent);
        Stretch(r, 0f);
        var t = r.gameObject.AddComponent<TextMeshProUGUI>();
        TMP_FontAsset font = UiTheme.FontBodyBold;
        if (font != null) t.font = font;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.raycastTarget = false;
        t.enableWordWrapping = false;
        t.outlineWidth = 0.2f;
        t.outlineColor = UiTheme.Ink;
        return t;
    }

    static void Stretch(RectTransform r, float inset)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.pivot = new Vector2(0.5f, 0.5f);
        r.offsetMin = new Vector2(inset, inset);
        r.offsetMax = new Vector2(-inset, -inset);
    }

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        var r = (RectTransform)go.transform;
        r.SetParent(parent, false);
        return r;
    }

    static Image NewImage(RectTransform parent, string name, Color color)
    {
        RectTransform r = NewRect(name, parent);
        var img = r.gameObject.AddComponent<Image>();
        img.sprite = WhiteSprite();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static Image NewFilled(RectTransform parent, string name, Color color)
    {
        Image img = NewImage(parent, name, color);
        Stretch(img.rectTransform, 0f);
        img.type = Image.Type.Filled;
        img.fillMethod = Image.FillMethod.Horizontal;
        img.fillOrigin = 0;
        img.fillAmount = 1f;
        return img;
    }

    static Sprite s_white;
    static Sprite WhiteSprite()
    {
        if (s_white == null)
        {
            Texture2D tex = Texture2D.whiteTexture;
            s_white = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
        }
        return s_white;
    }

    /// <summary>HP の帯: 左が暗い赤、右が明るい赤。縦にも上を少し明るくして丸みを出す。</summary>
    static Sprite s_hpGradient;
    static Sprite HpGradientSprite()
    {
        if (s_hpGradient != null)
            return s_hpGradient;
        UiTheme.GaugeEndpoints(UiTheme.Hp, out Color left, out Color right);
        const int w = 128, h = 16;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        for (int y = 0; y < h; y++)
        {
            float v = y / (h - 1f);
            float lift = Mathf.Lerp(0.82f, 1.12f, v);   // 下を暗く、上を明るく
            for (int x = 0; x < w; x++)
            {
                Color c = Color.Lerp(left, right, x / (w - 1f));
                tex.SetPixel(x, y, new Color(c.r * lift, c.g * lift, c.b * lift, 1f));
            }
        }
        tex.Apply();
        s_hpGradient = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
        s_hpGradient.hideFlags = HideFlags.HideAndDontSave;
        return s_hpGradient;
    }
}
