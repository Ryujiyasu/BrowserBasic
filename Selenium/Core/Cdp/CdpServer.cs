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
        private string _pageSession;
        private string _targetId;
        private string _mainFrameId;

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
                    return _targetId;
            }
            if (_dialogMessage != null) {
                // TODO(truth): compare with chromedriver 2.x, which may also dismiss the dialog.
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
            }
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
            }
            if (method == RequestMethod.GET && sub.StartsWith("attribute/"))
                return CallOn(obj, CdpScripts.GET_ATTRIBUTE, true, sub.Substring("attribute/".Length));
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
                _conn = new CdpConnection(_browser.WebSocketUrl, _timeout);
                _conn.EventReceived = OnEvent;
                AttachToFirstPage();
            } catch (CdpException ex) {
                Dispose();
                throw new WireError(33, "session not created: " + ex.Message);
            }

            _keyboard = new CdpKeyboard((m, prm) => Page(m, prm));
            _wireSessionId = Guid.NewGuid().ToString("N");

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
            chrome.Add("userDataDir", _browser.UserDataDir);
            caps.Add(_browserName == "msedge" ? "msedge" : "chrome", chrome);
            return caps;
        }

        private void AttachToFirstPage() {
            var targets = (List)_conn.Call("Target.getTargets", null, null, _timeout)["targetInfos"];
            string targetId = null;
            foreach (Dictionary t in targets) {
                if ((string)t.Get("type", "") == "page") {
                    targetId = (string)t["targetId"];
                    break;
                }
            }
            if (targetId == null) {
                var created = _conn.Call("Target.createTarget", P("url", "data:,"), null, _timeout);
                targetId = (string)created["targetId"];
            }
            var attached = _conn.Call("Target.attachToTarget", P("targetId", targetId, "flatten", true), null, _timeout);
            _pageSession = (string)attached["sessionId"];
            _targetId = targetId;

            Page("Page.enable", null);
            Page("Page.bringToFront", null);
            var tree = Page("Page.getFrameTree", null);
            _mainFrameId = (string)((Dictionary)((Dictionary)tree["frameTree"])["frame"])["id"];
        }

        private void OnEvent(string method, Dictionary p, string sessionId) {
            if (sessionId != _pageSession)
                return;
            switch (method) {
                case "Page.frameStartedLoading":
                case "Page.frameRequestedNavigation":
                    if ((string)p.Get("frameId", null) == _mainFrameId) {
                        _loading = true;
                        _navigationStarted.Set();
                    }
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
            try {
                if (_conn != null && !_conn.IsClosed)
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
                            continue;
                        var state = ((Dictionary)r["result"]).Get("value", null) as string;
                        if (state == "complete")
                            break;
                    } catch (CdpException) {
                        // the document is being replaced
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

        private string DocumentObject() {
            var r = Page("Runtime.evaluate", P("expression", "document", "objectGroup", OBJECT_GROUP));
            return (string)((Dictionary)r["result"])["objectId"];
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
            var props = (List)Page("Runtime.getProperties", P("objectId", result["objectId"], "ownProperties", true))["result"];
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
            foreach (string obj in byIndex.Values)
                list.Add(ElementValue(obj));
            return list;
        }

        private void Click(string obj) {
            CallOn(obj, CdpScripts.SCROLL_INTO_VIEW, true);

            List quads;
            try {
                quads = (List)Page("DOM.getContentQuads", P("objectId", obj))["quads"];
            } catch (CdpException) {
                quads = null;
            }
            if (quads == null || quads.Count == 0)
                throw new WireError(11, "element not visible");
            var q = (List)quads[0];
            double x = (D(q[0]) + D(q[2]) + D(q[4]) + D(q[6])) / 4;
            double y = (D(q[1]) + D(q[3]) + D(q[5]) + D(q[7])) / 4;
            x = Math.Floor(x);
            y = Math.Floor(y);

            var other = CallOn(obj, CdpScripts.HIT_TEST, true, x, y) as string;
            if (other != null) {
                throw new WireError(13, string.Format(CultureInfo.InvariantCulture,
                    "unknown error: Element is not clickable at point ({0}, {1}). Other element would receive the click: {2}", x, y, other));
            }

            _navigationStarted.Reset();
            Page("Input.dispatchMouseEvent", P("type", "mouseMoved", "x", x, "y", y));
            Page("Input.dispatchMouseEvent", P("type", "mousePressed", "x", x, "y", y, "button", "left", "buttons", 1, "clickCount", 1));
            Page("Input.dispatchMouseEvent", P("type", "mouseReleased", "x", x, "y", y, "button", "left", "buttons", 0, "clickCount", 1));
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

        #region DevTools helpers

        private Dictionary Page(string method, Dictionary parameters) {
            if (_conn == null)
                throw new WireError(6, "invalid session id");
            // While no dialog is open, a dialog opening ends the wait (returns null).
            WaitHandle interrupt = _dialogMessage == null ? _dialogOpened : null;
            return _conn.Call(method, parameters, _pageSession, _timeout, interrupt);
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
                    _conn.Call("Runtime.releaseObjectGroup", P("objectGroup", OBJECT_GROUP), _pageSession, _timeout);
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

        #endregion

    }

}
