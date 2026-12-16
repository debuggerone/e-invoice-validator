#!/usr/bin/env python3
"""Build standalone NLCIUS or OIOUBL rule packages from digest-pinned public inputs."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import time
import urllib.request
from zipfile import ZipFile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("standard", choices=["nlcius", "oioubl"])
parser.add_argument("output", type=Path)
parser.add_argument("--examples", action="store_true", help="Extract Danish publisher examples alongside the package")
args = parser.parse_args()
root = args.output
if root.exists():
    raise SystemExit("Use a new package directory.")
nl = args.standard == "nlcius"
version = "2026-11-27" if nl else "1.17.2"
identity = "urn:cen.eu:en16931:2017#compliant#urn:fdc:nen.nl:nlcius:v1.0" if nl else "OIOUBL-2.1"
profile = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0" if nl else "urn:www.nesubl.eu:profiles:profile5:ver2.0"
assets, profiles = {}, {}


def fetch(url, expected):
    for attempt in range(3):
        try:
            with urllib.request.urlopen(url, timeout=40) as response:
                data = response.read(8_000_001)
            break
        except OSError:
            if attempt == 2:
                raise
            time.sleep(2)
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError("Unexpected SHA-256 for " + url)
    return data


def add(name, data, source, license_name):
    target = root / name
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_bytes(data)
    assets[name] = dict(path=name, sha256=hashlib.sha256(data).hexdigest(), source=source,
                        license=license_name, distribution="download")
    return name


# Do not mix the Danish legacy profile with BIS or convert its warnings into errors.
def wrap(original):
    entry = '<xsl:template match="/">'
    if original.count(entry) != 1 or original.count('</xsl:stylesheet>') != 1:
        raise ValueError("Unexpected Danish template structure")
    original = original.replace(entry, '<xsl:template name="national-report">')
    # SaxonCS 13.1 breaks parent pointers when lifting a nested attribute/child
    # union. Attributes always precede child nodes and these axes are disjoint.
    original = original.replace('select="@*|*|comment()|processing-instruction()"',
                                'select="(@*, node()[not(self::text())])"')
    original = original.replace('select="@*|node()"', 'select="(@*, node())"')
    adapter = """      <xsl:template match="/">
        <xsl:variable name="report"><xsl:call-template name="national-report"/></xsl:variable>
        <xsl:if test="not($report/Schematron/Information) or $report/Schematron/*[not(self::Information or self::Error)]">
          <xsl:message terminate="yes">Unexpected OIOUBL output</xsl:message>
        </xsl:if>
        <svrl:schematron-output xmlns:svrl="http://purl.oclc.org/dsdl/svrl">
          <xsl:for-each select="$report/Schematron/Error">
            <xsl:variable name="code" select="substring-before(substring-after(Description,'['),']')"/>
            <svrl:failed-assert id="{$code}" location="{Xpath}" test="{Pattern}"
                flag="{if (starts-with($code,'W-')) then 'warning' else 'fatal'}">
              <svrl:text><xsl:value-of select="normalize-space(Description)"/></svrl:text>
            </svrl:failed-assert>
          </xsl:for-each>
        </svrl:schematron-output>
      </xsl:template>
    </xsl:stylesheet>"""
    return original.replace('</xsl:stylesheet>', adapter).encode()


pins = json.loads((Path(__file__).resolve().parents[1] / "resources/national-schemas.json").read_text())
kosit = pins["ro-syntax.zip"]
with ZipFile(io.BytesIO(fetch(kosit["url"], kosit["sha256"]))) as syntax:
    for folder, prefix in [("resources/ubl/2.1/xsd/", "ubl/"), ("resources/cii/16b/xsd/", "cii/")]:
        if not nl and prefix == "cii/":
            continue
        for path in sorted(syntax.namelist()):
            if path.startswith(folder) and path.endswith(".xsd"):
                add(prefix + path[len(folder):], syntax.read(path), kosit["url"], "See KoSIT distribution notices")

if nl:
    base = "https://raw.githubusercontent.com/peppolautoriteit-nl/validation/3e61a0b7ff89142e0844a5a1e6bb312b8c0dab15/xsl/"
    for name, digest in [("si-ubl-2.0.xsl", "356a5203a0d1511a01f7c7a9eff6d84a39c1d0892d62c8f3adfd42f6119993cf"),
                         ("nlcius-cii-1.0.xsl", "0e065417c9592b85cb9ef61fc2dc41b39e6cfd5b079accd2cc4ca221aef074a3")]:
        add(name, fetch(base + name, digest), base + name, "MIT, Stichting Simplerinvoicing. Retain CEN notices.")
else:
    url = ("https://raw.githubusercontent.com/phax/phive-rules/7fdd209fb57ca1fd5423de7211501e20faa5d65b/"
           "phive-rules-oioubl/docs/OIOUBL_Schematron_2026-05-01_v1.17.2.ec0bcd89.zip")
    with ZipFile(io.BytesIO(fetch(url, "d8b84ac521abacebde7d15f799f2fcb6dfce01f98ca706fe3c09b7c13c5d4bff"))) as archive:
        for kind in ("Invoice", "CreditNote"):
            original = kind + ".xsl"
            add(original, archive.read(f"Stylesheets/OIOUBL_{kind}_Schematron.xsl"), url, "See NemHandel release terms")
            add(kind + "-svrl.xsl", wrap((root / original).read_text(encoding="utf-8-sig")), "https://github.com/debuggerone/e-invoice-validator", "AGPL-3.0-only")
            if args.examples:
                with (root.parent / f"dk-{kind}.xml").open("xb") as out:
                    out.write(archive.read(f"Eksempelfiler/OIOUBL_{kind}_v2p2.xml"))

for kind in (["Invoice", "CreditNote", "CII"] if nl else ["Invoice", "CreditNote"]):
    cii = kind == "CII"
    schema = "cii/CrossIndustryInvoice_100pD16B.xsd" if cii else f"ubl/maindoc/UBL-{kind}-2.1.xsd"
    graph = [key for key in assets if key.startswith("cii/" if cii else "ubl/") and key != schema]
    xsd = dict(id="xsd", type="xsd", artifact=schema, dependencies=graph, resultFormat="schema-diagnostics", onFailure="stop")
    if not cii:
        sig = ["ubl/common/UBL-xmldsig-core-schema-2.1.xsd"]
        xsd.update(preloadedSchemas=sig, trustedInternalDtdSchemas=sig)
    sheet = ("nlcius-cii-1.0.xsl" if cii else "si-ubl-2.0.xsl") if nl else kind + "-svrl.xsl"
    rules = dict(id=args.standard, type="xslt", artifact=sheet, dependencies=[],
                 resultFormat="svrl", onFailure="continue")
    entry = dict(syntax="CrossIndustryInvoice" if cii else "Ubl"+kind, documentIdentifiers=[identity], steps=[xsd,rules])
    if nl:
        profiles[kind] = entry
    if not cii:
        profiles[kind+"-process"] = dict(entry, processIdentifiers=[profile])
(root / "manifest.json").write_text(json.dumps(dict(schemaVersion=1, standard=args.standard, version=version,
                                                  artifacts=assets, profiles=profiles), indent=2)+"\n")
