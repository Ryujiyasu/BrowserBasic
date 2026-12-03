// Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).

using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using SysCollections = System.Collections.Generic;

namespace Selenium.Core.Cdp {

    /// <summary>
    /// A JSON Wire Protocol error to answer with, as chromedriver would.
    /// </summary>
    class WireError : Exception {
        public readonly int Status;
        public WireError(int status, string message) : base(message) { Status = status; }
    }

    /// <summary>
    /// Answers the JSON Wire Protocol commands of a session by driving Chrome or
    /// Edge over the DevTools Protocol, in place of chromedriver. It takes the
    /// same (method, relative URI, parameters) as RemoteServer and answers with
    /// the same {"status", "value"} dictionaries, so the layers above
    /// (WebDriver, WebElement, SearchContext...) run unchanged.
    /// </summary>
    class CdpServer : IRemoteServer, IDisposable {

        const string OBJECT_GROUP = "seleniumbasic";

        private readonly string _browserName;    // "chrome" or "msedge"
        private readonly int _timeout;           // for one DevTools command, in ms

        private CdpBrowser _browser;
        private CdpConnection _conn;
        private CdpKeyboard _keyboard;
        private string _wireSessionId;
        // Set when the last window was closed: the session is over, as with
        // chromedriver, and only its deletion (Quit) still answers.
        private bool _sessionEnded;
        // Frames of any window between the start and the end of a load (OnEvent).
        private readonly SysCollections.HashSet<string> _loadingFrames = new SysCollections.HashSet<string>();

        // The window (page target) commands apply to; all three are null once
        // it is closed, until the macro switches to another window.
        private string _pageSession;
        private string _targetId;
        private string _mainFrameId;

        // Window handles (target ids) in the order they were first seen, and
        // the DevTools session and main frame of each window attached to.
        private readonly SysCollections.List<string> _handles = new SysCollections.List<string>();
        private readonly SysCollections.Dictionary<string, string[]> _attached = new SysCollections.Dictionary<string, string[]>();

        // The frame commands apply to: the backendNodeIds of the FRAME/IFRAME
        // elements from the top document down; empty for the top document.
        // Replaced, never changed in place (the event thread resets it).
        private volatile int[] _frames = new int[0];

        // Mouse state for the session's mouse (moveto, click, buttondown...)
        private double _mouseX, _mouseY;
        private int _mouseButtons;

        private int _timeoutPageLoad = 60000;
        private int _timeoutScript = 30000;

        // JavaScript dialog (alert, confirm, prompt) currently open in the page
        private readonly ManualResetEvent _dialogOpened = new ManualResetEvent(false);
        private volatile string _dialogMessage;
        private string _promptText;

        private volatile bool _loading;
        private readonly ManualResetEvent _navigationStarted = new ManualResetEvent(false);

        private RequestMethod _lastMethod;
        private string _lastUri;
        private Dictionary _lastParams;

        public CdpServer(string browserName, int timeout) {
            _browserName = browserName;
            _timeout = timeout;
        }

        #region IRemoteServer

        public Dictionary GetStatus() {
            return (Dictionary)Send(RequestMethod.GET, "/status")["value"];
        }

        public List GetSessions() {
            return (List)Send(RequestMethod.GET, "/sessions")["value"];
        }

        public void ShutDown() {
            Dispose();
        }

        public Dictionary Send(RequestMethod method, string relativeUri) {
            return Send(method, relativeUri, null);
        }

        public Dictionary SendAgain() {
            return Send(_lastMethod, _lastUri, _lastParams);
        }

        public Dictionary Send(RequestMethod method, string relativeUri, Dictionary param) {
            // The parameters are live objects (string[], WebElement...). Round-trip
            // them through JSON so that this server reads exactly what a driver
            // would have received over HTTP.
            if (param != null)
                param = (Dictionary)Serializer.JSON.Parse(Serializer.JSON.Serialize(param).ToString());

            _lastMethod = method;
            _lastUri = relativeUri;
            _lastParams = param;

            var response = new Dictionary();
            object value = null;
            int status = 0;
            try {
                value = Execute(method, relativeUri ?? "", param ?? new Dictionary());
            } catch (WireError ex) {
                status = ex.Status;
                value = ErrorValue(ex.Message);
            } catch (CdpException ex) {
                status = IsStale(ex.Message) ? 10 : 13;
                value = ErrorValue((status == 10 ? "stale element reference: " : "unknown error: ") + ex.Message);
            } catch (TimeoutException ex) {
                status = 21;
                value = ErrorValue("timeout: " + ex.Message);
            } finally {
                ReleaseObjects();
            }

            if (_wireSessionId != null)
                response.Add("sessionId", _wireSessionId);
            response.Add("status", status);
            response.Add("value", value);
            RemoteServer.ThrowOnError(response);
            return response;
        }

        #endregion

        private static Dictionary ErrorValue(string message) {
            var d = new Dictionary();
            d.Add("message", message);
            return d;
        }

        private static bool IsStale(string message) {
            return message.IndexOf("No node with given id", StringComparison.OrdinalIgnoreCase) != -1
                || message.IndexOf("Could not find node", StringComparison.OrdinalIgnoreCase) != -1
                || message.IndexOf("Cannot find context", StringComparison.OrdinalIgnoreCase) != -1
                || message.IndexOf("Could not find object", StringComparison.OrdinalIgnoreCase) != -1
                || message.IndexOf("No node found", StringComparison.OrdinalIgnoreCase) != -1;
        }

        /// <summary>
        /// Routes a JSON Wire command. Returns the "value" of the answer.
        /// </summary>
        private object Execute(RequestMethod method, string uri, Dictionary p) {
            string[] seg = uri.Trim('/').Split('/');
            if (seg[0] == "status")
                return StatusValue();
            if (seg[0] == "sessions") {
                var list = new List();
                if (_wireSessionId != null) {
                    var s = new Dictionary();
                    s.Add("id", _wireSessionId);
                    list.Add(s);
                }
                return list;
            }
            if (seg[0] == "shutdown") {
                Dispose();
                return null;
            }
            if (seg[0] != "session")
                throw Unknown(method, uri);

            if (seg.Length == 1) {
                if (method != RequestMethod.POST)
                    throw Unknown(method, uri);
                return NewSession(p);
            }

            if (_wireSessionId == null || seg[1] != _wireSessionId)
                throw new WireError(6, "invalid session id");
            if (_sessionEnded) {
                if (seg.Length == 2 && method == RequestMethod.DELETE) {
                    CloseBrowser();
                    return null;
                }
                throw new WireError(6, "no such session");
            }

            if (seg.Length == 2) {
                if (method == RequestMethod.DELETE) {
                    CloseBrowser();
                    return null;
                }
                throw Unknown(method, uri);
            }

