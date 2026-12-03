# Selenium.Tests without a driver

These are the existing NUnit tests from the 2.0.9.0 sources. Milestone 3 counts them as the measure of compatibility: each Chrome fixture has to pass over the DevTools Protocol, as it does on the released 2.0.9.0 with chromedriver. Tests that do not pass are listed here with the reason.

Run them with:

```powershell
powershell -File tools\run-selenium-tests.ps1
```

The script:
- fetches NUnit 2.6.4;
- builds the suite in the `Test` configuration;
- runs the Chrome fixtures with no driver next to the DLL;
- fails only on failures that are not listed below.

## Result (2026-12-03, Chrome 158, Windows 11, headed)

| Build | Passed | Failed |
|---|---|---|
| This build, no driver | 69 of 70 (4 runs) | `ShouldAddAndDeleteCookies` |
| Released 2.0.9.0 with chromedriver 158 | 69 of 70 (2 runs) | `ShouldAddAndDeleteCookies` |

`ShouldSendAndReadCharsSIP` and `ShouldSendAndReadCharsSMP` are ignored by the suite itself and are not counted.

To get the 2.0.9.0 row:
1. Compile the same test sources against the released DLL. Leave out `TS_Zip`, `TS_Serialiser` and `TS_Excel`: they use internals that the release does not expose, and Excel.
2. Put chromedriver 158 next to the DLL.

## Known failures

| Test | Why |
|---|---|
| `TS_Manage.ShouldAddAndDeleteCookies` | The test adds a cookie that expires on 2017-06-15, so the browser drops it at once. The cookie count is 0 on any build and any browser after that date. The test is out of date; the library is not at fault. |

## Fixed to pass

The suite found these differences from chromedriver. All of them are fixed:

- **A script that opens an alert after it returns** (`TS_Alert`). The page stopped answering, and the next call waited 90 s. Now a call to a page blocked by a dialog ends at once with 26 (unexpected alert open), and a value with no elements in it needs no second call.
- **`return arguments;`** (`TS_ExecuteScript`). The value came back as a dictionary. It is now a list, as with chromedriver.
- **Shift + click on a link** (`TS_Windows`). The link opens a new window, but the command waited 60 s for the old page to load. It now waits only for a navigation in the current tab.
- **Keys typed into a window behind another one** (`TS_Element`, `TS_Keyboard`). The keys were sometimes lost: in 40 of 48 tries with six headed browsers open. Chrome now starts with chromedriver 158's switches, including `--disable-backgrounding-occluded-windows`.

## Not run

- The suite has no Edge fixture, so Edge is covered by the macro corpus (`tests/macros`) only.
- The fixtures for Firefox, Opera, IE and PhantomJS are out of scope: the DevTools translation is for Chrome and Edge.
