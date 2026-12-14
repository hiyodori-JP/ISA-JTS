# Foliage 描画システム 仕様書

- 対象: `Assets/My Assets/Scripts/Foliage/` のすべて
- 版: 5(2026-10-26: 地形の陰に隠れた物を描かない、描く距離の端のディザ、地面(Terrain)の描き方の管理。版 4: 設定を FoliageSystem に一本化。草の間引きは距離だけ。版 3: 2026-10-23。画面の大きさでの間引き、区画の裏での組み立て、草の傾き、塗った区画だけの読み直し、影の段の上限を追加)
- 関連: [RESEARCH.md](RESEARCH.md)(調べた技術と、Flora の機能との対応)、[DESIGN.md](DESIGN.md)(最初の設計メモ)

---

## 1. 概要

**Terrain を軽く、きれいに描く**ための描画システム。Flora Renderer 6(Magnetic Arcade)を手本に自作した。

描くもの:
- Terrain の**草(Detail)**と**木**(Terrain のブラシで塗ったもの)
- **置いたプレハブ**(岩・茂みなど。FoliageInstanceRenderer / FoliageInstanceContainer)

仕組み:
- Unity の **BatchRendererGroup(BRG)** で描く。データは GPU に一度送るだけ
- カメラ・影の段ごとに、**1本ずつ**見えるか判定する(Burst のジョブ、複数スレッド)
- **LOD とディザのクロスフェード**、**遠くの草の間引き(距離で決める)**、**小さすぎる物の除外**、**影の距離・影用の LOD・影の段の上限**、**風で揺れる草のモーションベクトル**
- **草を地面の傾きに合わせる**
- **地形の陰(丘・尾根の向こう)に隠れた物を描かない**(地形の高さの地図で判定。カメラの視点だけ)
- **描く距離の端で、パッと消えず、ディザで薄くなって消える**
- **地面(Terrain)の描き方も管理する**: 形の細かさ(カメラごと)、ベースマップの距離、模様の境目を高さで混ぜる
- 草の区画の組み立ては**裏のスレッド**(移動してもカクつきにくい)
- 編集中に塗ると、**変わった区画だけ**をすぐ読み直す
- 設定は **FoliageSystem の Inspector に一本化**(カメラごとは FoliageCameraSettings、プレハブごとは FoliagePrototypeSettings)。影・間引き・LOD などは、再生中に変えてもすぐ効く
- **再生中も編集中も**描く。地面は Terrain が描く

---

## 2. 動作環境と必要な設定

| 項目 | 内容 |
|---|---|
| Unity / HDRP | 6000.3.21f1 / 17.3 |
| パッケージ | Burst、Collections、Mathematics、Core RP(すでに入っている) |
| シェーダー | 全パスが DOTS Instancing に対応(HDRP/Lit、HDRP の Shader Graph は対応) |
| **Project Settings → Graphics → BatchRendererGroup Variants** | **Keep All**(ビルドで草が消えないように) |
| **HDRP Asset の LOD のディザのクロスフェード**(`supportDitheringCrossFade`) | **オン**。オフだと、LOD の切り替えと間引きが、なめらかにならず、パッと切り替わる |
| **シェーダーの Support LOD CrossFade** | 草の TerrainGrass はオンにした。ほかの Shader Graph も、なめらかにしたければオン |

---

## 3. ファイル構成

