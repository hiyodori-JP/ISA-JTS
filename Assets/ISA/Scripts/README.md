# Scripts の構成

| フォルダ | 中身 |
|---|---|
| `Player/` | プレイヤー。`FpsPlayer`(本体・設定)を役割ごとのファイルに分けてある: `.Movement`(移動・姿勢・ジャンプ・スタミナ)、`.Camera`(視点・ADS・頭の揺れ・カメラの高さ・背骨の曲げ)、`.Lean`(リーン)、`.Audio`(体の音)、`.Animation`(アニメーション)、`.Debug`(診断ログ・スタミナの表示)。設定のデータ `PlayerDef`、一人称の体 `FirstPersonBody`(背骨・腕と足の IK・頭を消す)、入力 `FpsInput` |
| `Weapons/` | 武器。`WeaponSystem`(本体・持ち替え)を `.Shooting`(射撃)、`.Ammo`(弾薬・リロード)、`.Audio`(銃の音)、`.Pose`(構え・反動・揺れ)に分けてある。設定のデータ `WeaponDef`、弾 `Projectile`、曳光弾 `BulletTracer`、薬莢 `ShellCasing`、スコープ `PipScope`、ADS のボケ `ViewmodelBlur` |
| `Audio/` | 音。銃声 `GunshotAcoustics`(本体・設定)を `.Propagation`(伝わり方)、`.Reflections`(周りの様子)、`.Tail`(残響を鳴らす)、`.Synthesis`(残響・こだまの音を作る)、`.Crack`(弾の衝撃波)に分けてある。音のまとめ役 `SoundSystem`・設定 `SoundDef`・耳の処理 `ListenerFx`、壁の向こうの音 `SoundChannel`、AI が聞く音 `SoundEvents`、材質の判定 `Surfaces` |
| `Combat/` | 戦闘。体力 `Health`・部位 `HitZone`・体の状態 `CombatCondition`、撃たれたときの反応 `HitReaction`、制圧 `Suppression`、包帯 `BandageUser`、ラグドール `RagdollSwitch`、画面の効果 `ScreenFx`・`CombatChromaticAberration` |
| `Common/` | 共通の道具。バネ `Spring`、単位の表示 `UnitAttribute`、デバッグ表示 `DebugOverlay` |
| `UI/` | 画面の表示(弾数・射撃モード)と、マガジン・ダメージのインターフェース |
| `Foliage/` | 草・木・地面の描画(専用のアセンブリ)。仕様は `Foliage/SPEC.md` |
| `Editor/` | エディタの道具(アニメーターを作る、PlayerData の書き出し、単位の表示、URP → HDRP、Foliage の検証) |

一つのクラスを複数のファイルに分けたもの(`partial`)は、設定の項目(Inspector に出る値)を、すべて本体のファイル(`FpsPlayer.cs` など)に置いてある。
項目の名前は変えていないので、保存されている値はそのまま。

データ: `My Assets/Data/PlayerData.asset`(プレイヤー)、`My Assets/Weapons/WeaponsData/`(武器)、`My Assets/Data/SoundData.asset`(音。エディタでは自動で見つける。ビルドするときは、シーンの SoundSystem の Def に入れる)。銃以外のデータは、すべて `My Assets/Data` に置く。
