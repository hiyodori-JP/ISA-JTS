# 統合フォリッジ描画システム 設計メモ

Flora Renderer 6(Magnetic Arcade)と同じ考え方で、Terrain の木・草と、置いた物(岩など)を、一つの仕組みでまとめて描く。
自作する。名前は仮に **Foliage**(フォルダ `Assets/My Assets/Scripts/Foliage/`)。

## 1. 目的と範囲

- 草原を見たときの FPS 低下(草原 約50 / 空 約150)をなくす。影は残す。
- **地面そのもの(高さ・地面のテクスチャ)は、Unity の Terrain のまま描く。** 置き換えるのは、Terrain の上に乗る物だけ。
- **Terrain は、これまでどおり「塗る道具」として使う。** 草も木も、Terrain のブラシで塗る。実行時に、塗った内容を読んで描く。
- このシステムが動いている間は、Terrain 側の木と草の描画を切る(`Terrain.drawTreesAndFoliage = false`)。木の当たり判定(TerrainCollider の Tree Colliders)は、そのまま Terrain が受け持つ。

## 2. Flora から取り入れるもの・入れないもの

| 機能 | 採用 | 理由 |
|---|---|---|
| BatchRendererGroup(BRG)で描く | する | Unity 6 の GPU Resident Drawer と同じ描き方。HDRP の Lit と Shader Graph が、そのまま使える |
| Terrain の木と草を読んで描く | する | Terrain で塗る作業を変えない |
| 距離で読み込む・捨てる(ストリーミング) | する | 草は数が多いので、カメラの近くの区画だけを持つ |
| LOD と、なめらかな切り替え(クロスフェード) | する | LODGroup の付いたプレハブに対応する |
| 距離で草を間引く(Range Density) | する | 今の草には LOD がない。遠くほど本数を減らし、残りを少し大きくして、すき間を隠す |
| 影の距離の上限・影に使う LOD | する | 影は残すが、遠くの草は影を落とさない。影は粗い LOD で描く |
| カメラごとの選別 | する | メイン・スコープ・シーンビュー・影の各段(カスケード) |
| 草の量を調べる(クエリ) | する | ボットの「草に隠れているか」の判定に使う |
| GPU の隠れ判定(オクルージョン) | 後回し | 見通しのいい屋外では、判定の処理のほうが重くなることがある(Flora の資料にも書かれている) |
| 原点のずらし(Origin Shift) | しない | マップはそこまで広くない |
| SpeedTree の風 | しない | 使っていない |

## 3. 全体の構成

```
FoliageSystem(シーンに1つ)
 ├ BatchRendererGroup を1つ持つ。メッシュとマテリアルを登録する
 ├ InstanceStore   … 全インスタンスの位置・回転・大きさ・種類・乱数(NativeArray の SoA)
 │                    区画(例: 32m 四方)ごとに分けて持つ
 ├ GPU バッファ    … 各インスタンスの行列(3x4 に詰める)と、追加の値(乱数・色のばらつき)
 ├ Sources(読み込み元)
 │   ├ TerrainTreeSource   … TerrainData.GetTreeInstances(全部を最初に読む)
 │   ├ TerrainDetailSource … 草。カメラの近くの区画だけ、
 │   │                       TerrainData.ComputeDetailInstanceTransforms で、Unity と同じ位置に作る
 │   └ PlacedSource        … 手で置いたプレハブ(岩など)を変換したもの(後の段階)
 └ Culling(BRG の OnPerformCulling で、カメラ・影の段ごとに呼ばれる)
     Burst のジョブで:
     区画の視錐台判定 → インスタンスの視錐台・距離判定 → LOD 選び → 間引き → 描く命令を作る
     影の視点では: 影の距離の上限、影用の LOD、影の段(cullingSplits)ごとの判定
```

- 選別は、まず CPU(Burst のジョブ、複数スレッド)で行う。それで重ければ、草だけ GPU の選別(コンピュートシェーダー + `BatchDrawCommandIndirect`)に移す。
- 描く命令は、(メッシュ, マテリアル, LOD, 影を落とすか)の組ごとにまとめる。

## 4. LOD

- プレハブに LODGroup があれば、各 LOD のメッシュと切り替えの高さ(画面に対する大きさ)を読む。
- LODGroup がなければ、メッシュ1つとして扱う(今の草はこれ)。
- 切り替えの境目は、インスタンスごとに少しずらす(全部が同じ線で切り替わると、境目が見える)。
- クロスフェードは BRG のクロスフェード(`BatchDrawCommandFlags` の LOD クロスフェード)を使う。シェーダー側は `LOD_FADE_CROSSFADE` のディザ。
- 草の間引き: 距離が離れるほど、残す割合を下げる。消える草は、いきなり消さず、ディザで薄くする。

