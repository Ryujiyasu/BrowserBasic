# Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).
#
# Serves the stand-ins for the sites that Examples/Excel/Examples.xlsm visits,
# one local port per site, so that a macro's relative URLs ("/intl/en/about/")
# and baseUrl stay on the same stand-in. substitutions.tsv maps each real
# origin to its port.
#
#   python serve.py            (Ctrl+C to stop)
#
# Under sites/<host>/ a request path maps to a file:
#   /                 -> index.html
#   /a/b              -> a/b.html, or a/b/index.html
#   ':' in a path     -> '_'  (Windows file names cannot hold ':')
# A few paths behave like the real site; see ROUTES below.

import base64
import http.server
import os
import socketserver
import sys
import threading

HERE = os.path.dirname(os.path.abspath(__file__))
SITES = os.path.join(HERE, 'sites')

PORTS = {
    8801: 'www.google.co.uk',
    8802: 'en.wikipedia.org',
    8803: 'the-internet.herokuapp.com',
    8804: 'www.amazon.com',
    8805: 'html5demos.com',
    8806: 'www.mozilla.org',
    8807: 'odyniec.net',
    8808: 'form.timeform.betfair.com',
    8809: 'stats.nba.com',
    8810: 'vortex.data.microsoft.com',
}

# Paths behind HTTP basic authentication (admin / admin), as on the-internet.
AUTH = {('the-internet.herokuapp.com', '/basic_auth'),
        ('the-internet.herokuapp.com', '/download_secure')}

# Paths the real site redirects to a canonical form.
REDIRECTS = {
    ('en.wikipedia.org', '/'): '/wiki/Main_Page',
    ('www.google.co.uk', '/intl/en/policies/privacy'): '/intl/en/policies/privacy/',
}

TYPES = {'.html': 'text/html; charset=utf-8', '.js': 'application/javascript',
         '.json': 'application/json', '.pdf': 'application/pdf', '.png': 'image/png',
         '.css': 'text/css'}


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'

    def site(self):
        return PORTS[self.server.server_address[1]]

    def send(self, code, body, ctype='text/html; charset=utf-8', headers=()):
        if isinstance(body, str):
            body = body.encode('utf-8')
        self.send_response(code)
        self.send_header('Content-Type', ctype)
        self.send_header('Content-Length', str(len(body)))
        self.send_header('Cache-Control', 'no-store')
        for k, v in headers:
            self.send_header(k, v)
        self.end_headers()
        if self.command != 'HEAD':
            self.wfile.write(body)

    def authorised(self, path):
        if (self.site(), path) not in AUTH:
            return True
        want = 'Basic ' + base64.b64encode(b'admin:admin').decode()
        if self.headers.get('Authorization') == want:
            return True
        self.send(401, '<html><body>Not authorized</body></html>',
                  headers=[('WWW-Authenticate', 'Basic realm="Restricted Area"')])
        return False

    def file_for(self, path):
        root = os.path.join(SITES, self.site())
        rel = path.lstrip('/').replace(':', '_')
        candidates = [rel] if os.path.splitext(rel)[1] else []
        candidates += [rel + '.html', os.path.join(rel, 'index.html')]
        for c in candidates:
            full = os.path.normpath(os.path.join(root, c))
            if full.startswith(root) and os.path.isfile(full):
                return full
        return None

    def do_HEAD(self):
        self.do_GET()

    def do_GET(self):
        path = self.path.split('?', 1)[0].split('#', 1)[0]
        target = REDIRECTS.get((self.site(), path))
        if target:
            return self.send(301, '', headers=[('Location', target)])
        if not self.authorised(path):
            return
        if (self.site(), path) == ('the-internet.herokuapp.com', '/download_secure'):
            # The real page sets its session cookie here (Handle_Cookies reads it).
            extra = [('Set-Cookie', 'rack.session=stand-in; path=/; HttpOnly')]
        else:
            extra = []
        if path == '/collect/v1':
            # vortex.data.microsoft.com answered telemetry posts with {"acc":1}.
            return self.send(200, '{"acc":1}', 'application/json',
                             [('Access-Control-Allow-Origin', '*')])
        full = self.file_for(path)
        if not full:
            return self.send(404, '<html><head><title>Not Found</title></head>'
                                  '<body><h1>Not Found</h1></body></html>')
        with open(full, 'rb') as f:
            body = f.read()
        if full.endswith('.pdf'):
            # Served as a download, as the real document links were, so that a
            # macro's download folder (SetPreference) is what gets tested.
            extra.append(('Content-Disposition', 'attachment; filename="%s"' % os.path.basename(full)))
        self.send(200, body, TYPES.get(os.path.splitext(full)[1], 'application/octet-stream'), extra)

    def do_POST(self):
        path = self.path.split('?', 1)[0]
        length = int(self.headers.get('Content-Length') or 0)
        data = self.rfile.read(length) if length else b''
        if (self.site(), path) == ('the-internet.herokuapp.com', '/upload'):
            name = b''
            marker = b'filename="'
            if marker in data:
                name = data.split(marker, 1)[1].split(b'"', 1)[0]
            return self.send(200, '<html><head><title>The Internet</title></head><body>'
                                  '<div class="example"><h3>File Uploaded!</h3>'
                                  '<div id="uploaded-files">%s</div></div></body></html>'
                             % name.decode('utf-8', 'replace'))
        self.send(404, 'Not Found')

    def log_message(self, fmt, *args):
        sys.stderr.write('%s %s\n' % (self.site(), fmt % args))


class Server(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True
    allow_reuse_address = True


def main():
    servers = [Server(('127.0.0.1', port), Handler) for port in PORTS]
    for s in servers:
        threading.Thread(target=s.serve_forever, daemon=True).start()
    print('serving %d stand-in sites on ports %d-%d' % (len(servers), min(PORTS), max(PORTS)), flush=True)
    try:
        threading.Event().wait()
    except KeyboardInterrupt:
        pass


if __name__ == '__main__':
    main()
