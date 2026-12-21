using UnityEngine;

/// <summary>
/// ワールド上のインタラクトを外部から許可／拒否する。
/// 例: <see cref="WorldTreasureChest"/> の開封や <see cref="WorldDimensionalRift"/> の起動を
/// 強制戦闘部屋がゲートする。
/// </summary>
public interface IWorldInteractGate
{
    /// <summary>実行を許可するなら true。false のときは <see cref="OnInteractBlocked"/> が呼ばれる。</summary>
    bool CanInteract(Transform player);

    /// <summary>実行が拒否されたとき（例: 強制戦闘開始）。</summary>
    void OnInteractBlocked(Transform player);
}

/// <summary>
/// 強制戦闘部屋（<c>DungeonGen.DungeonForcedCombatRoom</c>）から駆動される
/// 「戦闘の起点になるオブジェクト」の共通口。宝箱でも裂け目でも実装できる。
/// </summary>
public interface IForcedCombatRoomTrigger
{
    /// <summary>ゲート（部屋）を紐付ける。</summary>
    void SetInteractGate(IWorldInteractGate gate);

    /// <summary>ゲートを外す。</summary>
    void ClearInteractGate();

    /// <summary>すでに使い切られていて、これ以上の演出が不要なら true。</summary>
    bool IsTriggerConsumed { get; }

    /// <summary>戦闘開始が確定した瞬間（プレイヤーの起動操作直後）。</summary>
    void OnEncounterBegan();

    /// <summary>部屋の敵を全滅させたとき。報酬演出や収束演出はここで行う。</summary>
    void OnEncounterCleared();

    /// <summary>参照用の Transform（部屋側のログ・ギズモ用）。</summary>
    Transform TriggerTransform { get; }
}
