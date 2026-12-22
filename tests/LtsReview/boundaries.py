"""Probe isolated regulatory boundaries without treating unrelated findings as success."""
import json
from pathlib import Path
import re
import traceback
import xml.etree.ElementTree as ET

from replay import CI, CBC, CAC, examples, transform


def require(condition, label):
    if not condition:
        raise ValueError(label)
    print("Passed", label, flush=True)


def rules(source):
    return {element.get("id"): element.get("test") for element in ET.parse(source).iterfind(".//{*}assert")}


def probe(doc, sheet):
    path = CI / "boundary.xml"
    ET.ElementTree(doc).write(path, encoding="utf-8", xml_declaration=True)
    return transform(path, sheet)


def invoice(name):
    version = json.loads((CI / name / "manifest.json").read_text())["version"]
    return ET.fromstring(examples(name, version)[0])


def bis(name):
    directory = CI / name / "rules"
    old = CI / "old" if name == "billing" else CI / "sb-old/rules"
    source = "CEN-EN16931-UBL.sch"
    before, after = rules(old / source), rules(directory / source)
    def vatex(table):
        return set(re.findall(r"VATEX-[A-Za-z0-9-]+", table["BR-CL-22"]))
    additions = vatex(after) - vatex(before)
    require(len(additions) == 18, (name, sorted(additions)))
    root = invoice(name)
    party = root.find(".//" + CAC + "Party")
    tax = root.find(".//" + CAC + "TaxSubtotal/" + CAC + "TaxCategory")
    for code in ("0208", "0249", "0250", "0251"):
        ET.SubElement(ET.SubElement(party, CAC + "PartyIdentification"), CBC + "ID", schemeID=code).text = "123"
    for code in sorted(additions | {"VATEX-FR-CGI261D-3"}):
        ET.SubElement(tax, CBC + "TaxExemptionReasonCode").text = code
    sheet = directory / "CEN-EN16931-UBL.xslt"
    targets = {"BR-CL-10", "BR-CL-22"}
    require(not targets.intersection(probe(root, sheet)), name + " ICD and VATEX")
    ET.SubElement(ET.SubElement(party, CAC + "PartyIdentification"), CBC + "ID", schemeID="9999").text = "123"
    ET.SubElement(tax, CBC + "TaxExemptionReasonCode").text = "VATEX-INVALID"
    require(targets <= probe(root, sheet).keys(), name + " invalid ICD and VATEX")


def currencies():
    source = rules(CI / "regional-rules/CEN-EN16931-UBL.sch")
    catalog = ET.parse(CI / "regional-codelists/structure/codelist/ISO4217_2015.xml")
    values = {n.text.strip() for n in catalog.findall(".//{*}Code/{*}Id")}
    for rule in ("BR-CL-03", "BR-CL-04", "BR-CL-05"):
        embedded = set(re.search(r"contains\(\s*' ([A-Z ]+) '\s*,", source[rule])[1].split())
        require(embedded == values and "STN" in values and "STD" not in values, (rule, sorted(values ^ embedded)))
    diff = json.loads((CI / "billing/cen-provenance/UNCL4451-source-comparison.json").read_text())
    require(not diff["peppolOnly"] and not diff["cenOnly"], diff)


def billing_types():
    root = invoice("billing")
    for folder in ("old", "regional-rules"):
        for country in ("DE", "SE", "SK"):
            for side in ("Supplier", "Customer"):
                party = root.find(CAC + "Accounting" + side + "Party")
                party.find(".//" + CAC + "PostalAddress/" + CAC + "Country/" + CBC + "IdentificationCode").text = country
            for code in ("384", "326", "389"):
                root.find(CBC + "InvoiceTypeCode").text = code
                findings = probe(root, CI / folder / "PEPPOL-EN16931-UBL.xslt")
                allowed = country == "DE" or (country == "SK" and code == "384")
                require(("PEPPOL-EN16931-P0112" in findings) != allowed, (folder, country, code))