| ファイル | 役割 |
|---|---|
| `Foliage.asmdef` | 専用のアセンブリ(unsafe を許す)。参照: Burst、Collections、Mathematics、Core RP |
| `FoliageSystem.cs` | 本体。設定、開始・終了・毎フレーム、編集中の動き |
| `FoliageSystem.Prototypes.cs` | 描く種類(プレハブ → 部品・LOD・マテリアルが消える距離)と、選別用の値 |
| `FoliageSystem.TerrainSource.cs` | Terrain の読み込み(草の種類・木・地形の高さ)と、変更の検出 |
| `FoliageSystem.Streaming.cs` | 置いたプレハブと、草の区画の読み込み・組み立て(裏のスレッド)・捨てる |
| `FoliageSystem.Culling.cs` | ジョブが読む一覧を作る、カメラ・影ごとの選別 |
| `FoliageSystem.Queries.cs` | 問い合わせ(草の本数、木・置いた物を探す) |
| `FoliageSystem.Terrain.cs` | 地面(Terrain)の描き方の管理と、地形の陰の地図 |
| `FoliageOcclusion.cs` | 地形の陰の判定(地形の高さの地図と、線のたどり方) |
| `FoliageVerify.cs` | 調査用。改良の前と後を、同じ景色で比べて測る(メニュー Tools / Foliage / 版 5 の検証) |
| `FoliageCulling.cs` | 選別のデータ構造(間引きのルール DensitySettings を含む)と、Burst のジョブ 2 つ |
| `FoliageBuild.cs` | 区画の組み立ての Burst のジョブ(草の根元の行列・地面の傾き、GPU 用の行列・選別の球) |
| `FoliageCameraSettings.cs` | カメラごとの設定 |
| `FoliagePrototypeSettings.cs` | 種類(プレハブ)ごとの設定 |
| `FoliageInstanceRenderer.cs` | 置いたプレハブを、このシステムで描く |
| `FoliageInstanceContainer.cs` | 一つのプレハブを、位置だけ保存してたくさん置く |
| `FoliageBenchmark.cs` | 調査用。Terrain の描画と比べる |

---

## 4. 使い方

1. シーンに空のオブジェクトを作り、**FoliageSystem** を付ける(シーンに一つ)
2. 描き方(距離・影・間引き・LOD)は、すべて **FoliageSystem の Inspector** で変える
3. 置いたプレハブを軽くしたいときは、プレハブの一番上に **FoliageInstanceRenderer** を付ける
4. 同じプレハブをたくさん置くときは、**FoliageInstanceContainer** を使う(「7.2」)
5. スコープのカメラなどを軽くしたいときは、そのカメラに **FoliageCameraSettings** を付け、LOD Bias Scale を下げる

---

## 5. 全体の流れ

```
[開始] 再生の最初の LateUpdate / 編集中の EditorApplication.update
  Initialize
   ├ BRG を作る
   ├ Terrain ごとに: 草の種類と木を読み、Terrain の草と木の表示を切る
   ├ 置いたプレハブを読む
   └ カメラの近くの草の区画を全部読む → 一覧(ジョブ用)を作る

[毎フレーム] Tick
   ├ 前フレームの選別ジョブの完了を待ち、統計を読む
   ├ 裏のスレッドで組み立て終わった草の区画を、GPU に送って描けるようにする
   ├ Terrain が変わった(塗った・地形を変えた)→ 変わった区画・木だけを読み直す
   ├ 置いたプレハブが動いた・増えた・減った → 作り直す
   ├ 草の区画: 遠くなってしばらくたったものを捨て、近いものの組み立てを裏のスレッドで始める
   └ 変わったら、一覧を作り直す

[描画のとき] Unity が、カメラ・影ごとに選別を呼ぶ
   ├ カメラの設定(描かない、LOD Bias Scale)と、FoliageSystem の設定を読む
   ├ CullChunksJob(並列): 1本ずつ、見えるか・影の段・LOD・フェード
   └ EmitDrawCommandsJob: 描く命令を作って、Unity に渡す
   (編集中のシーンビューで、クリックしたとき・選んでいるときは、置いたプレハブを選べるように描く)

[終了] 無効にした・再生を止めた
   └ 全部を捨て、Terrain の草と木の表示と、置いたプレハブの Renderer を元に戻す
```

---

## 6. コンポーネントと設定

### 6.1 FoliageSystem

すべての設定はここ。**【すぐ効く】**の項目は、再生中に変えると次のフレームから効く。それ以外は、変えると 0.2 秒後に全部を読み直す。

