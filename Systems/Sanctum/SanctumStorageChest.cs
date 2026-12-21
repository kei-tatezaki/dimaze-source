using UnityEngine;

/// <summary>
/// 拠点のチェスト（2026-11-17。本人「チェストを新しい家具として置こう。素材もアイテムとしてバックパックに拾われるようにしよう」）。
/// バックパックの素材をしまう倉庫。しまった物は死んでも残る（<see cref="SanctumProgressStore"/> に覚える）。
/// 設備を直す時は、バックパックとチェストの両方から使う（<see cref="SanctumInventory"/>）ので、取り出す操作は要らない。
/// できる事が 1 つなので、1 回押すだけ。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class SanctumStorageChest : MonoBehaviour, IWorldInteractable
{
    [Header("ふた")]
    [Tooltip("ふたのアニメーター（ダンジョンの宝箱と同じ箱）。普段は止めて閉じた姿にしておき、しまう時だけ開ける")]
    [SerializeField] Animator lidAnimator;
    [SerializeField] string openAnimationState = "chest_opening";
    [Tooltip("ふたの軸（板を組んだ木の箱）。アニメーターが無い時は、これを回して開ける")]
    [SerializeField] Transform lidHinge;
    [Tooltip("開いた時の角度（度）。奥へ倒れる向き")]
    [SerializeField, Range(10f, 120f)] float lidOpenAngle = 68f;
    [SerializeField, Min(0.1f)] float openSeconds = 0.75f;
    [SerializeField, Min(0f)] float holdSeconds = 0.45f;
    [SerializeField, Min(0.05f)] float closeSeconds = 0.35f;

    BoxCollider volume;
    Coroutine lidRoutine;

    void Awake()
    {
        volume = GetComponent<BoxCollider>();
        volume.isTrigger = true;
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable()
    {
        WorldInteractableRegistry.Unregister(this);
        lidRoutine = null;
    }

    /// <summary>ふたを開けて、少し待って、閉める。</summary>
    System.Collections.IEnumerator CoOpenAndClose()
    {
        if (lidAnimator == null || lidAnimator.runtimeAnimatorController == null)
        {
            if (lidHinge != null)
                yield return CoHingeOpenAndClose();
            lidRoutine = null;
            yield break;
        }

        lidAnimator.enabled = true;
        lidAnimator.speed = 0f;   // 自分で時刻を進める（開く・止める・逆に戻す、を 1 本のアニメでやる）
        for (float t = 0f; t < openSeconds; t += Time.deltaTime)
        {
            float k = t / openSeconds;
            lidAnimator.Play(openAnimationState, 0, 1f - (1f - k) * (1f - k));
            yield return null;
        }
        lidAnimator.Play(openAnimationState, 0, 0.999f);
        yield return new WaitForSeconds(holdSeconds);
        for (float t = 0f; t < closeSeconds; t += Time.deltaTime)
        {
            float k = 1f - t / closeSeconds;
            lidAnimator.Play(openAnimationState, 0, k * k);
            yield return null;
        }
        lidAnimator.Play(openAnimationState, 0, 0f);
        yield return null;
        lidAnimator.speed = 1f;
        lidAnimator.enabled = false;
        lidRoutine = null;
    }

    /// <summary>軸を回して開け閉めする。開く時は少し行きすぎて戻り、閉じる時は最後にすとんと落ちる。</summary>
    System.Collections.IEnumerator CoHingeOpenAndClose()
    {
        Quaternion closed = Quaternion.identity;
        for (float t = 0f; t < openSeconds; t += Time.deltaTime)
        {
            float k = t / openSeconds;
            float e = 1f - Mathf.Pow(1f - k, 3f);
            float overshoot = Mathf.Sin(k * Mathf.PI) * 0.06f;
            lidHinge.localRotation = closed * Quaternion.Euler(-lidOpenAngle * (e + overshoot), 0f, 0f);
            yield return null;
        }
        lidHinge.localRotation = closed * Quaternion.Euler(-lidOpenAngle, 0f, 0f);
        yield return new WaitForSeconds(holdSeconds);
        for (float t = 0f; t < closeSeconds; t += Time.deltaTime)
        {
            float k = t / closeSeconds;
            lidHinge.localRotation = closed * Quaternion.Euler(-lidOpenAngle * (1f - k * k), 0f, 0f);
            yield return null;
        }
        lidHinge.localRotation = closed;
    }

    public bool IsAvailable(Transform player) =>
        isActiveAndEnabled && player != null && GameSessionState.CanTradeAtGuild()
        && WorldInteractableVolume.IsInside(volume, player);

    public string GetDisplayLabel()
    {
        int carrying = SanctumInventory.CountCarriedMaterials();
        return carrying > 0
            ? string.Format(GameStrings.Get("sanctum.chest.store"), carrying)
            : string.Format(GameStrings.Get("sanctum.chest.label"), SanctumInventory.CountStoredMaterials());
    }

    public Sprite GetDisplayIcon() => null;
    public float GetDistanceSqr(Transform player) => WorldInteractableVolume.GetDistanceSqr(volume, player);

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player)) return false;
        int moved = SanctumInventory.StoreAllCarriedMaterials();
        if (moved <= 0)
        {
            GameLoopObjectiveController.FlashBlockReason(GameStrings.Get("sanctum.chest.nothing"));
            return false;
        }
        if (lidRoutine != null) StopCoroutine(lidRoutine);
        lidRoutine = StartCoroutine(CoOpenAndClose());
        return true;
    }
}

