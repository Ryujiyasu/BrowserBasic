# Macro corpus

These are stand-ins for what real SeleniumBasic macros do. They are used to check, milestone by milestone, that existing macros keep working unchanged.

## Where they come from

On 2026-12-03 we looked at 57 real macros: 19 GitHub repositories and 38 Qiita articles. We tallied which members they use; the table is in the "優先順位" section of `CLAUDE.md`. Each macro here reproduces one of those common patterns, written from scratch:

- the login form;
- search and read the results;
- read a table into an array;
- pick from drop-downs;
- wait for something that appears late;
- frames, windows and dialogs;
- JavaScript, screenshots, options before Start, missing elements, page navigation, uploads;
- window size, mouse and keyboard actions, cookies and storage.

No code was copied from the sources, because their licences vary. Everything in this folder is BSD-3-Clause.

The pages they open are in `pages/` and are served locally. **No macro touches an outside site.**

| Macro | Pattern | Members |
|---|---|---|
| 01_login | log in and read the message | Start, Get, FindElementById/ByName, SendKeys, Click, Text, Title |
| 02_search_enter | type, press Enter, read every result | Keys.Enter, FindElementsByXPath/ByCss, Count, Item, Url |
| 03_scrape_table | table rows into an array | FindElementsByCss/ByTag, FindElementByXPath |
| 04_form_select | fill a form and send it | Clear, AsSelect.SelectByText/Value/Index, IsSelected, Submit |
| 05_wait_delayed | wait for late content | Find with timeout, Wait, IsElementPresent + By, WaitDisplayed |
| 06_frame | work inside an iframe | SwitchToFrame (name, index), SwitchToDefaultContent |
| 07_window | a link opens a second window | Windows.Count, SwitchToNextWindow, Close, SwitchToPreviousWindow |
| 08_script | run JavaScript | ExecuteScript with values, arguments and an element |
| 09_screenshot | save a screenshot | TakeScreenshot.SaveAs |
| 10_options | set the browser up before Start | AddArgument, SetPreference |
| 11_attributes | read attributes and states | Attribute, Value, IsDisplayed, IsEnabled, ByLinkText, ByClass, TagName |
| 12_alert | answer alert and confirm | SwitchToAlert, Text, Accept, Dismiss |
| 13_errors | what a missing element does | raise:=False → Nothing; Err.Number (printed as NOTE) |
| 14_navigation | move between pages | GoBack, GoForward, Refresh, Url |
| 15_upload | choose a file to upload | SendKeys of a path into input[type=file] |
| 16_actions_window | window size, mouse and keyboard actions, script timeouts, a table | Window.SetSize/Size/Maximize, Actions (Click, ClickDouble, ClickContext, DragAndDrop, KeyDown/KeyUp), Keyboard.SendKeys, Timeouts.Script, ExecuteAsyncScript, AsTable.Data |
| 17_session_state | what else a macro reads from the page | Manage.AddCookie/Cookies/DeleteCookieByName/DeleteAllCookies, Manage.StorageLocal, PageSource, ActiveElement, Location, Size, CssValue, Equals, SwitchToParentFrame |

## The author's own examples

`upstream/` runs the example workbook that SeleniumBasic's author shipped, `Examples/Excel/Examples.xlsm`, in Excel. It runs 66 of its 96 procedures against local stand-ins of the sites they visit. Only the URLs, the driver class and the author's `Debug.Assert 0` stops are changed. This is the real-macro check of milestone 4; see `upstream/README.md`.

## Running

```powershell
# Once, as administrator: register the build for COM (both bitnesses)
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe" /codebase /tlb Selenium\bin\Release\Selenium.dll
& "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\RegAsm.exe" /codebase Selenium\bin\Release\Selenium.dll

powershell -File tests\macros\run.ps1 -Browser chrome -Headless
```

Without administrator rights, register for the current user instead (HKCU, both bitnesses, type libraries included; `-Export` keeps a copy of the registration it replaces):

```powershell
powershell -File tools\register-user.ps1 -Export saved.reg -Dll Selenium\bin\Release\Selenium.dll
```

Chrome and Edge are driven without chromedriver by default. `SELENIUMBASIC_DRIVER=chromedriver` in the environment brings the driver back (the baseline run in CI uses it). `-Require <regex>` makes only the matching macros decide the exit code.

Results go to `tests/macros/results/`:
- one log per macro;
- `summary.md`.

A macro passes when it exits 0 and prints no `FAIL` line. `NOTE` lines record values worth keeping the same, such as the error number for a missing element. Compare them between the chromedriver baseline and the CDP build.

The sources are UTF-8. `run.ps1` hands cscript UTF-16 copies of them.

## The released 2.0.9.0 as the reference

The corpus and `probe_truth.vbs` also run on the released 2.0.9.0. This is how the answers of this build are checked against the original. The pages use only ES5, so that Chrome 47 can run them too.