            string cmd = seg[2];
            string path0 = string.Join("/", seg, 2, seg.Length - 2);
            switch (method + " " + path0) {
                case "GET alert_text":
                    return RequireDialog();
                case "POST alert_text":
                    RequireDialog();
                    _promptText = p.Get("text", "") as string;
                    return null;
                case "POST accept_alert":
                    CloseDialog(true);
                    return null;
                case "POST dismiss_alert":
                    CloseDialog(false);
                    return null;
                case "POST timeouts":
                    SetTimeout(p);
                    return null;
                case "GET window_handle":
                    RequireWindow();
                    return _targetId;
                case "GET window_handles":
                    return WindowHandles();
                case "POST window":
                    SwitchToWindow(p.Get("name", "") as string ?? "");
                    return null;
            }
            if (_dialogMessage != null) {
                // 26 for every command, the dialog left open for the macro to
                // answer (2.0.9.0 with chromedriver 2.21 and 158).
                throw new WireError(26, "unexpected alert open: {Alert text : " + _dialogMessage + "}");
            }

            string elementId = null;
            string sub = null;
            if (cmd == "element" && seg.Length >= 4 && seg[3] != "active") {
                elementId = seg[3];
                sub = seg.Length >= 5 ? string.Join("/", seg, 4, seg.Length - 4) : "";
            }

            if (elementId != null)
                return ExecuteElement(method, uri, elementId, sub, p);

            string path = string.Join("/", seg, 2, seg.Length - 2);
            switch (method + " " + path) {
                case "POST url":
                    Navigate((string)p.Get("url", ""));
                    return null;
                case "GET url":
                    WaitPendingNavigation();
                    return Evaluate("location.href");
                case "GET title":
                    WaitPendingNavigation();
                    return Evaluate("document.title");
                case "POST element":
                    WaitPendingNavigation();
                    return FindElement(DocumentObject(), p, false);
                case "POST elements":
                    WaitPendingNavigation();
                    return FindElement(DocumentObject(), p, true);
                case "POST element/active":
                    WaitPendingNavigation();
                    return ElementValue((string)((Dictionary)CallOn(DocumentObject(), CdpScripts.ACTIVE_ELEMENT, false))["objectId"]);
                case "POST execute":
                    WaitPendingNavigation();
                    return ExecuteScript(p, false);
                case "POST execute_async":
                    WaitPendingNavigation();
                    return ExecuteScript(p, true);
                case "POST frame":
                    WaitPendingNavigation();
                    SwitchToFrame(p.Get("id", null));
                    return null;
                case "POST frame/parent":
                    if (_frames.Length != 0) {
                        var parent = new int[_frames.Length - 1];
                        Array.Copy(_frames, parent, parent.Length);
                        _frames = parent;
                    }
                    return null;
                case "DELETE window":
                    CloseWindow();
                    return null;
                case "GET screenshot":
                    WaitPendingNavigation();
                    return Page("Page.captureScreenshot", P("format", "png"))["data"];
                case "POST back":
                    History(-1);
                    return null;
                case "POST forward":
                    History(1);
                    return null;
                case "POST refresh":
                    Reload();
                    return null;
                case "GET source":
                    WaitPendingNavigation();
                    return CallOn(DocumentObject(), CdpScripts.PAGE_SOURCE, true);
                case "GET cookie":
                    return GetCookies();
                case "POST cookie":
                    AddCookie(p.Get("cookie", null) as Dictionary);
                    return null;
                case "DELETE cookie":
                    foreach (Dictionary c in GetCookies())
                        DeleteCookie((string)c["name"]);
                    return null;
                case "POST keys":
                    TypeKeys(p, false);
                    return null;
                case "POST moveto":
                    MoveMouse(p);
                    return null;
                case "POST click":
                    MouseClick(p, 1);
                    return null;
                case "POST doubleclick":
                    MouseClick(p, 2);
                    return null;
                case "POST buttondown":
                    MouseButton(p, true);
                    return null;
                case "POST buttonup":
                    MouseButton(p, false);
                    return null;
            }
            if (method == RequestMethod.DELETE && path.StartsWith("cookie/")) {
                DeleteCookie(Uri.UnescapeDataString(path.Substring("cookie/".Length)));
                return null;
            }
            if (cmd == "local_storage" || cmd == "session_storage")
                return Storage(method, cmd == "local_storage" ? "localStorage" : "sessionStorage", seg, p, uri);
            if (cmd == "window" && seg.Length == 5)
                return WindowBounds(method, seg[3], seg[4], p, uri);
            throw Unknown(method, uri);
        }

        private object ExecuteElement(RequestMethod method, string uri, string elementId, string sub, Dictionary p) {
            WaitPendingNavigation();
            string obj = ResolveElement(elementId);
            switch (method + " " + sub) {
                case "POST element":
                    return FindElement(obj, p, false);
                case "POST elements":
                    return FindElement(obj, p, true);
                case "POST click":
                    Click(obj);
                    return null;
                case "POST value":
                    TypeInto(obj, p);
                    return null;
                case "POST clear":
                    CallOn(obj, CdpScripts.CLEAR, true);
                    return null;
                case "GET text":
                    return CallOn(obj, CdpScripts.TEXT, true);
                case "GET name":
                    return CallOn(obj, CdpScripts.TAG_NAME, true);
                case "GET selected":
                    return CallOn(obj, CdpScripts.IS_SELECTED, true);
                case "GET enabled":
                    return CallOn(obj, CdpScripts.IS_ENABLED, true);
                case "GET displayed":
                    return CallOn(obj, CdpScripts.IS_DISPLAYED, true);
                case "POST submit":
                    _navigationStarted.Reset();
                    CallOn(obj, CdpScripts.SUBMIT, true);
                    WaitAfterAction();
                    return null;
                case "GET location": {
                    var r = (Dictionary)CallOn(obj, CdpScripts.RECT, true, false);
                    // Fractions go through as they are: Point rounds them half
                    // to even, as 2.0.9.0 did with chromedriver's (10.5 -> 10).
                    return P("x", D(r["x"]), "y", D(r["y"]));
                }
                case "GET location_in_view": {
                    // TODO(truth): an element in a frame (chromedriver may give
                    // the point in the top-level viewport).
                    var r = (Dictionary)CallOn(obj, CdpScripts.RECT, true, true);
                    return P("x", D(r["vx"]), "y", D(r["vy"]));
                }
                case "GET size": {
                    var r = (Dictionary)CallOn(obj, CdpScripts.RECT, true, false);
                    return P("width", Round(r["width"]), "height", Round(r["height"]));
                }
                case "GET rect": {
                    var r = (Dictionary)CallOn(obj, CdpScripts.RECT, true, false);
                    return P("x", r["x"], "y", r["y"], "width", r["width"], "height", r["height"]);
                }
            }
            if (method == RequestMethod.GET && sub.StartsWith("attribute/"))
                return CallOn(obj, CdpScripts.GET_ATTRIBUTE, true, sub.Substring("attribute/".Length));
            if (method == RequestMethod.GET && sub.StartsWith("css/"))
                return CallOn(obj, CdpScripts.CSS_VALUE, true, sub.Substring("css/".Length));
            if (method == RequestMethod.GET && sub.StartsWith("equals/")) {
                // A backendNodeId names one node: equal ids, same element.
                ResolveElement(sub.Substring("equals/".Length));
                return sub.Substring("equals/".Length) == elementId;
            }
            throw Unknown(method, uri);
        }

