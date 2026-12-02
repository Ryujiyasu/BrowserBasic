// Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).

namespace Selenium.Core {

    /// <summary>
    /// What a session sends its commands through: a JSON Wire Protocol endpoint.
    /// RemoteServer sends them over HTTP to a driver (chromedriver, geckodriver...);
    /// Cdp.CdpServer answers them itself by driving the browser over the
    /// Chrome DevTools Protocol. Both answer with the JSON Wire response
    /// ({"status": n, "value": ...}) and raise the same errors for a non-zero status.
    /// </summary>
    interface IRemoteServer {

        Dictionary GetStatus();

        List GetSessions();

        void ShutDown();

        Dictionary Send(RequestMethod method, string relativeUri);

        Dictionary Send(RequestMethod method, string relativeUri, Dictionary param);

        /// <summary>Sends the previous request again (used to poll).</summary>
        Dictionary SendAgain();

    }

}
