using UnityEngine;

/// <summary>
/// この壺を割るとディムグリフが 1 枚手に入る。レア壺に付ける。
/// 種類は下の重みで抽選する（色＝種類なので、割った瞬間に何を引いたか分かる）。
///
/// 加算するのは**取得演出が背中に着いた瞬間**。
/// 即座に足すと「いつの間にか背中に付いていた」になるので、演出と所持を必ず一致させる。
/// </summary>
[DisallowMultipleComponent]
public class PotDimglyphSource : MonoBehaviour
{
    [Header("種類の重み")]
    [SerializeField, Min(0f)] float dangerWeight = 1f;
    [SerializeField, Min(0f)] float rewardWeight = 1f;
    [SerializeField, Min(0f)] float bindWeight;

    [Tooltip("ON: 所持が上限でも壺は割れるが、ディムグリフは増えない")]
    [SerializeField] bool silentWhenFull = true;

    [Header("取得演出")]
    [Tooltip("OFF: 演出なしで即座に所持へ足す（デバッグ用）")]
    [SerializeField] bool playPickupFlight = true;

    [Tooltip("浮き上がる瞬間の音")]
    [SerializeField] AudioClip riseClip;

    [Tooltip("背中に着いた瞬間の音")]
    [SerializeField] AudioClip landClip;

    bool granted;

    /// <summary>PotBreakable が割れた瞬間に呼ぶ。</summary>
    public void OnPotBroken()
    {
        // コンポーネントを OFF にするとディムグリフは出ない（2026-10-19 本人「一回ディムグリフ消そう。一回オフにするだけ」）
        if (!enabled)
            return;
        if (granted)
            return;
        granted = true;

        if (DimglyphRun.IsFull && silentWhenFull)
            return;

        DimglyphType type = DimglyphRun.Roll(dangerWeight, rewardWeight, bindWeight);

        DimglyphBackMount mount = DimglyphBackMount.Active;
        if (!playPickupFlight || mount == null)
        {
            DimglyphRun.TryAdd(type);
            return;
        }

        DimglyphPickupFlight.Spawn(type, mount.PrefabForType(type), transform.position, riseClip, landClip);
    }
}