        private static WireError Unknown(RequestMethod method, string uri) {
            // Not translated yet: say so plainly rather than pretend.
            return new WireError(9, string.Format("unknown command: {0} {1} is not supported without a driver yet", method, uri));
        }

        #region Session

        private object StatusValue() {
            var build = new Dictionary();
            build.Add("version", "cdp");
            var value = new Dictionary();
            value.Add("ready", true);
            value.Add("build", build);
            return value;
        }

        private object NewSession(Dictionary p) {
            if (_wireSessionId != null)
                throw new WireError(33, "session not created: a session is already running");

            var desired = p.Get("desiredCapabilities", null) as Dictionary ?? new Dictionary();
            var opts = desired.Get("chromeOptions", null) as Dictionary
                    ?? desired.Get("goog:chromeOptions", null) as Dictionary
                    ?? desired.Get("ms:edgeOptions", null) as Dictionary
                    ?? new Dictionary();

            // SetCapability "debuggerAddress", "127.0.0.1:9222": a browser the
            // user already opened with --remote-debugging-port. As with
            // chromedriver, nothing is started, the other options are
            // ignored, and Quit leaves the browser and its pages open.
            string debuggerAddress = opts.Get("debuggerAddress", null) as string;
            string webSocketUrl = null;
            if (string.IsNullOrEmpty(debuggerAddress)) {
                string exe = opts.Get("binary", null) as string;
                if (string.IsNullOrEmpty(exe))
                    exe = CdpBrowser.FindExecutable(_browserName);
                if (exe == null)
                    throw new WireError(33, string.Format("session not created: cannot find {0} binary",
                        _browserName == "msedge" ? "Microsoft Edge" : "Chrome"));

                var args = new SysCollections.List<string>();
                var argList = opts.Get("args", null) as List;
                if (argList != null) {
                    foreach (object a in argList)
                        if (a != null) args.Add(a.ToString());
                }
                try {
                    _browser = new CdpBrowser(exe, args, opts.Get("prefs", null) as Dictionary, 60000);
                    webSocketUrl = _browser.WebSocketUrl;
                } catch (CdpException ex) {
                    Dispose();
                    throw new WireError(33, "session not created: " + ex.Message);
                }
            } else {
                try {
                    webSocketUrl = CdpBrowser.FindEndpoint(debuggerAddress, 60000);
                } catch (CdpException ex) {
                    throw new WireError(33, "session not created: " + ex.Message);
                }
            }

            try {
                _conn = new CdpConnection(webSocketUrl, _timeout);
                _conn.EventReceived = OnEvent;
                AttachToFirstPage();
            } catch (CdpException ex) {
                Dispose();
                throw new WireError(33, "session not created: " + ex.Message);
            }

            _keyboard = new CdpKeyboard((m, prm) => Page(m, prm));
            _wireSessionId = Guid.NewGuid().ToString("N");
            _sessionEnded = false;

            var version = _conn.Call("Browser.getVersion", null, null, _timeout);
            string product = version.Get("product", "") as string ?? "";   // "Chrome/131.0.6778.86"
            var caps = new Dictionary();
            caps.Add("browserName", _browserName == "msedge" ? "msedge" : "chrome");
            caps.Add("version", product.IndexOf('/') != -1 ? product.Substring(product.IndexOf('/') + 1) : product);
            caps.Add("platform", "Windows");
            caps.Add("javascriptEnabled", true);
            caps.Add("takesScreenshot", true);
            caps.Add("handlesAlerts", true);
            caps.Add("cssSelectorsEnabled", true);
            var chrome = new Dictionary();
            if (_browser != null)
                chrome.Add("userDataDir", _browser.UserDataDir);
            caps.Add(_browserName == "msedge" ? "msedge" : "chrome", chrome);
            return caps;
        }

        private void AttachToFirstPage() {
            var targets = (List)_conn.Call("Target.getTargets", null, null, _timeout)["targetInfos"];
            string targetId = null;
            foreach (Dictionary t in targets) {
                if ((string)t.Get("type", "") == "page") {
                    // A browser we started has one page. In one attached through
                    // debuggerAddress with several tabs, chromedriver 158 drove
                    // a different tab in each of three runs (neither the
                    // one in front nor the first or last opened), so no order
                    // is kept here either: the first page Chrome lists.
                    targetId = (string)t["targetId"];
                    break;
                }
            }
            if (targetId == null) {
                var created = _conn.Call("Target.createTarget", P("url", "data:,"), null, _timeout);
                targetId = (string)created["targetId"];
            }
            _handles.Add(targetId);
            // chromedriver leaves the tabs of an attached browser as the user
            // has them: the tab in front stays in front.
            Activate(targetId, _browser != null);
        }

        /// <summary>Attaches to a window (once) and makes it the one commands apply to.</summary>
        private void Activate(string targetId, bool bringToFront = true) {
            string[] page = Attach(targetId);
            _pageSession = page[0];
            _mainFrameId = page[1];
            _targetId = targetId;
            _frames = new int[0];
            lock (_loadingFrames)
                _loading = _loadingFrames.Contains(page[1]);
            _dialogMessage = null;
            _dialogOpened.Reset();
            _navigationStarted.Reset();
            if (bringToFront)
                _conn.Call("Page.bringToFront", null, _pageSession, _timeout);
        }

        /// <summary>{DevTools session, main frame id} of a window, attached once.</summary>
        private string[] Attach(string targetId) {
            string[] page;
            if (!_attached.TryGetValue(targetId, out page)) {
                var attached = _conn.Call("Target.attachToTarget", P("targetId", targetId, "flatten", true), null, _timeout);
                string session = (string)attached["sessionId"];
                _conn.Call("Page.enable", null, session, _timeout);
                var tree = _conn.Call("Page.getFrameTree", null, session, _timeout);
                string mainFrame = (string)((Dictionary)((Dictionary)tree["frameTree"])["frame"])["id"];
                page = new[] { session, mainFrame };
                _attached[targetId] = page;
            }
            return page;
        }

        private void RequireWindow() {
            if (_pageSession == null)
                throw new WireError(23, "no such window: target window already closed");
        }

