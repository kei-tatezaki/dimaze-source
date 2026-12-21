using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 画面左側にアイテム獲得通知を積み上げ表示する。
/// </summary>
[DisallowMultipleComponent]
public sealed class ItemPickupFeedUI : MonoBehaviour
{
    const int MaxVisibleEntries = 5;
    /// <summary>
    /// 地図の下から積む（2026-11-16）。前は上端 240px で、地図（下端 ≈330px）の下に古い通知が潜って字が切れていた。
    /// 同じ物を続けて拾ったら 1 行にまとめて「×2」にする（他のゲームと同じ）。
    /// </summary>
    public static bool BelowMinimapAndMerge = true;
    const float BelowMinimapTopY = -352f;
    /// <summary>「Acquired Gorotsuki Gauntlet [Common]」が 2 行に折れていたので、地図と同じ幅まで広げる（2026-11-16）。</summary>
    float EntryWidth => BelowMinimapAndMerge ? Mathf.Max(entryWidth, 380f) : entryWidth;
    const float EntryLifetimeSeconds = 3.2f;
    const float FadeOutSeconds = 0.45f;
    const float EntryHeight = 52f;
    const float EntrySpacing = 6f;

    static ItemPickupFeedUI s_instance;
    static bool s_subscribed;

    [SerializeField] RectTransform entryContainer;
    [SerializeField] float topOffsetY = -240f;
    [SerializeField] float leftOffsetX = 24f;
    [SerializeField] float entryWidth = 320f;
    [SerializeField] float iconSize = 44f;
    // 右下のスキル輪（上端 y≈580）に届かない高さ
    const float FeedHeight = 320f;
    static Color textColor => UiTheme.TextBody;

    readonly List<EntryView> _activeEntries = new();

    sealed class EntryView
    {
        public RectTransform root;
        public CanvasGroup canvasGroup;
        public Image iconImage;
        public TextMeshProUGUI label;
        public Coroutine lifetimeRoutine;
        public string itemId;
        public ItemRarity rarity;
        public int count;
        public string displayName;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void SubscribePickupEvent()
    {
        if (s_subscribed)
            return;

        WorldDroppedItem.ItemPickedUpWithRoll += HandleItemPickedUp;
        s_subscribed = true;
    }

    static void HandleItemPickedUp(string itemId, int count, ItemRarity rarity, int roll)
    {
        if (string.IsNullOrEmpty(itemId))
            return;

        EnsureOnMainCanvas()?.ShowPickup(itemId, count, rarity, roll);
    }

    public static ItemPickupFeedUI EnsureOnMainCanvas()
    {
        if (s_instance != null)
            return s_instance;

        GameObject canvasRoot = MainCanvasUtility.Find(includeInactive: true);
        if (canvasRoot == null)
            return null;

        s_instance = canvasRoot.GetComponentInChildren<ItemPickupFeedUI>(true);
        if (s_instance != null)
            return s_instance;

        Transform playerPanel = MainCanvasUtility.FindChild(canvasRoot.transform, "PlayerPanel");
        Transform parent = playerPanel != null ? playerPanel : canvasRoot.transform;

        var feedGo = new GameObject("ItemPickupFeedUI", typeof(RectTransform));
        feedGo.transform.SetParent(parent, false);
        var feedRect = feedGo.GetComponent<RectTransform>();
        feedRect.anchorMin = new Vector2(0f, 1f);
        feedRect.anchorMax = new Vector2(0f, 1f);
        feedRect.pivot = new Vector2(0f, 1f);
        feedRect.anchoredPosition = new Vector2(24f, -240f);
        feedRect.sizeDelta = new Vector2(320f, 420f);

        var containerGo = new GameObject("EntryContainer", typeof(RectTransform));
        containerGo.transform.SetParent(feedGo.transform, false);
        var containerRect = containerGo.GetComponent<RectTransform>();
        containerRect.anchorMin = new Vector2(0f, 1f);
        containerRect.anchorMax = new Vector2(0f, 1f);
        containerRect.pivot = new Vector2(0f, 1f);
        containerRect.anchoredPosition = Vector2.zero;
        containerRect.sizeDelta = new Vector2(320f, 420f);

        var feed = feedGo.AddComponent<ItemPickupFeedUI>();
        feed.entryContainer = containerRect;
        s_instance = feed;
        return feed;
    }

