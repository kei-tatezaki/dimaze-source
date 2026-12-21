#if UNITY_EDITOR
using UnityEngine;

/// <summary>テスト用: 付けている間、すべてのダメージを弾く。ビルドには入らない。</summary>
[AddComponentMenu("")]
public sealed class FakeDamageGuard : MonoBehaviour, IDamageIntakeGuard
{
    public bool Block = true;
    public int Blocked;

    public bool ShouldBlockDamage(float amount, in DamageHitContext context) => Block;

    public void OnDamageBlocked(float amount, in DamageHitContext context) => Blocked++;
}
#endif
