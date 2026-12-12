"""Browser checks for local-only invoice XML inspection; run separately with Playwright."""
from pathlib import Path
from playwright.sync_api import sync_playwright

root = Path(__file__).resolve().parents[2]
page_url = (root / 'web/offline-validation/index.html').as_uri()
with sync_playwright() as playwright:
    browser = playwright.chromium.launch()
    page = browser.new_page()
    requests = []
    page.on('request', lambda request: requests.append(request.url))
    page.goto(page_url)
    picker = page.locator('#invoice')
    picker.set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"/>'})
    page.locator('#inspect').click()
    page.get_by_role('status').get_by_text('Incomplete:', exact=False).wait_for()
    picker.set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<Invoice>'})
    page.locator('#inspect').click()
    page.get_by_role('status').get_by_text('Rejected:', exact=False).wait_for()
    picker.set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<!DOCTYPE Invoice><Invoice/>'})
    page.locator('#inspect').click()
    page.get_by_role('status').get_by_text('Rejected:', exact=False).wait_for()
    assert all(url.startswith('file:') for url in requests), requests
    browser.close()
