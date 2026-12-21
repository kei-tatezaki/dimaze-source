using UnityEngine;

/// <summary>
/// 任意のユニットの頭上に、指定した画像をビルボード表示する汎用ヘルパー。
/// バフ継続中のマーク表示などに使う（前身は Banjaシールド専用のシールド表示だったが、
/// バーサーク化に伴い「何の画像でも出せる」汎用部品へ一般化した）。
/// 指定秒数で自動的に消える。VFX プレハブ不要のコード演出。
/// </summary>
[DisallowMultipleComponent]
public class BuffOverheadBillboard : MonoBehaviour
{
    SpriteRenderer spriteRenderer;
    Sprite runtimeSprite;
    float endsAtUnscaled;
    Camera billboardCamera;

    /// <summary>follow の頭上に texture を duration 秒だけビルボード表示する。</summary>
    public static BuffOverheadBillboard Spawn(
        Transform follow,
        Texture2D texture,
        float heightAboveHead,
        float sizeMeters,
        float durationSeconds)
    {
        if (follow == null || texture == null || durationSeconds <= 0f)
            return null;

        var go = new GameObject("Buff_Overhead");
        go.transform.SetParent(follow, false);
        go.transform.localPosition = new Vector3(0f, heightAboveHead, 0f);

        var overhead = go.AddComponent<BuffOverheadBillboard>();
        overhead.Initialize(texture, sizeMeters, durationSeconds);
        return overhead;
    }

    void Initialize(Texture2D texture, float sizeMeters, float durationSeconds)
    {
        endsAtUnscaled = Time.unscaledTime + durationSeconds;

        float pixelsPerUnit = Mathf.Max(1f, texture.height / Mathf.Max(0.01f, sizeMeters));
        runtimeSprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            pixelsPerUnit);

        spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
        spriteRenderer.sprite = runtimeSprite;
        spriteRenderer.sortingOrder = 5000;
    }

    void LateUpdate()
    {
        if (Time.unscaledTime >= endsAtUnscaled)
        {
            Destroy(gameObject);
            return;
        }

        if (billboardCamera == null)
            billboardCamera = Camera.main;
        if (billboardCamera == null)
            return;

        Vector3 toCamera = transform.position - billboardCamera.transform.position;
        if (toCamera.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(toCamera, Vector3.up);
    }

    void OnDestroy()
    {
        if (runtimeSprite != null)
            Destroy(runtimeSprite);
    }
}
