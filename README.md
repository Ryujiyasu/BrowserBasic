# BrowserBasic

**既存の SeleniumBasic マクロを 1 行も直さずに、chromedriver なしで Chrome / Edge を動かす。**

BrowserBasic は [florentbr/SeleniumBasic](https://github.com/florentbr/SeleniumBasic)（v2.0.9.0, 2016）のフォークです。
VBA・VBScript から使う部品（`Selenium.ChromeDriver` などの ProgID、型ライブラリ、メンバー、エラー番号）はそのままに、
中身だけを入れ替えました。ブラウザとは chromedriver を介さず、Chrome DevTools Protocol で直接やり取りします。

*English: BrowserBasic is a drop-in replacement for SeleniumBasic 2.0.9.0. Existing VBA / VBScript macros run
unchanged against Chrome and Edge, with no chromedriver: the library talks to the browser over the Chrome DevTools
Protocol. Same ProgIDs, type library and error numbers; requires .NET Framework 4.8.*

## なぜ作ったか

SeleniumBasic 2.0.9.0 には、いま次の問題があります。

- **ドライバのバージョンずれ** — Chrome / Edge が更新されるたびに chromedriver を差し替えないと
  `session not created` で止まる
- **2026-10 の Windows 更新 KB5127936 で `Start` が止まる**（[florentbr/SeleniumBasic#299](https://github.com/florentbr/SeleniumBasic/issues/299)）
- **.NET Framework 3.5 が必要** — Windows 11 の新しい版では標準機能でなくなった
  （[Microsoft の告知](https://devblogs.microsoft.com/dotnet/dotnet-framework-3-5-moves-to-standalone-deployment-in-new-versions-of-windows/)）

BrowserBasic はドライバを使わないのでバージョンずれが起きず、.NET Framework 4.8（Windows 10 1903 以降は標準搭載）で動きます。

## 使い方

### 1. インストーラを落とす

[Releases](https://github.com/Ryujiyasu/BrowserBasic/releases) の最新版の **Assets** から `BrowserBasic-<版>.exe` を落とします。

<img src="docs/images/install/1-download.png" alt="Releases ページの Assets。BrowserBasic-0.9.0.exe を選ぶ" width="640">

インストーラにはまだコード署名がないため、Edge では「一般的にダウンロードされていません」と出て、保存が止まることがあります。
ダウンロード一覧で「…」→「保存」を押し、次の画面で「削除」の横の ∨ →「保持する」を選んでください。

<img src="docs/images/install/8a-edge-save.png" alt="Edge のダウンロード一覧。「…」メニューの「保存」" width="497"> <img src="docs/images/install/8b-edge-keep.png" alt="Edge の確認画面。「削除」の横の ∨ から「保持する」" width="348">

### 2. インストーラを実行する

管理者権限は要りません。自分のユーザーにだけ入ります。

- インストーラにはまだコード署名がありません。「Windows によって PC が保護されました」と出たら、
  「詳細情報」を押してから「実行」を押してください。
- 同じユーザーに入っている SeleniumBasic 2.0.9.0 は、自動で取り除かれます。
- インストール先は、既存の参照設定を活かすため、従来どおり `%LOCALAPPDATA%\SeleniumBasic` です。

1. 言語を選んで「OK」
2. 使用許諾（BSD-3-Clause）に「同意する」を選んで「次へ」
3. コンポーネントはそのままで「次へ」
4. 「インストール」
5. 「完了」

<p>
<img src="docs/images/install/2-language.png" alt="言語の選択" width="300">
<img src="docs/images/install/3-license.png" alt="使用許諾契約書の同意。同意するを選ぶ" width="400">
<img src="docs/images/install/4-components.png" alt="コンポーネントの選択。そのまま次へ" width="400">
<img src="docs/images/install/5-ready.png" alt="インストール準備完了。インストール先は %LOCALAPPDATA%\SeleniumBasic" width="400">
<img src="docs/images/install/6-finish.png" alt="セットアップウィザードの完了" width="400">
</p>

### 3. 既存のマクロをそのまま実行する

マクロは直しません。参照設定（Selenium Type Library）も `CreateObject("Selenium.ChromeDriver")` もそのままで動きます。
SeleniumBasic を使っていたブックなら、VBE の「ツール」→「参照設定」で、もう Selenium Type Library に印が付いています。
新しく書くときだけ、ここで印を付けてください。

<img src="docs/images/install/7-references.png" alt="VBE の参照設定で Selenium Type Library に印が付いている" width="460">

```vba
Dim driver As New Selenium.ChromeDriver
driver.Start "chrome"
driver.Get "https://example.com/"
Debug.Print driver.Title
driver.Quit
```

インストーラは `tools\build-setup.ps1` で自分でビルドすることもできます（Visual Studio Build Tools と Inno Setup 6 が必要）。

### chromedriver 方式に戻すには

環境変数 `SELENIUMBASIC_DRIVER=chromedriver` を設定すると、すべてのマクロが従来のドライバ方式で動きます
（マクロごとなら `driver.SetCapability "seleniumbasic:driver", "chromedriver"`）。
インストーラはドライバを含まないので、このときは chromedriver.exe / edgedriver.exe を自分でインストール先に置いてください。

## 対応範囲

- **Chrome と Edge** に対応します。Firefox・IE・Opera・PhantomJS には手を入れていません
  - IE と PhantomJS はブラウザ自体の提供が終わっています。headless で動かしたいときは Chrome に `AddArgument "--headless=new"` を
  - Firefox 用に書かれたマクロ（本家の Examples の多く）は、`FirefoxDriver` を `ChromeDriver` か `EdgeDriver` に書き換えれば動くことがほとんどです。
    2.0.9.0 の FirefoxDriver は今の Firefox ではもともと動きません
- 既に開いている Chrome への接続（`SetCapability "debuggerAddress", "127.0.0.1:9222"`）にも対応します
- 互換の確かめ方と結果は [tests/macros/README.md](tests/macros/README.md) にあります。
  実際のマクロでよく使われる操作を VBScript / Excel マクロで再現し、元の 2.0.9.0 + chromedriver と結果を突き合わせています

## SeleniumVBA との違い

VBA からブラウザを動かす OSS には、ほかに [SeleniumVBA](https://github.com/GCuser99/SeleniumVBA)（GCuser99 氏）があります。
SeleniumBasic とは別のライブラリで、目的が違います。

| | BrowserBasic | SeleniumVBA |
|---|---|---|
| 目的 | SeleniumBasic 2.0.9.0 の既存マクロをそのまま動かす | VBA から WebDriver を使うための新しいライブラリ |
| SeleniumBasic のマクロ | 1 行も直さずに動く（ProgID・型ライブラリ・メンバー・エラー番号が同じ） | 書き直しが必要（`WebDriver` クラスの `StartChrome` / `OpenBrowser` / `NavigateTo` など、別のオブジェクトモデル） |
| ブラウザとのやり取り | ドライバなし。Chrome DevTools Protocol で直接 | chromedriver などの WebDriver を使う。ブラウザに合う版を自動でダウンロード |
| 対応ブラウザ | Chrome、Edge | Chrome、Edge、Firefox |
| 配布形態 | COM の DLL とインストーラ（管理者権限不要） | VBA ソース入りの Excel ブック / Access DB、または twinBASIC 製の ActiveX DLL |
| 必要なもの | .NET Framework 4.8 | ブックなら追加なし。ドライバの取得にはインターネット接続が必要（取得済みならオフラインでも起動） |
| ライセンス | BSD-3-Clause | MIT |

SeleniumBasic で書いたマクロが手元にあるなら BrowserBasic を、これから新しく書くなら SeleniumVBA も選択肢です。
SeleniumVBA には WebDriver BiDi で SPA の待ちを扱う拡張（[hanamichi77777/WebDriver-BiDi-for-SeleniumVBA](https://github.com/hanamichi77777/WebDriver-BiDi-for-SeleniumVBA)）もあります。

## 既知の制約

- **Chrome 136 以降、普段使いのプロファイル（既定のユーザーデータフォルダ）ではリモートデバッグが無効**です
  （[Chrome の告知](https://developer.chrome.com/blog/remote-debugging-port)）。
  `SetProfile` で普段のプロファイルを指定してログイン状態を使い回すマクロは、BrowserBasic でも chromedriver でも動きません。
  別のプロファイルフォルダを指定すれば動きます
- 会社のポリシーで `RemoteDebuggingAllowed` が無効にされている環境では、BrowserBasic もドライバ方式も動きません
- .NET Framework 4.8 が必要です

## 名前とライセンス

- BSD-3-Clause です。元の作者 Florent BREHERET（florentbr）の著作権表示は [LICENSE.txt](LICENSE.txt) にそのまま残しています
- ProgID・型ライブラリ名の「Selenium」は既存マクロとの互換のために残しているもので、
  BrowserBasic は Selenium プロジェクト（Software Freedom Conservancy）とも florentbr 氏とも関係ありません
