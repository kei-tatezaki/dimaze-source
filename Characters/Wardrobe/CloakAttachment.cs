using UnityEngine;

/// <summary>
/// マントを人型の背中に付ける部品（2026-10-15）。
///
/// 今は静寂の層の番人（<see cref="SilentWarden"/>）が着る。いずれプレイヤーも装備できるようにするため、
/// 敵の中には作り込まず、別のプレハブ（Resources/Wardrobe/WardenCloak）として持っている。
/// 着る側には何も要らない。Animator が人型なら胸の骨、そうでなければ体の中心に付く。
///
/// 見た目は「裾が広く、肩が狭い三角」（シルエットで強さを見せる）。背中に刻まれた紋（光らない）がある。
/// 紋はいずれ「背後からなら吸える魔法陣」にする予定（光ったら吸える、の約束を守るため今は光らせない）。
/// </summary>
public sealed class CloakAttachment : MonoBehaviour
{
    [Tooltip("胸の骨からの位置（着る側のスケールに合わせて掛かる）。")]
    [SerializeField] Vector3 localOffset = new Vector3(0f, 0.18f, -0.16f);
    [SerializeField] Vector3 localEuler = Vector3.zero;
    [Tooltip("体の大きさに対する倍率。")]
    [SerializeField, Min(0.1f)] float scale = 1f;
    [Tooltip("歩くと裾が揺れる強さ。")]
    [SerializeField, Range(0f, 30f)] float swayDegrees = 9f;

    Transform _bone;
    Transform _wearer;
    Vector3 _lastWearerPos;
    float _sway;

    public void AttachTo(GameObject wearer)
    {
        _wearer = wearer.transform;
        Animator anim = wearer.GetComponentInChildren<Animator>();
        Transform bone = null;
        if (anim != null && anim.isHuman)
        {
            bone = anim.GetBoneTransform(HumanBodyBones.UpperChest);
            if (bone == null)
                bone = anim.GetBoneTransform(HumanBodyBones.Chest);
            if (bone == null)
                bone = anim.GetBoneTransform(HumanBodyBones.Spine);
        }

        _bone = bone != null ? bone : _wearer;
        transform.SetParent(_wearer, false);
        _lastWearerPos = _wearer.position;
        LateUpdate();
    }

    void LateUpdate()
    {
        if (_bone == null || _wearer == null)
            return;

        // 骨の回転をそのまま使うとアニメで裾が暴れるので、位置だけ骨に、向きは体に合わせる
        Vector3 up = _wearer.up;
        Vector3 fwd = _wearer.forward;
        float s = _wearer.lossyScale.y;
        transform.position = _bone.position + _wearer.rotation * (localOffset * s);

        Vector3 v = (_wearer.position - _lastWearerPos) / Mathf.Max(Time.deltaTime, 1e-4f);
        _lastWearerPos = _wearer.position;
        float forwardSpeed = Vector3.Dot(v, fwd);
        _sway = Mathf.Lerp(_sway, Mathf.Clamp(forwardSpeed / 6f, -1f, 1f) * swayDegrees, Time.deltaTime * 6f);

        transform.rotation = Quaternion.LookRotation(fwd, up) * Quaternion.Euler(localEuler.x - _sway, localEuler.y, localEuler.z);
        transform.localScale = Vector3.one * scale;
    }
}