2.0.9.0 is a .NET 2.0 assembly. On a PC with only .NET 4:
1. copy `cscript.exe` (and its `.mui` folders) to a folder of your own;
2. put a `cscript.exe.config` next to it:

```xml
<configuration>
  <startup useLegacyV2RuntimeActivationPolicy="true">
    <supportedRuntime version="v4.0"/>
  </startup>
</configuration>
```

3. register 2.0.9.0 for the current user, after keeping this build's registration with `tools\register-user.ps1 -Export`;
4. run with `-Cscript <that cscript.exe>`.

There are two reference setups:

- **2.0.9.0 with the chromedriver for the installed Chrome.** This is what macros run on today, and the main reference.
- **2.0.9.0 with the chromedriver 2.21 it shipped with,** started with `-Binary` on a Chromium 47 snapshot (build 352221). This is the 2016 behaviour.

`probe_attach.vbs` covers `SetCapability "debuggerAddress", "127.0.0.1:<port>"`, which attaches to a Chrome the user already opened with `--remote-debugging-port`. It starts that Chrome itself, on its own profile folder. Since Chrome 136 the default profile does not open the port, so a separate `--user-data-dir` is needed on any build.

Its checks hold what 2.0.9.0 with chromedriver 158 did (2026-12-04):
- The macro drives the open page.
- `Quit` leaves the browser and its page open.
- With nothing listening, `Start` raises 33 after 60 s ("cannot connect to chrome at ... from chrome not reachable").

Run it with `-Pattern '^probe_attach'`.

`probe_truth.vbs` prints `VALUE` lines for the cases the DevTools translation had to match. Run it with `-Pattern '^probe'` and compare the lines between the reference and this build.

Measured on 2026-12-03, Chrome 158, both references, this build on Chrome and Edge:

- Every macro passes on both references.
- The `VALUE` lines of this build match 2.0.9.0 with chromedriver 158, with three exceptions:
  - **Shift held with `Keyboard.SendKeys`:** chromedriver 158 drops the keys. This build types them shifted, as 2.21 did.
  - **Commands after the last window is closed:** with chromedriver 158, 2.0.9.0 cannot read the error and raises Err.Number 0. This build ends the session and raises 6, as 2.21 did.
  - **`LocationInView` on Edge:** Edge's viewport is shorter than Chrome's, so the value differs.

Edge reference, measured 2026-12-04 (Edge 158.0.4370.45, headed). It is 2.0.9.0 with msedgedriver 158 renamed to `edgedriver.exe`, the usual way to run `Selenium.EdgeDriver` today:

- 16 of 17 macros pass.
- `10_options` fails: the window is 945 px wide instead of 900. 2.0.9.0's EdgeDriver sends an empty `edgeOptions`: `AddArgument` (and `SetPreference`) never reach the browser, so `--window-size` has no effect.
- This build passes the same 17 macros, because it hands the arguments to Edge.
- `driver.Start` did not fail in 34 runs on this PC (17 on Chrome, 17 on Edge).

## Excel

`excel/CorpusExcel.bas` covers what only Excel can show: `AsTable.ToExcel` and `WebElements.Text.ToExcel` into a sheet, and the early-bound `Dim driver As New Selenium.ChromeDriver`. CI has no Excel, so run it on a Windows PC with Excel:

```powershell
powershell -File tests\macros\excel\run.ps1
```

`run.ps1` does the following:
- It serves the pages and starts a new Excel.
- It sets the reference to "Selenium Type Library", imports the module and runs `RunAllText`.
- It prints the PASS / FAIL lines and writes them to `excel\excel.log`.
- While it runs, it turns on "Trust access to the VBA project object model" for the current user, then sets it back.

By hand:
1. Import the module in the VBE.
2. Set a reference to "Selenium Type Library".
3. Run `RunAll` with the pages served as above. The results go to the Immediate window.

An error in one test is reported as a FAIL line, and the next test still runs. The file is saved in Shift_JIS (CP932), so the VBE imports it as is.

### Results (2026-12-04, Excel 16 64-bit, Chrome 158 headed, Windows 11)

| Build | Result |
|---|---|
| This build, installed with `SeleniumBasicSetup.iss`, no driver | 6 of 6 |
| Released 2.0.9.0 with chromedriver 158 | 6 of 6 |
| The same, with a second Excel running (one left over by automation, no workbook) | `early-bound login` passes. `TableToExcel` and `TextListToExcel` fail with 1004 (0x800A03EC) |

**Why 2.0.9.0 fails with a second Excel:** before it wrote to the range it was given, `ToExcel` took "the" running Excel from the running object table and read its `Worksheets`. That Excel was the other one, which had no workbook open.

**The fix in this build:** it writes to the range or sheet it is given (`Selenium\Internal\ExcelExt.cs`). With one Excel, both builds give the same result. The result changes only where 2.0.9.0 raised that error.
