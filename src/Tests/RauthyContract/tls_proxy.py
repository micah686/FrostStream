"""Test-only TLS terminator in check_deployment's disposable network."""
import http.client
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import ssl


class Proxy(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        backend = http.client.HTTPConnection("rauthy", 8080, timeout=5)
        headers = dict(self.headers)
        headers.update({"X-Forwarded-For": self.client_address[0], "X-Forwarded-Proto": "https"})
        try:
            backend.request(self.command, self.path, self.rfile.read(int(headers.get("Content-Length", 0))), headers)
            response = backend.getresponse()
            self.send_response(response.status)
            self.end_headers()
            self.wfile.write(response.read())
        finally:
            backend.close()

    do_PUT = do_GET


server = ThreadingHTTPServer(("0.0.0.0", 443), Proxy)
context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
context.load_cert_chain("/cert.pem", "/key.pem")
server.socket = context.wrap_socket(server.socket, server_side=True)
server.serve_forever()