        /// <summary>
        /// The handles of the open windows (page targets), the oldest first.
        /// </summary>
        private List WindowHandles() {
            var open = new SysCollections.HashSet<string>();
            var targets = (List)_conn.Call("Target.getTargets", null, null, _timeout)["targetInfos"];
            foreach (Dictionary t in targets) {
                if ((string)t.Get("type", "") != "page")
                    continue;
                string id = (string)t["targetId"];
                open.Add(id);
                if (!_handles.Contains(id))
                    _handles.Add(id);
            }
            _handles.RemoveAll(id => !open.Contains(id));
            foreach (string id in new SysCollections.List<string>(_attached.Keys))
                if (!open.Contains(id)) _attached.Remove(id);
            var list = new List();
            foreach (string id in _handles)
                list.Add(id);
            return list;
        }

        /// <summary>
        /// Switches to the window whose handle, or else whose window.name, is
        /// the given name (chromedriver's order).
        /// </summary>
        private void SwitchToWindow(string name) {
            var handles = WindowHandles();
            if (_handles.Contains(name)) {
                Activate(name);
                WaitForLoadQuietly();
                return;
            }
            foreach (string id in handles) {
                string[] page = Attach(id);
                var r = _conn.Call("Runtime.evaluate", P("expression", "window.name", "returnByValue", true), page[0], _timeout);
                if (r != null && (((Dictionary)r["result"]).Get("value", null) as string) == name) {
                    Activate(id);
                    WaitForLoadQuietly();
                    return;
                }
            }
            throw new WireError(23, "no such window");
        }

        private void CloseWindow() {
            RequireWindow();
            string id = _targetId;
            _conn.Call("Target.closeTarget", P("targetId", id), null, _timeout);
            _attached.Remove(id);
            _handles.Remove(id);
            _pageSession = null;
            _targetId = null;
            _mainFrameId = null;
            _frames = new int[0];
            // With the last window gone the session ends and the browser closes:
            // 2.0.9.0 with chromedriver 2.21 then raises 6 (NoSuchDriverError) on
            // every command, and Quit succeeds.
            WindowHandles();
            _handles.Remove(id);
            if (_handles.Count == 0) {
                _sessionEnded = true;
                try {
                    if (_browser != null)   // not one attached through debuggerAddress
                        _conn.Call("Browser.close", null, null, 5000);
                } catch { }
            }
        }

        /// <summary>
        /// GET and POST /window/{handle}/size, position; POST maximize, fullscreen.
        /// </summary>
        private object WindowBounds(RequestMethod method, string handle, string what, Dictionary p, string uri) {
            string target = handle == "current" ? _targetId : handle;
            WindowHandles();
            if (target == null || !_handles.Contains(target))
                throw new WireError(23, "no such window");
            var win = _conn.Call("Browser.getWindowForTarget", P("targetId", target), null, _timeout);
            object windowId = win["windowId"];
            var bounds = (Dictionary)win["bounds"];
            switch (method + " " + what) {
                case "GET size":
                    return P("width", bounds["width"], "height", bounds["height"]);
                case "GET position":
                    return P("x", bounds["left"], "y", bounds["top"]);
                case "POST size":
                    SetBounds(windowId, bounds, P("width", Convert.ToInt32(p["width"]), "height", Convert.ToInt32(p["height"])));
                    return null;
                case "POST position":
                    SetBounds(windowId, bounds, P("left", Convert.ToInt32(p["x"]), "top", Convert.ToInt32(p["y"])));
                    return null;
                case "POST maximize":
                    _conn.Call("Browser.setWindowBounds", P("windowId", windowId, "bounds", P("windowState", "maximized")), null, _timeout);
                    return null;
                case "POST fullscreen":
                    _conn.Call("Browser.setWindowBounds", P("windowId", windowId, "bounds", P("windowState", "fullscreen")), null, _timeout);
                    return null;
            }
            throw Unknown(method, uri);
        }

        private void SetBounds(object windowId, Dictionary current, Dictionary bounds) {
            // Size and position can only be set on a normal window.
            if ((current.Get("windowState", "normal") as string) != "normal")
                _conn.Call("Browser.setWindowBounds", P("windowId", windowId, "bounds", P("windowState", "normal")), null, _timeout);
            _conn.Call("Browser.setWindowBounds", P("windowId", windowId, "bounds", bounds), null, _timeout);
        }

        private void OnEvent(string method, Dictionary p, string sessionId) {
            // Loads in every window are noted, so that switching to a window
            // whose page is still on its way (one just opened by a link or
            // window.open) waits for it: its navigation starts as soon as it is
            // attached, before it is the current window.
            // From the commit on, WaitForLoad goes by the new document's readyState.
            switch (method) {
                case "Page.frameStartedLoading":
                    lock (_loadingFrames)
                        _loadingFrames.Add((string)p.Get("frameId", ""));
                    break;
                case "Page.frameStartedNavigating":
                    if ((p.Get("navigationType", "") as string) != "sameDocument")
                        lock (_loadingFrames)
                            _loadingFrames.Add((string)p.Get("frameId", ""));
                    break;
                case "Page.frameNavigated": {
                    var committed = p.Get("frame", null) as Dictionary;
                    if (committed != null)
                        lock (_loadingFrames)
                            _loadingFrames.Remove((string)committed.Get("id", ""));
                    break;
                }
                case "Page.frameStoppedLoading":
                    lock (_loadingFrames)
                        _loadingFrames.Remove((string)p.Get("frameId", ""));
                    break;
            }
            if (sessionId != _pageSession)
                return;
            switch (method) {
                case "Page.frameRequestedNavigation":
                    // A link opened in a new window or tab (Shift + click, a
                    // target) leaves this page as it is: nothing to wait for here.
                    string disposition = p.Get("disposition", "currentTab") as string;
                    if (disposition != "currentTab")
                        break;
                    goto case "Page.frameStartedLoading";
                case "Page.frameStartedLoading":
                    if ((string)p.Get("frameId", null) == _mainFrameId) {
                        _loading = true;
                        _navigationStarted.Set();
                    }
                    break;
                case "Page.frameNavigated":
                    // A new top-level document: commands go back to it, as with chromedriver.
                    var frame = p.Get("frame", null) as Dictionary;
                    if (frame != null && frame.Get("parentId", null) == null)
                        _frames = new int[0];
                    break;
                case "Page.frameStoppedLoading":
                    if ((string)p.Get("frameId", null) == _mainFrameId)
                        _loading = false;
                    break;
                case "Page.javascriptDialogOpening":
                    _dialogMessage = p.Get("message", "") as string ?? "";
                    _promptText = null;
                    _dialogOpened.Set();
                    break;
                case "Page.javascriptDialogClosed":
                    _dialogMessage = null;
                    _dialogOpened.Reset();
                    break;
            }
        }

        private string RequireDialog() {
            string message = _dialogMessage;
            if (message == null)
                throw new WireError(27, "no such alert");
            return message;
        }

        private void CloseDialog(bool accept) {
            RequireDialog();
            var prm = P("accept", accept);
            if (accept && _promptText != null)
                prm.Add("promptText", _promptText);
            _conn.Call("Page.handleJavaScriptDialog", prm, _pageSession, _timeout);
            _dialogMessage = null;
            _dialogOpened.Reset();
        }

