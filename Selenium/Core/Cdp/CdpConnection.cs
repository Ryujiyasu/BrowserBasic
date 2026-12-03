// Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).

using Selenium.Serializer;
using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using SysCollections = System.Collections.Generic;

namespace Selenium.Core.Cdp {

    /// <summary>
    /// An error answered by the browser to a DevTools Protocol command.
    /// </summary>
    class CdpException : Exception {
        public readonly int Code;
        public CdpException(int code, string message) : base(message) { Code = code; }
    }

    /// <summary>
    /// One WebSocket connection to the browser endpoint of the DevTools Protocol.
    /// Commands to a page go through the same connection with the sessionId
    /// returned by Target.attachToTarget (flatten mode).
    /// </summary>
    class CdpConnection : IDisposable {

        class Pending {
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            public Dictionary Result;
            public Dictionary Error;
        }

        /// <summary>Receives the events: method, params, sessionId (null for the browser).</summary>
        public Action<string, Dictionary, string> EventReceived;

        private readonly ClientWebSocket _socket = new ClientWebSocket();
        private readonly SysCollections.Dictionary<int, Pending> _pending = new SysCollections.Dictionary<int, Pending>();
        private readonly object _sendLock = new object();
        private readonly Thread _reader;
        private int _lastId = 0;
        private volatile string _closedReason = null;

        // SELENIUMBASIC_CDP_LOG=<file> records every message, for debugging.
        private static readonly object _logLock = new object();
        private static readonly string _logFile = Environment.GetEnvironmentVariable("SELENIUMBASIC_CDP_LOG");

        private static void Log(string direction, byte[] data, int length) {
            if (string.IsNullOrEmpty(_logFile))
                return;
            string text = Encoding.UTF8.GetString(data, 0, Math.Min(length, 4000));
            lock (_logLock) {
                try {
                    File.AppendAllText(_logFile, DateTime.Now.ToString("HH:mm:ss.fff ") + direction + " " + text + Environment.NewLine);
                } catch { }
            }
        }

        public CdpConnection(string webSocketUrl, int timeout) {
            _socket.Options.KeepAliveInterval = TimeSpan.Zero;
            if (!_socket.ConnectAsync(new Uri(webSocketUrl), CancellationToken.None).Wait(timeout))
                throw new TimeoutException("No answer from the browser at " + webSocketUrl);
            _reader = new Thread(ReadLoop);
            _reader.IsBackground = true;
            _reader.Name = "CdpConnection";
            _reader.Start();
        }

        public bool IsClosed {
            get { return _closedReason != null; }
        }

        /// <summary>
        /// Sends a command and waits for its result.
        /// </summary>
        public Dictionary Call(string method, Dictionary parameters, string sessionId, int timeout) {
            return Call(method, parameters, sessionId, timeout, null);
        }

        /// <summary>
        /// Sends a command and waits for its result, or until `interrupt` is
        /// set: a JavaScript dialog blocks the page, and a command that opened
        /// one (a click on a button calling alert()) gets no answer until the
        /// dialog is closed. Returns null when interrupted.
        /// </summary>
        public Dictionary Call(string method, Dictionary parameters, string sessionId, int timeout, WaitHandle interrupt) {
            if (_closedReason != null)
                throw new CdpException(-1, "The connection to the browser is closed: " + _closedReason);

            var pending = new Pending();
            int id = Interlocked.Increment(ref _lastId);
            lock (_pending)
                _pending[id] = pending;

            var message = new Dictionary();
            message.Add("id", id);
            message.Add("method", method);
            message.Add("params", parameters ?? new Dictionary());
            if (sessionId != null)
                message.Add("sessionId", sessionId);

            try {
                JSON json = JSON.Serialize(message);
                var segment = new ArraySegment<byte>(json.GetBuffer(), 0, json.Length);
                Log(">>", json.GetBuffer(), json.Length);
                lock (_sendLock) {
                    // Bounded like the answer: a socket that stops taking data
                    // (the browser going away) must not hold the macro forever.
                    if (!_socket.SendAsync(segment, WebSocketMessageType.Text, true, CancellationToken.None).Wait(timeout))
                        throw new TimeoutException(string.Format("Could not send {0} to the browser within {1} ms", method, timeout));
                }
                if (interrupt == null) {
                    if (!pending.Done.WaitOne(timeout))
                        throw new TimeoutException(string.Format("No answer from the browser to {0} within {1} ms", method, timeout));
                } else {
                    int signaled = WaitHandle.WaitAny(new[] { pending.Done, interrupt }, timeout);
                    if (signaled == WaitHandle.WaitTimeout)
                        throw new TimeoutException(string.Format("No answer from the browser to {0} within {1} ms", method, timeout));
                    if (signaled == 1 && !pending.Done.WaitOne(0))
                        return null;
                }
            } catch (AggregateException ex) {
                throw new CdpException(-1, "Failed to send to the browser: " + ex.InnerException.Message);
            } finally {
                lock (_pending)
                    _pending.Remove(id);
            }

            if (pending.Error != null) {
                int code = Convert.ToInt32(pending.Error.Get("code", -1));
                string msg = pending.Error.Get("message", "") as string;
                object data = pending.Error.Get("data", null);
                if (data != null)
                    msg += " (" + data + ")";
                throw new CdpException(code, msg);
            }
            return pending.Result ?? new Dictionary();
        }

        private void ReadLoop() {
            var buffer = new byte[64 * 1024];
            var message = new MemoryStream();
            try {
                while (_socket.State == WebSocketState.Open) {
                    var result = _socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).Result;
                    if (result.MessageType == WebSocketMessageType.Close) {
                        _closedReason = "closed by the browser";
                        break;
                    }
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage)
                        continue;
                    Log("<<", message.GetBuffer(), (int)message.Length);
                    message.Position = 0;
                    Dictionary dict = JSON.Parse(message) as Dictionary;
                    message.SetLength(0);
                    if (dict != null)
                        Dispatch(dict);
                }
            } catch (Exception ex) {
                if (_closedReason == null)
                    _closedReason = ex.GetBaseException().Message;
            }
            if (_closedReason == null)
                _closedReason = "closed";
            // release the waiting callers
            lock (_pending) {
                foreach (var p in _pending.Values) {
                    p.Error = new Dictionary();
                    p.Error.Add("code", -1);
                    p.Error.Add("message", "The connection to the browser is closed: " + _closedReason);
                    p.Done.Set();
                }
            }
        }

        private void Dispatch(Dictionary dict) {
            object idObj = dict.Get("id", null);
            if (idObj != null) {
                Pending pending;
                lock (_pending) {
                    _pending.TryGetValue(Convert.ToInt32(idObj), out pending);
                }
                if (pending != null) {
                    pending.Result = dict.Get("result", null) as Dictionary;
                    pending.Error = dict.Get("error", null) as Dictionary;
                    pending.Done.Set();
                }
                return;
            }
            var handler = EventReceived;
            if (handler != null) {
                try {
                    handler((string)dict.Get("method", null),
                        dict.Get("params", null) as Dictionary ?? new Dictionary(),
                        dict.Get("sessionId", null) as string);
                } catch { }
            }
        }

        public void Dispose() {
            if (_closedReason == null)
                _closedReason = "disposed";
            try {
                if (_socket.State == WebSocketState.Open)
                    _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None).Wait(1000);
            } catch { }
            try { _socket.Dispose(); } catch { }
        }

    }

}
