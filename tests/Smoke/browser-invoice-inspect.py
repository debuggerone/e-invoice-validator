"""Exercise local XML inspection without a remote invoice service."""
import http.server
import json
from functools import partial
from pathlib import Path
import threading
from playwright.sync_api import sync_playwright

root = Path(__file__).resolve().parents[2]
handler = partial(http.server.SimpleHTTPRequestHandler, directory=str(root / 'src/EInvoice.Api/wwwroot'))
server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), handler)
threading.Thread(target=server.serve_forever, daemon=True).start()
try:
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch()
        for width in (320, 375, 390, 768, 1024, 1440, 1920):
            page = browser.new_page(viewport={'width': width, 'height': 900}, locale='de-DE')
            requests = []
            def inspect(route):
                requests.append(route.request.url)
                route.fulfill(status=200, content_type='application/json', body=json.dumps({'document': {'id': 'INV-1'}, 'unsupportedPaths': [], 'issues': []}))
            page.route('**/v1/invoices/inspect', inspect)
            page.goto(f'http://127.0.0.1:{server.server_port}/')
            page.locator('#token').fill('local-test')
            page.locator('#file').set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<Invoice/>'})
            page.locator('#inspect button').click()
            page.locator('#download:visible').wait_for()
            assert 'INV-1' in page.locator('#result').inner_text() and len(requests) == 1
            assert page.evaluate('document.documentElement.scrollWidth <= window.innerWidth')
            page.locator('#language').select_option('en')
            page.get_by_text('Read an electronic invoice', exact=True).wait_for()
            page.close()
        browser.close()
finally:
    server.shutdown()
    server.server_close()