        private void CloseBrowser() {
            // A browser attached through debuggerAddress is not ours to close:
            // closing the connection detaches from it.
            try {
                if (_browser != null && _conn != null && !_conn.IsClosed)
                    _conn.Call("Browser.close", null, null, 5000);
            } catch { }
            _wireSessionId = null;
        }

        public void Dispose() {
            CloseBrowser();
            if (_conn != null) {
                _conn.Dispose();
                _conn = null;
            }
            if (_browser != null) {
                _browser.Dispose();
                _browser = null;
            }
        }

        private void SetTimeout(Dictionary p) {
            string type = p.Get("type", "") as string;
            int ms = Convert.ToInt32(p.Get("ms", 0));
            switch (type) {
                case "page load": _timeoutPageLoad = ms; break;
                case "script": _timeoutScript = ms; break;
                // "implicit": SeleniumBasic polls on its side (SearchContext), the driver answers at once.
            }
        }

        #endregion

        #region Navigation

        private void Navigate(string url) {
            _navigationStarted.Reset();
            var result = Page("Page.navigate", P("url", url));
            string error = result.Get("errorText", null) as string;
            if (!string.IsNullOrEmpty(error))
                throw new WireError(13, "unknown error: " + error);
            if (result.Get("loaderId", null) != null)   // not a same-document navigation
                _loading = true;
            WaitForLoad();
            _frames = new int[0];
        }

        /// <summary>Back (-1) or forward (1) in the history; nothing at either end.</summary>
        private void History(int delta) {
            WaitPendingNavigation();
            var history = Page("Page.getNavigationHistory", null);
            var entries = (List)history["entries"];
            int index = Convert.ToInt32(history["currentIndex"]) + delta;
            if (index < 0 || index >= entries.Count)
                return;
            var entry = (Dictionary)entries[index];
            string url = entry.Get("url", "") as string;
            _navigationStarted.Reset();
            Page("Page.navigateToHistoryEntry", P("entryId", entry["id"]));
            // A page restored from the back/forward cache, or a move within the
            // same document, may not load: wait for the address as well.
            _navigationStarted.WaitOne(500);
            WaitForLoad();
            DateTime end = DateTime.UtcNow.AddMilliseconds(_timeoutPageLoad);
            while ((Evaluate("location.href") as string) != url && _dialogMessage == null) {
                if (DateTime.UtcNow > end)
                    throw new WireError(21, "timeout: the history navigation did not complete");
                Thread.Sleep(20);
            }
            _frames = new int[0];
        }

        private void Reload() {
            WaitPendingNavigation();
            _navigationStarted.Reset();
            Page("Page.reload", null);
            _navigationStarted.WaitOne(Math.Min(_timeoutPageLoad, 10000));
            WaitForLoad();
            _frames = new int[0];
        }

        /// <summary>Waits for a load in progress in a window just switched to.</summary>
        private void WaitForLoadQuietly() {
            try {
                WaitForLoad();
            } catch (WireError) { }
        }

        /// <summary>
        /// chromedriver waits for a navigation in progress before running a
        /// command, so that a command after a click that loads a page applies
        /// to the new page.
        /// </summary>
        private void WaitPendingNavigation() {
            if (_loading)
                WaitForLoad();
        }

        /// <summary>After an action: if it started a navigation, waits for the page.</summary>
        private void WaitAfterAction() {
            if (_dialogMessage != null)
                return;
            if (_navigationStarted.WaitOne(100) || _loading)
                WaitForLoad();
        }

        private void WaitForLoad() {
            DateTime end = DateTime.UtcNow.AddMilliseconds(_timeoutPageLoad);
            while (true) {
                if (_dialogMessage != null)
                    break;   // the page is blocked by a dialog: the macro answers it next
                if (!_loading) {
                    try {
                        var r = Page("Runtime.evaluate", P("expression", CdpScripts.READY_STATE, "returnByValue", true));
                        if (r == null)
                            break;   // a dialog opened meanwhile: the same as above
                        var state = ((Dictionary)r["result"]).Get("value", null) as string;
                        if (state == "complete")
                            break;
                    } catch (CdpException) {
                        // the document is being replaced
                    } catch (WireError) {
                        if (_dialogMessage != null)
                            break;   // the dialog opened just before the call
                        throw;
                    }
                }
                if (DateTime.UtcNow > end) {
                    _loading = false;
                    throw new WireError(21, string.Format(CultureInfo.InvariantCulture,
                        "timeout: Timed out receiving message from renderer: {0:0.000}", _timeoutPageLoad / 1000.0));
                }
                Thread.Sleep(20);
            }
            _navigationStarted.Reset();
        }

        #endregion

        #region Elements

        /// <summary>
        /// The document of the current frame, as a remote object in that frame's
        /// own JavaScript context (so that scripts run there see its globals).
        /// </summary>
        private string DocumentObject() {
            int[] frames = _frames;
            if (frames.Length == 0) {
                var r = Page("Runtime.evaluate", P("expression", "document", "objectGroup", OBJECT_GROUP));
                return (string)((Dictionary)r["result"])["objectId"];
            }
            int frameElement = frames[frames.Length - 1];
            Dictionary node;
            try {
                node = (Dictionary)Page("DOM.describeNode", P("backendNodeId", frameElement))["node"];
            } catch (CdpException) {
                throw new WireError(8, "no such frame: the frame is no longer in the page");
            }
            var doc = node.Get("contentDocument", null) as Dictionary;
            if (doc == null) {
                // Out-of-process (cross-site) frames are separate DevTools targets.
                throw new WireError(13, "unknown error: the frame's document cannot be reached (a cross-site frame is not supported without a driver yet)");
            }
            var resolved = Page("DOM.resolveNode", P("backendNodeId", doc["backendNodeId"], "objectGroup", OBJECT_GROUP));
            return (string)((Dictionary)resolved["object"])["objectId"];
        }

        /// <summary>
        /// POST /frame: null for the top document, a number for the index of a
        /// frame, a string for its name or id, or an element.
        /// </summary>
        private void SwitchToFrame(object id) {
            if (id == null) {
                _frames = new int[0];
                return;
            }
            string frameObject;
            var element = id as Dictionary;
            if (element != null) {
                string elementId = element.Get("ELEMENT", null) as string
                    ?? element.Get("element-6066-11e4-a52e-4f735466cecf", null) as string;
                if (elementId == null)
                    throw new WireError(8, "no such frame");
                frameObject = ResolveElement(elementId);
                string tag = CallOn(frameObject, CdpScripts.TAG_NAME, true) as string;
                if (tag != "frame" && tag != "iframe")
                    throw new WireError(8, "no such frame: element is not a frame");
            } else {
                object key = id is string ? id : (object)Convert.ToInt32(id, CultureInfo.InvariantCulture);
                var found = (Dictionary)CallOn(DocumentObject(), CdpScripts.FIND_FRAME, false, key);
                frameObject = found.Get("objectId", null) as string;
                if (frameObject == null)
                    throw new WireError(8, "no such frame");
            }
            var node = (Dictionary)Page("DOM.describeNode", P("objectId", frameObject))["node"];
            int[] frames = _frames;
            var deeper = new int[frames.Length + 1];
            Array.Copy(frames, deeper, frames.Length);
            deeper[frames.Length] = Convert.ToInt32(node["backendNodeId"], CultureInfo.InvariantCulture);
            _frames = deeper;
        }