| 区分 | 項目 | 既定値 | 内容 |
|---|---|---|---|
| 対象 | Terrains | 空 | 描く Terrain。空なら全部 |
| 対象 | Streaming Camera | 空 | 草を読み込む基準のカメラ。空なら Camera.main(シーンに MainCamera のタグが無いときは、ここに入れる)。編集中はシーンビューのカメラも |
| 対象 | Draw Details / Draw Trees / Draw Instances | オン | 草 / 木 / 置いたプレハブを描くか |
| 対象 | Render In Edit Mode | オン | 編集中も描くか |
| 草 | Detail Distance | 0 | 草を描く距離(m)。0 なら Terrain の値。**草のマテリアルの Distance Fade End と同じにすると、むだがない** |
| 草 | Detail Density | -1 | 密度(0〜1)。負なら Terrain の値。0 は草なし |
| 草 | Detail Align To Ground | 0.7 | 草を地面の傾きに合わせる割合。負なら Terrain の草ごとの Align To Ground |
| 草 | Detail Shadow Distance | 30 | 【すぐ効く】草が影を落とす距離(m)。0 なら描く距離と同じ |
| 草 | Motion Vector Distance | 20 | 【すぐ効く】揺れる草の動きの情報を描く距離(m)。**草のマテリアルの Animation Cutoff と同じにすると、むだがない**。0 なら描かない |
| 間引き | Range Density | 0.4 | 【すぐ効く】いちばん間引いたときに残す草の割合。1 なら間引かない |
| 間引き | Range Density Start / End | 30 / 100 | 【すぐ効く】間引き始める距離 / いちばん間引く距離(m)。スコープで覗いても、距離で決まる(拡大しても、遠くの草は減ったまま) |
| 間引き | Range Density Falloff | 2 | 【すぐ効く】間引きのカーブ。1 で直線、2 で近くの密度を保ち遠くで急に減る |
| 間引き | Range Density Fade Band | 0.1 | 【すぐ効く】間引かれる草が、ディザで薄くなる幅 |
| 木・置いた物 | Tree Distance | 0 | 木を描く距離(m)。0 なら Terrain の値 |
| 木・置いた物 | Tree Shadow Distance | 0 | 【すぐ効く】木が影を落とす距離(m)。0 なら描く距離と同じ |
| 木・置いた物 | Cell Size | 64 | まとめて選別する区画の大きさ(m) |
| LOD・影 | Lod Bias | 1 | 【すぐ効く】LOD の倍率(Quality の LOD Bias に掛ける)。大きいほど細かい |
| LOD・影 | Cross Fade | オン | 【すぐ効く】LOD の切り替えを、ディザでなめらかにする |
| LOD・影 | Randomize Lod Transition | 0.1 | 【すぐ効く】切り替えの位置を、1本ずつずらす割合 |
| LOD・影 | Min Screen Size | 0 | 【すぐ効く】画面の高さに対して、これより小さいものは描かない(0 なら使わない) |
| LOD・影 | Min Shadow Lod | 0 | 【すぐ効く】影に使う、いちばん細かい LOD |
| LOD・影 | Max Shadow Cascades | 2 | 【すぐ効く】太陽の影を、近いほうから何段目(カスケード)まで落とすか。0 なら全部 |
| LOD・影 | Default Fade Width | 0.2 | LODGroup の Fade Mode が None のときの、クロスフェードの幅 |
| 軽くする | Terrain Occlusion | オン | 【すぐ効く】丘や尾根の向こうに隠れた草・木・置いた物を描かない(カメラの視点だけ。影は描く)。建物の陰は対象外 |
| 軽くする | Occlusion Cell Size | 4 | 地形の陰の判定に使う地図のマスの大きさ(m)。変えると全部を読み直す |
| 軽くする | Occlusion Margin | 1 | 【すぐ効く】地形が見る線より、これ(m)以上高いときだけ隠れているとする |
| 軽くする | Match Material Fade Distance | オン | 草のマテリアルが自分で消える距離(Distance Fade End)より遠くは、描かない・読み込まない(見えないのに描いていた分を省く)。変えると全部を読み直す |
| 軽くする | Distance Fade Band | 0.1 | 【すぐ効く】描く距離の端で、ディザで薄くなって消える幅(描く距離に対する割合)。0 ならパッと消える |
| 地面 | Manage Terrain Rendering | オン | 地面の描き方を、下の値にする。オフで Terrain の設定のまま。止める・シーンを保存するときは、元の値に戻す |
| 地面 | Terrain Pixel Error | 6 | 【すぐ効く】地面の形の細かさ(画面で何ピクセルずれてよいか)。小さいほど細かい。カメラごとの倍率は FoliageCameraSettings |
| 地面 | Terrain Basemap Distance | 0 | 【すぐ効く】これより遠い地面は、焼き込んだ 1 枚の絵で描く(m)。0 なら Terrain の値 |
| 地面 | Terrain Height Blend / Transition | オン / 0.2 | 【すぐ効く】地面の模様の境目を、高さ(マスクマップの青)で混ぜる。Terrain のマテリアルを複製して使う(元は変えない) |
| 読み込み | Patches Per Frame | 8 | 1フレームに読み始める区画の最大数 |
| 読み込み | Streaming Budget Ms | 2 | 1フレームに区画を読み始めるのに使ってよい時間(ms) |
| 読み込み | Unload Margin / Unload Delay | 10 / 0.5 | 捨てるまでの余分の距離(m)/ 時間(秒) |
| 確認用 | Force Lod | -1 | 【すぐ効く】0 以上で、その LOD だけを描く |
| 確認用 | Dbg … | — | 区画・単位・候補・種類の数、基準のカメラで描いた数、描く命令の数 |

