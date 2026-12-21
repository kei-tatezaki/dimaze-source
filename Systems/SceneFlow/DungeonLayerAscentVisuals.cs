using UnityEngine;

/// <summary>
/// 出撃時の層上昇演出（<see cref="ShopToDungeonLayerAscentTransition"/>）の見た目を
/// Inspector から詰めるためのコンポーネント。
///
/// <para>
/// 演出本体は static クラスで Inspector を持てないので、ここで組んだ設定を
/// static へ退避して橋渡しする。常駐オブジェクト（PersistentAppRoot 等）に付けておけば、
/// シーン遷移中に自分が破棄されても参照は残る。
/// </para>
/// </summary>
/// <remarks>
/// 置かなくても既定値で動く。塔の色・尺・雲海の高さなどを触りたくなったら置く。
/// </remarks>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-100)]
public sealed class DungeonLayerAscentVisuals : MonoBehaviour
{
    [Header("3D 舞台の設定")]
    [Tooltip("塔・空・雲海・カメラの詰め値。ここを触ると次の出撃から反映される。")]
    [SerializeField] DungeonLayerAscentStage3D.Settings stage3D = new();

    // シーン遷移で自分が消えても演出が参照できるよう static に退避する。
    static DungeonLayerAscentStage3D.Settings s_stage3D;

    /// <summary>割り当て済みの 3D 設定。未設置なら既定値。</summary>
    public static DungeonLayerAscentStage3D.Settings Stage3DSettings =>
        s_stage3D ??= new DungeonLayerAscentStage3D.Settings();

    void Awake() => Publish();

    [Header("下ごしらえ")]
    [Tooltip("起動直後に、石の塔のシェーダーを一度だけ見えない所で描いておく。"
             + "しないと最初の出撃でシェーダーの準備が走り、上昇の頭で 1〜2 秒止まる。")]
    [SerializeField] bool prewarmShaders = true;

    System.Collections.IEnumerator Start()
    {
        if (!prewarmShaders)
            yield break;

        // 起動の山（シーン生成）を避けて、少し落ち着いてから。
        yield return null;
        yield return null;
        LayerAscentShaderPrewarm.Run();
    }

    void OnEnable() => Publish();

#if UNITY_EDITOR
    void OnValidate()
    {
        if (Application.isPlaying)
            Publish();
    }
#endif

    void Publish()
    {
        if (stage3D != null)
            s_stage3D = stage3D;
    }
}
