// Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).

using Microsoft.Win32;
using Selenium.Serializer;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using SysCollections = System.Collections.Generic;

namespace Selenium.Core.Cdp {

    /// <summary>
    /// A Chrome or Edge process started with the DevTools Protocol enabled,
    /// the way chromedriver starts it.
    /// </summary>
    class CdpBrowser : IDisposable {

        // The switches chromedriver adds by default, so that a page sees the
        // same browser as with chromedriver (no first-run page, no popup
        // blocking, the "controlled by automated test software" bar...).
        static readonly string[] DEFAULT_SWITCHES = {
            "--disable-background-networking",
            "--disable-client-side-phishing-detection",
            "--disable-default-apps",
            "--disable-hang-monitor",
            "--disable-popup-blocking",
            "--disable-prompt-on-repost",
            "--disable-sync",
            "--enable-automation",
            "--no-first-run",
            "--no-service-autorun",
            "--password-store=basic",
            "--test-type=webdriver",
            "--use-mock-keychain",
        };

        public readonly string Executable;
        public readonly string UserDataDir;
        public readonly string WebSocketUrl;
        private readonly bool _isTempProfile;
        private Process _process;

        /// <summary>
        /// Finds the executable of a browser: "chrome" or "msedge".
        /// </summary>
        public static string FindExecutable(string name) {
            string exe = name + ".exe";
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine }) {
                using (var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe)) {
                    var path = key == null ? null : key.GetValue(null) as string;
                    if (path != null) {
                        path = path.Trim('"');
                        if (File.Exists(path))
                            return path;
                    }
                }
            }
            string sub = name == "msedge" ? @"Microsoft\Edge\Application\" : @"Google\Chrome\Application\";
            foreach (var dir in new[] {
                Environment.GetEnvironmentVariable("ProgramFiles"),
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetEnvironmentVariable("ProgramW6432"),
                Environment.GetEnvironmentVariable("LOCALAPPDATA") }) {
                if (string.IsNullOrEmpty(dir))
                    continue;
                string path = Path.Combine(Path.Combine(dir, sub), exe);
                if (File.Exists(path))
                    return path;
            }
            return null;
        }

        /// <summary>
        /// Starts the browser and waits until its DevTools endpoint is up.
        /// </summary>
        /// <param name="executable">Path of chrome.exe / msedge.exe</param>
        /// <param name="arguments">Arguments given by the macro (AddArgument, SetProfile), with or without the leading "--"</param>
        /// <param name="prefs">Preferences given by the macro (SetPreference), dotted keys allowed</param>
        /// <param name="timeout">Time allowed for the browser to start, in ms</param>
        public CdpBrowser(string executable, SysCollections.IEnumerable<string> arguments, Dictionary prefs, int timeout) {
            Executable = executable;

            var args = new SysCollections.List<string>(DEFAULT_SWITCHES);
            string userDataDir = null;
            foreach (string raw in arguments) {
                if (string.IsNullOrEmpty(raw))
                    continue;
                string arg = raw.StartsWith("-") ? raw : "--" + raw;   // as chromedriver does
                if (arg.StartsWith("--user-data-dir=", StringComparison.OrdinalIgnoreCase)) {
                    userDataDir = arg.Substring("--user-data-dir=".Length).Trim('"');
                    continue;
                }
                if (arg.StartsWith("--remote-debugging-", StringComparison.OrdinalIgnoreCase))
                    continue;   // the endpoint is ours
                args.Add(arg);
            }

            _isTempProfile = userDataDir == null;
            if (_isTempProfile) {
                userDataDir = Path.Combine(DriverService.GetTempFolder(), "cdp_" + Guid.NewGuid().ToString("N"));
            }
            Directory.CreateDirectory(userDataDir);
            UserDataDir = userDataDir;

            if (prefs != null && prefs.Count != 0)
                WritePreferences(userDataDir, prefs);

            string portFile = Path.Combine(userDataDir, "DevToolsActivePort");
            if (File.Exists(portFile))
                File.Delete(portFile);

            args.Add("--remote-debugging-port=0");
            args.Add("--user-data-dir=" + userDataDir);
            args.Add("data:,");   // chromedriver's first page

            var info = new ProcessStartInfo(executable, JoinArguments(args));
            info.UseShellExecute = false;
            _process = Process.Start(info);

            WebSocketUrl = WaitForEndpoint(portFile, timeout);
        }

        public bool HasExited {
            get {
                try { return _process == null || _process.HasExited; } catch { return true; }
            }
        }

        private string WaitForEndpoint(string portFile, int timeout) {
            // The browser writes "<port>\n<path>" once it listens. Reading this
            // file replaces any scan of the TCP table (see KB5127936, #299).
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeout);
            while (true) {
                if (File.Exists(portFile)) {
                    try {
                        string[] lines = File.ReadAllText(portFile).Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                        if (lines.Length >= 2)
                            return "ws://127.0.0.1:" + lines[0].Trim() + lines[1].Trim();
                    } catch (IOException) { }
                }
                if (HasExited) {
                    throw new CdpException(-1, string.Format(
                        "{0} failed to start: exited with code {1}. If the profile folder is in use by another browser window, close it or use another folder.",
                        Path.GetFileName(Executable), SafeExitCode()));
                }
                if (DateTime.UtcNow > end)
                    throw new CdpException(-1, string.Format("{0} did not open its DevTools endpoint within {1} s.",
                        Path.GetFileName(Executable), timeout / 1000));
                Thread.Sleep(50);
            }
        }

        private string SafeExitCode() {
            try { return _process.ExitCode.ToString(); } catch { return "?"; }
        }

        /// <summary>
        /// Writes the preferences into Default\Preferences as chromedriver does,
        /// expanding dotted keys ("download.default_directory") into nested objects.
        /// </summary>
        private static void WritePreferences(string userDataDir, Dictionary prefs) {
            string dir = Path.Combine(userDataDir, "Default");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "Preferences");

            Dictionary root = null;
            if (File.Exists(file)) {
                try { root = JSON.Parse(File.ReadAllText(file, Encoding.UTF8)) as Dictionary; } catch { }
            }
            if (root == null)
                root = new Dictionary();

            foreach (DictionaryItem item in prefs) {
                string[] parts = item.Key.Split('.');
                Dictionary node = root;
                for (int i = 0; i < parts.Length - 1; i++) {
                    var child = node.Get(parts[i], null) as Dictionary;
                    if (child == null) {
                        child = new Dictionary();
                        node[parts[i]] = child;
                    }
                    node = child;
                }
                node[parts[parts.Length - 1]] = item.Value;
            }
            using (var stream = File.Create(file)) {
                JSON.Serialize(root, stream);
            }
        }

        private static string JoinArguments(SysCollections.IEnumerable<string> args) {
            var sb = new StringBuilder();
            foreach (string arg in args) {
                if (sb.Length != 0)
                    sb.Append(' ');
                sb.Append(QuoteArgument(arg));
            }
            return sb.ToString();
        }

        // CommandLineToArgvW quoting
        private static string QuoteArgument(string arg) {
            if (arg.Length != 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) == -1)
                return arg;
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in arg) {
                if (c == '\\') {
                    slashes++;
                } else if (c == '"') {
                    sb.Append('\\', slashes * 2 + 1).Append('"');
                    slashes = 0;
                } else {
                    sb.Append('\\', slashes).Append(c);
                    slashes = 0;
                }
            }
            sb.Append('\\', slashes * 2).Append('"');
            return sb.ToString();
        }

        /// <summary>
        /// Waits for the process to end (after Browser.close), then kills it if
        /// needed and removes the temporary profile.
        /// </summary>
        public void Dispose() {
            if (_process != null) {
                try {
                    if (!_process.WaitForExit(5000))
                        _process.Kill();
                    _process.WaitForExit(5000);
                } catch { }
                _process.Dispose();
                _process = null;
            }
            if (_isTempProfile) {
                for (int i = 0; i < 10; i++) {   // child processes may hold files for a moment
                    try {
                        if (Directory.Exists(UserDataDir))
                            Directory.Delete(UserDataDir, true);
                        break;
                    } catch {
                        Thread.Sleep(200);
                    }
                }
            }
        }

    }

}
