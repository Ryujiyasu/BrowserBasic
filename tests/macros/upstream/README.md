# The original author's example macros (milestone 4)

Milestone 4 asks for real macros, run unchanged except for their URLs. The most widely copied SeleniumBasic macros are the ones its author shipped: `Examples/Excel/Examples.xlsm` is installed with SeleniumBasic, and many blog and Qiita macros start from it. It holds 96 procedures in 23 modules. It is BSD-3-Clause like the rest of this repository, so it can be run here as it is.

Macros from Qiita or blogs are **not** copied into this repository. Code posted on Qiita without a stated licence is only licensed for registered users to use (Qiita terms, article 7.3). That does not clearly cover redistribution. The patterns they use are covered by the self-authored corpus one folder up.

## What is changed, and only that

`run.ps1` copies the workbook and makes the replacements in `substitutions.tsv` in the copy's modules and sheet cells:

- **URLs:** each site the macros visit becomes a local stand-in on its own port (8801–8810). Each site keeps its own origin, so relative `Get "/intl/en/about/"` and `baseUrl` still work. The cookie domain that `Handle_Cookies` asserts becomes `localhost`.
- **Driver class:** `FirefoxDriver` and `IEDriver` become `ChromeDriver`, or `EdgeDriver` in an Edge run. Most examples were written for Firefox, which BrowserBasic does not drive.
- **`Debug.Assert 0`:** these are the author's stops for looking at the browser. They would hang an unattended run, so they are commented out. `Debug.Assert` lines that test a value are kept.

The modules that were changed are written to `results/modules/` before and after the replacements, so the run can be checked against the workbook.

## Which procedures run

`procedures.tsv` lists all 96 procedures, in the order they run:

- **66 run.** Some have notes on what they depend on.
- **30 are skipped,** each with its reason:
  - another browser: Firefox, Internet Explorer, Opera, PhantomJS, CEF;
  - an outside service: a Selenium server, an extension download;
  - IE's own dialogs;
  - Chrome 47's PDF plugin API;
  - the browser's default profile, which Chrome 136+ refuses to debug even with chromedriver;
  - no SeleniumBasic call at all.

## The stand-in sites

`sites/<host>/` holds pages written for this test. They contain only what the macros touch: the ids, names, link texts, titles, frames, dialogs and scripts they use. They are served by `serve.py`, which also reproduces:
- the sites' redirects;
- the-internet's basic authentication (admin / admin) and its session cookie;
- the upload form's POST;
- PDF links that download.

A few behaviours are deliberate, so that the macro can do what it was written to do:
- the Amazon results show a loading bar for 300 ms (`WaitNotElement`);
- the TinyMCE page has a small stand-in for the editor API the macro calls;
- the `/windows` page also links "Dropdown", which `Windows_Open_New_Tab` Ctrl+clicks.

## Running

The run needs:
- Excel;
- Python on PATH;
- a registered `Selenium.dll`.

```powershell
powershell -File tests\macros\upstream\run.ps1 -Browser chrome
powershell -File tests\macros\upstream\run.ps1 -Browser edge -Out tests\macros\upstream\results-edge
powershell -File tests\macros\upstream\run.ps1 -Only 'usage_window\.'   # a subset
```

**Results:**
- one line per procedure, written to `results/summary.md`;
- each procedure is `pass`, `fail` (with the error it raised) or `timeout`.

A procedure that does not return within `-TimeoutSec` (90 by default) is ended by closing Excel. The next procedure then gets a fresh Excel.

**How a procedure is called:** each module gets one function, `UpstreamRunOne`, added at its end. It calls the module's procedures by name, directly, under `On Error`.
- It does not use `Application.Run`. An error raised in a procedure started by `Application.Run` is not caught by the caller's `On Error`: VBA stops there, in a dialog nobody sees in a hidden Excel, and the run could only report a timeout.
- Checked in Excel 16 on 2026-12-04:
  - `Err.Raise` in a Public Sub, `Err.Raise` in a Private Sub and a division by zero all stopped there.
  - Called directly, they came back as `FAIL 1234 ...` and `FAIL 11 ...`.
- What is left as a timeout is a procedure that really does not return, or that stops on a `Debug.Assert`.

**Between procedures:**
- Browsers stay open while the next procedure is in the same module. `browsers_static` keeps one driver for three procedures.
- Browsers are stopped when the module changes.

**Browser processes:** the runner stops only the browser and driver processes that started during the run. Browsers that were already open are left alone.

**Baseline:** run it twice, once with the released 2.0.9.0 (and a matching chromedriver) registered and once with this build. Compare the two `summary.md` files. A procedure that fails on 2.0.9.0 too says something about the example, not about BrowserBasic.

## Results (2026-12-05)

Excel 16, Chrome 158.0.8127.108, Edge 158.0.4370.45. BrowserBasic was installed from master f786978.

| Run | Passed |
|---|---|
| 2.0.9.0 + chromedriver 158, Chrome | 57 of 66 |
| BrowserBasic, Chrome | 61 of 66 |
| BrowserBasic, Edge | 61 of 66 |

No procedure that passes on 2.0.9.0 fails on BrowserBasic, in Chrome or in Edge.

**Pass on BrowserBasic only (Chrome and Edge):**
- `browsers_debug.Connect_To_Chrome`: 2.0.9.0 fails with "no such window".
- `example_amazon.Search_Amazon`: on 2.0.9.0, Excel went away after 1.2 s (RPC server unavailable). Windows logged no crash; the cause is not known.
- `usage_dragdrop.Perform_DragAndDrop_HTML5`: 2.0.9.0 fails with a stale element reference.
- `usage_dragdrop.Perform_DropFile_HTML5`: 2.0.9.0 fails with "File not found".

**Fail on all three, with the same error:**
- `usage_download.Usage_Download_StaticLink`: the macro reads `navigator.userLanguage`, which only Internet Explorer has, and sends the empty value as a header (-2147012746).
- `usage_input.Handle_TinyMCE_Simulate`: the editor body is still empty when it is compared.
- `usage_screenshot.Take_ScreenShot_Element`: "Element outside of the screenshot."
- `usage_screenshot.Take_ScreenShot_Desktop`: times out. The desktop screenshot does not return from a hidden Excel; why is not known.
- `usage_wait.Should_Wait_For_Delegate`: "A function is expected" (`AddressOf` delegates).