    void OnDestroy()
    {
        if (s_instance == this)
            s_instance = null;
    }

    void Awake()
    {
        if (entryContainer == null)
            entryContainer = transform as RectTransform;

        ApplyLayoutDefaults();
    }

    void ApplyLayoutDefaults()
    {
        if (entryContainer == null)
            return;

        var selfRect = transform as RectTransform;
        if (selfRect != null)
        {
            // 2026-10-12: 左の操作ガイド（y 238〜703）と重なっていたので画面の右上へ移した。
            // leftOffsetX は「画面の端からの距離」として使う（右上なので右端から）。
            selfRect.anchorMin = new Vector2(1f, 1f);
            selfRect.anchorMax = new Vector2(1f, 1f);
            selfRect.pivot = new Vector2(1f, 1f);
            selfRect.anchoredPosition = new Vector2(-leftOffsetX, BelowMinimapAndMerge ? Mathf.Min(topOffsetY, BelowMinimapTopY) : topOffsetY);
            selfRect.sizeDelta = new Vector2(EntryWidth, FeedHeight);
        }

        entryContainer.anchorMin = new Vector2(0f, 1f);
        entryContainer.anchorMax = new Vector2(0f, 1f);
        entryContainer.pivot = new Vector2(0f, 1f);
        entryContainer.anchoredPosition = Vector2.zero;
        entryContainer.sizeDelta = new Vector2(EntryWidth, FeedHeight);
    }

    public void ShowPickup(string itemId, int count = 1) =>
        ShowPickup(itemId, count, ItemRarity.Common);

    public void ShowPickup(string itemId, int count, ItemRarity droppedRarity) =>
        ShowPickup(itemId, count, droppedRarity, WeaponRarityRules.NeutralRoll);

    public void ShowPickup(string itemId, int count, ItemRarity droppedRarity, int droppedRoll)
    {
        if (string.IsNullOrEmpty(itemId) || entryContainer == null)
            return;

        count = Mathf.Max(1, count);
        if (BelowMinimapAndMerge && TryMergeInto(itemId, count, droppedRarity))
            return;
        TrimOverflowEntries();

        ItemData data = ResolveItemData(itemId);
        Sprite icon = ResolveIcon(itemId);

        // 拾った時点で ItemBox へ登録されるが、念のためレア度指定があれば武器として扱う。
        if (data == null && droppedRarity != ItemRarity.Common)
            data = ItemBox.ResolveInstance()?.GetItemData(itemId);

        // 武器は個体ごとにレア度が違う。ItemData.rarity（＝最低レア度）ではなく
        // 実際に落ちた個体のレア度で色と名前を出す。
        // Banja鉱石もレア度が個体ごとに違う（魔石の Lv にレア度を載せている）。
        bool hasRolledRarity = WeaponRarityRules.SupportsRarity(data) || MagicStoneRules.UsesRarityTiers(data);
        ItemRarity rarity = hasRolledRarity
            ? WeaponRarityRules.Clamp(droppedRarity)
            : data != null ? data.rarity : ItemRarity.Common;

        string displayName;
        if (hasRolledRarity)
        {
            displayName = WeaponRarityRules.FormatDisplayName(data, rarity);
        }
        else
        {
            displayName = ResolveDisplayName(itemId, data);
        }

        EntryView entry = CreateEntry(displayName, icon, count, rarity);
        entry.itemId = itemId; entry.rarity = droppedRarity; entry.count = count; entry.displayName = displayName;
        _activeEntries.Add(entry);
        LayoutEntries();
        if (isActiveAndEnabled && gameObject.activeInHierarchy)
            entry.lifetimeRoutine = StartCoroutine(CoEntryLifetime(entry));
    }

    public static void NotifySkillLearned(PlayerSkillDefinition skill)
    {
        if (skill == null)
            return;

        BackpackNewBadge.AddSkill();   // バックパックの「新しい」通知（2026-10-16）
        EnsureOnMainCanvas()?.ShowSkillLearned(skill);
    }