**距離の上限は、種類ごとの上限(FoliagePrototypeSettings)と比べて、小さいほうが使われる。**

**版 3 までの Volume の「Foliage Render Settings」は、なくなった。** シーンの Volume Profile に残っていると「見つからないスクリプト」と表示されるので、その項目を消しておく。場所ごとに設定を変える機能も、なくなった。

### 6.3 FoliageCameraSettings(カメラに付ける)

| 項目 | 既定値 | 内容 |
|---|---|---|
| Disable Rendering | オフ | このカメラには描かない |
| Lod Bias Scale | 1 | このカメラだけの LOD の倍率 |
| Terrain Pixel Error Scale | 1 | このカメラだけの、地面の形の細かさの倍率。1 より大きいと粗い(軽い)。スコープのカメラは、武器データの Scope Terrain Pixel Error Scale(1.5)が入る |

### 6.4 FoliagePrototypeSettings(プレハブの一番上に付ける)

| 項目 | 既定値 | 内容 |
|---|---|---|
| Max Render Distance / Max Shadow Distance | 0 / 0 | この種類の距離の上限(0 は上限なし) |
| Min Shadow Lod | 0 | この種類の影に使う、いちばん細かい LOD |
| Max Shadow Cascades | 0 | この種類の太陽の影を、何段目まで落とすか(0 なら FoliageSystem に従う) |
| Range Density | Auto | 間引きの対象か(Auto: Terrain の草だけ) |
| Small Mesh Culling | Auto | 小さすぎる物を消す対象か(Auto: 対象) |
| Motion Vectors | Auto | 動きの情報を描くか(Auto: Terrain の草だけ。マテリアルに MotionVectors のパスがあるとき) |

### 6.5 FoliageBenchmark

前の版と同じ。FoliageSystem と同じオブジェクトに付けて再生すると、Terrain の描画と交互に切り替えて測り、`Logs/FoliageBench.txt` に書く。

---

## 7. 描く物の出どころ

### 7.1 プレハブから「種類」と「部品」へ

- LODGroup があれば、**各 LOD の MeshRenderer** を使う(8 段まで)。なければ、子を含む全部の MeshRenderer を LOD0 とする
- 部品(MeshRenderer + MeshFilter)ごとに、サブメッシュ s をマテリアル s で描く
- **部品の位置(根元からの行列)が同じものは、一つのまとまり**にして、同じ行列で描く。位置が違う部品があると、まとまりが増える(重さが少し増える)
- LOD の大きさ・基準点は LODGroup の Size と Local Reference Point。LODGroup がないときは、部品全部の箱から決める
- フェードの幅: LODGroup の Fade Mode が Cross Fade なら各 LOD の Fade Transition Width、それ以外は Default Fade Width
- **同じ形(メッシュ・マテリアル・部品の位置・LOD の設定・影などの設定)のものは、同じ種類としてまとめる**(別の GameObject でも)
- Renderer から写すもの: Cast Shadows、Receive Shadows、Layer、Rendering Layer Mask、Motion Vectors(Force No Motion なら動きの情報を描かない)

### 7.2 置いたプレハブ

