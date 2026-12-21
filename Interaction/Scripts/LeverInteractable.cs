using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>
/// E で引くレバー。引くと <see cref="RaisableGate.Open"/> を呼び、以降リストから消える（1 回きり）。
/// <see cref="WorldInteractableRegistry"/> に登録されるので InteractionListPanel に自動表示される
/// （UI・<c>PlayerInteractionController</c> 側の改修は不要）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BoxCollider))]
public sealed class LeverInteractable : MonoBehaviour, IWorldInteractable
{
    [Tooltip("引いたとき開けるゲート（Jail_Wall の RaisableGate）。")]
    [SerializeField] RaisableGate target;
    [SerializeField] string displayLabel = "interact.lever.pull";

    [Header("必要なもの")]
    [Tooltip("ON: ドレインホールを拾うまで引けない。スタート部屋のレバーで使う。\n\n"
        + "一覧からは消さずに、ラベルを『引けない理由』に差し替えて残す。"
        + "消してしまうと、プレイヤーは何をすれば進めるのかを推測するしかなくなる。"
        + "見えていて引けないほうが、次にやることが確定する。")]
    [SerializeField] bool requireDrainHole;

    [Tooltip("まだ拾っていないときに一覧へ出すラベル。")]
    [SerializeField] string lockedLabel = "interact.lever.locked_drain_hole";

    [Header("SE")]
    [Tooltip("レバーを倒す音。")]
    [SerializeField] AudioClip pullClip;
    [SerializeField, Range(0f, 1f)] float pullVolume = 1f;

    [Tooltip("引けなかったときの音。未設定なら音は鳴らず、手だけが揺れる。")]
    [SerializeField] AudioClip deniedClip;
    [SerializeField, Range(0f, 1f)] float deniedVolume = 0.8f;

    [Header("アニメーション")]
    [Tooltip("レバーの Animator（FBX モデルのルート）。")]
    [SerializeField] Animator leverAnimator;
    [Tooltip("引いたとき再生するクリップ（レバー｜オン）。")]
    [SerializeField] AnimationClip pullAnimation;
    [Tooltip("Animator を使わずハンドルを倒すだけの簡易演出。上の 2 つの代わりに使える。")]
    [SerializeField] LeverHandleSwing handleSwing;

    BoxCollider volume;
    bool used;
    PlayableGraph pullGraph;
    bool pullGraphValid;

    void Reset()
    {
        // 追加時のデフォルト: プレイヤーが手前に立てる程度の範囲。
        var box = GetComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(2f, 2f, 2f);
        box.center = new Vector3(0f, 1f, 0f);
    }

    void Awake()
    {
        volume = GetComponent<BoxCollider>();
        if (volume != null)
            volume.isTrigger = true;
    }

    void OnEnable() => WorldInteractableRegistry.Register(this);

    void OnDisable()
    {
        WorldInteractableRegistry.Unregister(this);
        DestroyPullGraph();
    }

    void OnDestroy() => DestroyPullGraph();

    public bool IsAvailable(Transform player)
    {
        if (used || !isActiveAndEnabled || target == null)
            return false;

        // 層に着いて目標が出るまで（鍵へのカメラが終わるまで）は引けない（10/16）。
        // ただし「渦に触れろ」待ちのレバーは、引けない理由を一覧に出し続ける（何をすればいいかが分かるように）
        if (FloorTitleCard.IsIntroPending && !IsLockedByDrainHole)
            return false;

        return WorldInteractableVolume.IsInside(volume, player);
    }

    /// <summary>まだ引けないなら、ラベル自身が「何が足りないか」を言う。</summary>
    public string GetDisplayLabel() =>
        GameStrings.ResolveLabel(IsLockedByDrainHole ? lockedLabel : displayLabel);

    /// <summary>
    /// ドレインホール待ちで引けない状態か。
    ///
    /// 球が置かれていない層では要求しない（<see cref="DrainHoleGrantState.OrbAvailable"/>）。
    /// 拾う手段が無いのに要求し続けると、部屋から出られないランになる。
    /// </summary>
    bool IsLockedByDrainHole =>
        requireDrainHole
        && !DrainHoleGrantState.IsGranted
        && DrainHoleGrantState.OrbAvailable;

    public Sprite GetDisplayIcon() => null;

    public float GetDistanceSqr(Transform player) =>
        WorldInteractableVolume.GetDistanceSqr(volume, player);

    public bool TryExecute(Transform player)
    {
        if (!IsAvailable(player))
            return false;

        // 引けないときは false を返す。一覧は残り、ラベルが理由を出したままになる。
        // 音と軽い揺れだけ返して「押したことは伝わったが、まだ足りない」を作る。
        if (IsLockedByDrainHole)
        {
            CombatOneShotAudio.PlayAtPoint(deniedClip, transform.position, deniedVolume);
            GameplayCameraShake.Impulse(0.06f, 0.16f, 30f, 0.2f);
            return false;
        }

        used = true;
        CombatOneShotAudio.PlayAtPoint(pullClip, transform.position, pullVolume);
        PlayPullAnimation();
        target.Open();
        WorldInteractableRegistry.Unregister(this);
        return true;
    }

    void PlayPullAnimation()
    {
        if (handleSwing != null)
            handleSwing.Play();

        if (leverAnimator == null || pullAnimation == null)
            return;

        DestroyPullGraph();
        AnimationPlayableUtilities.PlayClip(leverAnimator, pullAnimation, out pullGraph);
        pullGraphValid = true;
    }

    void DestroyPullGraph()
    {
        if (pullGraphValid && pullGraph.IsValid())
            pullGraph.Destroy();
        pullGraphValid = false;
    }
}
