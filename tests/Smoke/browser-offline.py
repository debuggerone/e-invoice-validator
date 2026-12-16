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
        # XML is parsed in a detached XML document, never inserted as HTML.
        # Active content and external references must remain inert.
        payload = b'''<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
            xmlns:svg="http://www.w3.org/2000/svg" xmlns:html="http://www.w3.org/1999/xhtml">
            <html:script>window.invoiceXssExecuted = true</html:script>
            <svg:svg onload="window.invoiceXssExecuted = true"/>
            <html:img src="https://invoice-xss.invalid/tracker" onerror="window.invoiceXssExecuted = true"/>
        </Invoice>'''
        picker.set_input_files({'name': 'active-content.xml', 'mimeType': 'application/xml', 'buffer': payload})
        page.locator('#inspect').click()
        page.get_by_text('Incomplete:', exact=False).wait_for()
        page.wait_for_timeout(300)
        assert page.evaluate('window.invoiceXssExecuted === undefined')
        assert page.locator('#result').locator('script, svg, img').count() == 0
        assert all(url.startswith(origin + '/') for url in requests), requests
        picker.set_input_files([
            {'name': 'one.xml', 'mimeType': 'application/xml', 'buffer': payload},
            {'name': 'two.pdf', 'mimeType': 'application/pdf', 'buffer': b'%PDF-1.7'}])
        page.locator('#inspect').click()
        page.get_by_text('2 files processed.').wait_for()
        assert page.locator('#documents section').count() == 2
        assert page.locator('#documents script, #documents svg, #documents img').count() == 0
        with page.expect_download() as exported:
            page.locator('#download').click()
        import json
        reports = json.loads(exported.value.path().read_bytes())
        assert [r['file'] for r in reports] == ['one.xml', 'two.pdf']
        assert all(r['outcome'] == 'incomplete' for r in reports)
        assert not any('/native/' in url for url in requests)
        browser.close()
finally:
    server.shutdown()
    server.server_close()