| | FoliageInstanceRenderer | FoliageInstanceContainer |
|---|---|---|
| 付ける場所 | 置いたプレハブの一番上 | 空のオブジェクト |
| GameObject | 残る(当たり判定も残る) | 持たない(当たり判定なし。いちばん軽い) |
| 元の Renderer | 描かない(forceRenderingOff。シーンには保存されない) | — |
| 動かしたとき | 自動で追いかける(作り直すので、毎フレーム動かす物には向かない) | コンテナを動かすと、全部が動く |
| 置き方 | ふつうに置く | 子として置き、右クリック →「子のプレハブを取り込む」。戻すときは「GameObject に戻す」。スクリプトからは AddInstance |
| シーンビューでクリック | その GameObject が選ばれる | コンテナが選ばれる |

- FoliageSystem がシーンに無いときは、ふつうの Renderer として描かれる
- 区画(Cell Size)ごとにまとめて選別する

### 7.3 Terrain の草

| 項目 | 仕様 |
|---|---|
| 区画 | Terrain の Detail の区画と同じ(一辺 = ceil(Detail Resolution ÷ Detail Resolution Per Patch)) |
| 置く位置 | `TerrainData.ComputeDetailInstanceTransforms`(Unity の Terrain と同じ位置・大きさ・向き)。メインの処理で行う |
| 傾き | Align To Ground の割合だけ、地面の傾き(地形の高さのデータから計算)に合わせる。向き(Y 軸の回転)は保つ |
| 組み立て | 根元の行列・GPU 用の行列(正・逆)・選別の球は、**Burst のジョブで裏のスレッド**。終わったら次のフレーム以降に GPU に送って描き始める(それまでは、その区画の草は出ない) |
| 読む条件 | 中心(カメラ、ストリーミングの球)から区画までの水平の距離 ≦ 描く距離(球は、その半径まで) |
| 捨てる条件 | 描く距離 + Unload Margin より遠い状態が、Unload Delay 秒続いた |
| 順番 | 近い区画から、1フレームに Patches Per Frame 個まで、または Streaming Budget Ms まで(最初だけ全部読み、組み立ても待つ) |
| テクスチャの草 | 描かない(警告を出す) |

### 7.4 Terrain の木

- 初期化のときに全部読み、種類ごと・Cell Size の四角ごとにまとめる
- 位置 = Terrain の位置 + 正規化された位置 × Terrain の大きさ、回転 = Y 軸に rotation(ラジアン)、大きさ = (widthScale, heightScale, widthScale)
- 当たり判定は Terrain Collider のまま
- LODGroup の LOD を使う。ビルボード(BillboardRenderer)の LOD は描かない(その LOD の距離では、何も出ない)

### 7.5 編集中

- Render In Edit Mode がオンなら、再生していなくても描く
- **草を塗る**: 読み込んでいる区画ごとに、塗った内容の指紋(GetDetailLayer)を比べ、**変わった区画だけ**をすぐ読み直す(塗っている最中も反映される)
- **木を植える・消す**: 木の一覧の指紋を比べ、変わったら木だけを読み直す
- **地形を盛る・削る**: 変わった範囲の高さを写し直し、その範囲の草の区画と、木を読み直す(再生中に地形を変えたときも同じ)
- **Terrain の設定**(距離・密度・草の種類・大きさ・位置など)を変える: 全部を読み直す
- シーンを保存するときは、Terrain の草と木の表示を一度元に戻してから保存する(切ったまま保存しない)

---

## 7.6 ストリーミングの球(スクリプト)

```csharp
var sphere = FoliageSystem.Instance.CreateStreamingSphere(position, 50f);
sphere.position = 新しい位置;   // 動かす
sphere.Dispose();               // 消す
```
カメラ以外の場所でも、草を読み込んでおく(観戦カメラの行き先、ボットの周りの問い合わせなど)。

---

## 8. 選別の仕様

### 8.1 呼ばれるとき

| 視点 | 扱い |
|---|---|
| Camera | 描く。FoliageCameraSettings の Disable Rendering なら描かない |
| Light(影) | 描く(フェードなし、影用の LOD) |
| Picking / SelectionOutline(編集中のシーンビュー) | 置いたプレハブだけ、1つずつ描く(クリックで選べる・選んだ枠が出る) |
| そのほか | 描かない |

### 8.2 1本ずつの判定(CullChunksJob)