def pint():
    def locks(version):
        return json.loads(Path(f"resources/pint-{version}/sources.json").read_text())["jurisdictions"]
    baseline, candidate = locks("1.1.3"), locks("1.1.4")
    for key in ("jp", "ae", "ae-sb", "om", "om-sb"):
        require(baseline[key] == candidate[key], key + " retained")
    for key in ("aunz", "sg", "my"):
        for kind in ("invoice", "creditnote"):
            directory = CI / key / "pint" / ("trn-" + kind) / "schematron"
            shared = rules(directory / "PINT-UBL-validation-preprocessed.sch")
            for rule, codes in (("10", ["0249", "0250", "0251"]), ("25", ["9960"]), ("04", ["XXX"]), ("16", ["69"])):
                require(all(" " + code + " " in shared["ibr-cl-" + rule] for code in codes), (key, kind, codes))


def aligned(name):
    return CI / name / "pint/trn-invoice/schematron/PINT-jurisdiction-aligned-rules.xslt"


def australia():
    root = invoice("aunz")
    ET.SubElement(root, CAC + "TaxRepresentativeParty")
    amount = root.find(".//" + CBC + "PayableAmount")
    amount.set("currencyID", "JPY")
    amount.text = "1.1"
    bad = probe(root, aligned("aunz"))
    require({"aligned-ibrp-005", "aligned-ibr-006-aunz"} <= bad.keys(), "A-NZ JPY and tax representative")
    amount.set("currencyID", "KWD")
    amount.text = "1.123"
    require("aligned-ibrp-005" not in probe(root, aligned("aunz")), "A-NZ KWD")


def malaysia():
    root = invoice("my")
    seller = root.find(CAC + "AccountingSupplierParty/" + CAC + "Party")
    for tax in seller.findall(CAC + "PartyTaxScheme"):
        tax.find(CAC + "TaxScheme/" + CBC + "ID").text = "AAL"
    for identifier in seller.findall(CAC + "PartyIdentification/" + CBC + "ID"):
        identifier.attrib.pop("schemeName", None)
    require("ibr-04-my" in probe(root, aligned("my")), "AAL cannot replace TIN")
    ET.SubElement(ET.SubElement(seller, CAC + "PartyIdentification"), CBC + "ID", schemeName="TIN").text = "C1234567890"
    require("ibr-04-my" not in probe(root, aligned("my")), "Explicit TIN")


def singapore():
    root = invoice("sg")
    folder = aligned("sg").parent
    rules_text = (folder / "PINT-jurisdiction-aligned-rules.sch").read_text()
    require(all(code in rules_text for code in ("SR-DSPS", "SR-GMS")), "Singapore special GST categories")
    for total in root.findall(CAC + "TaxTotal"):
        for child in total.findall(CAC + "TaxSubtotal"):
            total.remove(child)
    require("BR-CO-18-GST-SG" in probe(root, aligned("sg")), "Singapore GST breakdown")
    ns = "{http://www.unece.org/cefact/namespaces/StandardBusinessDocumentHeader}"
    wrapper = ET.Element(ns + "StandardBusinessDocument")
    header = ET.SubElement(wrapper, ns + "StandardBusinessDocumentHeader")
    for role in ("Sender", "Receiver"):
        ET.SubElement(ET.SubElement(header, ns + role), ns + "Identifier").text = "0002:wrong"
    wrapper.append(root)
    result = probe(wrapper, folder / "SG-Envelope-Rules.xslt")
    require(all(result.get("BR-SBDH-" + n) == "warning" for n in "12"), ("SG envelope", result))


errors = []
for case in (currencies, lambda: bis("billing"), lambda: bis("sb"), pint, australia, malaysia, singapore, billing_types):
    try:
        case()
    except Exception:
        traceback.print_exc()
        errors.append(case.__name__)
if errors:
    raise SystemExit(errors)
