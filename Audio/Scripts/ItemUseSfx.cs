using UnityEngine;

/// <summary>
/// アイテムを「使った瞬間」の音。ポーションを飲む音、巻物を破く音など。
///
/// <para>
/// 鳴らす場所は <see cref="ItemUseService"/> の効果成立点ひとつだけ。
/// 各 <see cref="ItemUseEffect"/> が自前で鳴らすと、効果を 2 つ刺したアイテムで
/// 音が二重になる ―― 「1 回飲んだのに 2 回ゴクリと鳴る」事故が起きる。
/// </para>
/// </summary>
public static class ItemUseSfx
{
    public static void Play(ItemData data, Transform user)
    {
        if (data == null || !data.HasUseSfx)
            return;

        AudioClip clip = PickRandom(data.useSfxClips);
        if (clip == null)
            return;

        float volume = data.ResolveUseSfxVolume();
        if (volume <= 0.0001f)
            return;

        float jitter = Mathf.Clamp(data.useSfxPitchJitter, 0f, 0.3f);
        float pitch = 1f + Random.Range(-jitter, jitter);

        // 自分が飲む音は距離で小さくならないほうが良い。カメラが離れる場面でも同じ手応えが要る。
        if (data.useSfxSpatial && user != null)
            GameSfx.PlayAtPoint(clip, user.position, volume, pitch);
        else
            GameSfx.Play2D(clip, volume, pitch);
    }

    static AudioClip PickRandom(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0)
            return null;

        // 空欄が混ざっていても無音にならないよう、詰まっているものだけから選ぶ。
        int filled = 0;
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i] != null)
                filled++;
        }

        if (filled == 0)
            return null;

        int pick = Random.Range(0, filled);
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i] == null)
                continue;

            if (pick == 0)
                return clips[i];

            pick--;
        }

        return null;
    }
}
