using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 層上昇演出の 3D 舞台。タイトル画（<c>L08_TowerMass</c>）の塔をそのまま立体にしたもの。
///
/// <para>
/// <b>造形の考え方</b> ── 塔は建物ではなく、削り出した岩が螺旋に積み上がった塊。
/// 中心には上から下まで通った発光コアがあり、岩と岩の隙間からそれが漏れて
/// 螺旋の光の帯に見える。だから「層」は床でも階でもなく<b>岩の一巻き</b>で、
/// 光の帯そのものが層の境目になる。多角柱を積むと建物になってしまい、
/// この世界の塔には見えない。
/// </para>
///
/// <para>
/// <b>高度で作る</b> ── 塔は 1 階を地面に置いて上へ伸び、雲海も渦も決まった高さにある。
/// 進行度で見た目を作ると毎回同じ絵になるが、高度で作れば
/// 浅い層への出撃は地面から、深い層への出撃は雲の上から始まる。到達層そのものが画になる。
/// </para>
///
/// <para>
/// 現場のシーンとは二重に切り離してある。専用レイヤー（<see cref="LayerName"/>）で
/// カメラのカリングと Volume のマスクを絞り、さらに <see cref="StageWorldOffset"/> だけ
/// 上空に建てて距離でも離す。どちらか片方が破れても混ざらない。
/// </para>
///
/// <para>
/// 陰影は頂点カラーに焼いてある。URP のライトはカリングマスクを持たず、
/// 現場のライトが演出に混ざるのを防ぎきれないため、演出側にライトを一切置かない。
/// </para>
/// </summary>
public sealed class DungeonLayerAscentStage3D : IDisposable
{
    // ---------------------------------------------------------------- 設定

    /// <summary>Inspector から詰められる見た目と尺の値。</summary>
    [Serializable]
    public sealed class Settings
    {
        [Header("塔のかたち")]
        [Tooltip("1周を何分割して岩を刻むか。少ないほど面が大きく、削り出しらしくなる。")]
        [Range(8, 48)] public int angularSteps = 16;

        [Tooltip("1層ぶんの高さ（m）。螺旋が1周する高さでもある。")]
        [Min(1f)] public float floorHeight = 8.5f;

        [Tooltip("岩の基準半径（m）。")]
        [Min(1f)] public float bodyRadius = 7.4f;

        [Tooltip("柱を縦に何段の輪で刻むか（1層あたり）。多いほど凹凸が細かくなる。")]
        [Range(1, 8)] public int ringsPerFloor = 3;

        [Tooltip("外周の凸凹の強さ（半径への比）。0 で真円。")]
        [Range(0f, 0.6f)] public float roughness = 0.24f;

        [Tooltip("輪の高さのばらつき（m）。0 だと定規で切ったように積まれる。")]
        [Min(0f)] public float edgeWobble = 1.0f;

        [Tooltip("この階層ぶん上がるあいだに半径が細くなりきる。塔の先細り。")]
        [Min(4f)] public float taperOverFloors = 34f;

        [Tooltip("先細りの終着点（基準半径への比）。")]
        [Range(0.2f, 1f)] public float taperMinScale = 0.52f;

        [Tooltip("根元の張り出し（基準半径への比）。1 で張り出さない。")]
        [Range(1f, 2f)] public float baseFlareScale = 1.34f;

        [Tooltip("塔の芯がふらつく量（m）。0 だと押し出した筒になる。"
                 + "真っ直ぐ立った塔は、どれだけ表面を凝っても筒に見える。")]
        [Min(0f)] public float axisSway = 5.2f;

        [Tooltip("高さ方向の膨らみ（半径への比）。層ごとに太い／細いを作る。")]
        [Range(0f, 0.6f)] public float bulge = 0.24f;

        [Tooltip("面ごとの色ムラ。0 で均一（＝のっぺりしたプラスチック）。")]
        [Range(0f, 0.4f)] public float mottle = 0.14f;

        [Header("巻き付くピンクの帯")]
        [Tooltip("帯の縦幅（m）。1周で1層ぶん上がるので、これが層の見え方を決める。")]
        [Min(0.1f)] public float bandWidth = 2.7f;

        [Tooltip("帯が柱から張り出す厚み（m）。")]
        [Min(0.05f)] public float bandDepth = 1.5f;

        [Tooltip("帯を柱へ食い込ませる量（m）。少し埋めると『巻き付いている』が『浮いている』にならない。")]
        [Min(0f)] public float bandSink = 0.5f;

        [Tooltip("帯を1周で何分割するか。少ないほど角ばる。")]
        [Range(8, 96)] public int bandSteps = 40;

        [Tooltip("いちばん細くなる所の太さ（比）。1 で等幅＝ただのリボン。"
                 + "小さいほど『振り抜いた斬撃』に寄る。")]
        [Range(0.05f, 1f)] public float bandTaperMin = 0.22f;

        [Tooltip("太さが1往復する周期（周）。1 ちょうどにすると細くなる点が"
                 + "毎層同じ方位に並び、塔に縦の継ぎ目が入って見える。")]
        [Min(0.2f)] public float bandTaperCycles = 1.18f;

        [Tooltip("外面に走る白い芯の幅（帯の半幅への比）。")]
        [Range(0f, 1f)] public float bandCoreWidth = 0.42f;

        [Header("斬撃の火花")]
        [Tooltip("1層あたりに散らす粒の数。0 で散らさない。")]
        [Range(0, 60)] public int bandSparkCount = 14;

        [Min(0.01f)] public float bandSparkSize = 0.28f;

        [Header("帯の色")]
        [Tooltip("帯の基本色。ブルームで白く飛ばすので、強さは intensity 側で稼ぐ。")]
        public Color bandColor = new(1f, 0.14f, 0.68f, 1f);

        [Tooltip("帯の上面の色。光を受ける面なので明るい。")]
        public Color bandTopColor = new(1f, 0.62f, 0.95f, 1f);

        [Tooltip("外面に走る芯の色。刃先の一番熱いところ。ほぼ白でいい。")]
        public Color bandCoreColor = new(1f, 0.93f, 1f, 1f);

        [Tooltip("ボス層の芯の色。")]
        public Color bossBandCoreColor = new(1f, 0.86f, 0.62f, 1f);

        [Tooltip("色の強さ。1 を超えるとブルームが乗る。")]
        [Min(0.1f)] public float bandIntensity = 2.9f;

        [Tooltip("ボス層（既定で5層ごと）の帯の色。ピンクの列に赤が一本混じることで、"
                 + "上昇中に「次のボスまであと何層か」が数えられる。")]
        public Color bossBandColor = new(1f, 0.11f, 0.07f, 1f);

        [Tooltip("ボス層の帯の上面。")]
        public Color bossBandTopColor = new(1f, 0.46f, 0.30f, 1f);

        [Header("帯の光の回り込み")]
        [Tooltip("帯のそばの岩がどれだけピンクを拾うか。"
                 + "0 だと岩と帯が無関係な二枚の絵に見え、いくら形を作っても嘘くさい。")]
        [Range(0f, 1f)] public float glowBleed = 0.45f;

        [Tooltip("何 m 離れると光を拾わなくなるか。")]
        [Min(0.05f)] public float glowBleedFalloff = 2.2f;

        [Header("帯のにじみ（加算）")]
        [Tooltip("帯の外面に沿って上下へ滲ませる加算の光の強さ。0 で滲ませない。"
                 + "帯そのものは不透明のまま（透けると巻き付いた実体に見えない）なので、"
                 + "『光っている』という印象はここが担う。")]
        [Min(0f)] public float bandGlowIntensity = 1.5f;

        [Tooltip("にじみが帯の上下へ広がる幅（帯の半幅への比）。"
                 + "広げ過ぎると上下の巻きの光が繋がり、層の切れ目が消えて塔が一本の光る筒になる。")]
        [Min(0.1f)] public float bandGlowSpread = 2.4f;

        [Header("浮遊する岩塊")]
        [Range(0, 80)] public int debrisCount = 20;

        [Tooltip("岩塊が漂う範囲（塔の半径への加算・m）。")]
        [Min(1f)] public float debrisSpread = 38f;

        [Min(0.05f)] public float debrisSize = 0.7f;

        [Header("柱の岩の色")]
        [Tooltip("柱は黒い岩。ここが暗いほど巻き付いたピンクが立つ。"
                 + "明るくすると帯と喧嘩して、どちらが主役か分からなくなる。")]
        public Color rockColor = new(0.09f, 0.08f, 0.11f, 1f);
        public Color rockTopColor = new(0.19f, 0.17f, 0.23f, 1f);
        public Color rockShadowColor = new(0.03f, 0.025f, 0.04f, 1f);

        [Header("ボス層の岩")]
        public Color bossRockColor = new(0.15f, 0.07f, 0.07f, 1f);
        public Color bossRockTopColor = new(0.26f, 0.13f, 0.12f, 1f);

        [Tooltip("到達層の帯をこの倍だけ強くする。にじみにも同じ倍率が乗る。")]
        [Min(1f)] public float destinationGlowBoost = 2.1f;

        [Header("カメラ")]
        [Tooltip("塔の中心軸からカメラまでの水平距離（m）。近すぎると塔に見えない。")]
        [Min(3f)] public float cameraRadius = 54f;

        [Tooltip("1層ぶん上がるあいだに塔を回り込む角度。螺旋の巻きの強さ。")]
        public float spiralDegreesPerFloor = 52f;

        [Tooltip("上昇の開始時の方位（度）。")]
        public float startAzimuthDegrees = 210f;

        [Tooltip("カメラを注視点より何 m 下に置くか。大きいほど見上げる角度が付く。"
                 + "注視点＝狙っている層は常に画面の中央に来るので、ここをいくら動かしても層は中央から外れない。")]
        public float cameraLookUpBias = 7.5f;

        [Tooltip("画面中央に来る高さを、狙っている層の中心から何 m ずらすか。"
                 + "0 で層がちょうど真ん中。正で層が画面の下寄り、負で上寄りになる。")]
        public float focusHeightBias = 0f;

        [Range(20f, 90f)] public float fieldOfView = 42f;

        [Header("空（下＝地表の闇、上＝マゼンタの高空）")]
        [Tooltip("この階層で空が完全に『上空』の色になる。1 が地表。")]
        [Min(2f)] public float skyTopFloor = 14f;

        public Color lowGroundColor = new(0.05f, 0.03f, 0.08f, 1f);
        public Color lowHorizonColor = new(0.24f, 0.05f, 0.30f, 1f);
        public Color lowZenithColor = new(0.45f, 0.06f, 0.50f, 1f);

        public Color highGroundColor = new(0.20f, 0.06f, 0.26f, 1f);
        public Color highHorizonColor = new(0.72f, 0.10f, 0.78f, 1f);
        public Color highZenithColor = new(1f, 0.22f, 0.92f, 1f);

        [Tooltip("天頂に置く光の強さ。上が明るいと『上へ向かっている』が読める。")]
        [Range(0f, 1f)] public float skyGlowStrength = 0.5f;

        [Tooltip("地平の帯の締まり。大きいほど細く鋭くなる。")]
        [Range(0.2f, 6f)] public float skyHorizonSharpness = 2.4f;

        [Header("雲（明るい空に浮かぶ暗い千切れ）")]
        [Tooltip("雲海が浮かんでいる階層。ここを突き抜ける瞬間が演出の山になる。")]
        [Min(1f)] public float cloudFloor = 5f;

        [Tooltip("足元／頭上を流れる雲の枚数。")]
        [Range(0, 60)] public int cloudCount = 26;

        [Tooltip("雲海が広がる半径（m）。")]
        [Min(10f)] public float cloudFieldRadius = 165f;

        [Tooltip("遠景に立てる雲の壁の枚数。真横から見ても雲海があると分かるのはこれ。")]
        [Range(0, 40)] public int cloudBankCount = 22;

        [Tooltip("雲の壁を置く距離（m）。")]
        [Min(20f)] public float cloudBankRadius = 280f;

        [Tooltip("雲の色。タイトル画の雲は空より暗い紫のシルエット。明るくすると空に溶けて消える。")]
        public Color cloudColor = new(0.30f, 0.19f, 0.62f, 1f);

        [Header("上空の渦")]
        [Tooltip("渦が開いている階層。塔はここへ向かって伸びている。0 で渦を作らない。")]
        [Min(0f)] public float vortexFloor = 30f;

        [Min(1f)] public float vortexRadius = 95f;

        public Color vortexCoreColor = new(0.12f, 0.02f, 0.14f, 0.95f);
        public Color vortexRimColor = new(1f, 0.32f, 0.95f, 1f);

        [Header("地面")]
        [Tooltip("塔の足元に敷く地面の半径（m）。0 で地面を作らない。")]
        [Min(0f)] public float groundRadius = 460f;

        public Color groundNearColor = new(0.12f, 0.07f, 0.16f, 1f);
        public Color groundFarColor = new(0.26f, 0.07f, 0.32f, 1f);

        [Header("塵（速度感）")]
        [Range(0, 400)] public int dustCount = 170;

        [Tooltip("塵が漂う筒の半径（m）。カメラを中心に置く。")]
        [Min(1f)] public float dustRadius = 34f;

        [Tooltip("塵が漂う筒の高さ（m）。")]
        [Min(1f)] public float dustHeight = 95f;

        [Min(0.005f)] public float dustSize = 0.075f;

        public Color dustColor = new(1f, 0.72f, 0.96f, 0.9f);

        [Header("フォグ")]
        [Tooltip("この距離から空の色へ溶け始める（m）。")]
        [Min(1f)] public float fogStart = 55f;

        [Tooltip("この距離で完全に空の色になる（m）。")]
        [Min(2f)] public float fogEnd = 420f;

        [Header("ブルーム")]
        public bool useBloom = true;
        [Min(0f)] public float bloomIntensity = 1.7f;
        // 閾値はこれ以上下げない。空の天頂色（マゼンタ）が輝度 1 に近いので、
        // 下げると空まで滲んで塔の帯が埋もれる。明るさは帯側で稼ぐ。
        [Range(0f, 3f)] public float bloomThreshold = 0.95f;
        [Range(0f, 1f)] public float bloomScatter = 0.55f;

        [Header("階層番号")]
        [Tooltip("番号を塔の横に何 m ずらして置くか。塔の輪郭より外に出す値にする。")]
        [Min(0f)] public float labelSideOffset = 19f;

        [Tooltip("番号の文字サイズ（TextMeshPro のポイント）。")]
        [Min(1f)] public float labelSize = 24f;

        [Tooltip("到達層の番号だけこの倍に大きくする。")]
        [Min(1f)] public float destinationLabelScale = 1.7f;

        public Color labelColor = new(1f, 0.94f, 1f, 1f);

        [Tooltip("OFF にすると階層番号（Floor N / 第 N 層）を一切作らない。"
                 + "タイトル背景のように番号が要らない所で使う。")]
        public bool showFloorLabels = true;

        [Header("空の差し替え（任意）")]
        [Tooltip("入れると空の球をこの材質の複製で描く。タイトルでは壁の裂け目の外の景色（DIMAZE/OutsideWindow）を入れて、"
                 + "裂け目から見える世界と同じ空の中に塔を立てる。空のときは従来のマゼンタの空。")]
        public Material skyOverrideMaterial;

        [Tooltip("空を差し替えたときの、塔が溶けていく霧の色。差し替えた空の水平線に合わせる。")]
        public Color skyOverrideFogColor = new(0.30f, 0.20f, 0.46f, 1f);

