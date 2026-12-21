using UnityEngine;

/// <summary>
/// 初めて魔法を覚える演出（FirstSpellLearnCinematic）の設定（2026-10-20）。Player.prefab に付ける。
/// Inspector で変えた値は、再生中でもすぐ効く。
/// </summary>
[DisallowMultipleComponent]
public sealed class FirstSpellLearnSettings : MonoBehaviour
{
    [Tooltip("OFF で前のまま（スローの中でアイコンが敵から枠へ飛ぶだけ）。")]
    public bool cinematicEnabled = true;
    [Tooltip("魔法の名前を出す（見比べ用。本人の方針は出さない）。")]
    public bool showName = false;
    [Tooltip("覚えたときだけ鳴らす音。空なら鳴らさない。")]
    public AudioClip learnClip;
    [Range(0f, 2f)] public float learnClipVolume = 0.9f;
    [Tooltip("世界を止めるまでの待ち（魔法陣が渦に吸い込まれきるまで）。PlayerDrainHoleSkill の circlePeelSeconds に合わせる。")]
    [Range(0f, 1.5f)] public float waitBeforeFreeze = 0.6f;
    [Tooltip("止めている間、カメラを寄せる量（画角の倍率。1 で寄らない）。")]
    [Range(0.6f, 1f)] public float cameraFovScale = 0.88f;
    [Tooltip("世界が動き出した直後の無敵（秒）。")]
    [Range(0f, 2f)] public float iFramesAfter = 0.5f;
    [Tooltip("この秒数たったら、どのボタンでも飛ばせる。")]
    [Range(0f, 2f)] public float skipAfter = 0.5f;

    void OnEnable() => Push();
    void OnValidate() { if (Application.isPlaying) Push(); }

    void Push()
    {
        FirstSpellLearnCinematic.Enabled = cinematicEnabled;
        FirstSpellLearnCinematic.ShowName = showName;
        FirstSpellLearnCinematic.LearnClip = learnClip;
        FirstSpellLearnCinematic.LearnClipVolume = learnClipVolume;
        FirstSpellLearnCinematic.WaitBeforeFreeze = waitBeforeFreeze;
        FirstSpellLearnCinematic.IFramesAfterSeconds = iFramesAfter;
        FirstSpellLearnCinematic.SkipAfterSeconds = skipAfter;
        CameraFovPush.FovScale = cameraFovScale;
    }
}
