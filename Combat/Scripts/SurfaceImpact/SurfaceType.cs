using UnityEngine;

/// <summary>
/// 壁・床・オブジェクトの材質タグ。攻撃が当たったときに出すエフェクトを決める。
/// コライダー本体か、その親のどこかに付けておけば拾われる（プレハブのルートに付けるのが楽）。
/// 付け忘れたものは <see cref="SurfaceKind.Default"/> 扱いになる。
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("RogueAI/Combat/Surface Type (材質)")]
public class SurfaceType : MonoBehaviour
{
    [Tooltip("このオブジェクトの材質。攻撃ヒット時のエフェクトと SE がこれで決まる。")]
    [SerializeField] SurfaceKind kind = SurfaceKind.Stone;

    [Tooltip("エフェクトの大きさ倍率。分厚い壁は大きめ、小物は小さめにするなど。")]
    [SerializeField, Min(0f)] float effectScaleMultiplier = 1f;

    [Tooltip("OFF にすると、このオブジェクトに当ててもエフェクトを出さない（見えない当たり判定用の壁など）。")]
    [SerializeField] bool spawnImpactEffects = true;

    public SurfaceKind Kind => kind;
    public float EffectScaleMultiplier => Mathf.Max(0f, effectScaleMultiplier);
    public bool SpawnImpactEffects => spawnImpactEffects;

    /// <summary>実行時に材質を差し替える（破壊で石→土に変わる等）。</summary>
    public void SetKind(SurfaceKind newKind) => kind = newKind;

    /// <summary>
    /// コライダーから材質コンポーネントを探す。自分→親の順に辿る。見つからなければ null。
    /// </summary>
    public static SurfaceType FindFor(Component collider)
    {
        if (collider == null)
            return null;
        return collider.GetComponentInParent<SurfaceType>();
    }
}