    /// <summary>ホイールが埋まっていて、吸ったスキルが控えに入った（2026-10-08）。</summary>
    /// <param name="addBadgeNow">
    /// false なら未読バッジを増やさない（アイコン飛行の着弾側 PlayerStolenSkillAcquireFx が増やす）。
    /// </param>
    public static void NotifySkillReserved(PlayerSkillDefinition skill, bool addBadgeNow = true)
    {
        if (skill == null)
            return;

        if (addBadgeNow)
            BackpackNewBadge.AddSkill();
        EnsureOnMainCanvas()?.ShowSkillLearned(skill, "skill.learn.feed_reserve");
    }

    public void ShowSkillLearned(PlayerSkillDefinition skill) => ShowSkillLearned(skill, "skill.learn.feed");

    public void ShowSkillLearned(PlayerSkillDefinition skill, string formatKey)
    {
        if (skill == null || entryContainer == null)
            return;

        TrimOverflowEntries();
        string label = GameStrings.Format(formatKey, skill.ResolveDisplayName());
        EntryView entry = CreateEntry(label, skill.icon, 1, ItemRarity.Rare, preformattedText: true);
        _activeEntries.Add(entry);
        LayoutEntries();
        if (isActiveAndEnabled && gameObject.activeInHierarchy)
            entry.lifetimeRoutine = StartCoroutine(CoEntryLifetime(entry));
    }

    ItemData ResolveItemData(string itemId)
    {
        ItemBox box = ItemBox.ResolveInstance();
        return box != null ? box.GetItemData(itemId) : null;
    }

    string ResolveDisplayName(string itemId, ItemData data)
    {
        if (data != null)
            return data.ResolveDisplayName();

        if (GameStrings.TryGet(GameStrings.ItemNameKey(itemId), out string localized))
            return localized;

        return itemId;
    }

    Sprite ResolveIcon(string itemId)
    {
        ItemBox box = ItemBox.ResolveInstance();
        return box != null ? box.GetItemIconSprite(itemId) : null;
    }

