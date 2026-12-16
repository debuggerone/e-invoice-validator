"""Use the returned response as a context manager. HTTP errors retain their original body."""
from http.client import HTTPConnection, HTTPSConnection
from urllib.parse import quote, urlencode, urlsplit
from operations import OPERATIONS
import json
import re


def request(base, token, operation, body=None, media="application/xml", *, path=None, query=None,
            timeout=30, background=False):
    method, route = OPERATIONS[operation]
    url = urlsplit(base)
    if url.scheme not in ("http", "https"):
        raise ValueError("HTTP(S) URL required")
    route = re.sub(r"{(\w+)}", lambda m: quote((path or {})[m[1]], safe=""), route)
    connection = (HTTPSConnection if url.scheme == "https" else HTTPConnection)(url.netloc, timeout=timeout)
    headers = {"Authorization": "Bearer " + token, "Content-Type": media, "Connection": "close"}
    if background:
        headers["Prefer"] = "respond-async"
    connection.request(method, url.path.rstrip("/") + route + ("?" + urlencode(query, doseq=True) if query else ""),
                       body=body, headers=headers)
    return connection.getresponse()


def rows(response):
    if response.status != 200 or response.headers.get_content_type() != "application/x-ndjson":
        raise ValueError(response.status, response.read())
    for line in response:
        yield json.loads(line)
