using UnityEngine;

/// <summary>
/// 出た瞬間に、エフェクトをカメラの方へ寄せる（2026-10-03）。
///
/// 1. ヒットのエフェクトは敵の体の表面に出るので、そのままだと体にめり込んで半分隠れる → カメラへ pullMeters 寄せる。
/// 2. カメラはプレイヤーの真後ろにあるので、プレイヤーの体がエフェクトを隠すことがある。
///    そのときは視線に沿ってプレイヤーの手前まで寄せ、そのぶん小さくする（画面上の位置と大きさは変わらない。
///    プレイヤーの上に重ねて描かれるだけ）。
/// 視線に沿って動かすので、画面上の位置はずれない。
/// </summary>
[DisallowMultipleComponent]
public sealed class VfxCameraPull : MonoBehaviour
{
    [Tooltip("カメラへ寄せる距離（m）。敵の体にめり込まない程度。")]
    [SerializeField, Min(0f)] float pullMeters = 0.3f;

    [Tooltip("カメラまでの距離に対して、寄せてよい割合の上限（1. のぶん）。")]
    [SerializeField, Range(0f, 0.5f)] float maxFractionOfDistance = 0.2f;

    [Tooltip("ON: プレイヤーの体が手前にあって隠れるときは、プレイヤーの手前まで寄せて同じ大きさに見えるよう縮める。")]
    [SerializeField] bool comeInFrontOfPlayer = true;

    [Tooltip("プレイヤーの手前に出すとき、体の表面からさらにカメラ側へ離す距離（m）。")]
    [SerializeField, Min(0f)] float playerFrontMargin = 0.15f;

    void Start()
    {
        Camera cam = Camera.main;
        if (cam == null)
            return;
        Vector3 camPos = cam.transform.position;
        Vector3 toCam = camPos - transform.position;
        float dist = toCam.magnitude;
        if (dist < 0.01f)
            return;
        Vector3 dirToCam = toCam / dist;

        float pull = Mathf.Min(pullMeters, dist * maxFractionOfDistance);
        float newDist = dist - pull;

        if (comeInFrontOfPlayer)
        {
            // カメラ → エフェクトの視線上で、いちばん手前にあるプレイヤーの体
            Vector3 dirFromCam = -dirToCam;
            RaycastHit[] hits = Physics.RaycastAll(camPos, dirFromCam, newDist, ~0, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            Collider nearestCol = null;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider c = hits[i].collider;
                if (c == null)
                    continue;
                Transform root = c.attachedRigidbody != null ? c.attachedRigidbody.transform.root : c.transform.root;
                if (!root.CompareTag("Player") && !c.CompareTag("Player"))
                    continue;
                if (hits[i].distance < nearest)
                {
                    nearest = hits[i].distance;
                    nearestCol = c;
                }
            }
            if (nearest < float.MaxValue)
            {
                // プレイヤーに当たったエフェクト（エフェクトがプレイヤーの体のすぐそば）だけ、プレイヤーの手前へ出す。
                // 敵に当たったエフェクト（プレイヤーより奥）を手前へ出すと、プレイヤーの頭・顔の上に描かれて
                // 「ヒットエフェクトがプレイヤーの頭から出ている」ように見えた（2026-10-11。どの武器でも起きていた）。
                // そのときは寄せずに元の場所（血しぶきと同じ点）に出す。
                bool onPlayer = nearestCol != null
                    && (nearestCol.ClosestPoint(transform.position) - transform.position).sqrMagnitude < 0.5f * 0.5f;
                if (onPlayer)
                    newDist = Mathf.Max(0.5f, Mathf.Min(newDist, nearest - playerFrontMargin));
                else
                    newDist = dist;
            }
        }

        // 視線に沿って動かし、画面上の大きさが変わらないよう距離の比で縮める
        float scale = newDist / dist;
        transform.position = camPos - dirToCam * newDist;
        if (scale < 0.999f)
            transform.localScale *= scale;
    }
}
