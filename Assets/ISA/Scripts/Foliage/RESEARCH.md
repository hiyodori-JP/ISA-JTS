# Foliage 技術調査メモ

目的: **Terrain を軽くし、きれいに描く**。Flora Renderer 6 の機能を最低限そろえる。
調べた日: 2026-10-23。調べたもの:
- Flora の公式ドキュメント全 33 ページ(flora.magneticarcade.com、llms.txt の一覧)
- Unity の GPU Resident Drawer のソース(com.unity.render-pipelines.core 17.3 の Runtime/GPUDriven。BRG を使う Unity 公式の実装)
- HDRP 17.3 のシェーダーのソース(DOTS インスタンシング、モーションベクトル)
- 大きなゲームの草の描き方(GDC などの資料)

---

## 1. Flora の機能一覧と、このシステムでの扱い

| Flora の機能 | 中身 | 扱い |
|---|---|---|
| BRG で描く | CPU の描画準備を減らす | **済** |
| Terrain の木と草を読む | Terrain を塗る道具のまま使う | **済** |
| 草の距離ストリーミング | Detail Distance で読み込み・捨てる。捨てるまでの猶予 0.5 秒(DetailUnloadHysteresisSeconds) | 済(距離の余裕)。**時間の猶予を足す** |
| 区画ごと・1本ずつの選別 | カリンググリッド | **済** |
| **LODGroup 対応 + クロスフェード** | CrossFadeDuration、RandomizeLODTransition、LODBiasScale(カメラごと) | **作る** |
| **MinShadowLOD / MaxShadowDistance** | 影は粗い LOD、決めた距離まで | 影の距離は済。**影の LOD を作る** |
| **MaxRenderDistance** | 描く距離の上限 | 済(種類ごと)。**全体の上限を作る** |
| **MinScreenSize** | 画面で小さすぎるものを描かない(Renderer の smallMeshCulling) | **作る** |
| **Range Density** | 遠くの小さいものを間引く(RangeDensity、Falloff、ScreenPercentage、Mask) | **作る** |
| Render Settings を Volume で | 全体・場所ごとに設定を変え、境目でなめらかに混ぜる。距離の上限は小さいほうが勝つ | **作る** |
| **モーションベクトル** | 動く物・風で揺れる物の動きの情報。草は AllowedDetailFeatures の MotionVectors | **作る** |
| カメラごとの設定 | 描かない、ストリーミングの基準にしない、LODBiasScale、Teleported | **作る**(Teleported 以外) |
| Instance Renderer | 置いたプレハブ(LODGroup / MeshRenderer)を、このシステムで描く。元の Renderer は止める | **作る** |
| Instance Container | 位置だけを保存し、GameObject を持たない置き方 | **作る**(取り込みは右クリックメニュー) |
| 位置・範囲の問い合わせ | FindInstancesIntersecting…、FindInstanceOriginsWithin… | **作る**(球の範囲) |
| 草の問い合わせ | FloraTerrainDetailQuery(種類・位置・半径 → 本数) | **作る**(ボットの「草に隠れているか」に使う) |
| ストリーミングの球 | カメラ以外の場所も読み込む(CreateTerrainStreamingSphere) | **作る** |
| 編集中の表示 | 再生していなくても描く | **作る** |
| 統計・デバッグ | Rendering Debugger、統計(5Hz) | **作る**(統計と LOD の固定) |
| ライトプローブ / APV | HDRP の APV に任せる | 済(HDRP 任せ) |
| GPU の隠れ判定(オクルージョン) | 前フレームの深度で判定。見通しのいい屋外では、判定のほうが重いことがある(公式の注意書き) | **作らない**(下の理由) |
| 静的な空間キャッシュ | 読み込みの時間を減らす(実験的、描画は速くならない) | 作らない |
| SpeedTree の風 | SpeedTree 専用 | 作らない(使っていない) |
| シーンビューで個別に選ぶ・動かす | 専用の編集モード | 作らない(Terrain の草は、元から選べない) |
| インスタンスごとの色・乱数 | flora_RandomID、flora_VariationColor | 作らない(今の草のシェーダーが使わない) |

**GPU の隠れ判定を作らない理由**: このゲームのマップは、見通しのいい屋外が中心。Flora の資料にも「開けた場所では、判定の処理のほうが重いことがある」とある。HDRP の深度ピラミッドを使う方法は、Unity 内部の仕組みに頼る部分が多く、作る量が大きい。建物が多いマップを作るときに、もう一度考える。

---

## 2. BRG の技術メモ(GPU Resident Drawer のソースから)

### 2.1 LOD の選び方
- 画面に対する大きさで選ぶ。カメラの値: `metric = 2 × tan(視野角 / 2) ÷ LOD Bias`
- 物の「見かけの距離」 = 実際の距離 × metric
- LOD i の境目の距離 = `大きさ ÷ LOD i の screenRelativeTransitionHeight`
- 大きさ = LODGroup.size × いちばん大きい拡大率。基準点 = LODGroup.localReferencePoint をワールドに直したもの
- 最後の LOD の境目より遠い → 描かない

