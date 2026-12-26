#!/usr/bin/env python3
"""Check UNECE D.96A and D.22A against frozen inputs. No archive is retained."""
import base64
import hashlib
import json
from pathlib import Path
import re
import runpy
import tempfile
from urllib.parse import urlsplit
from urllib.request import urlopen

from playwright.sync_api import sync_playwright

INDEX = "https://unece.org/trade/uncefact/unedifact/download"
SOURCES = {
    "D96A": "smooks/smooks-edi-cartridge/b60b715cfc84cfffdecb1cfbbf7065af08107ecd",
    "D22A": "Guite/smooks-edi-cartridge/60d5107ebe29475a6f35d6e858a9762d2f73acb4",
}
comparison = runpy.run_path(str(Path(__file__).with_name("compare-edifact-original.py")))
LIMIT = comparison["LIMIT"]


def find_link(page, edition):
    links = page.locator("a[href]").evaluate_all(
        "nodes => nodes.map(a => [a.textContent.trim(), a.href])")
    urls = {href for label, href in links
            if re.fullmatch(r"D\.?\s*" + edition[1:], label, re.I)}
    if len(urls) != 1:
        raise ValueError(f"{edition}: expected one UNECE download link, found {len(urls)}")
    url = urls.pop()
    parts = urlsplit(url)
    if parts.scheme != "https" or parts.netloc != "unece.org" or "#" in url:
        raise ValueError(f"{edition}: unexpected download origin or fragment")
    return url


def download(page, edition, target):
    url = find_link(page, edition)
    # Use Chromium's session, including the index's cookies and referrer.
    reader = page.evaluate_handle("""async url => {
        const response = await fetch(url, {mode: 'same-origin', redirect: 'error',
            signal: AbortSignal.timeout(60000)});
        if (response.status !== 200) throw Error('UNECE HTTP ' + response.status);
        return response.body.getReader();
    }""", url)
    try:
        with target.open("wb") as stream:
            while True:
                chunk = reader.evaluate("""async reader => {
                    const {done, value} = await reader.read();
                    if (done) return null;
                    let binary = '';
                    for (let i = 0; i < value.length; i += 8192)
                        binary += String.fromCharCode(...value.subarray(i, i + 8192));
                    return btoa(binary);
                }""")
                if chunk is None:
                    break
                stream.write(base64.b64decode(chunk, validate=True))
                if stream.tell() > LIMIT:
                    raise ValueError(f"{edition}: archive too large")
    finally:
        reader.dispose()
    with target.open("rb") as stream:
        if stream.read(4) != b"PK\x03\x04":
            raise ValueError(f"{edition}: UNECE response is not a ZIP")
    return comparison["inventory"](target)


def check(page, edition, folder):
    digest, actual = download(page, edition, folder / "unece.zip")
    pin = comparison["PINS"][edition]
    if digest == pin:
        different = 0
    else:
        source = f"https://raw.githubusercontent.com/{SOURCES[edition]}/edifact-schemas/src/main/resources/{edition.lower()}.zip"
        with urlopen(source, timeout=45) as response:
            data = response.read(LIMIT + 1)
        if hashlib.sha256(data).hexdigest() != pin:
            raise ValueError(f"{edition}: reference checksum mismatch")
        reference = folder / "reference.zip"
        reference.write_bytes(data)
        _, expected = comparison["inventory"](reference)
        different = sum(sorted(actual.get(k, [])) != sorted(expected.get(k, []))
                        for k in actual.keys() | expected.keys())
    print(json.dumps(dict(directory=edition, original=digest, pinned=pin,
                          identicalArchive=digest == pin, differingHashGroups=different)))
    return different == 0


def run(page):
    response = page.goto(INDEX, wait_until="domcontentloaded", timeout=60000)
    if response is None or response.status != 200 or page.url.rstrip("/") != INDEX:
        raise RuntimeError(f"UNECE index unavailable (HTTP {response.status if response else 'unknown'})")
    page.locator("a[href]").filter(has_text=re.compile(r"^\s*D\.?\s*96A\s*$", re.I)).first.wait_for(state="attached")
    success = True
    for edition in SOURCES:
        with tempfile.TemporaryDirectory() as directory:
            success &= check(page, edition, Path(directory))
    return success


if __name__ == "__main__":
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch()
        try:
            if not run(browser.new_page(service_workers="block")):
                raise SystemExit("Directory members differ. Review privately before changing pins.")
        finally:
            browser.close()