区画ごと(並列)に:
1. 距離の上限 = min(区画の距離, 種類の上限)。影の視点では、さらに Detail Shadow Distance(草)/ Tree Shadow Distance(木)
2. 区画の箱が、上限より遠い・どの段の面にも入らない → 区画ごと終わり
   - **地形の陰**(カメラの視点、Terrain Occlusion オン): 区画の箱の上の面の四隅と真ん中(5 点)への線が、全部地形に遮られていれば、区画ごと終わり。一部だけ遮られていれば、木・置いた物は 1本ずつ、包む球のてっぺんへの線も調べる(草は区画ごとだけ)
   - 線の調べ方: 地形の高さの地図(マスごとに、周りの 8 マスも含めた、いちばん低い高さ)を、マスの間隔(最大 192 回)でたどる。目と目標のそれぞれ 1.5 マスの中は調べない。地形 > 線の高さ + Occlusion Margin なら遮られている。低めに見積もるので、見えている物は消さない
3. 1本ずつ:
   1. 球の中心が上限より遠い → 描かない
   2. 段(split)ごとに球を面で判定 → マスク(6 段まで。それより多いと「どれかに入る」だけ)
   3. **間引き**(対象の種類だけ): 残す割合 `keep = lerp(1, Range Density, t^Falloff)`
      - `t = saturate((距離 − Start) ÷ (End − Start))`(距離 = カメラから根元まで)
      - 1本ごとの乱数 r2(根元の位置から作る)が keep 以上なら描かない。keep − 幅 より大きければ、ディザで薄くする。幅 = Fade Band × saturate((1 − keep) ÷ Fade Band)(間引きが始まっていない keep = 1 では 0。近くの草が透けないように)
      - 影も、同じルールで間引く(影だけ残らない)
   3b. **描く距離の端**(Distance Fade Band > 0): 端の手前、描く距離 × 幅 の中では、ディザで薄くする(1本ずつ、乱数 r1 で少しずらす)
   4. **LOD を選ぶ距離** = 実際の距離 × 2·tan(視野角/2) ÷ (Quality の LOD Bias × FoliageSystem の Lod Bias × カメラの Lod Bias Scale) × (1 ± Randomize の乱数 r1)
   5. **小さすぎる物**(対象の種類だけ、Min Screen Size > 0): 消える距離 = 大きさ ÷ Min Screen Size。その 1.1 倍の画面の大きさのところから、ディザで薄くする
   6. **LOD**: 境目の距離 = 大きさ ÷ その LOD の画面の高さ。最初に「LOD を選ぶ距離 ≦ 境目」となる LOD。最後の LOD より遠い → 描かない
   7. **クロスフェード**(カメラの視点、Cross Fade オン): 境目の手前のフェードの幅の中なら、今の LOD を +p、次の LOD を −p で両方描く(p = 境目までの残り ÷ 幅)
   8. 間引き・小さい物で薄くするときは、クロスフェードはせず、今の LOD だけを薄くする
   9. 影の視点: 薄くなる途中のものは、半分を境に描く・描かない。LOD は Min Shadow Lod より細かくしない。太陽の影では、Max Shadow Cascades より遠い段には描かない
   10. Force LOD が 0 以上なら、その LOD だけ
4. 結果を「LOD × フェードあり/なし × マスク」の箱ごとに数える

正射影のカメラでは、距離ではなく画面の大きさ(2 × Ortho Size)だけで LOD を選ぶ。

### 8.3 描く命令(EmitDrawCommandsJob)

- 箱ごと・サブメッシュごとに、描く命令を1つ。同じ箱のサブメッシュは、見える番号の並びを共有する
- フラグ: いつも `LODCrossFadeValuePacked`。フェードありの箱は `LODCrossFadeKeyword`(シェーダーのディザが有効になる)
- フェードの値は、見える番号の上位 8 ビットに入れる(−127〜127)
- 動きの情報: カメラの視点で、区画が Motion Vector Distance より近く、部品が対象なら `HasMotion` を付け、フィルターの Motion Mode を Object にする。HDRP が、前フレームの時刻で風の計算をやり直して、動きを出す
- 部品の Layer がカメラの Culling Mask に入っていないもの、影の視点で Cast Shadows がオフのもの、カメラの視点で Shadows Only のものは描かない

### 8.4 GPU のデータ