        [Tooltip("空を差し替えたとき、高度に応じて材質の _Altitude を 0 からこの値まで上げる（skyTopFloor で最大）。")]
        [Range(0f, 1f)] public float skyOverrideMaxAltitude = 0.55f;

        [Header("繰り返し（タイトルの無限ループ用）")]
        [Tooltip("0 より大きいと、塔の形・帯・ボス層の色・浮遊岩がこの層数ごとにまったく同じになる。"
                 + "カメラをちょうどこの層数だけ下げても絵が変わらないので、継ぎ目なしで無限に昇り続けられる。"
                 + "有効なあいだは先細りを使わない（先細りは周期にできない）。根元の張り出し（1〜3層）は残る。")]
        [Min(0)] public int shapePeriodFloors = 0;

        [Tooltip("ON で地面と雲海がカメラの高さに付いてくる（常に同じ距離だけ下に見える）。"
                 + "高度を巻き戻しても足元の景色が飛ばない。")]
        public bool groundFollowsCamera = false;

        [Tooltip("groundFollowsCamera のとき、地面と雲海が本来の高さにある高度（階層）。"
                 + "カメラがここから何層昇っても、足元の景色はこの高度で見たときと同じ距離に保たれる。")]
        public float groundFollowAnchorFloor = 1f;

        [Tooltip("0 以上なら空の高度（0..1）をこの値に固定する。負なら高度に合わせて変わる。")]
        public float skyFixedAltitude = -1f;

        // ------------------------------------------------------------ 石の塔（10/19）
        [Header("石の塔（ダンジョンの石材で組む）")]
        [Tooltip("ON でダンジョンと同じ壁・柱・松明で塔を組む。OFF で従来の光る岩の塔。"
                 + "部品（Resources/LayerAscent/LayerAscentKit）が無いときも従来の塔になる。")]
        public bool useDungeonKitTower = true;

        [Tooltip("石の塔: ON で全部の層の松明を最初から灯す（点火の演出なし）。タイトル用。")]
        public bool kitAllFloorsLit = false;

        [Tooltip("石の塔: 0 より大きいと、この層数ごとをボス層の見た目にする（体験版の層の決まりを使わない）。タイトル用。")]
        [Min(0)] public int kitBossEveryFloors = 0;

        [Tooltip("演出カメラのレンダラー番号。1 = PC_Renderer_NoFog（既定のレンダラーは高さフォグで画面が灰色になる）。負で触らない。")]
        public int rendererIndex = 1;

        [Min(3f)] public float kitRadius = 11f;
        [Range(0.3f, 1f)] public float kitTaperMinScale = 0.82f;
        [Tooltip("1 周の壁の枚数。")]
        [Range(12, 64)] public int kitSegments = 36;
        [Tooltip("何枚おきに柱と松明を立てるか。")]
        [Range(1, 12)] public int kitTorchEvery = 3;
        [Tooltip("窓の間隔（壁の枚数）。")]
        [Range(2, 24)] public int kitWindowEvery = 6;
        [Tooltip("塔から剥がれて浮いている石の数。")]
        [Range(0, 200)] public int kitFragmentCount = 34;

        [Header("石の塔：光（周りは暗く、松明が主役）")]
        [Tooltip("月明かりの向き（光が進む向き）。")]
        public Vector3 kitKeyLightEuler = new(24f, -40f, 0f);
        public Color kitKeyColor = new(0.45f, 0.55f, 0.85f, 1f);
        [Min(0f)] public float kitKeyIntensity = 0.32f;
        public Color kitSkyAmbient = new(0.055f, 0.06f, 0.11f, 1f);
        public Color kitGroundAmbient = new(0.03f, 0.022f, 0.03f, 1f);
        public Color kitRimColor = new(0.40f, 0.48f, 0.95f, 1f);
        [Min(0f)] public float kitRimIntensity = 0.5f;

        [Header("石の塔：松明")]
        [Tooltip("床から松明の金具までの高さ（m）。")]
        public float kitTorchHeight = 4.4f;
        [Tooltip("金具から炎の中心まで（上・外）。")]
        public float kitFlameUp = 1.45f;
        public float kitFlameOut = 0.45f;
        [Min(0.5f)] public float kitTorchRange = 8f;
        public Color kitTorchColor = new(1f, 0.56f, 0.24f, 1f);
        [Min(0f)] public float kitTorchIntensity = 3.2f;
        [Tooltip("ボス層の火。行く前から燃えている。")]
        public Color kitBossTorchColor = new(1f, 0.14f, 0.07f, 1f);
        [Min(0f)] public float kitBossTorchIntensity = 4.2f;
        public Vector2 kitFlameSize = new(0.55f, 0.95f);
        [Min(0f)] public float kitFlameIntensity = 3.5f;
        [Tooltip("到達層の何層手前で点火を始めるか。")]
        public float kitIgniteLeadFloors = 0.12f;
        [Tooltip("到達層の松明が正面から裏まで点き終わる時間（秒）。")]
        [Min(0.05f)] public float kitIgniteSeconds = 0.7f;

        [Header("石の塔：崩れ・霞")]
        [Tooltip("層に崩れ（壁が抜けて紫が漏れる所）がある確率。ボス層と 1 層には作らない。")]
        [Range(0f, 1f)] public float kitBreachChance = 0.4f;
        public Vector2 kitBreachGlowSize = new(3.2f, 4.2f);
        [Min(0f)] public float kitBreachGlowIntensity = 1.1f;
        [Tooltip("灯った層のまわりに滲む暖かい霞。塔の輪郭の外にだけ見える。")]
        [Min(0f)] public float kitHaloIntensity = 0.09f;
        [Min(0.5f)] public float kitHaloWidthScale = 1.12f;
        [Min(0.5f)] public float kitHaloHeightScale = 0.75f;

        [Header("石の塔：窓（中身は次元が狂っている）")]
        public Color kitWindowColor = new(0.50f, 0.20f, 1f, 1f);
        public Vector2 kitWindowSize = new(1.1f, 2.4f);
        [Min(0f)] public float kitWindowIntensity = 1.3f;

        [Header("石の塔：外の景色（裂け目から見える世界と同じ空）")]
        [Tooltip("ON で塔の周りの空を、ダンジョンの壁の裂け目から見える外の世界（LayerAscentKit の outsideSkyMaterial）にする。")]
        public bool kitUseOutsideSky = true;
        [Tooltip("外の景色の明るさ。裂け目（1.15）より暗くして、松明を主役に保つ。")]
        [Range(0f, 2f)] public float kitOutsideSkyExposure = 0.55f;
        [Tooltip("裂け目と同じ高さの決まり：Altitude = (層-1) / この値。WallCrackOutsideView.topDepth と揃える。")]
        [Min(1)] public int kitOutsideSkyTopDepth = 9;
        [Tooltip("外の景色の太陽の方向から月明かり（キー）を当てる。OFF なら kitKeyLightEuler。")]
        public bool kitKeyFromOutsideSun = true;
        [Tooltip("外の景色を使うときの霞の色（景色の地平に合わせる）。")]
        public Color kitOutsideFogColor = new(0.10f, 0.075f, 0.13f, 1f);
        [Tooltip("外の景色の夕日から当たる光の色と強さ。")]
        public Color kitOutsideKeyColor = new(1f, 0.62f, 0.42f, 1f);
        [Min(0f)] public float kitOutsideKeyIntensity = 0.38f;

        [Header("石の塔：空と霞（外の景色を使わないとき）")]
        public Color kitSkyGround = new(0.006f, 0.006f, 0.012f, 1f);
        public Color kitSkyHorizon = new(0.05f, 0.045f, 0.09f, 1f);
        public Color kitSkyZenith = new(0.012f, 0.012f, 0.035f, 1f);
        public Color kitSkyHighHorizon = new(0.10f, 0.05f, 0.16f, 1f);
        public Color kitSkyHighZenith = new(0.03f, 0.015f, 0.07f, 1f);
        public Color kitFogColor = new(0.03f, 0.028f, 0.055f, 1f);
        [Min(0f)] public float kitFogStart = 60f;
        [Min(1f)] public float kitFogEnd = 380f;
        [Range(0f, 1f)] public float kitFogMax = 1f;
        public Color kitCloudColor = new(0.06f, 0.05f, 0.10f, 1f);
        public Color kitDustColor = new(1f, 0.62f, 0.32f, 0.8f);

        [Header("石の塔：カメラ")]
        [Tooltip("ON で速さに合わせて画角・距離・傾き・揺れを変える。OFF で従来の一定の螺旋。")]
        public bool kitCameraDynamic = true;
        [Tooltip("この速さ（層/秒）で速さの効果が最大になる。")]
        [Min(0.1f)] public float kitCamFullSpeed = 3.2f;
        [Tooltip("最高速で画角を何度広げるか。")]
        public float kitCamSpeedFov = 11f;
        [Tooltip("最高速でどれだけ寄るか（距離への比）。手前を庇や浮いた石が横切る。")]
        [Range(0f, 0.6f)] public float kitCamSpeedPull = 0.24f;
        [Tooltip("最高速で注視点を何層ぶん先（上）へ出すか。")]
        public float kitCamLookAheadFloors = 0.45f;
        [Tooltip("最高速のロール（度）。")]
        public float kitCamRollDegrees = 3f;
        [Tooltip("揺れの大きさ（m）。")]
        [Min(0f)] public float kitCamShake = 0.35f;
        [Tooltip("着いたときにカメラをさらに何 m 下げて見上げるか。")]
        public float kitCamArriveLowExtra = 3.5f;
        [Tooltip("一つ上がボス層のとき、着いたら注視点を何層ぶん上げてボス層を覗かせるか。")]
        public float kitCamBossPeekFloors = 0.35f;
        [Tooltip("着いて止まったあと、1 秒あたりどれだけ寄り続けるか（距離への比）。")]
        [Min(0f)] public float kitCamHoldPushIn = 0.06f;
        [Tooltip("点火の瞬間の揺れ（0..1）。")]
        [Range(0f, 1f)] public float kitCamIgniteTrauma = 0.55f;
        [Tooltip("点火の瞬間に画角を何度締めるか（負で寄る）。")]
        public float kitCamIgniteFovPunch = -3f;

        [Header("石の塔：足元（浮島）")]
        [Tooltip("1 層の下の基壇の高さ（m）。広場はこの分だけ 1 層の床より下。")]
        [Min(0.5f)] public float kitPlinthHeight = 4f;
        [Tooltip("広場（浮島の上面）の半径（m）。")]
        [Min(20f)] public float kitIslandRadius = 34f;
        [Tooltip("浮島が下へ垂れ下がる深さ（m）。")]
        [Min(5f)] public float kitIslandDepth = 70f;
        [Tooltip("広場の篝火の数（0〜8）。")]
        [Range(0, 8)] public int kitBrazierCount = 8;
        [Tooltip("塔の壁から篝火までの距離（m）。")]
        public float kitBrazierDistance = 11f;
        [Min(0.2f)] public float kitBrazierScale = 1.6f;
        [Tooltip("篝火が照らす半径（m）。")]
        [Min(0.5f)] public float kitBrazierRange = 11f;
        [Min(0f)] public float kitBrazierIntensity = 1.3f;
        [Tooltip("カメラを広場の上面から最低何 m 上に保つか。")]
        [Min(0.3f)] public float kitCamMinAboveGround = 2.2f;

        [Header("石の塔：番号")]
        [Tooltip("石の塔では番号を塔の手前の面の奥行きに置くので、近いぶん小さく・内側に寄せる。")]
        [Min(1f)] public float kitLabelSize = 19f;
        [Min(0f)] public float kitLabelSideOffset = 13.5f;

        [Header("石の塔：画作り")]
        [Min(0f)] public float kitBloomIntensity = 0.9f;
        [Range(0f, 3f)] public float kitBloomThreshold = 0.95f;
        [Range(0f, 1f)] public float kitBloomScatter = 0.65f;
        [Range(0f, 1f)] public float kitVignette = 0.38f;
        public bool kitTonemapACES = true;

        /// <summary>CloneForKitLook の前に舞台が刺す、外の景色の材質（LayerAscentKit から）。</summary>
        [NonSerialized] public Material kitOutsideSkyMaterial;

        /// <summary>石の塔のときに使う見た目へ差し替えた複製。元の設定（Inspector の値）は触らない。</summary>
        public Settings CloneForKitLook()
        {
            var c = (Settings)MemberwiseClone();
            c.lowGroundColor = kitSkyGround;
            c.highGroundColor = kitSkyGround;
            c.lowHorizonColor = kitSkyHorizon;
            c.lowZenithColor = kitSkyZenith;
            c.highHorizonColor = kitSkyHighHorizon;
            c.highZenithColor = kitSkyHighZenith;
            c.skyGlowStrength = 0.15f;
            c.cloudColor = kitCloudColor;
            // 地面も夜に沈める（従来の紫のままだと、足元に青い板が一枚浮いて見える）。
            c.groundNearColor = kitSkyGround;
            c.groundFarColor = kitSkyHorizon;
            c.dustColor = kitDustColor;
            c.bloomIntensity = kitBloomIntensity;
            c.bloomThreshold = kitBloomThreshold;
            c.bloomScatter = kitBloomScatter;
            c.axisSway = 0f;
            c.labelSize = kitLabelSize;
            if (kitUseOutsideSky && c.skyOverrideMaterial == null && kitOutsideSkyMaterial != null)
            {
                c.skyOverrideMaterial = kitOutsideSkyMaterial;
                c.skyOverrideFogColor = kitOutsideFogColor;
                c.kitFogColor = kitOutsideFogColor;
                c.kitKeyColor = kitOutsideKeyColor;
                c.kitKeyIntensity = kitOutsideKeyIntensity;
            }
            c.labelSideOffset = kitLabelSideOffset;
            // 地面の板は浮島（KitTower 側）に置き換える。
            c.groundRadius = 0f;
            c.fogStart = kitFogStart;
            c.fogEnd = kitFogEnd;
            return c;
        }
    }

    // ---------------------------------------------------------------- 定数

    /// <summary>演出専用レイヤー。カメラのカリングと Volume のマスクをここだけに絞る。</summary>
    public const string LayerName = "LayerAscentFX";

    /// <summary>現場のシーンと物理的に離すための建設位置。ゲームプレイカメラの far clip の遥か外。</summary>
    static readonly Vector3 StageWorldOffset = new(0f, 20000f, 0f);

    /// <summary>塔のカメラは他のすべてより後に描く（＝画面を塗り潰す）。</summary>
    const float CameraDepth = 100f;

    const string TowerMaterialResource = "LayerAscent/M_LayerAscentTower";
    const string GlowMaterialResource = "LayerAscent/M_LayerAscentGlow";
    const string CloudMaterialResource = "LayerAscent/M_LayerAscentCloud";
    const string SkyMaterialResource = "LayerAscent/M_LayerAscentSky";
    const string LabelPrefabResource = "LayerAscent/LayerAscentFloorLabel";

    /// <summary>陰影を焼くときの光の向き（塔のローカル空間）。</summary>
    static readonly Vector3 BakedLightDirection = new Vector3(-0.5f, 0.68f, -0.54f).normalized;

    // ---------------------------------------------------------------- 状態

    Settings _settings;
    readonly int _originFloor;
    readonly int _destinationFloor;

    readonly List<UnityEngine.Object> _owned = new();
    readonly List<FloorVisual> _floors = new();