### 2.2 クロスフェード(ディザ)
- LOD i のフェードの幅(距離) = `境目の距離 − 大きさ ÷ (高さ_i + fadeTransitionWidth_i × (高さ_{i-1} − 高さ_i))`
- 境目の手前、幅の中にいるとき、LOD i(出ていく側)と LOD i+1(入ってくる側)の両方を描く
- 割合 p = (境目の距離 − 見かけの距離) ÷ 幅。出ていく側は +p、入ってくる側は −p
- 値の詰め方: `(-1〜1) → 0〜254`(127 が 0)。BRG に渡す番号の上位 8 ビットに `(値 − 127)` を入れる
- 描く命令のフラグ: `LODCrossFadeValuePacked`(いつも)、`LODCrossFadeKeyword`(フェード中のものだけ。シェーダーの LOD_FADE_CROSSFADE が有効になる)
- シェーダー側: `unity_LODFade.x = 値 ÷ 127`。HDRP がディザで消す

### 2.3 小さすぎるものを消す(Small Mesh Culling)
- 消える距離 = 大きさ ÷ 最小の画面の割合
- その少し手前(割合の 1.1 倍の距離)から、ディザで消していく(GPU Resident Drawer の値)

### 2.4 モーションベクトル
- 描く命令に `HasMotion` を付け、フィルターの motionMode を Object にすると、HDRP が動きの情報のパスでも描く
- HDRP のモーションベクトルのパスは、**前フレームの時刻(_LastTimeParameters)で頂点の処理をもう一度行い**、前の位置を出す。だから、風で揺れる草も、正しい動きの情報になる
- 前フレームの行列(unity_MatrixPreviousM)は、動かない物なら今の行列と同じでよい
- GPU Resident Drawer は「マテリアルに MotionVectors のパスがある」ときに、いつも HasMotion を付ける
- 動きの情報のパスは、もう一度草を描くことになる(重さが増える)。近くだけに付けると、重さを抑えられる

### 2.5 カメラの見分け方
- 選別のときの `BatchCullingContext.viewID.GetInstanceID()` が、カメラ(または光)のインスタンス ID
- `viewType` が Camera のときだけ、カメラごとの設定を使う

### 2.6 HDRP の DOTS インスタンシング
- 行列は 3x4(48 バイト)で、列ごとに並べる。絶対座標で渡す(HDRP がカメラ相対に直す)
- 値が無いマテリアルのプロパティは、マテリアルの値になる(HDRP/Lit の `UNITY_ACCESS_DOTS_INSTANCED_PROP_WITH_DEFAULT`)
- 環境光(SH)は Unity が自動で入れる(2023.1 から)。APV を使うときは APV から取る

---

## 3. 草をきれいに描く技術

| 技術 | 内容 | 扱い |
|---|---|---|
| 距離のフェード(ディザ) | 描く距離の手前で、ディザで少しずつ消す。半透明で混ぜるより軽い | シェーダーにある(TerrainGrass の Distance Fade Start / End) |
| LOD のディザのクロスフェード | 切り替えの瞬間に形が飛ばない | **作る**(2.2) |
| 間引きのディザ | 遠くで本数を減らすとき、1本ずつディザで消す。急に消えない | **作る**(LOD のフェードと同じ仕組みを使う) |
| 切り替え位置のばらつき | 全部が同じ線で切り替わると、境目が線に見える。1本ずつ少しずらす | **作る**(RandomizeLODTransition) |
| 風の動きの情報 | TAA で揺れる草がにじむのを防ぐ | **作る**(2.4) |
| 近くだけ影 | 遠くの草の影は、ほとんど見えない | 済 |
| 間引いたぶん、残った草を太らせる | 遠くの草が薄く見えないように、幅を広げる(Ghost of Tsushima で使われた、と言われている) | 今は作らない(行列を毎フレーム変える必要がある。シェーダー側でやるのがよい) |
| 草の色を地面の色に寄せる | 遠くほど、地面のテクスチャの色に近づける。継ぎ目が目立たない | 今は作らない(シェーダー側の仕事) |
| 草の法線を地面の法線に寄せる | 草が板に見えず、ふわっとした光り方になる | 今は作らない(シェーダー側の仕事) |
| 根元を暗くする(AO) | 根元を暗く、先を明るく | シェーダーにある(AO Scale) |
| 光の透過 | 逆光で草が光る | シェーダーにある(Translucent。少し重い) |

シェーダー側の技術(太らせる、色・法線を地面に寄せる)は、TerrainGrass の Shader Graph を直す必要がある。描画システムの次の段階として残す。

---

## 4. 出典

- [Flora Renderer ドキュメント](https://flora.magneticarcade.com/)(llms.txt の 33 ページ)
- [Flora Renderer – Unity Discussions](https://discussions.unity.com/t/released-flora-renderer/1670348)
- Unity GPU Resident Drawer のソース: `Library/PackageCache/com.unity.render-pipelines.core@*/Runtime/GPUDriven/`(InstanceCuller.cs、LODGroupDataPool.cs、LODRenderingUtils.cs、InstanceCullingBatcherBurst.cs)
- HDRP のソース: `Runtime/ShaderLibrary/ShaderVariables.hlsl`、`Runtime/RenderPipeline/ShaderPass/MotionVectorVertexShaderCommon.hlsl`
- [Procedural Grass in 'Ghost of Tsushima'(GDC 2021)](https://gdcvault.com/play/1027214/Advanced-Graphics-Summit-Procedural-Grass)
- [GodotGrass(Ghost of Tsushima の手法の再現)](https://github.com/2Retr0/GodotGrass)
- [GPU-Based Procedural Placement in Horizon Zero Dawn(GDC 2017)](https://www.guerrilla-games.com/read/gpu-based-procedural-placement-in-horizon-zero-dawn)
- [Unity Discussions: 草の距離フェード](https://discussions.unity.com/t/unity-terrain-grass-objects-is-being-rendered-as-chunks/1543542)
