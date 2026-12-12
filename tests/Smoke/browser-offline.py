"""Browser checks for local-only invoice XML inspection."""
import http.server
from functools import partial
from pathlib import Path
import threading
from playwright.sync_api import sync_playwright

root = Path(__file__).resolve().parents[2]
handler = partial(http.server.SimpleHTTPRequestHandler, directory=str(root / 'web/offline-validation'))
server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), handler)
threading.Thread(target=server.serve_forever, daemon=True).start()
try:
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch()
        page = browser.new_page()
        requests = []
        page.on('request', lambda request: requests.append(request.url))
        origin = f'http://127.0.0.1:{server.server_port}'
        page.goto(origin + '/')
        picker = page.locator('#invoice')
        picker.set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"/>'})
        page.locator('#inspect').click()
        page.get_by_text('Incomplete:', exact=False).wait_for()
        picker.set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<Invoice>'})
        page.locator('#inspect').click()
        page.get_by_text('Rejected:', exact=False).wait_for()
        picker.set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<!DOCTYPE Invoice><Invoice/>'})
        page.locator('#inspect').click()
        page.get_by_text('Rejected:', exact=False).wait_for()
        assert all(url.startswith(origin + '/') for url in requests), requests
        browser.close()
finally:
    server.shutdown()
    server.server_close()
