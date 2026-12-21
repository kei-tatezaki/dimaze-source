using System.Collections;
using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 対象（既定は自分の Transform）を上方向へ持ち上げて道を開けるゲート（Jail_Wall 等）。
/// <see cref="LeverInteractable"/> などから <see cref="Open"/> を呼ぶ。1 回きり（idempotent）。
/// 上げ切った瞬間に <see cref="onOpened"/> を発火する（start 演出・敵スポーン等の起点）。
/// </summary>
[DisallowMultipleComponent]
public sealed class RaisableGate : MonoBehaviour
{
    [Tooltip("持ち上げる対象。未設定なら自分の Transform。")]
    [SerializeField] Transform moveTarget;
    [Tooltip("上昇量（ワールド Y、メートル）。")]
    [SerializeField, Min(0f)] float liftHeight = 4f;
    [Tooltip("上げ切るまでの秒数。")]
    [SerializeField, Min(0.01f)] float liftSeconds = 1.2f;
    [Tooltip("上げ切ったら無効化する通行阻害 Collider。未設定なら moveTarget の Collider を自動取得。")]
    [SerializeField] Collider blockingCollider;
    [Tooltip("上げ切った瞬間に一度だけ発火。start 演出・敵スポーン・次ゾーン開始などをここに繋ぐ。")]
    public UnityEvent onOpened;

    [Header("SE")]
    [Tooltip("鉄の扉が開く音（Open 開始時に再生）。")]
    [SerializeField] AudioClip openClip;
    [SerializeField, Range(0f, 1f)] float openVolume = 1f;

    bool opened;

    /// <summary>すでに開けたか。</summary>
    public bool IsOpened => opened;

    void Awake()
    {
        if (moveTarget == null)
            moveTarget = transform;
        if (blockingCollider == null && moveTarget != null)
            blockingCollider = moveTarget.GetComponent<Collider>();
        // 扉の絵を NavMesh に焼き込まず、閉じている間だけ穴あけで塞ぐ（開けた後に敵・相棒が追って来られるように 11-15）
        if (moveTarget != null)
            navCarve = DoorNavCarve.Attach(moveTarget.gameObject, blockingCollider);
    }

    UnityEngine.AI.NavMeshObstacle navCarve;

    /// <summary>壁を上げて道を開ける。多重呼び出しは無視。</summary>
    public void Open()
    {
        if (opened)
            return;

        opened = true;
        CombatOneShotAudio.PlayAtPoint(openClip, transform.position, openVolume);
        StartCoroutine(CoLift());
    }

    IEnumerator CoLift()
    {
        if (moveTarget == null)
            moveTarget = transform;

        Vector3 start = moveTarget.position;
        Vector3 end = start + Vector3.up * liftHeight;

        float t = 0f;
        while (t < liftSeconds)
        {
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / liftSeconds));
            moveTarget.position = Vector3.Lerp(start, end, k);
            yield return null;
        }

        moveTarget.position = end;

        if (blockingCollider != null)
            blockingCollider.enabled = false;
        DoorNavCarve.SetClosed(navCarve, false);

        onOpened?.Invoke();
    }
}
