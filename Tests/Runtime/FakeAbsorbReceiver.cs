#if UNITY_EDITOR
using UnityEngine;

/// <summary>
/// テスト用: 吸収による中断を受け取った回数を数えるだけ。
/// Editor フォルダの MonoBehaviour は GameObject に付けられないので、ここ（ランタイム側）に置く。
/// ビルドには入らない（UNITY_EDITOR）。
/// </summary>
[AddComponentMenu("")]
public sealed class FakeAbsorbReceiver : MonoBehaviour, IEnemyAbsorbCancelReceiver
{
    public int Count;

    public void OnPlayerAbsorbedMyAttack(in EnemyAbsorbCancelInfo info) => Count++;
}
#endif
