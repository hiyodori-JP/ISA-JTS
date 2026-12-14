# ISA JOINT TACTICAL SIMULATOR (ISA JTS)

北海道を舞台にした、航空機と歩兵の対戦シミュレーター(Unity 6 / HDRP / Fish-Net)。

- F-16C(飛行モデル・コックピット・アビオニクス・兵装)は [ISA Flight Core](https://github.com/hiyodori-JP/ISA-Flight-Core) から移植
- 200 km 四方の北海道の地形(Copernicus DEM)、旭川(RJEC)と帯広(RJCB)
- マルチプレイ: 青・赤チーム、空港を選んでエプロンから出る、撃墜・リスポーン
- 音声無線: 2 台の無線機(機上 UHF/VHF・携帯無線機)、地形と地平線で届き方が変わる、暗号なし
- M の地図(等高線・経緯線・距離と角度の道具)、HOTAS・OpenTrack、操作と音の設定

## 遊ぶ

[Releases](https://github.com/hiyodori-JP/ISA-JTS/releases) から `ISA-JTS-Launcher.zip` を落として `ISALauncher.exe` を起動します(.NET 9 デスクトップ ランタイムが必要)。
ランチャーがゲーム本体を落とし、新しい版が出たら更新します。参加・ホスト・専用サーバーもランチャーから。

| キー | 動作 |
|---|---|
| Esc | メニュー |
| M | 地図 |
| CapsLock / Y | 無線 1 / 2 で送信(押している間) |
| F2 | 無線のパネル |

## ソースから作る

このリポジトリにあるのは自作の部分だけです。**第三者のアセットは含みません**(Unity Asset Store の規約で配れないため)。
開くには次を自分で入手して `Assets/` に入れてください。無いものは見た目が欠けたり、プレハブの参照が外れたりします。

- Unity **6000.3.27f1**(HDRP)。Fish-Net 4.7.5 は Package Manager が Git から取ってきます
- 歩兵・銃・環境: Footsteps - Essentials、Basic Shooter Pack、M4A1 と ACOG のモデル、Military 系のモデル、
  NatureManufacture River Auto Material 3、AllSkyFree、Realistic Terrain Textures Lite、Procedural Terrain Painter
- 銃声などいくつかの効果音(`Assets/ISA/Sounds`)

### 地図のデータ

標高データは容量が大きいので入っていません。[Copernicus DEM GLO-30](https://spacedata.copernicus.eu/collections/copernicus-digital-elevation-model) の北海道のタイルを `GIS/raw/` に置いて

```
python -I GIS/tools/build_heightmap.py GIS/raw Assets/StreamingAssets/Maps/Hokkaido
```

### リリースを作る

```
powershell -File Tools/release.ps1 -Version v0.1.0 -Notes "変更点"
```

ゲーム(Unity のビルド)とランチャーを zip にして、GitHub Release の下書きを作ります(`-Publish` で公開)。

## ライセンス

GPL-3.0-or-later(`LICENSE`)。

- F-16 のコックピット計器の一部は FlightGear(FGData、[NikolaiVChr/f16](https://github.com/NikolaiVChr/f16))から、GPL-2.0-or-later。各フォルダの README を参照
- 地形: Produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved.