区画ごとの Raw バッファ: 先頭 64 バイトは 0、続いて 物体→ワールドの行列(3x4)× N、ワールド→物体の行列 × N。
`unity_MatrixPreviousM` / `unity_MatrixPreviousMI` は、今の行列と同じ場所を指す(動かないので)。

---

## 9. 問い合わせ(スクリプト)

```csharp
FoliageSystem fs = FoliageSystem.Instance;
int n  = fs.CountDetails(位置, 半径);                    // 球の中の草の本数
int n2 = fs.CountDetailsNearSegment(目, 目標, 半径);       // 線分の近くの草の本数(間引きは関係なく全部)
int n3 = fs.CountVisibleDetailsNearSegment(目, 目標, 半径, 見る人の位置);     // 見る人から見て描かれている(間引かれていない)草だけ
var list = new List<FoliageInstanceInfo>();
fs.FindInstances(位置, 半径, list);                      // 球の中の木・置いた物(種類、根元の位置、出どころ)
```
- 草は**読み込んでいる区画のものだけ**(遠くの草は数えない。必要ならストリーミングの球を置く)
- 根元の位置で判定する
- CountVisible… は、**選別のジョブと同じ間引きのルール**(同じ乱数・同じ式)で数える。プレイヤーの画面で草に隠れて見える敵は、判定でも隠れていることになる。間引きの設定は FoliageSystem の値を使う
- ほかのものは、間引き・LOD は関係なく、全部を数える
- メインスレッドから呼ぶ

---

## 10. 制限・未対応

| 項目 | 今の動き |
|---|---|
| GPU の隠れ判定(オクルージョン) | しない。地形の陰だけは、地形の高さの地図で判定する(建物の陰は対象外) |
| 間引いた分、残った草を太らせる | しない(シェーダー側の仕事) |
| 草の色・法線を地面に寄せる | しない(シェーダー側の仕事) |
| LOD のクロスフェードの時間アニメーション | しない(距離で決まる、ディザのクロスフェード) |
| テクスチャの草、木のビルボード | 描かない |
| インスタンスごとの色・乱数をシェーダーに渡す | しない |
| 木のストリーミング | しない(全部を最初に読む) |
| 置いたプレハブを毎フレーム動かす | 向かない(動くたびに作り直す) |
| 静的な空間キャッシュ、SpeedTree の風 | しない |
| 区画の読み込み | 草の位置の計算(ComputeDetailInstanceTransforms)だけはメインの処理(Unity の API の制限)。Streaming Budget Ms で1フレームの量を抑える |

---

## 10.5 地面(Terrain)の描き方(FoliageSystem.Terrain.cs)

- Tick ごとに、対象の Terrain の Pixel Error・Basemap Distance・Material Template を、FoliageSystem の値にする(変わったときだけ書く)
- **カメラごとの形の細かさ**: `RenderPipelineManager.beginCameraRendering`(カメラの選別の前)で、Terrain Pixel Error × そのカメラの Terrain Pixel Error Scale にする
- **高さで混ぜる**: Terrain の Material Template を複製し、`_EnableHeightBlend = 1`、キーワード `_TERRAIN_BLEND_HEIGHT`、`_HeightTransition` を付けて差し替える。Material Template が空(HDRP の既定)のときは、`Resources/FoliageTerrainHeightBlend.mat` を複製する。このマテリアルは、ビルドに高さで混ぜるシェーダーを残す役目もある
- 元の値は覚えておき、止めたとき・読み直すとき・シーンを保存するときに戻す(シーンには元の値が保存される)

## 11. 仮定していること(実機で確かめる)

| 仮定 | 間違っていたら |
|---|---|
| `DetailInstanceTransform` の位置は Terrain の中の座標 | Terrain が原点にない場所で草がずれる(今のマップは原点) |
| `rotationY` はラジアン | 度でも、向きがばらばらなのは同じ |

まだ確かめていないこと: 版 5 の機能(地形の陰、描く距離の端、地面の描き方)、版 2・版 3 の機能すべて(LOD、クロスフェード、間引き、小さい物、モーションベクトル、置いたプレハブ、コンテナ、編集中の表示、クリックで選ぶ、問い合わせ、Burst のコンパイル)。

---

## 12. 性能(版 1 で測った結果)

TestMap で草原を向いて静止、草の距離・影の距離 100m、エディタ上:

