"""Loopback-only static viewer with two explicit, same-origin native operations."""
import argparse
import http.client
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import os
from pathlib import Path

root = Path(__file__).resolve().parents[1] / "web/offline-validation"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--api-port", type=int, default=8080)
parser.add_argument("--port", type=int, default=8181)
args = parser.parse_args()
token = os.environ["EINVOICE_API_KEY"]
origin = f"http://127.0.0.1:{args.port}"


class Inspector(SimpleHTTPRequestHandler):
    def __init__(self, *values):
        super().__init__(*values, directory=str(root))

    def do_POST(self):
        if self.headers.get("Origin") != origin or self.headers.get("Host") != origin[7:]:
            return self.send_error(403)
        if self.path not in ("/native/hybrid/extract", "/native/validate?language=en", "/native/validate?language=de"):
            return self.send_error(404)
        length = self.headers.get("Content-Length", "")
        if not length.isdecimal() or not 0 < int(length) <= 5242880:
            return self.send_error(413)
        conn = http.client.HTTPConnection("127.0.0.1", args.api_port, timeout=90)
        try:
            conn.request("POST", "/v1/invoices/" + self.path[8:], body=self.rfile.read(int(length)),
                         headers={"Authorization": "Bearer " + token, "Content-Type":
                                  "application/pdf" if self.path.endswith("extract") else "application/xml"})
            response = conn.getresponse()
            data = response.read(8000001)
            if response.status != 200 or len(data) > 8000000:
                return self.send_error(422 if response.status == 422 else 503)
            self.send_response(200)
            self.send_header("Content-Type", "application/xml" if self.path.endswith("extract") else "application/json")
            self.send_header("Cache-Control", "no-store")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)
        except (OSError, http.client.HTTPException):
            self.send_error(503)
        finally:
            conn.close()


print(origin, flush=True)
ThreadingHTTPServer(("127.0.0.1", args.port), Inspector).serve_forever()
