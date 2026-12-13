# Scale Atelier の動作証跡

Windows x64 ビルドを撮影モードで起動し、操縦役が 60 Hz の固定 Tick で 5 区画を通過した（合計 1,648 Tick ＝ 27.5 秒、掴む・離す 14 回）。1280×720、JPEG 品質 85。HUD の字体は Windows 標準の BIZ UDPゴシック。

同じビルド（Build GUID `271b76a47af0470591a67a750edb465f`）を 2 回起動して撮影し、撮影記録 `20261213T072306Z-8f5dc540` と `20261213T072325Z-c4bdcdd5` で 10 枚すべての SHA-256、撮影時点の注記、記録値が一致した（1 回目の記録は次の公開で消える）。10 枚の SHA-256 に重複はない。

- [タイトルと操作案内](captures/d1750fd4a6df61ee/00-title.jpg)
- [区画 1 の紹介（区画名と遠回しな一言）](captures/d1750fd4a6df61ee/01-intro.jpg)
- [区画 1：段の前の壁を見て箱を辺 1.12 m に広げる（離す直前）](captures/d1750fd4a6df61ee/02-climb-aim.jpg)
- [区画 1：大きくした箱に乗って段へ](captures/d1750fd4a6df61ee/03-climb-step.jpg)
- [区画 2：小窓越しに奥の受け皿を見て箱を広げる](captures/d1750fd4a6df61ee/04-window-aim.jpg)
- [区画 3：遠くを見て辺 2.27 m にし、受け皿に乗せる](captures/d1750fd4a6df61ee/05-weight-aim.jpg)
- [区画 3：受け皿の上の箱と、その左奥に開いた扉](captures/d1750fd4a6df61ee/06-weight-door.jpg)
- [区画 4：幅 5 m の穴の底へ、向こう岸の壁に当てて大きく落とした箱（足場）に乗ったところ](captures/d1750fd4a6df61ee/07-bridge.jpg)
- [区画 5：箱 B に乗り、開いた段の上の扉へ](captures/d1750fd4a6df61ee/08-finale.jpg)
- [全区画の通過と区画ごとの記録（ヒントを見たかを含む）](captures/d1750fd4a6df61ee/09-result.jpg)
- [現在の撮影記録](current.json)

テスト（2026-12-13）：Core 27 件・App 29 件（.NET）、Unity EditMode 130 件・PlayMode 21 件（Mono）がすべて通過。5 区画の最終ハッシュは .NET と Mono で同じ固定値。`dev build 086` も通過した。