| | Terrain | Foliage(版 1) |
|---|---|---|
| FPS | 40.1 | 62.7 |
| GPU | 11.7ms | 7.7ms |
| Batches | 1,887 | 398 |
| 三角形 | 9,300万 | 5,160万 |

版 2 の間引き(Range Density)と小さい物の除外を使うと、さらに軽くなる見込み。版 2 では測っていない。

---

### 12.1 版 5 の検証(2026-10-26、Unity 6000.3.27f1、TestMap、FoliageVerify で自動測定)

同じ場所・同じ向きで、設定を切り替えて測った(谷から丘を向く 3 か所、40m 上から見下ろす 2 か所、ランダム 3 か所の平均)。エディタはフレームが 88.5 FPS で頭打ちなので、GPU の処理時間と三角形の数で比べる。

| | 三角形(千) | 描いた本数 | GPU GBuffer | GPU 影 | CPU 選別 | 地面の Pixel Error |
|---|---|---|---|---|---|---|
| 旧(陰なし・端なし・地面 200・草は 100m まで) | 5,619 | 18,693 | 1.10ms | 0.15ms | 0.041ms | 200 |
| 前回(陰・端・地面 6) | 5,595 | 18,397 | 1.08ms | 0.15ms | 0.041ms | 6 |
| **新(全部。草はマテリアルが消える 80m まで)** | **4,824(−14%)** | **15,312(−18%)** | **0.95ms(−14%)** | 0.15ms | 0.040ms | 6 |

- **草のマテリアルが消える距離に合わせる(Match Material Fade Distance)**: TerrainGrass の草は Distance Fade End(80m)で全部消えるのに、描く距離は 100m だった。80〜100m の草(面積で 36%)は見えないのに描いていた。合わせると、草原の景色で三角形が 1〜2 割、高い所から見ると 25% 減り、GBuffer の時間も同じだけ減った。画像は旧と見分けがつかない(風の揺れの違いだけ)
- 地面を細かく(200 → 6)しても、三角形は場所により +6〜10 万だけで、GPU の時間は変わらなかった。見下ろした画像では、角ばっていた山の輪郭が、なめらかな形になった
- 描く距離の端のディザで、描く本数が約 1.6% 減った(マテリアルが自分で消す草には、かけない)
- 地形の陰: このマップは起伏がなだらかで、草が平らな所に集まっているので、陰で消えた区画は 0〜1 個(効果はほぼ無い)。判定の重さも、ほぼ 0。起伏の大きいマップで効く
- 結果: Logs/FoliageVerify.txt、画像: Logs/FoliageVerify_*.png。測り直すときは、メニュー Tools / Foliage / 版 5 の検証

## 13. 困ったとき

| 症状 | 確かめること |
|---|---|
| 何も出ない | FoliageSystem が有効か。Dbg Instances が 0 でないか。Detail Density が 0 でないか |
| ピンク・真っ黒 | シェーダーが DOTS Instancing に対応しているか |
| ビルドで出ない | BatchRendererGroup Variants が Keep All か |
| LOD の切り替え・間引きがパッと切り替わる | HDRP Asset の LOD のディザのクロスフェードがオンか。シェーダーの Support LOD CrossFade がオンか |
| 遠くの草が薄い | Range Density を上げる、Start / End を遠くする |
| 揺れる草がにじむ | Motion Vector Distance を長くする |
| 置いたプレハブが二重に見える | 元の Renderer が止まっていない(FoliageInstanceRenderer が有効か) |
| 置いたプレハブをクリックできない | シェーダーの ScenePickingPass が unity_SelectionID を返しているか(HDRP の標準のシェーダーは対応) |
| 歩くと一瞬止まる / 草が出るのが遅い | Streaming Budget Ms・Patches Per Frame を下げる / 上げる |
| スコープで覗くと、遠くの草がスカスカ | 間引きは距離で決まるので、拡大しても遠くの草は減ったまま。気になるなら Range Density を上げる・End を遠くする |
| 斜面の草が浮く・沈む | Detail Align To Ground を下げる(草のメッシュの根元が一点でないと、傾けたときに端が浮く) |
| Terrain に塗っても変わらない | 塗った場所が、読み込んでいる区画か(カメラの近く)。それでもだめなら、FoliageSystem のチェックを入れ直す |