    EntryView CreateEntry(string displayName, Sprite icon, int count, ItemRarity rarity, bool preformattedText = false)
    {
        var rootGo = new GameObject("PickupEntry", typeof(RectTransform), typeof(CanvasRenderer), typeof(CanvasGroup), typeof(Image));
        rootGo.transform.SetParent(entryContainer, false);

        var rootRect = rootGo.GetComponent<RectTransform>();
        rootRect.anchorMin = new Vector2(0f, 1f);
        rootRect.anchorMax = new Vector2(0f, 1f);
        rootRect.pivot = new Vector2(0f, 1f);
        rootRect.sizeDelta = new Vector2(EntryWidth, EntryHeight);

        // 地は左が濃く右へ抜ける墨の帯。レア度は左の縦線ではなく、アイコンの枠の色で見せる。
        var background = rootGo.GetComponent<Image>();
        background.sprite = UiTheme.FadeRight;
        background.type = Image.Type.Simple;
        background.color = ItemRarityPalette.GetFeedBackground(rarity);
        background.raycastTarget = false;

        Color rarityColor = ItemRarityPalette.GetAccentColor(rarity);
        var accentGo = new GameObject("RarityFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        accentGo.transform.SetParent(rootGo.transform, false);
        var accentRect = accentGo.GetComponent<RectTransform>();
        accentRect.anchorMin = new Vector2(0f, 0.5f);
        accentRect.anchorMax = new Vector2(0f, 0.5f);
        accentRect.pivot = new Vector2(0f, 0.5f);
        accentRect.anchoredPosition = new Vector2(4f, 0f);
        accentRect.sizeDelta = new Vector2(iconSize + 8f, iconSize + 8f);
        var accentImage = accentGo.GetComponent<Image>();
        accentImage.sprite = UiTheme.PlateCham;
        accentImage.type = Image.Type.Sliced;
        accentImage.pixelsPerUnitMultiplier = 2f;
        accentImage.color = rarityColor;
        accentImage.raycastTarget = false;

        var wellGo = new GameObject("IconWell", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        wellGo.transform.SetParent(accentGo.transform, false);
        var wellRect = wellGo.GetComponent<RectTransform>();
        wellRect.anchorMin = Vector2.zero;
        wellRect.anchorMax = Vector2.one;
        wellRect.offsetMin = new Vector2(1.5f, 1.5f);
        wellRect.offsetMax = new Vector2(-1.5f, -1.5f);
        var wellImage = wellGo.GetComponent<Image>();
        wellImage.sprite = UiTheme.PlateCham;
        wellImage.type = Image.Type.Sliced;
        wellImage.pixelsPerUnitMultiplier = 2f;
        wellImage.color = UiTheme.Surface;
        wellImage.raycastTarget = false;

        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGo.transform.SetParent(rootGo.transform, false);
        var iconRect = iconGo.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0f, 0.5f);
        iconRect.anchorMax = new Vector2(0f, 0.5f);
        iconRect.pivot = new Vector2(0f, 0.5f);
        iconRect.anchoredPosition = new Vector2(8f, 0f);
        iconRect.sizeDelta = new Vector2(iconSize, iconSize);
        var iconImage = iconGo.GetComponent<Image>();
        iconImage.preserveAspect = true;
        iconImage.raycastTarget = false;
        iconImage.color = icon != null ? Color.white : new Color(1f, 1f, 1f, 0.2f);
        iconImage.sprite = icon;
        iconImage.enabled = icon != null;

        var labelGo = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        labelGo.transform.SetParent(rootGo.transform, false);
        var labelRect = labelGo.GetComponent<RectTransform>();
        labelRect.anchorMin = new Vector2(0f, 0f);
        labelRect.anchorMax = new Vector2(1f, 1f);
        labelRect.offsetMin = new Vector2(iconSize + 16f, 4f);
        labelRect.offsetMax = new Vector2(-8f, -4f);
        var label = labelGo.GetComponent<TextMeshProUGUI>();
        label.text = preformattedText
            ? displayName
            : count > 1
                ? GameStrings.Format("item.pickup.feed_count", displayName, count)
                : GameStrings.Format("item.pickup.feed", displayName);
        label.fontSize = 21f;
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.raycastTarget = false;
        UiTheme.StyleBody(label, textColor);

        return new EntryView
        {
            root = rootRect,
            canvasGroup = rootGo.GetComponent<CanvasGroup>(),
            iconImage = iconImage,
            label = label
        };
    }

    /// <summary>まだ出ている同じ物の行に数を足して、出ている時間を延ばす。</summary>
    bool TryMergeInto(string itemId, int count, ItemRarity rarity)
    {
        for (int i = _activeEntries.Count - 1; i >= 0; i--)
        {
            EntryView e = _activeEntries[i];
            if (e == null || e.itemId != itemId || e.rarity != rarity || e.label == null) continue;
            e.count += count;
            e.label.text = GameStrings.Format("item.pickup.feed_count", e.displayName, e.count);
            if (e.canvasGroup != null) e.canvasGroup.alpha = 1f;
            if (e.lifetimeRoutine != null) StopCoroutine(e.lifetimeRoutine);
            if (isActiveAndEnabled && gameObject.activeInHierarchy)
                e.lifetimeRoutine = StartCoroutine(CoEntryLifetime(e));
            return true;
        }
        return false;
    }

    void TrimOverflowEntries()
    {
        while (_activeEntries.Count >= MaxVisibleEntries)
            RemoveEntry(_activeEntries[0], immediate: true);
    }

    void LayoutEntries()
    {
        for (int i = 0; i < _activeEntries.Count; i++)
        {
            float y = -(EntryHeight + EntrySpacing) * i;
            _activeEntries[i].root.anchoredPosition = new Vector2(0f, y);
        }
    }

    IEnumerator CoEntryLifetime(EntryView entry)
    {
        float elapsed = 0f;
        while (elapsed < EntryLifetimeSeconds)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }

        float fadeElapsed = 0f;
        while (fadeElapsed < FadeOutSeconds)
        {
            fadeElapsed += Time.unscaledDeltaTime;
            entry.canvasGroup.alpha = 1f - Mathf.Clamp01(fadeElapsed / FadeOutSeconds);
            yield return null;
        }

        RemoveEntry(entry, immediate: false);
    }

    void RemoveEntry(EntryView entry, bool immediate)
    {
        if (entry == null)
            return;

        if (entry.lifetimeRoutine != null)
            StopCoroutine(entry.lifetimeRoutine);

        _activeEntries.Remove(entry);
        if (entry.root != null)
            Destroy(entry.root.gameObject);

        LayoutEntries();
    }
}
