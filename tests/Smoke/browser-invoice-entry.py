"""Exercise the local entry screen without sending invoice data to an external service."""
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
            page = browser.new_page(viewport={'width': width, 'height': 900}, locale='en-US')
            seen = []
            def invoice(route):
                seen.append((route.request.url, json.loads(route.request.post_data)))
                route.fulfill(status=200, content_type='application/xml', body='<invoice/>')
            page.route('**/v2/invoices?*', invoice)
            page.goto(f'http://127.0.0.1:{server.server_port}/')
            page.locator('[name=apiKey]').fill('local-test')
            page.locator('[name=number]').fill('INV-1')
            page.locator('[name=issueDate]').fill('2026-12-01')
            page.locator('[name=sellerName]').fill('Seller')
            page.locator('[name=buyerName]').fill('Buyer')
            page.locator('[name=sellerContactEmail]').fill('invoice@example.invalid')
            page.locator('[name=paymentAccount]').fill('DE89370400440532013000')
            page.locator('[name=documentType]').select_option('381')
            page.locator('#add-line').click()
            for index in range(2):
                line = page.locator('.invoice-line').nth(index)
                line.locator('[name=item]').fill(f'Item {index + 1}')
                line.locator('[name=quantity]').fill('2')
                line.locator('[name=price]').fill('90')
            page.locator('[type=submit]').click()
            page.locator('#download:visible').wait_for()
            assert len(seen) == 1 and 'format=xrechnung-ubl-creditnote' in seen[0][0]
            assert seen[0][1]['invoice']['invoiceTypeCode'] == '381'
            assert len(seen[0][1]['invoice']['invoiceLines']) == 2
            assert seen[0][1]['invoice']['seller']['contactEmail'] == 'invoice@example.invalid'
            assert seen[0][1]['invoice']['payment']['accountIdentifier'] == 'DE89370400440532013000'
            assert page.evaluate('document.documentElement.scrollWidth <= window.innerWidth')
            page.locator('#language').select_option('de')
            page.get_by_text('Rechnung erstellen', exact=True).wait_for()
            page.close()
        browser.close()
finally:
    server.shutdown()
    server.server_close()