        /// <summary>POST /execute and /execute_async.</summary>
        private object ExecuteScript(Dictionary p, bool isAsync) {
            string script = p.Get("script", "") as string ?? "";
            var elements = new SysCollections.List<string>();
            object args = ReplaceElements(p.Get("args", null) ?? new List(), elements);

            var callArgs = new List();
            callArgs.Add(P("value", args));
            callArgs.Add(P("value", isAsync));
            callArgs.Add(P("value", _timeoutScript));
            foreach (string obj in elements)
                callArgs.Add(P("objectId", obj));

            int wait = isAsync ? Math.Max(_timeout, _timeoutScript + 5000) : _timeout;
            var r = Page("Runtime.callFunctionOn", P(
                "functionDeclaration", CdpScripts.EXECUTE_START + script + CdpScripts.EXECUTE_END,
                "objectId", DocumentObject(),
                "arguments", callArgs,
                "returnByValue", false,
                "awaitPromise", isAsync,
                "objectGroup", OBJECT_GROUP), wait);
            if (r == null)
                return null;   // interrupted by a dialog the script opened
            ThrowOnException(r);
            string result = (string)((Dictionary)r["result"])["objectId"];

            object value = CallOn(result, "function() { return this.value; }", true);
            // Only a value with elements in it needs them: a script that opens
            // an alert after returning leaves a page that answers nothing more
            // (Selenium.Tests TS_Alert.ShouldThrowUnexpectedAlert).
            if (!HasElements(value))
                return value;
            var found = (Dictionary)CallOn(result, "function() { return this.elements; }", false);
            var elementValues = new SysCollections.List<Dictionary>();
            foreach (string obj in ArrayItems((string)found["objectId"]))
                elementValues.Add(ElementValue(obj));
            return RestoreElements(value, elementValues);
        }

        /// <summary>Replaces each element in the arguments by {"__sb_element": n}.</summary>
        private object ReplaceElements(object value, SysCollections.List<string> objects) {
            var dict = value as Dictionary;
            if (dict != null) {
                string id = dict.Count == 1 ? dict.Get("ELEMENT", null) as string : null;
                if (id != null) {
                    objects.Add(ResolveElement(id));
                    return P("__sb_element", objects.Count - 1);
                }
                var copy = new Dictionary();
                foreach (DictionaryItem item in dict)
                    copy.Add(item.Key, ReplaceElements(item.Value, objects));
                return copy;
            }
            var list = value as List;
            if (list != null) {
                var copy = new List();
                foreach (object item in list)
                    copy.Add(ReplaceElements(item, objects));
                return copy;
            }
            return value;
        }

        /// <summary>Puts the elements back in place of {"__sb_element": n} in a script's result.</summary>
        /// <summary>Whether a script's value holds an {"__sb_element": n}.</summary>
        private static bool HasElements(object value) {
            var dict = value as Dictionary;
            if (dict != null) {
                if (dict.Count == 1 && dict.Get("__sb_element", null) != null)
                    return true;
                foreach (DictionaryItem item in dict)
                    if (HasElements(item.Value)) return true;
                return false;
            }
            var list = value as List;
            if (list != null) {
                for (int i = 0; i < list.Count; i++)
                    if (HasElements(list[i])) return true;
            }
            return false;
        }

        private static object RestoreElements(object value, SysCollections.List<Dictionary> elements) {
            var dict = value as Dictionary;
            if (dict != null) {
                object n = dict.Count == 1 ? dict.Get("__sb_element", null) : null;
                if (n != null)
                    return elements[Convert.ToInt32(n, CultureInfo.InvariantCulture)];
                foreach (DictionaryItem item in dict)
                    item.Value = RestoreElements(item.Value, elements);
                return dict;
            }
            var list = value as List;
            if (list != null) {
                for (int i = 0; i < list.Count; i++)
                    list[i] = RestoreElements(list[i], elements);
            }
            return value;
        }

        /// <summary>
        /// The element id given to the macro is the node's backendNodeId: it is
        /// stable for the life of the node, the same node always gets the same
        /// id, and nothing is written into the page.
        /// </summary>
        private string ResolveElement(string elementId) {
            int backendNodeId;
            if (!int.TryParse(elementId, NumberStyles.None, CultureInfo.InvariantCulture, out backendNodeId))
                throw new WireError(10, "stale element reference: element is not attached to the page document");
            try {
                var r = Page("DOM.resolveNode", P("backendNodeId", backendNodeId, "objectGroup", OBJECT_GROUP));
                return (string)((Dictionary)r["object"])["objectId"];
            } catch (CdpException) {
                throw new WireError(10, "stale element reference: element is not attached to the page document");
            }
        }

        private Dictionary ElementValue(string objectId) {
            var node = (Dictionary)Page("DOM.describeNode", P("objectId", objectId))["node"];
            var element = new Dictionary();
            element.Add("ELEMENT", Convert.ToString(node["backendNodeId"], CultureInfo.InvariantCulture));
            return element;
        }

        private object FindElement(string rootObject, Dictionary p, bool all) {
            string strategy = p.Get("using", "") as string;
            string value = p.Get("value", "") as string ?? "";
            var result = (Dictionary)CallOn(rootObject, CdpScripts.FIND, false, strategy, value, all);

            if (!all) {
                string obj = result.Get("objectId", null) as string;
                if (obj == null) {
                    throw new WireError(7, string.Format("no such element: Unable to locate element: {{\"method\":\"{0}\",\"selector\":\"{1}\"}}",
                        strategy, value.Replace("\\", "\\\\").Replace("\"", "\\\"")));
                }
                return ElementValue(obj);
            }

            var list = new List();
            foreach (string obj in ArrayItems((string)result["objectId"]))
                list.Add(ElementValue(obj));
            return list;
        }

        /// <summary>The remote objects in a remote array, in order.</summary>
        private SysCollections.IEnumerable<string> ArrayItems(string arrayObject) {
            var props = (List)Page("Runtime.getProperties", P("objectId", arrayObject, "ownProperties", true))["result"];
            var byIndex = new SysCollections.SortedDictionary<int, string>();
            foreach (Dictionary prop in props) {
                int index;
                if (!int.TryParse(prop.Get("name", "") as string, NumberStyles.None, CultureInfo.InvariantCulture, out index))
                    continue;
                var v = prop.Get("value", null) as Dictionary;
                string obj = v == null ? null : v.Get("objectId", null) as string;
                if (obj != null)
                    byIndex[index] = obj;
            }
            return byIndex.Values;
        }