    int _layer;
    GameObject _root;
    Transform _towerRoot;
    Transform _skyDome;
    Transform _cloudRoot;
    Transform _ground;
    float _cloudBaseY = float.NaN;
    float _groundBaseY = float.NaN;
    Transform _vortex;
    Mesh _dustMesh;
    Vector3[] _dustVertices;
    DustParticle[] _dust;
    Material _skyMaterial;
    Material _coverMaterial;
    Transform _cover;
    Texture2D _glowTexture;

    Camera _camera;
    float _altitudeFloor;

    /// <summary>石の塔（useDungeonKitTower）。null なら従来の岩の塔。</summary>
    DungeonLayerAscentKitTower _kitTower;
    LayerAscentKit _kit;
    const string KitResource = "LayerAscent/LayerAscentKit";

    /// <summary>外の景色の太陽の向き（光が来る方向・ワールド）。外の景色を使っていなければ null。</summary>
    Vector3? OutsideSunDirection()
    {
        if (_kit == null || !_settings.kitUseOutsideSky || !_settings.kitKeyFromOutsideSun || _skyMaterial == null
            || !_skyMaterial.HasProperty(SkyOverrideIds.SunAzimuth))
            return null;

        float az = _skyMaterial.GetFloat(SkyOverrideIds.SunAzimuth) * Mathf.Deg2Rad;   // 0=+Z, 90=+X
        float el = Mathf.Max(8f, _skyMaterial.GetFloat(SkyOverrideIds.SunElevation)) * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el)).normalized;
    }

    /// <summary>石の塔で組んだか。</summary>
    public bool UsesKitTower => _kitTower != null;

    /// <summary>到達層の松明が点き始めた（石の塔のときだけ）。</summary>
    public event Action DestinationIgnited;

    /// <summary>演出カメラ。</summary>
    public Camera Camera => _camera;

    /// <summary>現在の高度（小数の階層番号）。</summary>
    public float AltitudeFloor => _altitudeFloor;

    /// <summary>岩の縁・塵・帯で共用する「柔らかい光」の画像。</summary>
    Texture2D GlowTexture
    {
        get
        {
            if (_glowTexture == null)
            {
                _glowTexture = BuildSoftGlowTexture(64);
                _owned.Add(_glowTexture);
            }

            return _glowTexture;
        }
    }

    struct DustParticle
    {
        public Vector3 LocalPosition;   // カメラ基準の相対位置
        public float Size;
        public float Parallax;
    }

    sealed class FloorVisual
    {
        public int FloorNumber;
        public Material RockMaterial;
        public Material BandMaterial;
        public Material BandGlowMaterial;
        public TextMeshPro Label;
        public Transform LabelRoot;
        public bool IsDestination;
    }

    // ---------------------------------------------------------------- 構築

    /// <param name="originFloor">舞台の一番下として組む階層（1 未満は空白になる）。</param>
    /// <param name="topFloor">舞台の一番上として組む階層。</param>
    /// <param name="destinationFloor">到達層。強調表示に使う。</param>
    public DungeonLayerAscentStage3D(Settings settings, int originFloor, int topFloor, int destinationFloor)
    {
        _settings = settings ?? new Settings();
        if (_settings.useDungeonKitTower)
        {
            _kit = Resources.Load<LayerAscentKit>(KitResource);
            if (DungeonLayerAscentKitTower.IsUsable(_kit))
            {
                _settings.kitOutsideSkyMaterial = _kit.outsideSkyMaterial;
                _settings = _settings.CloneForKitLook();
            }
            else
                _kit = null;
        }
        _originFloor = originFloor;
        _destinationFloor = destinationFloor;

        Build(originFloor, topFloor);
    }

    void Build(int originFloor, int topFloor)
    {
        _layer = LayerMask.NameToLayer(LayerName);
        if (_layer < 0)
        {
            // レイヤーが無い環境でも動かす。距離で離してあるので致命傷にはならない。
            Debug.LogWarning(
                $"[{nameof(DungeonLayerAscentStage3D)}] レイヤー \"{LayerName}\" がありません。"
                + " 現場のカメラに演出が映り込む恐れがあります。");
            _layer = 0;
        }

        _root = new GameObject("DungeonLayerAscentStage3D");
        _root.transform.position = StageWorldOffset;

        // 演出はシーン遷移をまたぐので、遷移先のロードで消えないようにする。
        // エディタのプレビュー（Play 中でない）では呼べないので避ける。
        if (Application.isPlaying)
            UnityEngine.Object.DontDestroyOnLoad(_root);

        BuildCamera();
        BuildSky();
        BuildTower(originFloor, topFloor);
        BuildGround();
        BuildClouds();
        BuildVortex();
        BuildDust();
        BuildCover();

        ApplyLayerRecursively(_root.transform);
        SetAltitude(originFloor);
    }

    void ApplyLayerRecursively(Transform target)
    {
        target.gameObject.layer = _layer;
        for (int i = 0; i < target.childCount; i++)
            ApplyLayerRecursively(target.GetChild(i));
    }

    void BuildCamera()
    {
        var go = new GameObject("AscentCamera");
        go.transform.SetParent(_root.transform, false);

        _camera = go.AddComponent<Camera>();
        _camera.clearFlags = CameraClearFlags.SolidColor;
        _camera.backgroundColor = _settings.lowZenithColor;
        _camera.cullingMask = 1 << _layer;
        _camera.fieldOfView = _settings.fieldOfView;
        _camera.nearClipPlane = 0.05f;
        _camera.farClipPlane = 1200f;
        _camera.depth = CameraDepth;
        _camera.allowHDR = true;

        // 演出のあいだ、現場のシーンの音を持ち込まない（AudioListener は付けない）。

        // 既定のレンダラーは高さフォグ（深度で霧をかける）を持ち、塔ごと灰色に褪せる。霧の無いレンダラーで描く。
        if (_settings.rendererIndex >= 0)
        {
            var data = go.GetComponentOrNull<UniversalAdditionalCameraData>() ?? go.AddComponent<UniversalAdditionalCameraData>();
            data.SetRenderer(_settings.rendererIndex);
        }

        if (!_settings.useBloom)
            return;

        // ブルームが無いと、隙間から漏れる光が「ただの明るい面」になって岩へ滲まない。
        // Volume のマスクを演出レイヤーだけに絞り、現場の Volume と混ざらないようにする。
        var cameraData = go.GetComponent<UniversalAdditionalCameraData>();
        if (cameraData == null)
            cameraData = go.AddComponent<UniversalAdditionalCameraData>();

        cameraData.renderPostProcessing = true;
        cameraData.volumeLayerMask = 1 << _layer;

        var volumeGo = new GameObject("AscentVolume");
        volumeGo.transform.SetParent(_root.transform, false);

        var volume = volumeGo.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 1000f;

        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "AscentBloom";
        _owned.Add(profile);
        volume.sharedProfile = profile;

        var bloom = profile.Add<Bloom>(true);
        bloom.intensity.Override(_settings.bloomIntensity);
        bloom.threshold.Override(_settings.bloomThreshold);
        bloom.scatter.Override(_settings.bloomScatter);

        if (_kit != null)
        {
            if (_settings.kitTonemapACES)
            {
                var tone = profile.Add<Tonemapping>(true);
                tone.mode.Override(TonemappingMode.ACES);
            }

            if (_settings.kitVignette > 0.001f)
            {
                var vignette = profile.Add<Vignette>(true);
                vignette.intensity.Override(_settings.kitVignette);
                vignette.smoothness.Override(0.45f);
                vignette.color.Override(Color.black);
            }
        }
    }

    void BuildSky()
    {
        bool overrideSky = _settings.skyOverrideMaterial != null;
        Material source = overrideSky
            ? _settings.skyOverrideMaterial
            : LoadMaterial(SkyMaterialResource, "DIMAZE/LayerAscentSky");
        if (source == null)
            return;

        _skyMaterial = new Material(source);
        _owned.Add(_skyMaterial);

        var go = new GameObject("SkyDome");
        go.transform.SetParent(_root.transform, false);

        Mesh sphere = BuildSphereMesh(overrideSky ? 48 : 24, overrideSky ? 32 : 16);
        _owned.Add(sphere);

        if (overrideSky)
        {
            // 外の景色のシェーダーは頂点カラーのアルファで縁を暗く霞ませる（裂け目の縁用）。
            // 空の球には縁が無いので白で埋め、全面を素の景色にする。霞みも切る。
            var white = new Color[sphere.vertexCount];
            for (int i = 0; i < white.Length; i++)
                white[i] = Color.white;
            sphere.colors = white;
            _skyMaterial.SetFloat(SkyOverrideIds.EdgeHaze, 0f);
            if (_kit != null && _settings.kitUseOutsideSky)
                _skyMaterial.SetFloat(SkyOverrideIds.Exposure, _settings.kitOutsideSkyExposure);
        }

        go.AddComponent<MeshFilter>().sharedMesh = sphere;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _skyMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        _skyMaterial.SetFloat(ShaderIds.GlowStrength, _settings.skyGlowStrength);
        _skyMaterial.SetFloat(ShaderIds.HorizonSharpness, _settings.skyHorizonSharpness);

        go.transform.localScale = Vector3.one * 900f;
        _skyDome = go.transform;
    }

    void BuildTower(int originFloor, int topFloor)
    {
        var towerGo = new GameObject("Tower");
        towerGo.transform.SetParent(_root.transform, false);
        _towerRoot = towerGo.transform;

        if (_kit != null)
        {
            BuildKitTower(originFloor, topFloor);
            return;
        }

        Material rockSource = LoadMaterial(TowerMaterialResource, "DIMAZE/LayerAscentUnlit");
        Material glowSource = LoadMaterial(GlowMaterialResource, "DIMAZE/LayerAscentUnlit");

        for (int floorNumber = originFloor; floorNumber <= topFloor; floorNumber++)
        {
            // 1階より下は存在しない。何も建てずに空けておく（塔の根元＝地面になる）。
            if (floorNumber < 1)
                continue;

            _floors.Add(BuildFloor(floorNumber, rockSource, glowSource));
        }

        BuildDebris(rockSource, Mathf.Max(1, originFloor), topFloor);
    }

    /// <summary>ダンジョンの石材で組む塔。番号の札は従来どおりここで作る。</summary>
    void BuildKitTower(int originFloor, int topFloor)
    {
        var flameTexture = DungeonLayerAscentKitTower.BuildFlameTexture(64);
        _owned.Add(flameTexture);

        _kitTower = new DungeonLayerAscentKitTower(
            _settings, _kit, _towerRoot, _owned,
            LocalYForFloor,
            floor => _settings.kitBossEveryFloors > 0
                ? WrapFloor(floor) % _settings.kitBossEveryFloors == 0
                : DungeonGen.DungeonBossFloorRule.IsBossFloorNumber(WrapFloor(floor)),
            _destinationFloor)
        {
            ShapeFloor = WrapFloor,
            PeriodFloors = Mathf.Max(0, ShapePeriod),
            AllLit = _settings.kitAllFloorsLit,
        };
        _kitTower.DestinationIgnited += () =>
        {
            KickCameraForIgnition();
            DestinationIgnited?.Invoke();
        };
        _kitTower.Build(originFloor, topFloor, flameTexture);

        for (int floorNumber = Mathf.Max(1, originFloor); floorNumber <= topFloor; floorNumber++)
        {
            var visual = new FloorVisual
            {
                FloorNumber = floorNumber,
                IsDestination = floorNumber == _destinationFloor,
            };

            if (_settings.showFloorLabels)
                visual.Label = BuildFloorLabel(floorNumber, visual.IsDestination, out visual.LabelRoot);
            _floors.Add(visual);
        }
    }

    /// <summary>
    /// 塔の周りに浮いている岩塊。
    ///
    /// <para>
    /// 塔だけを丁寧に作っても、周りに何も無ければ「一本だけ置いた模型」に見える。
    /// 塔と同じ素材の欠片が宙に散っていると、塔がその場所から生えたものに変わる。
    /// 上昇中は手前を流れて視差にもなるので、速度感にも効く。
    /// </para>
    /// </summary>
    void BuildDebris(Material rockSource, int fromFloor, int toFloor)
    {
        if (_settings.debrisCount <= 0 || rockSource == null)
            return;

        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();

        var random = new System.Random(4242);

        for (int i = 0; i < _settings.debrisCount; i++)
        {
            float floorPosition = Mathf.Lerp(fromFloor, toFloor + 1, (float)random.NextDouble());
            float angle = (float)random.NextDouble() * Mathf.PI * 2f;

            // 塔の肌に張り付かせない。離すほど背景の欠片、近いほど手前を横切る欠片になる。
            // 塔に近すぎる欠片は輪郭に重なって塔そのものを潰す。十分離してから散らす。
            float radius = RadiusAtFloor(floorPosition)
                           + Mathf.Lerp(16f, _settings.debrisSpread, Mathf.Sqrt((float)random.NextDouble()));

            Vector3 center = AxisOffsetAtFloor(floorPosition)
                             + new Vector3(
                                 Mathf.Cos(angle) * radius,
                                 LocalYForFloor(floorPosition),
                                 Mathf.Sin(angle) * radius);

            float size = _settings.debrisSize * Mathf.Lerp(0.35f, 1.3f, (float)random.NextDouble());

            if (ShapePeriod <= 0)
            {
                AppendRockChunk(vertices, colors, uvs, indices, center, size, i, random);
                continue;
            }

            // 周期があるときは、最初の周期に撒いた欠片を周期ごとに同じ形で積み重ねる。
            int chunkSeed = random.Next();
            float wrappedFloor = fromFloor + Mathf.Repeat(floorPosition - fromFloor, ShapePeriod);
            Vector3 baseCenter = center + new Vector3(0f, LocalYForFloor(wrappedFloor) - LocalYForFloor(floorPosition), 0f);
            for (float copyFloor = wrappedFloor; copyFloor <= toFloor + 1; copyFloor += ShapePeriod)
            {
                Vector3 shifted = baseCenter + new Vector3(0f, LocalYForFloor(copyFloor) - LocalYForFloor(wrappedFloor), 0f);
                AppendRockChunk(vertices, colors, uvs, indices, shifted, size, i, new System.Random(chunkSeed));
            }
        }

        var mesh = new Mesh { name = "AscentDebris" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        _owned.Add(mesh);

        var material = new Material(rockSource);
        material.SetFloat(ShaderIds.FogStart, _settings.fogStart);
        material.SetFloat(ShaderIds.FogEnd, _settings.fogEnd);
        _owned.Add(material);

        var go = new GameObject("Debris");
        go.transform.SetParent(_towerRoot, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;

        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    /// <summary>歪ませた八面体をひとつ足す。低ポリの欠けた石として読める最小の形。</summary>
    void AppendRockChunk(
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<int> indices,
        Vector3 center, float size, int seed, System.Random random)
    {
        // 方向を軸ごとに縮めるだけだと、きれいな八面体＝浮いた宝石になる。
        // 頂点そのものを全方向へばらして、割れた石の非対称さを作る。
        Vector3 Jitter(Vector3 dir)
        {
            Vector3 offset = new(
                ((float)random.NextDouble() - 0.5f) * 1.3f,
                ((float)random.NextDouble() - 0.5f) * 1.3f,
                ((float)random.NextDouble() - 0.5f) * 1.3f);

            return center + (dir * Mathf.Lerp(0.6f, 1.4f, (float)random.NextDouble()) + offset) * size;
        }

        Vector3 up = Jitter(Vector3.up);
        Vector3 down = Jitter(Vector3.down);
        Vector3 px = Jitter(Vector3.right);
        Vector3 nx = Jitter(Vector3.left);
        Vector3 pz = Jitter(Vector3.forward);
        Vector3 nz = Jitter(Vector3.back);

        // 遠くの欠片まで明るいと空に点が散っているように見える。
        // 大半は暗いシルエットで、たまに面が光を返すくらいでいい。
        float tint = Mathf.Lerp(0.3f, 0.8f, Hash01(seed, 0, 17));
        Color bright = Lin(Scale(_settings.rockColor, tint));
        Color dark = Lin(Scale(_settings.rockShadowColor, tint));

        void Tri(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            int baseIndex = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            colors.Add(color); colors.Add(color); colors.Add(color);

            var uv = new Vector2(0.5f, 0.5f);
            uvs.Add(uv); uvs.Add(uv); uvs.Add(uv);

            indices.Add(baseIndex); indices.Add(baseIndex + 1); indices.Add(baseIndex + 2);
        }

        Tri(up, px, pz, bright);
        Tri(up, pz, nx, bright);
        Tri(up, nx, nz, Scale(bright, 0.82f));
        Tri(up, nz, px, Scale(bright, 0.82f));
        Tri(down, pz, px, dark);
        Tri(down, nx, pz, dark);
        Tri(down, nz, nx, dark);
        Tri(down, px, nz, dark);
    }

    FloorVisual BuildFloor(int floorNumber, Material rockSource, Material glowSource)
    {
        bool isBoss = DungeonGen.DungeonBossFloorRule.IsBossFloorNumber(WrapFloor(floorNumber));
        bool isDestination = floorNumber == _destinationFloor;

        var go = new GameObject($"Floor_{floorNumber}");
        go.transform.SetParent(_towerRoot, false);

        var visual = new FloorVisual
        {
            FloorNumber = floorNumber,
            IsDestination = isDestination,
        };

        // --- 黒い岩の柱（不透明・陰影は頂点カラー）---
        Mesh rockMesh = BuildRockColumnMesh(floorNumber, isBoss);
        _owned.Add(rockMesh);

        var rockGo = new GameObject("Rock");
        rockGo.transform.SetParent(go.transform, false);
        rockGo.AddComponent<MeshFilter>().sharedMesh = rockMesh;
        MeshRenderer rockRenderer = rockGo.AddComponent<MeshRenderer>();

        visual.RockMaterial = rockSource != null ? new Material(rockSource) : null;
        if (visual.RockMaterial != null)
        {
            _owned.Add(visual.RockMaterial);
            rockRenderer.sharedMaterial = visual.RockMaterial;
        }

        rockRenderer.shadowCastingMode = ShadowCastingMode.Off;
        rockRenderer.receiveShadows = false;

        // --- 柱に巻き付くピンクの帯。1周で1層ぶん上がる ---
        Mesh bandMesh = BuildSpiralBandMesh(floorNumber);
        _owned.Add(bandMesh);

        var bandGo = new GameObject("Band");
        bandGo.transform.SetParent(go.transform, false);
        bandGo.AddComponent<MeshFilter>().sharedMesh = bandMesh;
        MeshRenderer bandRenderer = bandGo.AddComponent<MeshRenderer>();

        // 帯は不透明で描く。加算にすると向こうが透けて「発光する幽霊」になり、
        // 巻き付いた実体に見えない。白飛びはブルームに任せる。
        visual.BandMaterial = rockSource != null ? new Material(rockSource) : null;
        if (visual.BandMaterial != null)
        {
            _owned.Add(visual.BandMaterial);

            float intensity = _settings.bandIntensity * (isDestination ? _settings.destinationGlowBoost : 1f);

            // 頂点カラーは Color32 に丸められて 1 を超えられない。
            // ブルームに乗せる 1 超の明るさはマテリアル側で持つ。
            visual.BandMaterial.SetColor(ShaderIds.BaseColor, Lin(Color.white) * intensity);

            // 帯は自ら光っている。距離で空へ溶かすと遠くの巻きだけ消えて嘘になる。
            visual.BandMaterial.SetFloat(ShaderIds.FogEnd, 100000f);
            bandRenderer.sharedMaterial = visual.BandMaterial;
        }

        bandRenderer.shadowCastingMode = ShadowCastingMode.Off;
        bandRenderer.receiveShadows = false;

        // --- 帯から上下へ滲む加算の光 ---
        // 帯本体は不透明なので、それだけでは「明るい塗り」であって「光」ではない。
        // 岩の上に一枚だけ加算を重ねて、帯の縁が外へ溶けるようにする。
        BuildBandGlow(go.transform, visual, floorNumber, isBoss, isDestination, glowSource);

        // 番号が要らない舞台（タイトル背景）では文字を一切作らない。後から隠すのではなく、無いものにする。
        if (_settings.showFloorLabels)
            visual.Label = BuildFloorLabel(floorNumber, isDestination, out visual.LabelRoot);
        return visual;
    }

    /// <summary>
    /// 帯の外面に沿って上下へ広がる加算の暈。
    ///
    /// <para>
    /// 「層を光らせる」を帯そのものの色で解こうとすると行き止まりになる。
    /// 不透明の面は、どれだけ明るい色を入れても<b>明るい塗り</b>にしかならず、
    /// 周りの岩へは一切こぼれない。光って見えるかどうかを決めているのは
    /// 中心の明るさではなく、<b>外へどう溶けているか</b>のほう。
    /// </para>
    /// <para>
    /// なので帯は不透明のまま置いておき（透かすと巻き付いた実体感が消える）、
    /// その上へ加算の薄い帯を一枚だけ重ねる。中心でアルファ 1、上下の端で 0 なので、
    /// 岩の色に光が乗って端で自然に消える。1 を超える明るさが乗るぶんは
    /// ブルームが拾って、帯の周りに暈が立つ。
    /// </para>
    /// </summary>
    void BuildBandGlow(
        Transform parent, FloorVisual visual, int floorNumber, bool isBoss, bool isDestination, Material glowSource)
    {
        if (glowSource == null || _settings.bandGlowIntensity <= 0.001f)
            return;

        Mesh mesh = BuildBandGlowMesh(floorNumber);
        if (mesh == null)
            return;

        _owned.Add(mesh);

        var go = new GameObject("BandGlow");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();

        var material = new Material(glowSource);
        _owned.Add(material);

        Color tint = isBoss ? _settings.bossBandColor : _settings.bandColor;
        float intensity = _settings.bandGlowIntensity * (isDestination ? _settings.destinationGlowBoost : 1f);

        // 頂点カラーは上下のグラデーション（アルファ）だけを持つ。色と 1 超の明るさはこちら側。
        material.SetColor(ShaderIds.BaseColor, Lin(tint) * intensity);

        // 加算は板ポリの中心 1px しか引かない。放射状のテクスチャが刺さっていると
        // 帯全体がその 1px の色に染まるので、白で潰しておく。
        material.SetTexture(ShaderIds.BaseMap, Texture2D.whiteTexture);

        // 自ら光っているものは距離で消さない。遠くの巻きだけ暗くなると嘘になる。
        material.SetFloat(ShaderIds.FogEnd, 100000f);

        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        visual.BandGlowMaterial = material;
    }

    Mesh BuildBandGlowMesh(int floorNumber)
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();

        int steps = Mathf.Max(8, _settings.bandSteps);

        var solid = new Color(1f, 1f, 1f, 1f);
        var clear = new Color(1f, 1f, 1f, 0f);

        for (int i = 0; i < steps; i++)
        {
            SampleBand(floorNumber, steps, i, out BandSlice s0);
            SampleBand(floorNumber, steps, i + 1, out BandSlice s1);

            // 帯の外面の中心線。ここが一番明るい。
            Vector3 m0 = (s0.OuterTop + s0.OuterBottom) * 0.5f;
            Vector3 m1 = (s1.OuterTop + s1.OuterBottom) * 0.5f;

            // 岩と同一面だと z ファイトで縞が出る。外へわずかに浮かせる。
            Vector3 n0 = (s0.OuterTop - s0.InnerTop).normalized;
            Vector3 n1 = (s1.OuterTop - s1.InnerTop).normalized;
            float lift = 0.05f + _settings.bandDepth * 0.06f;
            Vector3 a0 = m0 + n0 * lift;
            Vector3 a1 = m1 + n1 * lift;

            // 滲みの幅は帯の太さに追従させる。細く消えかけた所は暈も小さい。
            float h0 = (s0.OuterTop.y - s0.OuterBottom.y) * 0.5f * _settings.bandGlowSpread;
            float h1 = (s1.OuterTop.y - s1.OuterBottom.y) * 0.5f * _settings.bandGlowSpread;

            Vector3 up0 = Vector3.up * h0;
            Vector3 up1 = Vector3.up * h1;

            // 下half：端（透明）→ 中心（不透明）
            AppendQuadShaded(vertices, colors, uvs, indices,
                a0 - up0, a1 - up1, a1, a0,
                clear, clear, solid, solid);

            // 上half：中心（不透明）→ 端（透明）
            AppendQuadShaded(vertices, colors, uvs, indices,
                a0, a1, a1 + up1, a0 + up0,
                solid, solid, clear, clear);
        }

        var mesh = new Mesh { name = $"AscentBandGlow_{floorNumber}" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    TextMeshPro BuildFloorLabel(int floorNumber, bool isDestination, out Transform labelRoot)
    {
        // Resources のテンプレートを使う。ここに日本語フォントが刺さっている。
        // 素の TextMeshPro を組むと TMP 既定の LiberationSans になり、
        // 「第」「層」が豆腐や化けた字で出る（数字だけは読める）。
        TextMeshPro label = null;
        GameObject template = Resources.Load<GameObject>(LabelPrefabResource);
        if (template != null)
        {
            GameObject instance = UnityEngine.Object.Instantiate(template, _root.transform);
            instance.name = $"Label_{floorNumber}";
            label = instance.GetComponent<TextMeshPro>();
        }

        if (label == null)
        {
            Debug.LogWarning(
                $"[{nameof(DungeonLayerAscentStage3D)}] Resources/{LabelPrefabResource} が読めません。"
                + " 既定フォントで組むので日本語が化けます。");

            var go = new GameObject($"Label_{floorNumber}");
            go.transform.SetParent(_root.transform, false);
            label = go.AddComponent<TextMeshPro>();
        }

        // Transform を先に控えてはいけない。TextMeshPro は RectTransform を要求するので、
        // AddComponent の時点で元の Transform が差し替わり、控えた参照は破棄済みになる。
        // 見た目には「番号がどこにも出ない」という形で現れる（代入が黙って無視される）。
        labelRoot = label.rectTransform;

        // 10/16: 「Floor 5」ではなく数字だけにする。塔の段に並ぶ数字だけで層だと分かる。
        // 書体は数字用の装飾書体（Cinzel）。素のゴシックだと案内表示に見える
        label.text = floorNumber.ToString();
        if (UiTheme.FontNumeric != null)
            label.font = UiTheme.FontNumeric;
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = _settings.labelSize * (isDestination ? _settings.destinationLabelScale : 1f);
        label.color = _settings.labelColor;
        label.rectTransform.sizeDelta = new Vector2(20f, 5f);

        // 番号は光り輝くコアの手前に出る。縁取りが無いと白い光に埋もれて読めない。
        Material labelMaterial = label.fontMaterial;
        if (labelMaterial != null)
        {
            labelMaterial.EnableKeyword("OUTLINE_ON");
            labelMaterial.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0.09f, 0.01f, 0.13f, 1f));

            // 細い書体に太い縁を付けると、縁が字面を食い潰して黒い塊になる。
            // 縁は輪郭が分かる最小限にして、face 側を太らせて明るさを稼ぐ。
            labelMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.12f);
            labelMaterial.SetFloat(ShaderUtilities.ID_FaceDilate, 0.12f);
        }

        // TMP は自前の更新周期で文字を組む。演出は組み上がった同フレームに描き始めるので、
        // ここで確定させておかないと最初の何フレームか番号が出ない。
        label.ForceMeshUpdate(true, true);

        MeshRenderer renderer = label.GetComponent<MeshRenderer>();
        if (renderer != null)
        {
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        AttachBossPortrait(label, floorNumber);
        return label;
    }

    const string BossPortraitResource = "FloorTitle/BossPortrait_Majak";
    static Sprite s_bossPortrait;
    static Material s_portraitMaterial;

    /// <summary>
    /// 5 層の数字の横に、そこで待つ主（マジャーク）の顔を出す（10/16）。
    /// 上る演出のたびに「5 にはこいつがいる」と目に入るようにする。顔はまだマジャークしか無いので 5 層だけ。
    /// 数字と同じ親に付けるので、向き（常にカメラを向く）と位置は数字と一緒に動く。
    /// </summary>
    void AttachBossPortrait(TextMeshPro label, int floorNumber)
    {
        if (floorNumber != DungeonGen.DungeonBossFloorRule.Interval)
            return;
        if (s_bossPortrait == null)
            s_bossPortrait = Resources.Load<Sprite>(BossPortraitResource);
        if (s_bossPortrait == null)
            return;
        if (s_portraitMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
                s_portraitMaterial = new Material(shader) { name = "AscentBossPortrait" };
        }

        var go = new GameObject("BossPortrait");
        go.transform.SetParent(label.rectTransform, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = s_bossPortrait;
        if (s_portraitMaterial != null)
            sr.sharedMaterial = s_portraitMaterial;
        sr.shadowCastingMode = ShadowCastingMode.Off;
        sr.receiveShadows = false;

        // 数字の高さの 2 倍ほどの丸い顔を、数字の左（塔と反対側）に置く
        Bounds text = label.textBounds;
        float textHeight = Mathf.Max(1f, text.size.y);
        float size = textHeight * 2.1f;
        float spriteSize = Mathf.Max(0.01f, s_bossPortrait.bounds.size.y);
        go.transform.localScale = Vector3.one * (size / spriteSize);
        float x = text.min.x - size * 0.5f - textHeight * 0.35f;
        go.transform.localPosition = new Vector3(x, text.center.y, 0f);
        // TextMeshPro の面は -Z 側から読む。スプライトも同じ向きで表を見せる
        go.transform.localRotation = Quaternion.identity;
    }

    void BuildGround()
    {
        if (_settings.groundRadius <= 0.01f)
            return;

        Material source = LoadMaterial(TowerMaterialResource, "DIMAZE/LayerAscentUnlit");
        if (source == null)
            return;

        var material = new Material(source);

        // 地面は遠景そのものなので、距離フォグで消してしまうと縁が切れる。
        material.SetFloat(ShaderIds.FogEnd, 100000f);
        _owned.Add(material);

        Mesh mesh = BuildGroundDiscMesh(56, _settings.groundRadius);
        _owned.Add(mesh);

        var go = new GameObject("Ground");
        go.transform.SetParent(_root.transform, false);
        go.transform.localPosition = new Vector3(0f, LocalYForFloor(1) - 1.6f, 0f);
        _ground = go.transform;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;

        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    void BuildClouds()
    {
        if (_settings.cloudCount <= 0 && _settings.cloudBankCount <= 0)
            return;

        Material source = LoadMaterial(CloudMaterialResource, "DIMAZE/LayerAscentUnlit");
        if (source == null)
            return;

        var material = new Material(source);
        material.SetColor(ShaderIds.BaseColor, Lin(_settings.cloudColor));
        material.SetFloat(ShaderIds.FogEnd, 100000f);
        _owned.Add(material);

        Texture2D texture = BuildCloudTexture(192);
        _owned.Add(texture);
        material.SetTexture(ShaderIds.BaseMap, texture);

        Mesh quad = BuildQuadMesh();
        _owned.Add(quad);

        var rootGo = new GameObject("CloudSea");
        rootGo.transform.SetParent(_root.transform, false);
        rootGo.transform.localPosition = new Vector3(0f, LocalYForFloor(_settings.cloudFloor), 0f);
        _cloudRoot = rootGo.transform;

        // 見た目のばらつきは固定シードで作る。毎回同じ雲のほうが、
        // 続けて出撃したときに「同じ世界の同じ高さ」に見える。
        var random = new System.Random(20240905);

        for (int i = 0; i < _settings.cloudCount; i++)
        {
            float angle = (float)random.NextDouble() * Mathf.PI * 2f;

            // 中心に寄せすぎると塔に刺さる。sqrt で外周寄りに分布させる。
            float radius = Mathf.Lerp(
                _settings.bodyRadius * 2f,
                _settings.cloudFieldRadius,
                Mathf.Sqrt((float)random.NextDouble()));

            var go = new GameObject($"Cloud_{i}");
            go.transform.SetParent(_cloudRoot, false);
            go.transform.localPosition = new Vector3(
                Mathf.Cos(angle) * radius,
                ((float)random.NextDouble() - 0.5f) * _settings.floorHeight * 2f,
                Mathf.Sin(angle) * radius);

            // ほぼ水平に寝かせる。少し傾けておくと、同じ高さから見ても厚みが出る。
            go.transform.localRotation = Quaternion.Euler(
                90f + ((float)random.NextDouble() - 0.5f) * 34f,
                (float)random.NextDouble() * 360f,
                0f);

            float scale = Mathf.Lerp(42f, 108f, (float)random.NextDouble());
            go.transform.localScale = new Vector3(scale, scale * 0.62f, 1f);

            go.AddComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        BuildCloudBank(material, quad, random);
    }

    /// <summary>
    /// 遠景に立てる雲の壁。
    ///
    /// <para>
    /// 水平に寝かせた板だけで雲海を作ると、同じ高さから見たとき板が真横＝厚みゼロになって
    /// 何も見えない。上昇中はカメラがずっと雲の高さ付近を通るので、それでは
    /// 「雲を抜けた」瞬間しか雲が存在しないことになる。
    /// 遠くに立てた板なら常に見えていて、近づいて抜けるという筋が通る。
    /// </para>
    /// </summary>
    void BuildCloudBank(Material material, Mesh quad, System.Random random)
    {
        if (_settings.cloudBankCount <= 0 || _cloudRoot == null)
            return;

        for (int i = 0; i < _settings.cloudBankCount; i++)
        {
            // 全周に散らす。等間隔だと回り込んだときに周期が見えるので少しずらす。
            float angle = (i + (float)random.NextDouble() * 0.7f) / _settings.cloudBankCount * Mathf.PI * 2f;
            float radius = _settings.cloudBankRadius * Mathf.Lerp(0.8f, 1.25f, (float)random.NextDouble());

            var go = new GameObject($"CloudBank_{i}");
            go.transform.SetParent(_cloudRoot, false);
            go.transform.localPosition = new Vector3(
                Mathf.Cos(angle) * radius,
                ((float)random.NextDouble() - 0.3f) * _settings.floorHeight * 1.6f,
                Mathf.Sin(angle) * radius);

            // 中心（＝塔）を向かせる。回り込んでも常に正面を見せる。
            go.transform.localRotation = Quaternion.LookRotation(-go.transform.localPosition.normalized, Vector3.up);

            float width = Mathf.Lerp(135f, 255f, (float)random.NextDouble());
            go.transform.localScale = new Vector3(width, width * Mathf.Lerp(0.16f, 0.3f, (float)random.NextDouble()), 1f);

            go.AddComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    /// <summary>
    /// 上空に開いた渦。塔が向かっている先で、絵の中の「上」を指し示す役をする。
    /// 決まった高度に置いてあるので、深い層への出撃ほど近くに見える。
    /// </summary>
    void BuildVortex()
    {
        if (_settings.vortexFloor <= 0.01f)
            return;

        Material glowSource = LoadMaterial(GlowMaterialResource, "DIMAZE/LayerAscentUnlit");
        Material darkSource = LoadMaterial(CloudMaterialResource, "DIMAZE/LayerAscentUnlit");
        if (glowSource == null || darkSource == null)
            return;

        var go = new GameObject("Vortex");
        go.transform.SetParent(_root.transform, false);
        go.transform.localPosition = new Vector3(0f, LocalYForFloor(_settings.vortexFloor), 0f);
        _vortex = go.transform;

        // --- 穴（暗い円盤）---
        var coreMaterial = new Material(darkSource);
        coreMaterial.SetColor(ShaderIds.BaseColor, Lin(_settings.vortexCoreColor));
        coreMaterial.SetFloat(ShaderIds.FogEnd, 100000f);
        _owned.Add(coreMaterial);

        Mesh disc = BuildFlatDiscMesh(40, _settings.vortexRadius, Color.white);
        _owned.Add(disc);

        var discGo = new GameObject("Hole");
        discGo.transform.SetParent(go.transform, false);
        discGo.AddComponent<MeshFilter>().sharedMesh = disc;
        MeshRenderer discRenderer = discGo.AddComponent<MeshRenderer>();
        discRenderer.sharedMaterial = coreMaterial;
        discRenderer.shadowCastingMode = ShadowCastingMode.Off;
        discRenderer.receiveShadows = false;

        // --- 縁の光（内が明るく外へ消える輪）---
        var rimMaterial = new Material(glowSource);
        rimMaterial.SetColor(ShaderIds.BaseColor, Lin(_settings.vortexRimColor));
        rimMaterial.SetFloat(ShaderIds.FogEnd, 100000f);
        _owned.Add(rimMaterial);

        Mesh rim = BuildRingMesh(48, _settings.vortexRadius * 0.94f, _settings.vortexRadius * 1.5f);
        _owned.Add(rim);

        var rimGo = new GameObject("Rim");
        rimGo.transform.SetParent(go.transform, false);
        rimGo.transform.localPosition = new Vector3(0f, -0.2f, 0f);
        rimGo.AddComponent<MeshFilter>().sharedMesh = rim;
        MeshRenderer rimRenderer = rimGo.AddComponent<MeshRenderer>();
        rimRenderer.sharedMaterial = rimMaterial;
        rimRenderer.shadowCastingMode = ShadowCastingMode.Off;
        rimRenderer.receiveShadows = false;
    }

    void BuildDust()
    {
        if (_settings.dustCount <= 0)
            return;

        Material source = LoadMaterial(GlowMaterialResource, "DIMAZE/LayerAscentUnlit");
        if (source == null)
            return;

        var material = new Material(source);
        material.SetColor(ShaderIds.BaseColor, Lin(_settings.dustColor));
        material.SetTexture(ShaderIds.BaseMap, GlowTexture);
        material.SetFloat(ShaderIds.FogEnd, 100000f);
        _owned.Add(material);

        var go = new GameObject("Dust");
        go.transform.SetParent(_root.transform, false);

        _dust = new DustParticle[_settings.dustCount];
        var random = new System.Random(777);

        for (int i = 0; i < _dust.Length; i++)
        {
            float angle = (float)random.NextDouble() * Mathf.PI * 2f;
            float radius = Mathf.Lerp(2f, _settings.dustRadius, Mathf.Sqrt((float)random.NextDouble()));

            _dust[i] = new DustParticle
            {
                LocalPosition = new Vector3(
                    Mathf.Cos(angle) * radius,
                    ((float)random.NextDouble() - 0.5f) * _settings.dustHeight,
                    Mathf.Sin(angle) * radius),
                Size = _settings.dustSize * Mathf.Lerp(0.6f, 1.8f, (float)random.NextDouble()),

                // 近い粒ほど速く流れる。これが無いと塵が一枚の板に見える。
                Parallax = Mathf.Lerp(0.75f, 1.5f, (float)random.NextDouble()),
            };
        }

        _dustMesh = new Mesh { name = "AscentDust", indexFormat = IndexFormat.UInt32 };
        _dustMesh.MarkDynamic();
        _owned.Add(_dustMesh);

        _dustVertices = new Vector3[_dust.Length * 4];
        var uvs = new Vector2[_dust.Length * 4];
        var colors = new Color[_dust.Length * 4];
        var indices = new int[_dust.Length * 6];

        for (int i = 0; i < _dust.Length; i++)
        {
            int v = i * 4;
            uvs[v + 0] = new Vector2(0f, 0f);
            uvs[v + 1] = new Vector2(1f, 0f);
            uvs[v + 2] = new Vector2(1f, 1f);
            uvs[v + 3] = new Vector2(0f, 1f);

            for (int k = 0; k < 4; k++)
                colors[v + k] = Color.white;

            int t = i * 6;
            indices[t + 0] = v + 0;
            indices[t + 1] = v + 2;
            indices[t + 2] = v + 1;
            indices[t + 3] = v + 0;
            indices[t + 4] = v + 3;
            indices[t + 5] = v + 2;
        }

        _dustMesh.vertices = _dustVertices;
        _dustMesh.uv = uvs;
        _dustMesh.colors = colors;
        _dustMesh.triangles = indices;
        _dustMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);

        go.AddComponent<MeshFilter>().sharedMesh = _dustMesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    /// <summary>演出を畳むときに使う、カメラ直前の全画面幕。</summary>
    void BuildCover()
    {
        Material source = LoadMaterial(CloudMaterialResource, "DIMAZE/LayerAscentUnlit");
        if (source == null || _camera == null)
            return;

        _coverMaterial = new Material(source);
        _coverMaterial.SetColor(ShaderIds.BaseColor, new Color(0f, 0f, 0f, 0f));
        _coverMaterial.SetFloat(ShaderIds.FogEnd, 100000f);
        _coverMaterial.renderQueue = 4000;
        _owned.Add(_coverMaterial);

        Mesh quad = BuildQuadMesh();
        _owned.Add(quad);

        var go = new GameObject("Cover");
        go.transform.SetParent(_camera.transform, false);

        // near clip の少し先に、画角いっぱいの大きさで置く。
        float distance = _camera.nearClipPlane * 3f;
        float height = 2f * distance * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        go.transform.localPosition = new Vector3(0f, 0f, distance);
        go.transform.localScale = new Vector3(height * Mathf.Max(1f, _camera.aspect) * 1.3f, height * 1.3f, 1f);

        go.AddComponent<MeshFilter>().sharedMesh = quad;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _coverMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        _cover = go.transform;
        go.SetActive(false);
    }

    // ---------------------------------------------------------------- 毎フレーム

    float? _azimuthOverrideDegrees;
    float _cameraRadiusScale = 1f;

    /// <summary>
    /// 高度とは別に、カメラの方位（度）と塔からの距離の倍率を指定して合わせる。
    /// 通常の上昇演出は方位を高度に結び付けて螺旋を描くが、タイトル背景のように
    /// 「ゆっくり昇りながら一定の速さで周回する」画にしたいときはこちらを使う。
    /// </summary>
    public void SetView(float floorNumber, float azimuthDegrees, float cameraRadiusScale = 1f)
    {
        _azimuthOverrideDegrees = azimuthDegrees;
        _cameraRadiusScale = Mathf.Max(0.05f, cameraRadiusScale);
        SetAltitude(floorNumber);
    }

    /// <summary>高度（小数の階層番号）を渡してカメラ・空・塵をそこへ合わせる。</summary>
    public void SetAltitude(float floorNumber)
    {
        if (_root == null)
            return;

        float previous = _altitudeFloor;
        _altitudeFloor = floorNumber;

        UpdateCamera(floorNumber);
        UpdateSky(floorNumber);
        if (_kitTower != null && _camera != null)
        {
            Vector3 rel = _camera.transform.position - _root.transform.position;
            _kitTower.KeyDirectionOverride = OutsideSunDirection();
            _kitTower.Tick(floorNumber, Mathf.Atan2(rel.z, rel.x));
        }
        UpdateLabels();
        UpdateVortex();
        UpdateGroundFollow(floorNumber);

        // 周期ぶん巻き戻したときは、塵にとっては動いていないのと同じ。
        float delta = floorNumber - previous;
        if (ShapePeriod > 0 && Mathf.Abs(delta) > ShapePeriod * 0.5f)
            delta -= Mathf.Round(delta / ShapePeriod) * ShapePeriod;
        UpdateDust(delta);
    }

    /// <summary>地面と雲海をカメラの高さに付いてこさせる（groundFollowsCamera）。</summary>
    void UpdateGroundFollow(float floorNumber)
    {
        if (!_settings.groundFollowsCamera)
            return;

        // 組み上げた直後の高さを本来の高さとして控える。
        if (float.IsNaN(_cloudBaseY))
        {
            _cloudBaseY = _cloudRoot != null ? _cloudRoot.localPosition.y : 0f;
            _groundBaseY = _ground != null ? _ground.localPosition.y : 0f;
        }

        float offset = LocalYForFloor(floorNumber) - LocalYForFloor(_settings.groundFollowAnchorFloor);
        if (_cloudRoot != null)
            _cloudRoot.localPosition = new Vector3(_cloudRoot.localPosition.x, _cloudBaseY + offset, _cloudRoot.localPosition.z);
        if (_ground != null)
            _ground.localPosition = new Vector3(_ground.localPosition.x, _groundBaseY + offset, _ground.localPosition.z);
    }

    void UpdateCamera(float floorNumber)
    {
        if (_camera == null)
            return;

        float azimuth = (_azimuthOverrideDegrees
                         ?? _settings.startAzimuthDegrees + _settings.spiralDegreesPerFloor * (floorNumber - _originFloor))
                        * Mathf.Deg2Rad;
        float radius = _settings.cameraRadius * _cameraRadiusScale;

        // 狙っている層を画面の「真ん中」に置く。
        //
        // 以前はカメラの高さをそのまま層の中心に合わせ、注視点だけを上へずらしていた。
        // これだと狙っている層は常に画面中央より下 ── 半画角 21°に対して 7°ぶん、
        // つまり画面の下から 1/6 あたり ── に落ちる。上の空きばかりが広く、
        // 「これからどの層へ着くのか」が読み取れない画になっていた。
        //
        // 直し方は逆で、注視点を層の中心に固定し、カメラのほうを下げる。
        // 見上げる角度（＝上昇感）は cameraLookUpBias で今までどおり付くのに、
        // 層は必ず画面中央に居座る。
        float focusY = FocusYForFloor(floorNumber) + _settings.focusHeightBias;

        Vector3 local = new(
            Mathf.Cos(azimuth) * radius,
            focusY - _settings.cameraLookUpBias,
            Mathf.Sin(azimuth) * radius);

        Vector3 world = _root.transform.position + local;
        Vector3 lookTarget = _root.transform.position + new Vector3(0f, focusY, 0f);

        if (_kitTower != null && _settings.kitCameraDynamic)
        {
            ApplyDynamicCamera(floorNumber, azimuth, radius, focusY, out world, out Quaternion rot);
            _camera.transform.SetPositionAndRotation(world, rot);
            if (_skyDome != null)
                _skyDome.position = world;
            return;
        }

        _camera.transform.SetPositionAndRotation(world, Quaternion.LookRotation(lookTarget - world, Vector3.up));

        if (_skyDome != null)
            _skyDome.position = world;
    }

    // ---------------------------------------------------------------- 動きのあるカメラ（石の塔）

    float _camSpeed01;
    float _camLastAltitude = float.NaN;
    float _camLastTime;
    float _camTrauma;
    float _camFovPunch;
    float _camHoldSeconds;
    float _camArrive01;

    /// <summary>
    /// 石の塔のときのカメラ。速さに合わせて画角・距離・傾き・揺れを変える。
    ///
    /// <para>
    /// 速さは画角の広がり（＝周辺が流れる）、寄り（＝庇や浮いた石が手前を横切る視差）、
    /// わずかなロール（＝旋回の遠心）、手持ちの揺れで出す。どれも速さが 0 なら消えるので、
    /// 溜めと着地は静かな画になり、緩急が倍に見える。
    /// </para>
    /// <para>
    /// 着いたら低い位置から見上げ（到達層を大きく見せる）、点火の瞬間に画角を一瞬締めて小さく揺らす。
    /// そのあとは止まらずにゆっくり寄り続ける（止めると静止画に見える）。
    /// 一つ上がボス層なら、注視点を少し上げて画面の上 1/3 にボス層を覗かせる。
    /// </para>
    /// </summary>
    void ApplyDynamicCamera(float floorNumber, float azimuth, float radius, float focusY, out Vector3 world, out Quaternion rotation)
    {
        float now = Time.unscaledTime;
        float dt = float.IsNaN(_camLastAltitude) ? 0f : Mathf.Clamp(now - _camLastTime, 0f, 0.1f);
        float speed = dt > 0.0001f ? Mathf.Abs(floorNumber - _camLastAltitude) / dt : 0f;
        _camLastAltitude = floorNumber;
        _camLastTime = now;

        float targetSpeed01 = Mathf.Clamp01(speed / Mathf.Max(0.1f, _settings.kitCamFullSpeed));
        // 上がるときは素早く、落ちるときはゆっくり追う（減速の余韻を画に残す）。
        float rate = targetSpeed01 > _camSpeed01 ? 7f : 3.2f;
        _camSpeed01 = Mathf.Lerp(_camSpeed01, targetSpeed01, 1f - Mathf.Exp(-rate * dt));
        float s = _camSpeed01;

        // 到達の度合い（到達層の手前 0.6 層から 1 へ）。着地の構図へ寄せるのに使う。
        float arriveTarget = Mathf.Clamp01(Mathf.InverseLerp(_destinationFloor - 0.6f, _destinationFloor, floorNumber)) * (1f - s);
        _camArrive01 = Mathf.Lerp(_camArrive01, arriveTarget, 1f - Mathf.Exp(-4f * dt));
        float a = _camArrive01;

        if (a > 0.6f && s < 0.08f)
            _camHoldSeconds += dt;

        // 揺れの残りと画角の締めを減衰させる。
        _camTrauma = Mathf.Max(0f, _camTrauma - dt * 1.6f);
        _camFovPunch = Mathf.Lerp(_camFovPunch, 0f, 1f - Mathf.Exp(-5f * dt));

        float h = _settings.floorHeight;
        bool bossAbove = DungeonGen.DungeonBossFloorRule.IsBossFloorNumber(WrapFloor(_destinationFloor + 1));

        float r = radius * (1f - _settings.kitCamSpeedPull * s);
        r *= 1f - Mathf.Min(0.25f, _settings.kitCamHoldPushIn * _camHoldSeconds);

        float lookAhead = _settings.kitCamLookAheadFloors * h * s;
        float bossPeek = bossAbove ? _settings.kitCamBossPeekFloors * h * a : 0f;
        float aimY = focusY + lookAhead + bossPeek;

        float camY = focusY - _settings.cameraLookUpBias - _settings.kitCamArriveLowExtra * a;
        // 広場より下へ潜ると地面を裏から見ることになり、塔が宙に浮いて見える。
        camY = Mathf.Max(camY, _kitTower.GroundLocalY + _settings.kitCamMinAboveGround);

        world = _root.transform.position + new Vector3(Mathf.Cos(azimuth) * r, camY, Mathf.Sin(azimuth) * r);
        Vector3 aim = _root.transform.position + new Vector3(0f, aimY, 0f);

        // 手持ちの揺れ。速さのぶんは細かく、点火のぶんは大きく。
        float shake = _settings.kitCamShake * (0.35f * s + _camTrauma * _camTrauma);
        Vector3 noise = new(
            Mathf.PerlinNoise(now * 3.1f, 0.13f) - 0.5f,
            Mathf.PerlinNoise(0.71f, now * 2.7f) - 0.5f,
            Mathf.PerlinNoise(now * 2.3f, 0.47f) - 0.5f);
        world += noise * (2f * shake);

        float roll = _settings.kitCamRollDegrees * s
                     + (Mathf.PerlinNoise(now * 1.9f, 0.9f) - 0.5f) * 2f * _camTrauma * _camTrauma * 1.5f;
        rotation = Quaternion.LookRotation(aim - world, Vector3.up) * Quaternion.Euler(0f, 0f, roll);

        _camera.fieldOfView = _settings.fieldOfView + _settings.kitCamSpeedFov * s - 2f * a + _camFovPunch;
    }

    /// <summary>点火の瞬間のカメラの反応（画角を締めて小さく揺らす）。</summary>
    void KickCameraForIgnition()
    {
        _camTrauma = Mathf.Max(_camTrauma, _settings.kitCamIgniteTrauma);
        _camFovPunch = _settings.kitCamIgniteFovPunch;
    }

    void UpdateSky(float floorNumber)
    {
        float t = _settings.skyFixedAltitude >= 0f
            ? Mathf.Clamp01(_settings.skyFixedAltitude)
            : Mathf.Clamp01(Mathf.InverseLerp(1f, Mathf.Max(2f, _settings.skyTopFloor), floorNumber));

        if (_settings.skyOverrideMaterial != null)
        {
            UpdateOverrideSky(t);
            return;
        }

        Color ground = Color.Lerp(_settings.lowGroundColor, _settings.highGroundColor, t);
        Color horizon = Color.Lerp(_settings.lowHorizonColor, _settings.highHorizonColor, t);
        Color zenith = Color.Lerp(_settings.lowZenithColor, _settings.highZenithColor, t);

        if (_skyMaterial != null)
        {
            _skyMaterial.SetColor(ShaderIds.GroundColor, Lin(ground));
            _skyMaterial.SetColor(ShaderIds.HorizonColor, Lin(horizon));
            _skyMaterial.SetColor(ShaderIds.ZenithColor, Lin(zenith));
        }

        if (_camera != null)
            _camera.backgroundColor = zenith;

        // 塔が溶けていく先の色を空と揃える。ここがずれると塔だけ切り抜きに見える。
        Color fog = Color.Lerp(horizon, zenith, 0.4f);
        for (int i = 0; i < _floors.Count; i++)
        {
            Material rock = _floors[i].RockMaterial;
            if (rock == null)
                continue;

            rock.SetColor(ShaderIds.FogColor, Lin(fog));
            rock.SetFloat(ShaderIds.FogStart, _settings.fogStart);
            rock.SetFloat(ShaderIds.FogEnd, _settings.fogEnd);
        }
    }

    /// <summary>差し替えた空（外の景色）に高度を渡し、塔の霧をその水平線の色に揃える。</summary>
    void UpdateOverrideSky(float t)
    {
        if (_skyMaterial != null)
        {
            // 石の塔では裂け目（WallCrackOutsideView）と同じ決まりで高さを決める。
            // 3 層の裂け目から見えた空と、3 層へ昇る途中の空が同じになる。
            float altitude = _kit != null && _settings.kitUseOutsideSky
                ? Mathf.Clamp01((_altitudeFloor - 1f) / Mathf.Max(1, _settings.kitOutsideSkyTopDepth))
                : t * _settings.skyOverrideMaxAltitude;
            _skyMaterial.SetFloat(SkyOverrideIds.Altitude, altitude);
        }

        Color fog = _settings.skyOverrideFogColor;
        if (_camera != null)
            _camera.backgroundColor = fog;

        for (int i = 0; i < _floors.Count; i++)
        {
            Material rock = _floors[i].RockMaterial;
            if (rock == null)
                continue;

            rock.SetColor(ShaderIds.FogColor, Lin(fog));
            rock.SetFloat(ShaderIds.FogStart, _settings.fogStart);
            rock.SetFloat(ShaderIds.FogEnd, _settings.fogEnd);
        }
    }

    static class SkyOverrideIds
    {
        public static readonly int Altitude = Shader.PropertyToID("_Altitude");
        public static readonly int EdgeHaze = Shader.PropertyToID("_EdgeHaze");
        public static readonly int Exposure = Shader.PropertyToID("_Exposure");
        public static readonly int SunAzimuth = Shader.PropertyToID("_SunAzimuth");
        public static readonly int SunElevation = Shader.PropertyToID("_SunElevation");
    }

    void UpdateLabels()
    {
        if (_camera == null)
            return;

        Vector3 axis = _root.transform.position;
        Vector3 camPos = _camera.transform.position;

        Vector3 toCamera = camPos - axis;
        toCamera.y = 0f;
        if (toCamera.sqrMagnitude < 1e-4f)
            toCamera = Vector3.forward;
        toCamera.Normalize();

        // 番号は塔の「真横」に並べる。カメラ方向へ寄せると塔の手前に重なって読めず、
        // 方位で回すと奥行きが変わって層ごとに大きさがばらつく。
        // カメラから見て左右にずらすだけなら、どの高度でも同じ大きさで同じ位置に並ぶ。
        Vector3 sideDir = Vector3.Cross(Vector3.up, toCamera).normalized;

        for (int i = 0; i < _floors.Count; i++)
        {
            FloorVisual floor = _floors[i];
            if (floor.LabelRoot == null)
                continue;

            Vector3 pos = axis + sideDir * _settings.labelSideOffset;
            // 石の塔では番号を塔の手前の面と同じ奥行きに出す。軸の奥行きのままだと、
            // 見上げたときに手前の壁との視差で番号が一段下の層に付いて見える。
            if (_kitTower != null)
                pos += toCamera * _kitTower.Radius;
            // カメラの注視点と同じ高さに置く。到達層の番号がそのまま画面中央に来る。
            pos.y = axis.y + FocusYForFloor(floor.FloorNumber);
            floor.LabelRoot.position = pos;

            // 常にカメラを向ける。螺旋で回り込むので、固定の向きでは半分の時間読めない。
            floor.LabelRoot.rotation = Quaternion.LookRotation(pos - camPos, Vector3.up);

            if (floor.IsDestination && floor.Label != null)
            {
                // 到達層だけ息をさせる。どこへ着いたのかを目が拾いやすくなる。
                float pulse = 0.86f + 0.14f * Mathf.Sin(Time.unscaledTime * 6.2f);
                Color c = _settings.labelColor;
                floor.Label.color = new Color(c.r, c.g, c.b, c.a * pulse);
            }
        }
    }

    void UpdateVortex()
    {
        if (_vortex == null)
            return;

        // ゆっくり回す。止まっていると天井に貼った絵に見える。
        _vortex.localRotation = Quaternion.Euler(0f, Time.unscaledTime * 4f, 0f);
    }

    void UpdateDust(float floorDelta)
    {
        if (_dust == null || _dustMesh == null || _camera == null)
            return;

        Vector3 camPos = _camera.transform.position;
        Vector3 right = _camera.transform.right;
        Vector3 up = _camera.transform.up;

        // 上昇したぶんだけ塵は下へ流れる。上がっていない間は止まって見えるのが正しい。
        float rise = floorDelta * _settings.floorHeight;
        float halfHeight = _settings.dustHeight * 0.5f;

        for (int i = 0; i < _dust.Length; i++)
        {
            DustParticle p = _dust[i];

            p.LocalPosition.y -= rise * p.Parallax;

            // 筒から出たら反対側へ巻き戻す。粒は使い回す。
            if (p.LocalPosition.y < -halfHeight)
                p.LocalPosition.y += _settings.dustHeight;
            else if (p.LocalPosition.y > halfHeight)
                p.LocalPosition.y -= _settings.dustHeight;

            _dust[i] = p;

            Vector3 center = camPos + p.LocalPosition;
            Vector3 rx = right * p.Size;

            // 上昇中は縦に伸ばして線にする。止まっているときは点のまま。
            float stretch = 1f + Mathf.Min(9f, Mathf.Abs(rise) * p.Parallax * 5f);
            Vector3 ry = up * (p.Size * stretch);

            int v = i * 4;
            _dustVertices[v + 0] = center - rx - ry;
            _dustVertices[v + 1] = center + rx - ry;
            _dustVertices[v + 2] = center + rx + ry;
            _dustVertices[v + 3] = center - rx + ry;
        }

        _dustMesh.vertices = _dustVertices;
        _dustMesh.bounds = new Bounds(camPos, Vector3.one * 400f);
    }

    /// <summary>畳むときの全画面幕。0 で透明、1 で塗り潰し。</summary>
    public void SetCoverAlpha(float alpha, Color color)
    {
        if (_coverMaterial == null)
            return;

        _coverMaterial.SetColor(ShaderIds.BaseColor, new Color(color.r, color.g, color.b, Mathf.Clamp01(alpha)).linear);
        if (_cover != null)
        {
            bool show = alpha > 0.001f;
            _cover.gameObject.SetActive(show);
            if (show)
                FitCoverToCamera();
        }
    }

    /// <summary>
    /// 幕を今の画角と画面比で画面いっぱいに合わせ直す。組み上げた時点の値だけで決めると、
    /// 後から画角を広げたとき（タイトルの開始演出など）や画面比が違うときに四角い縁が見える。
    /// </summary>
    void FitCoverToCamera()
    {
        if (_cover == null || _camera == null)
            return;

        float distance = _cover.localPosition.z;
        float height = 2f * distance * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float aspect = Mathf.Max(1f, _camera.aspect, (float)Screen.width / Mathf.Max(1, Screen.height));
        _cover.localScale = new Vector3(height * aspect * 1.3f, height * 1.3f, 1f);
    }

    // ---------------------------------------------------------------- 塔のかたち

    float LocalYForFloor(float floorNumber) => (floorNumber - _originFloor) * _settings.floorHeight;

    /// <summary>
    /// その層の「顔」の高さ。カメラの注視点も階層番号もここに揃える。
    /// 層は帯ひと巻きぶんの高さを持つので、中心を代表点に取る。
    /// </summary>
    float FocusYForFloor(float floorNumber) => LocalYForFloor(floorNumber) + _settings.floorHeight * 0.5f;

    /// <summary>塔の半径。上へ行くほど細り、根元だけ張り出し、高さごとに膨らむ。</summary>
    float RadiusAtFloor(float floorNumber)
    {
        float taper = ShapePeriod > 0
            ? 1f
            : Mathf.Lerp(1f, _settings.taperMinScale,
                Mathf.Clamp01((floorNumber - 1f) / Mathf.Max(1f, _settings.taperOverFloors)));

        // 根元の張り出し。1〜3層のあたりだけ効く。
        float flare = Mathf.Lerp(_settings.baseFlareScale, 1f, Mathf.Clamp01((floorNumber - 1f) / 3f));

        // 高さ方向の膨らみ。太い層と細い層が交互に来ることで、
        // 視界の中で「同じ断面が続いている」感じが消える。先細りだけでは足りない。
        float bulge = 1f + (ShapeNoise(floorNumber, 0.37f, 11.3f) - 0.5f) * 2f * _settings.bulge;

        return _settings.bodyRadius * taper * flare * bulge;
    }

    /// <summary>
    /// その高さでの塔の芯の位置。
    ///
    /// <para>
    /// 真っ直ぐな軸に岩を巻き付けると、表面をどれだけ荒らしても「筒」に見える。
    /// 人が塔を塔として読むのは主に<b>輪郭</b>で、輪郭が上下で平行なら円柱と判断される。
    /// 芯そのものをゆっくり蛇行させると、輪郭が左右で非対称になって初めて岩塊になる。
    /// </para>
    /// </summary>
    Vector3 AxisOffsetAtFloor(float floorNumber)
    {
        if (_settings.axisSway <= 0.001f)
            return Vector3.zero;

        return new Vector3(
            (ShapeNoise(floorNumber, 0.19f, 3.1f) - 0.5f) * 2f * _settings.axisSway,
            0f,
            (ShapeNoise(floorNumber, 0.23f, 8.7f) - 0.5f) * 2f * _settings.axisSway);
    }

    // ---------------------------------------------------------------- 繰り返し

    int ShapePeriod => _settings.shapePeriodFloors;

    /// <summary>形を決める乱数に使う階層番号。周期があれば 1..周期 に畳む。</summary>
    int WrapFloor(int floorNumber)
    {
        int period = ShapePeriod;
        if (period <= 0)
            return floorNumber;
        return ((floorNumber - 1) % period + period) % period + 1;
    }

    /// <summary>輪の通し番号を周期で畳む。層 1 の一番下の輪と層「周期+1」の一番下の輪が同じ番号になる。</summary>
    int WrapRing(int ringIndex, int rings)
    {
        int period = ShapePeriod;
        if (period <= 0)
            return ringIndex;
        int span = period * rings;
        return ((ringIndex - rings) % span + span) % span + rings;
    }

    /// <summary>
    /// 高さ方向のなめらかなノイズ。周期があれば円周上をサンプルして、周期ちょうどで元に戻す
    /// （局所的な細かさは周期なしのときと同じになるよう半径を合わせる）。
    /// </summary>
    float ShapeNoise(float floorPosition, float frequency, float seed)
    {
        int period = ShapePeriod;
        if (period <= 0)
            return Mathf.PerlinNoise(floorPosition * frequency, seed);

        float angle = (floorPosition - 1f) / period * Mathf.PI * 2f;
        float radius = frequency * period / (Mathf.PI * 2f);
        return Mathf.PerlinNoise(Mathf.Cos(angle) * radius + seed, Mathf.Sin(angle) * radius + seed * 1.7f);
    }

    /// <summary>角度で 1 周する滑らかなノイズ。円周上をサンプルするので継ぎ目が出ない。</summary>
    static float PeriodicNoise(float angle, float scale, float seed)
    {
        return Mathf.PerlinNoise(
            Mathf.Cos(angle) * scale + seed,
            Mathf.Sin(angle) * scale + seed * 1.7f);
    }

    /// <summary>
    /// 黒い岩の柱。塔の本体はこれで、ピンクの帯はこの<b>外側に巻き付く</b>。
    ///
    /// <para>
    /// 柱は層で切れていない。上下の層と輪を共有して一本に繋がる。
    /// 層を刻んでいるのは巻き付いた帯のほうで、柱はただの岩塊。
    /// ここも段々に割ると柱と帯の両方が層を主張して、画が何を数えているのか分からなくなる。
    /// </para>
    /// </summary>
    Mesh BuildRockColumnMesh(int floorNumber, bool isBoss)
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();

        Color rock = isBoss ? _settings.bossRockColor : _settings.rockColor;
        Color rockTop = isBoss ? _settings.bossRockTopColor : _settings.rockTopColor;
        Color band = isBoss ? _settings.bossBandColor : _settings.bandColor;

        int steps = Mathf.Max(8, _settings.angularSteps);
        int rings = Mathf.Max(1, _settings.ringsPerFloor);
        float twoPi = Mathf.PI * 2f;

        for (int r = 0; r < rings; r++)
        {
            // 輪は層をまたいで通し番号にする。こうすると層 n の一番上の輪と
            // 層 n+1 の一番下の輪が同じ乱数を引き、継ぎ目が消えて一本の柱になる。
            int ringLow = floorNumber * rings + r;
            int ringHigh = ringLow + 1;

            for (int i = 0; i < steps; i++)
            {
                SampleColumn(ringLow, rings, steps, i, out Vector3 a0, out Vector3 n0);
                SampleColumn(ringLow, rings, steps, i + 1, out Vector3 a1, out Vector3 n1);
                SampleColumn(ringHigh, rings, steps, i, out Vector3 b0, out Vector3 _);
                SampleColumn(ringHigh, rings, steps, i + 1, out Vector3 b1, out Vector3 _);

                float shade0 = BakedShade(n0);
                float shade1 = BakedShade(n1);

                int mottleRing = WrapRing(ringLow, rings);
                float mottle0 = 1f + (Hash01(mottleRing, i, 91) - 0.5f) * 2f * _settings.mottle;
                float mottle1 = 1f + (Hash01(mottleRing, i + 1, 91) - 0.5f) * 2f * _settings.mottle;

                float angle0 = (float)i / steps * twoPi;
                float angle1 = (float)(i + 1) / steps * twoPi;

                // 帯に近い岩はピンクを拾う。これが無いと、岩と帯が
                // ただ重ねただけの二枚の絵に見える。
                Color lowA = TintByBand(Scale(rock, shade0 * mottle0), band, angle0, a0.y);
                Color lowB = TintByBand(Scale(rock, shade1 * mottle1), band, angle1, a1.y);
                Color highA = TintByBand(Scale(rockTop, shade0 * mottle0 * 0.75f), band, angle0, b0.y);
                Color highB = TintByBand(Scale(rockTop, shade1 * mottle1 * 0.75f), band, angle1, b1.y);

                AppendQuadShaded(vertices, colors, uvs, indices, a0, a1, b1, b0,
                    Lin(lowA), Lin(lowB), Lin(highB), Lin(highA));
            }
        }

        var mesh = new Mesh { name = $"AscentRockColumn_{floorNumber}" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// 柱の輪の一点。<paramref name="cornerIndex"/> は 0..steps で、
    /// steps のときは 0 と同じ乱数を引くので輪が閉じる。
    /// </summary>
    void SampleColumn(int ringIndex, int rings, int steps, int cornerIndex, out Vector3 position, out Vector3 normal)
    {
        int corner = ((cornerIndex % steps) + steps) % steps;
        float angle = (float)cornerIndex / steps * Mathf.PI * 2f;

        float floorPosition = (float)ringIndex / rings;
        float baseY = LocalYForFloor(floorPosition);

        // 輪の高さを角ごとにばらす。水平にきれいに揃った輪は「旋盤で挽いた筒」に見える。
        int hashRing = WrapRing(ringIndex, rings);
        float y = baseY + (Hash01(hashRing, corner, 11) - 0.5f) * 2f * _settings.edgeWobble;

        float jitter = Hash01(hashRing, corner, 37);

        // たまに大きく張り出す面を作って輪郭を崩す。等間隔で出すと規則が見える。
        float ledgeRoll = Hash01(hashRing, corner, 53);
        float ledge = ledgeRoll > 0.8f ? Mathf.Lerp(0.4f, 1.1f, (ledgeRoll - 0.8f) / 0.2f) : 0f;

        float radius = RadiusAtFloor(floorPosition)
                       * (1f + ((jitter - 0.5f) * 2f + ledge) * _settings.roughness);

        float cos = Mathf.Cos(angle);
        float sin = Mathf.Sin(angle);

        position = AxisOffsetAtFloor(floorPosition) + new Vector3(cos * radius, y, sin * radius);
        normal = new Vector3(cos, 0f, sin);
    }

    /// <summary>
    /// 柱に巻き付くピンクの帯。角度が 1 周するあいだにちょうど 1 層ぶん上がるので
    /// <b>ひと巻き＝ひと層</b>になる。層を数えているのはこの帯。
    ///
    /// <para>
    /// 内側は柱へ食い込ませてある（<see cref="Settings.bandSink"/>）。
    /// 表面に貼り付いているだけだと、巻き付いた紐ではなく描いた線に見える。
    /// </para>
    /// </summary>
    Mesh BuildSpiralBandMesh(int floorNumber)
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();

        int steps = Mathf.Max(8, _settings.bandSteps);
        bool isBoss = DungeonGen.DungeonBossFloorRule.IsBossFloorNumber(WrapFloor(floorNumber));

        // マテリアルが 1 超の明るさを持つので、頂点カラーは面どうしの明暗差だけを担う。
        Color side = isBoss ? _settings.bossBandColor : _settings.bandColor;
        Color top = isBoss ? _settings.bossBandTopColor : _settings.bandTopColor;
        Color core = isBoss ? _settings.bossBandCoreColor : _settings.bandCoreColor;
        Color bottom = Scale(side, 0.42f);

        for (int i = 0; i < steps; i++)
        {
            SampleBand(floorNumber, steps, i, out BandSlice s0);
            SampleBand(floorNumber, steps, i + 1, out BandSlice s1);

            // --- 外面。斬撃らしさはここで作る ---
            // 1枚のベタ塗りにせず、縁／芯／縁の3段に割る。
            // 芯だけを白く抜くと、太さの変化と相まって「振り抜いた跡」に見える。
            AppendQuadShaded(vertices, colors, uvs, indices,
                s0.OuterBottom, s1.OuterBottom, s1.OuterCoreBottom, s0.OuterCoreBottom,
                Lin(Scale(side, 0.5f)), Lin(Scale(side, 0.5f)), Lin(side), Lin(side));

            AppendQuadShaded(vertices, colors, uvs, indices,
                s0.OuterCoreBottom, s1.OuterCoreBottom, s1.OuterCoreTop, s0.OuterCoreTop,
                Lin(Color.Lerp(side, core, s0.CoreBlend)), Lin(Color.Lerp(side, core, s1.CoreBlend)),
                Lin(Color.Lerp(side, core, s1.CoreBlend)), Lin(Color.Lerp(side, core, s0.CoreBlend)));

            AppendQuadShaded(vertices, colors, uvs, indices,
                s0.OuterCoreTop, s1.OuterCoreTop, s1.OuterTop, s0.OuterTop,
                Lin(side), Lin(side), Lin(Scale(side, 0.5f)), Lin(Scale(side, 0.5f)));

            // 上面。光を受ける面。厚みはここで読める。
            AppendQuadShaded(vertices, colors, uvs, indices,
                s0.InnerTop, s1.InnerTop, s1.OuterTop, s0.OuterTop,
                Lin(top), Lin(top), Lin(Scale(top, 0.88f)), Lin(Scale(top, 0.88f)));

            // 下面。見上げたときここが暗くないと帯が板に見える。
            AppendQuadShaded(vertices, colors, uvs, indices,
                s0.OuterBottom, s1.OuterBottom, s1.InnerBottom, s0.InnerBottom,
                Lin(bottom), Lin(bottom), Lin(Scale(bottom, 0.7f)), Lin(Scale(bottom, 0.7f)));
        }

        AppendBandSparks(vertices, colors, uvs, indices, floorNumber, core);

        var mesh = new Mesh { name = $"AscentBand_{floorNumber}" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// 斬撃の細くなった側に散る火花。
    ///
    /// <para>
    /// 縁がぴたりと閉じた帯は「置いた物」に見える。刃が抜けた跡には必ず
    /// ちぎれた光が残っているので、細い側に粒を散らすと一気に「斬った跡」に寄る。
    /// 帯と同じメッシュ・同じマテリアルに入れるので、描画は増えない。
    /// </para>
    /// </summary>
    void AppendBandSparks(
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<int> indices,
        int floorNumber, Color core)
    {
        if (_settings.bandSparkCount <= 0)
            return;

        var random = new System.Random(WrapFloor(floorNumber) * 7919 + 13);

        for (int i = 0; i < _settings.bandSparkCount; i++)
        {
            float turn = (float)random.NextDouble();
            float widthScale = BandWidthScale(floorNumber + turn);

            // 太い所ではあまり散らさない。細く消えかける所ほど多く飛ばす。
            if ((float)random.NextDouble() < widthScale * 0.75f)
                continue;

            float angle = turn * Mathf.PI * 2f;
            float floorPosition = floorNumber + turn;
            float columnRadius = RadiusAtFloor(floorPosition) * (1f + _settings.roughness * 0.85f);
            float radius = columnRadius + _settings.bandDepth * Mathf.Lerp(0.6f, 1.9f, (float)random.NextDouble());

            float halfWidth = _settings.bandWidth * 0.5f * widthScale;
            float y = LocalYForFloor(floorPosition)
                      + ((float)random.NextDouble() - 0.5f) * halfWidth * 4.5f;

            Vector3 center = AxisOffsetAtFloor(floorPosition)
                             + new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);

            float size = _settings.bandSparkSize * Mathf.Lerp(0.4f, 1.6f, (float)random.NextDouble());
            AppendOctahedron(vertices, colors, uvs, indices, center, size, Lin(core), Lin(Scale(core, 0.55f)));
        }
    }

    /// <summary>帯の断面（内外 × 上下）と、外面に走る芯の位置。</summary>
    struct BandSlice
    {
        public Vector3 OuterTop;
        public Vector3 OuterBottom;
        public Vector3 InnerTop;
        public Vector3 InnerBottom;
        public Vector3 OuterCoreTop;
        public Vector3 OuterCoreBottom;

        /// <summary>芯の白さ。細くなるほど強く抜ける。</summary>
        public float CoreBlend;
    }

    /// <summary>
    /// 螺旋上の位置に対する帯の太さ。
    ///
    /// <para>
    /// 等幅のリボンは「巻き付けた紐」で、斬撃には見えない。斬撃は<b>太さが変わる</b>
    /// ── 振り抜いた真ん中がいちばん太く、両端へ細く消えていく。
    /// 周期を 1 周ぴったりにしないのがコツで、そうしないと細くなる点が
    /// 毎層まったく同じ方位に並び、塔に縦の継ぎ目が入って見える。
    /// </para>
    /// </summary>
    float BandWidthScale(float helixPosition)
    {
        // 周期があるときは、周期の中でちょうど整数回うねるよう巻き数を丸める。
        float cycles = ShapePeriod > 0
            ? Mathf.Max(1f, Mathf.Round(_settings.bandTaperCycles * ShapePeriod)) / ShapePeriod
            : _settings.bandTaperCycles;
        float phase = helixPosition * cycles * Mathf.PI * 2f;
        float wave = 0.5f + 0.5f * Mathf.Sin(phase);

        // 指数を寝かせて「太いまま保って端で急に細る」形にする。
        // 素の sin だと全体がなだらかに膨らむだけで、刃の走りが出ない。
        wave = Mathf.Pow(wave, 0.55f);
        return Mathf.Lerp(_settings.bandTaperMin, 1f, wave);
    }

    void SampleBand(int floorNumber, int steps, int cornerIndex, out BandSlice slice)
    {
        float turn = (float)cornerIndex / steps;
        float angle = turn * Mathf.PI * 2f;

        // 1 周で 1 層。だから上の巻きと continuous に繋がる。
        float floorPosition = floorNumber + turn;
        float y = LocalYForFloor(floorPosition);

        int corner = ((cornerIndex % steps) + steps) % steps;
        int seedFloor = WrapFloor(cornerIndex >= steps ? floorNumber + 1 : floorNumber);

        float widthScale = BandWidthScale(floorPosition);

        // 上下の縁を別々に揺らす。同じ量で揺らすと平行なリボンのままで、
        // 刃こぼれのような不揃いさが出ない。
        float topJitter = 1f + (Hash01(seedFloor, corner, 131) - 0.5f) * 0.5f;
        float bottomJitter = 1f + (Hash01(seedFloor, corner, 197) - 0.5f) * 0.5f;

        float half = _settings.bandWidth * 0.5f * widthScale;
        float halfTop = half * topJitter;
        float halfBottom = half * bottomJitter;

        // 柱の facet ジッタは追わない。凹凸を追わせると帯がガタガタになり、
        // 巻き付いた実体ではなく岩に描いた線に見える。
        // ただし平均半径のままだと、張り出した面に帯が飲み込まれて途切れる。
        // 凸側の分だけ持ち上げて、ほとんどの面の上を通すようにする。
        float columnRadius = RadiusAtFloor(floorPosition) * (1f + _settings.roughness * 0.85f);
        float innerRadius = columnRadius - _settings.bandSink;
        float outerRadius = columnRadius + _settings.bandDepth * widthScale - _settings.bandSink;

        float cos = Mathf.Cos(angle);
        float sin = Mathf.Sin(angle);
        Vector3 axis = AxisOffsetAtFloor(floorPosition);

        float coreHalf = Mathf.Min(halfTop, halfBottom) * _settings.bandCoreWidth;

        slice = new BandSlice
        {
            OuterTop = axis + new Vector3(cos * outerRadius, y + halfTop, sin * outerRadius),
            OuterBottom = axis + new Vector3(cos * outerRadius, y - halfBottom, sin * outerRadius),
            InnerTop = axis + new Vector3(cos * innerRadius, y + halfTop, sin * innerRadius),
            InnerBottom = axis + new Vector3(cos * innerRadius, y - halfBottom, sin * innerRadius),
            OuterCoreTop = axis + new Vector3(cos * outerRadius, y + coreHalf, sin * outerRadius),
            OuterCoreBottom = axis + new Vector3(cos * outerRadius, y - coreHalf, sin * outerRadius),

            // 細い所ほど芯が白く抜ける。刃先が一番熱い。
            CoreBlend = Mathf.Clamp01(Mathf.InverseLerp(1f, _settings.bandTaperMin, widthScale) * 0.7f + 0.3f),
        };
    }

    /// <summary>歪ませた八面体をひとつ足す。粒や欠片に使う最小の立体。</summary>
    static void AppendOctahedron(
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<int> indices,
        Vector3 center, float size, Color bright, Color dark)
    {
        Vector3 up = center + Vector3.up * size;
        Vector3 down = center + Vector3.down * size;
        Vector3 px = center + Vector3.right * size;
        Vector3 nx = center + Vector3.left * size;
        Vector3 pz = center + Vector3.forward * size;
        Vector3 nz = center + Vector3.back * size;

        void Tri(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            int baseIndex = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            colors.Add(color); colors.Add(color); colors.Add(color);

            var uv = new Vector2(0.5f, 0.5f);
            uvs.Add(uv); uvs.Add(uv); uvs.Add(uv);

            indices.Add(baseIndex); indices.Add(baseIndex + 1); indices.Add(baseIndex + 2);
        }

        Tri(up, px, pz, bright);
        Tri(up, pz, nx, bright);
        Tri(up, nx, nz, bright);
        Tri(up, nz, px, bright);
        Tri(down, pz, px, dark);
        Tri(down, nx, pz, dark);
        Tri(down, nz, nx, dark);
        Tri(down, px, nz, dark);
    }

    /// <summary>
    /// 岩が帯からどれだけ光を拾うか。帯は螺旋なので、同じ角度でも高さによって
    /// 一番近い巻きが変わる。角度から「その角度における帯の高さ」を逆算して距離を測る。
    /// </summary>
    Color TintByBand(Color rockColor, Color bandColor, float angle, float localY)
    {
        if (_settings.glowBleed <= 0.001f)
            return rockColor;

        float turn = angle / (Mathf.PI * 2f);

        // 帯の中心は y = (f + turn - origin) * floorHeight。これを f について解いて丸める。
        float k = localY / Mathf.Max(0.01f, _settings.floorHeight) + _originFloor - turn;
        float nearest = Mathf.Round(k);
        float bandY = (nearest + turn - _originFloor) * _settings.floorHeight;

        float distance = Mathf.Abs(localY - bandY);
        float t = Mathf.Clamp01(1f - distance / Mathf.Max(0.05f, _settings.glowBleedFalloff));

        // 二乗して、帯のすぐ脇だけ強く光らせる。線形だと柱全体がぼんやりピンクになる。
        t *= t;
        return Color.Lerp(rockColor, bandColor, t * _settings.glowBleed);
    }

    /// <summary>層・角・用途から決まる 0..1 の値。同じ層はいつ見ても同じかたちになる。</summary>
    static float Hash01(int a, int b, int salt)
    {
        unchecked
        {
            int h = a * 73856093 ^ b * 19349663 ^ salt * 83492791;
            h ^= h >> 13;
            h *= 1274126177;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }

    // ---------------------------------------------------------------- メッシュ補助

    Mesh BuildGroundDiscMesh(int segments, float radius)
    {
        var vertices = new List<Vector3> { Vector3.zero };
        var colors = new List<Color> { Lin(_settings.groundNearColor) };
        var uvs = new List<Vector2> { new(0.5f, 0.5f) };
        var indices = new List<int>();

        for (int i = 0; i <= segments; i++)
        {
            float a = (float)i / segments * Mathf.PI * 2f;

            // 縁を少し暴れさせる。真円の地面は「板を置いた」に見える。
            float r = radius * (0.86f + PeriodicNoise(a, 2.4f, 9.1f) * 0.28f);
            vertices.Add(new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r));
            colors.Add(Lin(_settings.groundFarColor));
            uvs.Add(new Vector2(Mathf.Cos(a) * 0.5f + 0.5f, Mathf.Sin(a) * 0.5f + 0.5f));
        }

        for (int i = 1; i <= segments; i++)
        {
            indices.Add(0);
            indices.Add(i + 1);
            indices.Add(i);
        }

        var mesh = new Mesh { name = "AscentGround" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildFlatDiscMesh(int segments, float radius, Color color)
    {
        var vertices = new List<Vector3> { Vector3.zero };
        var colors = new List<Color> { color };
        var uvs = new List<Vector2> { new(0.5f, 0.5f) };
        var indices = new List<int>();

        for (int i = 0; i <= segments; i++)
        {
            float a = (float)i / segments * Mathf.PI * 2f;
            vertices.Add(new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            colors.Add(color);
            uvs.Add(new Vector2(0.5f, 0.5f));
        }

        for (int i = 1; i <= segments; i++)
        {
            indices.Add(0);
            indices.Add(i);
            indices.Add(i + 1);
        }

        var mesh = new Mesh { name = "AscentDisc" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>内が明るく外へ消えていく輪。渦の縁に使う。</summary>
    static Mesh BuildRingMesh(int segments, float innerRadius, float outerRadius)
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();

        for (int i = 0; i <= segments; i++)
        {
            float a = (float)i / segments * Mathf.PI * 2f;
            float cos = Mathf.Cos(a);
            float sin = Mathf.Sin(a);

            vertices.Add(new Vector3(cos * innerRadius, 0f, sin * innerRadius));
            colors.Add(Color.white);
            uvs.Add(new Vector2(0.5f, 0.5f));

            vertices.Add(new Vector3(cos * outerRadius, 0f, sin * outerRadius));
            colors.Add(new Color(1f, 1f, 1f, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));
        }

        for (int i = 0; i < segments; i++)
        {
            int a = i * 2;
            indices.Add(a); indices.Add(a + 1); indices.Add(a + 2);
            indices.Add(a + 1); indices.Add(a + 3); indices.Add(a + 2);
        }

        var mesh = new Mesh { name = "AscentRing" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildQuadMesh()
    {
        var mesh = new Mesh { name = "AscentQuad" };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f),
            new Vector3(0.5f, -0.5f, 0f),
            new Vector3(0.5f, 0.5f, 0f),
            new Vector3(-0.5f, 0.5f, 0f),
        };
        mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>内側から見る用の球。法線は使わないので位置だけ作る。</summary>
    static Mesh BuildSphereMesh(int longitudes, int latitudes)
    {
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();

        for (int y = 0; y <= latitudes; y++)
        {
            float v = (float)y / latitudes;
            float phi = v * Mathf.PI;

            for (int x = 0; x <= longitudes; x++)
            {
                float u = (float)x / longitudes;
                float theta = u * Mathf.PI * 2f;

                vertices.Add(new Vector3(
                    Mathf.Sin(phi) * Mathf.Cos(theta),
                    Mathf.Cos(phi),
                    Mathf.Sin(phi) * Mathf.Sin(theta)));
                uvs.Add(new Vector2(u, 1f - v));
            }
        }

        int stride = longitudes + 1;
        for (int y = 0; y < latitudes; y++)
        {
            for (int x = 0; x < longitudes; x++)
            {
                int a = y * stride + x;
                int b = a + stride;

                indices.Add(a); indices.Add(a + 1); indices.Add(b);
                indices.Add(b); indices.Add(a + 1); indices.Add(b + 1);
            }
        }

        var mesh = new Mesh { name = "AscentSkyDome" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>角の丸い柔らかい光。塵と細かい発光に使う。</summary>
    static Texture2D BuildSoftGlowTexture(int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "AscentGlow",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = ((float)x / (size - 1)) * 2f - 1f;
                float v = ((float)y / (size - 1)) * 2f - 1f;

                float d = Mathf.Sqrt(u * u + v * v);
                float alpha = Mathf.Clamp01(1f - d);
                alpha = alpha * alpha * (3f - 2f * alpha);

                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        return texture;
    }

    /// <summary>
    /// 千切れた雲。タイトル画の雲は丸いふわふわではなく、横に引き伸ばされた破れた帯。
    /// ノイズを横方向に潰し、しきい値で切ることでその形を作る。
    /// </summary>
    static Texture2D BuildCloudTexture(int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "AscentCloud",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var pixels = new Color32[size * size];
        const float offset = 13.37f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size;
                float v = (float)y / size;

                // 横に潰したノイズ＝横へ流れた雲。3 オクターブで縁をちぎる。
                float n = 0f;
                float amplitude = 0.55f;
                float fx = 2.2f;
                float fy = 6.5f;
                for (int o = 0; o < 3; o++)
                {
                    n += Mathf.PerlinNoise(u * fx + offset, v * fy + offset) * amplitude;
                    amplitude *= 0.5f;
                    fx *= 2.1f;
                    fy *= 2.1f;
                }

                // 楕円に落として板の縁を消す。四角い雲ほど嘘くさいものはない。
                float dx = (u - 0.5f) * 2.1f;
                float dy = (v - 0.5f) * 2.4f;
                float falloff = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                falloff *= falloff;

                // しきい値で切ると、綿ではなく「千切れた帯」になる。
                // 高く取りすぎると薄すぎて空に溶け、雲が居ないのと同じになる。
                float alpha = Mathf.Clamp01((n - 0.30f) * 4.2f) * falloff;
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply(false, false);
        return texture;
    }

    static void AppendQuadShaded(
        List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<int> indices,
        Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
        Color c0, Color c1, Color c2, Color c3)
    {
        int baseIndex = vertices.Count;
        vertices.Add(p0); vertices.Add(p1); vertices.Add(p2); vertices.Add(p3);
        colors.Add(c0); colors.Add(c1); colors.Add(c2); colors.Add(c3);

        var center = new Vector2(0.5f, 0.5f);
        uvs.Add(center); uvs.Add(center); uvs.Add(center); uvs.Add(center);

        indices.Add(baseIndex + 0); indices.Add(baseIndex + 2); indices.Add(baseIndex + 1);
        indices.Add(baseIndex + 0); indices.Add(baseIndex + 3); indices.Add(baseIndex + 2);
    }

    /// <summary>面の向きから明るさを作る。真っ黒にはせず、暗い側にも形が残る値に留める。</summary>
    static float BakedShade(Vector3 normal) =>
        0.62f + 0.38f * Mathf.Clamp01(Vector3.Dot(normal, BakedLightDirection) * 0.5f + 0.5f);

    static Color Scale(Color color, float factor) =>
        new(color.r * factor, color.g * factor, color.b * factor, color.a);

    /// <summary>
    /// Inspector で見たとおりの色を出すための変換。
    ///
    /// <para>
    /// このプロジェクトはリニア色空間で描く。Inspector のカラーピッカーは sRGB の値を
    /// 自動でリニアへ直してからシェーダへ渡すが、<c>Material.SetColor</c> と
    /// 頂点カラーは<b>渡した値がそのまま</b>使われる。変換を挟まないと
    /// 中間色がごっそり明るく出て、暗い紫の岩が白っぽい灰色になる。
    /// 焼き込む色はすべてここを通す。
    /// </para>
    /// </summary>
    static Color Lin(Color color) =>
        QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;

    // ---------------------------------------------------------------- 資材

    /// <summary>
    /// Resources のマテリアルを優先し、無ければシェーダから作る。
    ///
    /// <para>
    /// <c>Shader.Find</c> だけに頼るとビルドにシェーダが含まれず、
    /// エディタでは映るのにビルドでピンク一色、という事故になる。
    /// Resources にマテリアルを置いてあるのはそれを防ぐため。
    /// </para>
    /// </summary>
    static Material LoadMaterial(string resourcePath, string shaderName)
    {
        Material material = Resources.Load<Material>(resourcePath);
        if (material != null)
            return material;

        Shader shader = Shader.Find(shaderName);
        if (shader == null)
        {
            Debug.LogWarning(
                $"[{nameof(DungeonLayerAscentStage3D)}] マテリアルもシェーダも見つかりません。"
                + $" Resources/{resourcePath} / {shaderName}");
            return null;
        }

        Debug.LogWarning(
            $"[{nameof(DungeonLayerAscentStage3D)}] Resources/{resourcePath} が無いのでシェーダから作ります。"
            + " ビルドに含まれない恐れがあるのでマテリアルを用意してください。");
        return new Material(shader);
    }

    static class ShaderIds
    {
        public static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        public static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        public static readonly int FogColor = Shader.PropertyToID("_FogColor");
        public static readonly int FogStart = Shader.PropertyToID("_FogStart");
        public static readonly int FogEnd = Shader.PropertyToID("_FogEnd");
        public static readonly int GroundColor = Shader.PropertyToID("_GroundColor");
        public static readonly int HorizonColor = Shader.PropertyToID("_HorizonColor");
        public static readonly int ZenithColor = Shader.PropertyToID("_ZenithColor");
        public static readonly int GlowColor = Shader.PropertyToID("_GlowColor");
        public static readonly int GlowStrength = Shader.PropertyToID("_GlowStrength");
        public static readonly int HorizonSharpness = Shader.PropertyToID("_HorizonSharpness");
    }

    // ---------------------------------------------------------------- 後始末

    public void Dispose()
    {
        for (int i = 0; i < _owned.Count; i++)
        {
            UnityEngine.Object obj = _owned[i];
            if (obj != null)
                UnityEngine.Object.Destroy(obj);
        }

        _owned.Clear();
        _floors.Clear();

        if (_root != null)
        {
            UnityEngine.Object.Destroy(_root);
            _root = null;
        }

        _camera = null;
        _dust = null;
        _dustMesh = null;
        _dustVertices = null;
    }
}
