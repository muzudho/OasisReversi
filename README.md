# OasisReversi

ゲームオアシス v5.0.0向けの古典リバーシのローカル対局アプリ。C#、MonoGame、MITライセンス。

## ビルド

隣接フォルダーに `KifuwarabeReversiEbonite` と `KifuwarabeGo2026` を置く。`dotnet build -c Release`。既定のエンジンは Release のエボナイトDLL、またはアプリの engines/Ebonite 配下のDLL。

- 引数なし: 人間（青）対エボナイト（琥珀）。合法手に小さな明色の印が出る。横・縦1〜19の盤、中央の最大2×2マスは空盤から交互配置。右側の±で次局の盤サイズと持ち石（∞または1〜面積）を設定できる。双方有限なら合計は盤面積以下。
- `--register-package`: エンジン、基準・角優先の比較エントリー、ローカルアプリを登録する。
- `--register-with-game-oasis`: ローカルアプリ登録と棋譜保存フォルダー通知。
- `--game-oasis-launch`、`--game-oasis-league-match`、`--game-oasis-check-engine-protocol`: 共通の起動・リーグ・プロトコル確認契約。
- `--self-play <新規出力フォルダー> [横 縦 [青の持ち石 琥珀の持ち石]]`: 基準版対角優先の試験対局。
- `--engine <DLL/EXE>`: 対局相手の明示指定。

## ローカルリーグの対局ルール

- 固定では各エントリーの従来の盤サイズ・持ち石設定を使用する。
- ランダムでは横・縦をそれぞれ5〜13、持ち石を整数10〜30個、または盤面積の25〜75%（端数切り上げ）から抽選する。抽選した双方の持ち石の合計が盤面積以下になる組み合わせを採用する。
- 持ち石の決め方もランダムにできる。この場合、対局の組ごとに整数・割合を同じ確率で選ぶ。
- 混合では固定の組とランダムの組を交互に実行する。先後交換の指定がある場合は2局とも同じルールを使う。抽選はリーグの保存先の識別子と組番号から再現可能にする。
- JSONの `leagueRules` に選択モード、実際のモード、持ち石の抽選方法、組番号、乱数シードと割合を記録する。実際の盤サイズと石数は従来どおり `width`、`height`、`blueStock`、`amberStock` に記録する。

棋譜は GGF と JSON。表示色の青／琥珀はデータ交換上のB／W（先手／後手）に対応する。GGFのBOは中央配置直後、JSONには古典配置の最初の着手とパスも含まれる。任意盤サイズと有限持ち石はJSONに記録し、GGFには独自拡張を用いる。外部ソフトのGGF互換性は8×8・無制限の形式が対象。対局エンジンのバージョン、バイナリーSHA256、設定、手数を保持。作戦オプションはエンジンが返す UniversalForms v1 の定義を用いて検証する。

ビルドに GameOasis.Shared (MIT) と MonoGame WindowsDX (Microsoft Public License)、SharpDX (MIT 等) を使用。[MonoGameのライセンス](https://github.com/MonoGame/MonoGame/blob/develop/LICENSE.txt)。

盤図・描画・思考規約の実装は独自制作。赤褐色のエボナイト板材をイメージした模様をプログラムで生成する。