        private void Click(string obj) {
            if (CallOn(obj, CdpScripts.SCROLL_INTO_VIEW, true) as string == "option") {
                // An option of a closed drop-down has no place on the screen:
                // chromedriver selects it with the setSelected atom instead.
                _navigationStarted.Reset();
                CallOn(obj, CdpScripts.SELECT_OPTION, true);
                WaitAfterAction();
                return;
            }
            double x, y;
            ClickPoint(obj, out x, out y);

            var other = CallOn(obj, CdpScripts.HIT_TEST, true, x, y) as string;
            if (other != null) {
                throw new WireError(13, string.Format(CultureInfo.InvariantCulture,
                    "unknown error: Element is not clickable at point ({0}, {1}). Other element would receive the click: {2}", x, y, other));
            }

            _navigationStarted.Reset();
            _mouseX = x;
            _mouseY = y;
            int mods = _keyboard.Modifiers;
            Page("Input.dispatchMouseEvent", P("type", "mouseMoved", "x", x, "y", y, "modifiers", mods));
            Page("Input.dispatchMouseEvent", P("type", "mousePressed", "x", x, "y", y, "modifiers", mods, "button", "left", "buttons", 1, "clickCount", 1));
            Page("Input.dispatchMouseEvent", P("type", "mouseReleased", "x", x, "y", y, "modifiers", mods, "button", "left", "buttons", 0, "clickCount", 1));
            WaitAfterAction();
        }

        /// <summary>The middle of the element in the top-level viewport, in whole pixels.</summary>
        private void ClickPoint(string obj, out double x, out double y) {
            List quads;
            try {
                quads = (List)Page("DOM.getContentQuads", P("objectId", obj))["quads"];
            } catch (CdpException) {
                quads = null;
            }
            if (quads == null || quads.Count == 0)
                throw new WireError(11, "element not visible");
            var q = (List)quads[0];
            x = Math.Floor((D(q[0]) + D(q[2]) + D(q[4]) + D(q[6])) / 4);
            y = Math.Floor((D(q[1]) + D(q[3]) + D(q[5]) + D(q[7])) / 4);
        }

        /// <summary>
        /// POST /moveto: to an element (its middle, or an offset from its top
        /// left corner), or by an offset from where the mouse is.
        /// </summary>
        private void MoveMouse(Dictionary p) {
            WaitPendingNavigation();
            string elementId = p.Get("element", null) as string;
            object xoffset = p.Get("xoffset", null), yoffset = p.Get("yoffset", null);
            double x, y;
            if (elementId != null) {
                string obj = ResolveElement(elementId);
                CallOn(obj, CdpScripts.SCROLL_INTO_VIEW, true);
                if (xoffset != null && yoffset != null) {
                    var quads = (List)Page("DOM.getContentQuads", P("objectId", obj))["quads"];
                    if (quads == null || quads.Count == 0)
                        throw new WireError(11, "element not visible");
                    var q = (List)quads[0];
                    x = Math.Floor(D(q[0]) + D(xoffset));
                    y = Math.Floor(D(q[1]) + D(yoffset));
                } else {
                    ClickPoint(obj, out x, out y);
                }
            } else {
                x = _mouseX + (xoffset == null ? 0 : D(xoffset));
                y = _mouseY + (yoffset == null ? 0 : D(yoffset));
            }
            _mouseX = x;
            _mouseY = y;
            Page("Input.dispatchMouseEvent", P("type", "mouseMoved", "x", x, "y", y, "modifiers", _keyboard.Modifiers, "buttons", _mouseButtons));
        }

        static string ButtonName(Dictionary p, out int flag) {
            switch (Convert.ToInt32(p.Get("button", 0))) {
                case 1: flag = 4; return "middle";
                case 2: flag = 2; return "right";
                default: flag = 1; return "left";
            }
        }

        /// <summary>POST /click (count 1) and /doubleclick (count 2) where the mouse is.</summary>
        private void MouseClick(Dictionary p, int count) {
            WaitPendingNavigation();
            int flag;
            string button = ButtonName(p, out flag);
            _navigationStarted.Reset();
            for (int n = 1; n <= count; n++) {
                Page("Input.dispatchMouseEvent", P("type", "mousePressed", "x", _mouseX, "y", _mouseY, "modifiers", _keyboard.Modifiers,
                    "button", button, "buttons", _mouseButtons | flag, "clickCount", n));
                Page("Input.dispatchMouseEvent", P("type", "mouseReleased", "x", _mouseX, "y", _mouseY, "modifiers", _keyboard.Modifiers,
                    "button", button, "buttons", _mouseButtons, "clickCount", n));
            }
            WaitAfterAction();
        }

        /// <summary>POST /buttondown and /buttonup where the mouse is.</summary>
        private void MouseButton(Dictionary p, bool down) {
            WaitPendingNavigation();
            int flag;
            string button = ButtonName(p, out flag);
            _mouseButtons = down ? (_mouseButtons | flag) : (_mouseButtons & ~flag);
            _navigationStarted.Reset();
            Page("Input.dispatchMouseEvent", P("type", down ? "mousePressed" : "mouseReleased", "x", _mouseX, "y", _mouseY,
                "modifiers", _keyboard.Modifiers, "button", button, "buttons", _mouseButtons, "clickCount", 1));
            if (!down)
                WaitAfterAction();
        }

        /// <summary>POST /keys: types into whatever has the focus; modifiers stay down.</summary>
        private void TypeKeys(Dictionary p, bool releaseModifiers) {
            WaitPendingNavigation();
            var sb = new StringBuilder();
            var keys = p.Get("value", null) as List;
            if (keys != null) {
                foreach (object k in keys)
                    sb.Append(k);
            }
            _navigationStarted.Reset();
            _keyboard.Type(sb.ToString(), releaseModifiers);
            WaitAfterAction();
        }

        private void TypeInto(string obj, Dictionary p) {
            var sb = new StringBuilder();
            var keys = p.Get("value", null) as List;
            if (keys != null) {
                foreach (object k in keys)
                    sb.Append(k);
            }
            string text = sb.ToString();

            string inputType = CallOn(obj, CdpScripts.FOCUS, true) as string;
            if (inputType == "file") {
                var files = new List();
                foreach (string f in text.Split('\n'))
                    if (f.Length != 0) files.Add(f);
                Page("DOM.setFileInputFiles", P("files", files, "objectId", obj));
                return;
            }

            _navigationStarted.Reset();
            _keyboard.Type(text);
            WaitAfterAction();
        }

        #endregion

        #region Cookies and storage

        private string CurrentUrl() {
            WaitPendingNavigation();
            return Evaluate("location.href") as string ?? "";
        }

