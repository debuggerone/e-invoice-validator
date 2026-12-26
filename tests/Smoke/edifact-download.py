"""Offline smoke tests. Every Chromium request is intercepted."""
import hashlib
import io
import os
from pathlib import Path
import runpy
import unittest
from unittest.mock import patch
import zipfile

from playwright.sync_api import sync_playwright, Error

module = runpy.run_path(str(Path(__file__).resolve().parents[2] / "scripts/download-edifact.py"))
run = module["run"]


def archive(name, content):
    result = io.BytesIO()
    with zipfile.ZipFile(result, 'w') as z:
        z.writestr(name, content)
    return result.getvalue()


class TestDownload(unittest.TestCase):
    def setUp(self):
        manager = sync_playwright().start()
        self.addCleanup(manager.stop)
        browser = manager.chromium.launch(executable_path=os.getenv("CHROMIUM_PATH"))
        self.addCleanup(browser.close)
        self.page = browser.new_page(service_workers="block")
        self.html = '<a href="/old.zip">D.96A<img></a><a href="/new.zip">D.22A</a>'
        self.data = archive("inner.zip", archive("test", b"sample"))
        self.status = 200
        self.page.route("**/*", self.route)
        network = patch.dict(run.__globals__, urlopen=unittest.mock.Mock(side_effect=AssertionError("unexpected network")))
        network.start()
        self.addCleanup(network.stop)
        for key in module["comparison"]["PINS"]:
            module["comparison"]["PINS"][key] = hashlib.sha256(self.data).hexdigest()

    def route(self, route):
        if route.request.url == module["INDEX"]:
            route.fulfill(content_type="text/html", body=self.html)
        elif route.request.url in ("https://unece.org/old.zip", "https://unece.org/new.zip"):
            route.fulfill(status=self.status, body=self.data)
        else:
            route.abort()

    def test_both(self):
        self.assertTrue(run(self.page))

    def test_denied(self):
        self.status = 403
        with self.assertRaisesRegex(Error, "HTTP 403"):
            run(self.page)

    def test_html(self):
        self.data = b"<html>Access denied</html>"
        with self.assertRaisesRegex(ValueError, "not a ZIP"):
            run(self.page)

    def test_links(self):
        for href in ["https://example.org/a", "/a"]:
            self.html = f'<a href="{href}">D96A</a>'
            if href == "/a":
                self.html += '<a href="/b">D.96A</a>'
            with self.assertRaises(ValueError):
                run(self.page)

    def test_mismatch(self):
        reference = self.data
        self.data = archive("inner.zip", archive("test", b"changed"))
        with patch.dict(run.__globals__, urlopen=lambda *a, **kw: io.BytesIO(reference)):
            self.assertFalse(run(self.page))


if __name__ == "__main__":
    unittest.main()
