using UnityEngine;

namespace Dimaze.Look
{
    /// <summary>
    /// シーンごとの「空気」の差分だけを持つデータ。
    /// グレーディング(色)はVolumeが担当し、こちらは深度ベースの高さフォグを担当する。
    /// </summary>
    [CreateAssetMenu(fileName = "LookProfile_", menuName = "DIMAZE/Look Profile", order = 0)]
    public class DimazeLookProfile : ScriptableObject
    {
        [Header("Fog Colors")]
        [ColorUsage(false, true)] public Color fogColorNear = new Color(0.16f, 0.19f, 0.26f);
        [ColorUsage(false, true)] public Color fogColorFar = new Color(0.30f, 0.35f, 0.46f);
        [ColorUsage(false, true)] public Color fogColorSun = new Color(0.62f, 0.55f, 0.44f);

        [Header("Density")]
        [Min(0f)] public float density = 0.018f;
        public float baseHeight = 2.0f;
        [Min(0f)] public float heightFalloff = 0.12f;
        [Min(0f)] public float startDistance = 3.0f;
        [Min(1f)] public float maxDistance = 120f;

        [Header("Sky / Sun")]
        [Range(0f, 1f)] public float skyAmount = 0.85f;
        [Range(0f, 2f)] public float sunIntensity = 0.35f;
        [Range(1f, 64f)] public float sunExponent = 8f;

        // ここから下は 2026-10-12「全体の雰囲気」見直しで追加。既定値のままなら今までと同じ見た目。

        [Header("Scene Lighting (Play 中だけ上書き)")]
        [Tooltip("環境光を上書きする。青い環境光が全体を一色にしていたので、暗く中立寄りにするために使う。")]
        public bool overrideAmbient = false;
        public Color ambientSky = new Color(0.06f, 0.064f, 0.08f);
        public Color ambientEquator = new Color(0.04f, 0.042f, 0.05f);
        public Color ambientGround = new Color(0.026f, 0.024f, 0.022f);
        [Tooltip("平行光源（月明かり）を上書きする。")]
        public bool overrideMainLight = false;
        public Color mainLightColor = new Color(0.72f, 0.80f, 1f);
        [Min(0f)] public float mainLightIntensity = 0.12f;
        public Vector3 mainLightEuler = new Vector3(60f, 150f, 0f);

        [Header("Torches")]
        [Tooltip("DungeonTorchFlicker の付いた松明すべてに掛ける明るさの倍率。")]
        [Min(0f)] public float torchIntensityScale = 1f;
        [Min(0f)] public float torchRangeScale = 1f;

        [Header("Player Light Pool")]
        [Tooltip("プレイヤーの頭上後ろに暖色の明かりを置き、足元に光の輪を作る（ディアブロの光半径の考え方）。")]
        public bool playerLight = false;
        public Color playerLightColor = new Color(1f, 0.82f, 0.62f);
        [Min(0f)] public float playerLightIntensity = 3f;
        [Min(0f)] public float playerLightRange = 10f;
        public Vector3 playerLightOffset = new Vector3(0.8f, 3.6f, -1.6f);
        public bool playerLightShadows = true;
    }
}
