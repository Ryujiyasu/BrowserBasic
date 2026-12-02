// Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).

using System.Net;

namespace Selenium.Core.Cdp {

    /// <summary>
    /// Stands where the driver process (chromedriver.exe) used to stand: the
    /// browser is started by the CdpServer itself when the session starts.
    /// </summary>
    class CdpService : IDriverService {

        /// <summary>
        /// Capability that brings back the driver executable for one macro:
        /// driver.SetCapability "seleniumbasic:driver", "chromedriver"
        /// </summary>
        public const string CAPABILITY_DRIVER = "seleniumbasic:driver";

        private readonly string _browserName;
        private CdpServer _server;

        public CdpService(string browserName) {
            _browserName = browserName;
        }

        /// <summary>
        /// Environment variable that brings back the driver executable for every
        /// macro, without touching them: SELENIUMBASIC_DRIVER=chromedriver
        /// </summary>
        public const string ENV_DRIVER = "SELENIUMBASIC_DRIVER";

        /// <summary>
        /// Returns true when the driver executable is asked for instead of the
        /// DevTools Protocol, by the macro (capability, which wins) or by the
        /// environment. The capability is removed so that the driver does not see it.
        /// </summary>
        public static bool DriverRequested(Capabilities capa) {
            object value;
            string s;
            if (capa.TryGetValue(CAPABILITY_DRIVER, out value)) {
                capa.Remove(CAPABILITY_DRIVER);
                s = value as string;
            } else {
                s = System.Environment.GetEnvironmentVariable(ENV_DRIVER);
            }
            return s != null && s.Trim().Length != 0 && s.Trim().ToLowerInvariant() != "cdp";
        }

        public CdpServer CreateServer(int timeout) {
            _server = new CdpServer(_browserName, timeout);
            return _server;
        }

        public IPEndPoint IPEndPoint {
            get { return null; }
        }

        public string Uri {
            get { return "cdp:" + _browserName; }
        }

        public void Quit(IRemoteServer server) {
            if (_server != null)
                _server.ShutDown();
        }

        public void Dispose() {
            if (_server != null) {
                _server.Dispose();
                _server = null;
            }
        }

    }

}