        /// <summary>The cookies visible to the current page, as chromedriver lists them.</summary>
        private List GetCookies() {
            var cookies = (List)Page("Network.getCookies", P("urls", new List { CurrentUrl() }))["cookies"];
            var list = new List();
            foreach (Dictionary c in cookies) {
                var d = new Dictionary();
                d.Add("name", c["name"]);
                d.Add("value", c["value"]);
                d.Add("path", c.Get("path", "/"));
                d.Add("domain", c.Get("domain", ""));
                d.Add("secure", c.Get("secure", false));
                d.Add("httpOnly", c.Get("httpOnly", false));
                if (!Convert.ToBoolean(c.Get("session", false)))
                    d.Add("expiry", (long)Math.Floor(D(c.Get("expires", 0))));
                list.Add(d);
            }
            return list;
        }

        private void AddCookie(Dictionary cookie) {
            if (cookie == null)
                throw new WireError(13, "unknown error: missing 'cookie'");
            var prm = P("name", cookie.Get("name", "") as string ?? "", "value", cookie.Get("value", "") as string ?? "");
            string domain = cookie.Get("domain", null) as string;
            if (string.IsNullOrEmpty(domain))
                prm.Add("url", CurrentUrl());
            else
                prm.Add("domain", domain);
            prm.Add("path", cookie.Get("path", null) as string ?? "/");
            if (cookie.Get("secure", null) != null)
                prm.Add("secure", Convert.ToBoolean(cookie["secure"]));
            if (cookie.Get("httpOnly", null) != null)
                prm.Add("httpOnly", Convert.ToBoolean(cookie["httpOnly"]));
            object expiry = cookie.Get("expiry", null);
            if (expiry != null && D(expiry) > 0)
                prm.Add("expires", D(expiry));
            var r = Page("Network.setCookie", prm);
            if (r != null && !Convert.ToBoolean(r.Get("success", true)))
                throw new WireError(25, "unable to set cookie");
        }

        private void DeleteCookie(string name) {
            Page("Network.deleteCookies", P("name", name, "url", CurrentUrl()));
        }

        /// <summary>/local_storage and /session_storage (key/{k}, size).</summary>
        private object Storage(RequestMethod method, string storage, string[] seg, Dictionary p, string uri) {
            WaitPendingNavigation();
            string doc = DocumentObject();
            string rest = string.Join("/", seg, 3, seg.Length - 3);
            switch (method + " " + rest) {
                case "GET ":
                    return CallOn(doc, CdpScripts.STORAGE, true, storage, "keys", null, null);
                case "POST ":
                    return CallOn(doc, CdpScripts.STORAGE, true, storage, "set", p.Get("key", null), p.Get("value", null));
                case "DELETE ":
                    return CallOn(doc, CdpScripts.STORAGE, true, storage, "clear", null, null);
                case "GET size":
                    return CallOn(doc, CdpScripts.STORAGE, true, storage, "size", null, null);
            }
            if (rest.StartsWith("key/")) {
                string key = Uri.UnescapeDataString(rest.Substring(4));
                if (method == RequestMethod.GET)
                    return CallOn(doc, CdpScripts.STORAGE, true, storage, "get", key, null);
                if (method == RequestMethod.DELETE)
                    return CallOn(doc, CdpScripts.STORAGE, true, storage, "remove", key, null);
            }
            throw Unknown(method, uri);
        }

        #endregion

        #region DevTools helpers

        private Dictionary Page(string method, Dictionary parameters) {
            return Page(method, parameters, _timeout);
        }

        private Dictionary Page(string method, Dictionary parameters, int timeout) {
            if (_conn == null)
                throw new WireError(6, "invalid session id");
            RequireWindow();
            // While no dialog is open, a dialog opening ends the wait (returns null).
            // With one open the page answers nothing until it is closed.
            if (_dialogMessage != null)
                throw new WireError(26, "unexpected alert open: {Alert text : " + _dialogMessage + "}");
            WaitHandle interrupt = _dialogOpened;
            return _conn.Call(method, parameters, _pageSession, timeout, interrupt);
        }

        private object Evaluate(string expression) {
            var r = Page("Runtime.evaluate", P("expression", expression, "returnByValue", true));
            if (r == null)
                return null;   // interrupted by a dialog
            ThrowOnException(r);
            return ((Dictionary)r["result"]).Get("value", null);
        }

        /// <summary>
        /// Calls a function on a remote object. Returns the value when byValue,
        /// otherwise the RemoteObject dictionary.
        /// </summary>
        private object CallOn(string objectId, string function, bool byValue, params object[] args) {
            var argList = new List();
            foreach (object a in args) {
                var d = new Dictionary();
                d.Add("value", a);
                argList.Add(d);
            }
            var r = Page("Runtime.callFunctionOn", P(
                "functionDeclaration", function,
                "objectId", objectId,
                "arguments", argList,
                "returnByValue", byValue,
                "objectGroup", OBJECT_GROUP));
            if (r == null)
                return null;   // interrupted by a dialog
            ThrowOnException(r);
            var result = (Dictionary)r["result"];
            return byValue ? result.Get("value", null) : result;
        }

        static readonly Regex RX_WIRE_ERROR = new Regex(@"WD:(\d+):([\s\S]*?)(?:\n    at |$)");

        private static void ThrowOnException(Dictionary r) {
            var details = r.Get("exceptionDetails", null) as Dictionary;
            if (details == null)
                return;
            var exception = details.Get("exception", null) as Dictionary;
            string text = (exception != null ? exception.Get("description", null) as string : null)
                       ?? details.Get("text", "") as string;
            var m = RX_WIRE_ERROR.Match(text);
            if (m.Success)
                throw new WireError(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), m.Groups[2].Value.TrimEnd());
            throw new WireError(17, "javascript error: " + text);
        }

        private void ReleaseObjects() {
            try {
                if (_conn != null && !_conn.IsClosed && _pageSession != null && _dialogMessage == null)
                    // A dialog opening meanwhile blocks the page, which then does
                    // not answer: the wait ends with it (Selenium.Tests TS_Alert,
                    // where a script opens an alert 100 ms after it returns).
                    _conn.Call("Runtime.releaseObjectGroup", P("objectGroup", OBJECT_GROUP), _pageSession, _timeout, _dialogOpened);
            } catch { }
        }

        private static Dictionary P(params object[] keyValues) {
            var d = new Dictionary();
            for (int i = 0; i < keyValues.Length; i += 2)
                d.Add((string)keyValues[i], keyValues[i + 1]);
            return d;
        }

        private static double D(object o) {
            return Convert.ToDouble(o, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// A size as a whole number, half away from zero: 2.0.9.0 with chromedriver
        /// 158 gives 12 x 13 for 11.5 x 12.5 and 13 x 15 for 13.25 x 14.75.
        /// </summary>
        private static int Round(object o) {
            return (int)Math.Round(D(o), MidpointRounding.AwayFromZero);
        }

        #endregion

    }

}