/// <summary>
/// 拠点の素材の数え方（2026-11-17）。素材は普通のアイテムで、バックパックにあるか、チェストにしまってあるかのどちらか。
/// 「何が素材か」は、設備の定義（どこかの段階の materials に出てくる ID）から決める。
/// </summary>
public static class SanctumInventory
{
    static System.Collections.Generic.HashSet<string> s_materialIds;

    /// <summary>設備を直すのに使われる素材の ID 全部。</summary>
    public static System.Collections.Generic.HashSet<string> MaterialIds
    {
        get
        {
            if (s_materialIds != null) return s_materialIds;
            s_materialIds = new System.Collections.Generic.HashSet<string>();
            foreach (var d in SanctumCatalog.All)
            {
                if (d == null || d.stages == null) continue;
                foreach (var st in d.stages)
                {
                    if (st == null || st.materials == null) continue;
                    foreach (var m in st.materials)
                        if (m != null && !string.IsNullOrEmpty(m.id)) s_materialIds.Add(m.id);
                }
            }
            return s_materialIds;
        }
    }

    public static void MarkDirty() => s_materialIds = null;

    public static int CountCarried(string materialId)
    {
        ItemBox box = ItemBox.ResolveInstance();
        return box != null ? CraftService.CountItem(box, materialId) : 0;
    }

    /// <summary>持っている数（バックパック＋チェスト）。</summary>
    public static int Count(string materialId) =>
        CountCarried(materialId) + SanctumProgressStore.GetMaterial(materialId);

    /// <summary>使う。バックパックの分から先に使い、足りない分をチェストから出す。</summary>
    public static bool TrySpend(string materialId, int amount)
    {
        if (amount <= 0) return true;
        if (Count(materialId) < amount) return false;
        ItemBox box = ItemBox.ResolveInstance();
        int fromBag = Mathf.Min(amount, CountCarried(materialId));
        if (fromBag > 0 && box != null)
        {
            CraftService.RemoveItems(box, materialId, fromBag);
            ItemBoxUI.instance?.RefreshAllSlotsUI();
        }
        int rest = amount - fromBag;
        return rest <= 0 || SanctumProgressStore.TrySpendMaterial(materialId, rest);
    }

    public static int CountCarriedMaterials()
    {
        int n = 0;
        foreach (string id in MaterialIds) n += CountCarried(id);
        return n;
    }

    public static int CountStoredMaterials()
    {
        int n = 0;
        foreach (string id in MaterialIds) n += SanctumProgressStore.GetMaterial(id);
        return n;
    }

    /// <summary>バックパックの素材を全部チェストへ移す。移した数を返す。</summary>
    public static int StoreAllCarriedMaterials()
    {
        ItemBox box = ItemBox.ResolveInstance();
        if (box == null) return 0;
        int total = 0;
        SanctumProgressStore.BeginBatch();   // 種類ごとに書かず、最後に 1 回だけ書く
        try
        {
            foreach (string id in MaterialIds)
            {
                int n = CraftService.CountItem(box, id);
                if (n <= 0) continue;
                CraftService.RemoveItems(box, id, n);
                SanctumProgressStore.AddMaterial(id, n);
                total += n;
            }
        }
        finally
        {
            SanctumProgressStore.EndBatch();
        }
        if (total > 0)
        {
            ItemBoxUI.instance?.RefreshAllSlotsUI();
            SanctumProgressStore.SaveHubCheckpoint("素材を預けた");   // 操作の最後に 1 回だけ
        }
        return total;
    }
}