## 5. シェーダーとマテリアル

- BRG で描くには、シェーダーの全パスが `DOTS_INSTANCING_ON` に対応している必要がある。
  - HDRP/Lit、HDRP の Shader Graph は対応している。TerrainGrass の Shader Graph も、DOTS Instancing がオン。
- 草の位置ごとの値(乱数など)は、Shader Graph のプロパティを「Hybrid Per Instance」にして渡す。
- ビルドしたときに、必要なシェーダーの種類が削られないよう、Project Settings の設定が要る(下の「7. 設定」)。

## 6. ゲームとのつながり

- **草に隠れているか**: CPU 側に、すべての草の位置がある。目と目標を結ぶ線の近くの草の量を数える関数を用意する(ボットの視界に使う)。
- **弾**: 草は弾を止めない(当たり判定なし)。
- **木の当たり判定**: Terrain の TerrainCollider に任せる。

## 7. 設定(作り始める前に、Unity の画面でやること)

| 場所 | 設定 | 今 | 変える値 |
|---|---|---|---|
| Project Settings → Graphics | BatchRendererGroup Variants | Strip if Entities Graphics is not installed(`m_BrgStripping: 0`) | **Keep All** |
| HDRP Asset → Rendering | GPU Resident Drawer | オフ(`mode: 0`) | オフのまま(このシステムとは別物。普通の MeshRenderer 用) |

- Burst(1.8.30)と Collections(2.6.8)は、ほかのパッケージにくっついて、すでに入っている。コードから使うので、Package Manager で直接入れておく(バージョンは今のまま)。
- 確認済み(Unity 6000.3.21f1): `BatchRendererGroup`、`BatchDrawCommandIndirect`、`BatchDrawCommandFlags`、`cullingSplits`、`TerrainData.ComputeDetailInstanceTransforms`、`TerrainData.GetTreeInstances`、`Terrain.drawTreesAndFoliage` が使える。

## 8. 作る順番

| 段階 | 内容 | できたら確かめること |
|---|---|---|
| 0 | 準備(この設計、設定) | — |
| 1 | FoliageSystem と BRG。Terrain の木を、LOD なしで描く | HDRP で正しく描ける。影が出る。マテリアルが正しい |
| 2 | 草。区画ごとの読み込み・捨てる処理。`ComputeDetailInstanceTransforms` で、Unity と同じ位置に置く | 見た目が今の草と同じ。FPS を比べる |
| 3 | Burst による選別。カメラ・影の段ごと。描く距離・影の距離の上限 | スコープを覗いたときも正しい。FPS |
| 4 | LOD・クロスフェード・草の間引き・影用の LOD | 境目が見えない。FPS |
| 5 | 置いたプレハブの変換。草に隠れているかの判定 | ボットの視界に使える |
| 6(必要なら) | 草の選別を GPU に移す。GPU の隠れ判定 | CPU の負荷 |

## 9. プロトタイプ(今あるもの)

ファイル: `Foliage.asmdef`(unsafe を許す専用のアセンブリ)、`FoliageSystem.cs`、`FoliageCulling.cs`。

できること:
- Terrain の草(メッシュの Detail)を、カメラの近くの区画だけ読み込んで描く。`ComputeDetailInstanceTransforms` で、Unity と同じ位置・大きさ・向きに置く
- Terrain の木を、区画(既定 64m)・種類ごとにまとめて描く(LODGroup は LOD0 だけ)
- カメラ・影の段ごとに、Burst のジョブで選別する(区画の箱 → 1本ずつの球)
- 草の影の距離の上限(既定 30m)
- 動いている間は、Terrain の木と草の描画を切り、止めると元に戻す

まだ無いもの: LOD の切り替え、草の間引き、風のモーションベクトル、置いたプレハブ、草に隠れているかの判定、テクスチャの草(Grass Texture)。

仮定していること(実機で確かめる):
- `DetailInstanceTransform` の位置は、Terrain の中の座標(Terrain の位置を足している)。今のマップは Terrain が原点なので、どちらでも同じ
- `rotationY` はラジアンとして扱う(度でも、向きがばらばらになるのは同じ)

使い方:
1. シーンに空のオブジェクトを作り、`FoliageSystem` を付ける
2. 再生する。Inspector の「状態」で、読み込んだ区画・インスタンスの数が見える
3. 比べるときは、`FoliageSystem` のチェックを外す(Terrain の描画に戻る)

## 10. 測り方

- 同じ場所・同じ向きで比べる(草原を見る / 空を見る)。今の値: 草原 約50 FPS、空 約150 FPS(Depth Offset をオフにする前)。
- Profiler(CPU と GPU)、Frame Debugger(描く命令の数)、Rendering Debugger。
- メインカメラだけのとき、スコープを覗いたときの両方。
