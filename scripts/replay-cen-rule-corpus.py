#!/usr/bin/env python3
"""Replay official CEN rule-scoped examples with the pinned release stylesheets."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path, PurePosixPath
import subprocess
from urllib.request import urlopen
from xml.dom import Node, minidom
import xml.etree.ElementTree as ET
from zipfile import ZipFile

REPO = Path(__file__).resolve().parents[1]
VEFA = "http://difi.no/xsd/vefa/validator/1.0"
SVRL = "{http://purl.oclc.org/dsdl/svrl}"
SYNTAX = {
    "Invoice": "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2",
    "CreditNote": "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2",
    "CrossIndustryInvoice": "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100",
}


def elements(node):
    return [child for child in node.childNodes if child.nodeType == Node.ELEMENT_NODE]


def select(node, name):
    return [child for child in elements(node) if child.namespaceURI == VEFA and child.localName == name]


def write_fragment(invoice, path):
    # A standalone document needs namespace declarations inherited from its VEFA wrapper.
    fragment = invoice.cloneNode(deep=True)
    ancestor = invoice.parentNode
    while ancestor.nodeType == Node.ELEMENT_NODE:
        for key in ancestor.attributes.keys():
            if (key == "xmlns" or key.startswith("xmlns:")) and not fragment.hasAttribute(key):
                fragment.setAttribute(key, ancestor.getAttribute(key))
        ancestor = ancestor.parentNode
    path.write_bytes(fragment.toxml(encoding="utf-8"))


def extract_cases(archive_path, output, lock):
    counts, files = Counter(), Counter()
    cases = []
    with ZipFile(archive_path) as archive:
        for item in sorted(archive.infolist(), key=lambda entry: entry.filename):
            member = PurePosixPath(item.filename)
            rel = PurePosixPath(*member.parts[1:])
            suite = str(rel.parent)
            if suite not in lock["suites"] or rel.suffix.lower() != ".xml":
                continue
            spec = lock["suites"][suite]
            xml = archive.read(item)
            if b"<!DOCTYPE" in xml.upper():
                raise ValueError(f"Unexpected DTD in upstream suite {rel}")
            doc = minidom.parseString(xml)
            root = doc.documentElement
            if root.namespaceURI != VEFA or root.localName != "testSet":
                raise ValueError(f"Unexpected test set in {rel}")
            files[suite] += 1
            for index, case in enumerate(select(root, "test"), start=1):
                expected = []
                [assertions] = select(case, "assert")
                for assertion in elements(assertions):
                    if assertion.namespaceURI != VEFA or assertion.localName not in ("description", "success", "warning", "error"):
                        raise ValueError(f"Unknown upstream assertion in {rel}#{index}")
                    if assertion.localName != "description":
                        rule = "".join(n.data for n in assertion.childNodes if n.nodeType == Node.TEXT_NODE).strip()
                        if not rule:
                            raise ValueError(f"Empty expected rule in {rel}#{index}")
                        expected.append({"rule": rule, "outcome": assertion.localName})
                [invoice] = [node for node in elements(case) if node is not assertions]
                # The upstream UBL credit-note suite also contains invoice-rooted
                # fragments. Preserve the actual root and report the discrepancy.
                actual_root = invoice.localName
                allowed_roots = ("Invoice", "CreditNote") if spec["syntax"] == "ubl" else ("CrossIndustryInvoice",)
                if not expected or actual_root not in allowed_roots or invoice.namespaceURI != SYNTAX[actual_root]:
                    raise ValueError(f"Missing expectation or incorrect syntax in {rel}#{index}")
                name = f"case-{len(cases):04}.xml"
                syntax = spec["syntax"]
                write_fragment(invoice, output / syntax / "inputs" / name)
                cases.append({"source": str(rel), "case": index, "syntax": syntax, "sourceSuiteRoot": spec["root"], "actualRoot": actual_root, "file": name, "expected": expected})
                counts[suite] += 1
            doc.unlink()
    for suite, spec in lock["suites"].items():
        if (counts[suite], files[suite]) != (spec["cases"], spec["files"]):
            raise ValueError(f"Unexpected size of the official {suite} corpus")
    return cases


def compare(case, report_path):
    try:
        doc = ET.parse(report_path).getroot()
        if doc.tag != SVRL + "schematron-output":
            raise ValueError("Missing SVRL root")
        findings = {}
        for node in doc.iter(SVRL + "failed-assert"):
            rule = node.get("id")
            flag = (node.get("flag") or node.get("role") or "error").lower()
            findings.setdefault(rule, set()).add("error" if flag == "fatal" else flag)
        differences = []
        for assertion in case["expected"]:
            rule, expected = assertion["rule"], assertion["outcome"]
            actual = sorted(findings.get(rule, ()))
            if (expected == "success" and actual) or (expected != "success" and expected not in actual):
                kind = "unexpected-rule" if expected == "success" else "wrong-severity" if actual else "missing-rule"
                differences.append({"rule": rule, "expected": expected, "observed": actual, "kind": kind})
        return {"differences": differences}
    except (OSError, ValueError, ET.ParseError) as error:
        return {"executionError": str(error)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("assets", type=Path, help="directory with the verified CEN release packages")
    parser.add_argument("saxon", type=Path, help="pinned Saxon-HE jar")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    lock = json.loads((REPO / "tests/Conformance/cen-rule-corpus.lock.json").read_text())
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    for syntax in ("ubl", "cii"):
        for name in ("inputs", "reports"):
            (output / syntax / name).mkdir(parents=True)
    with urlopen(lock["url"], timeout=90) as response:
        raw = response.read(lock["size"] + 1)
    if len(raw) != lock["size"] or hashlib.sha256(raw).hexdigest() != lock["sha256"]:
        raise ValueError("Official source archive differs from the lock")
    archive = output / "upstream.zip"
    archive.write_bytes(raw)
    cases = extract_cases(archive, output, lock)
    failures = {}
    for syntax in ("ubl", "cii"):
        sheet = args.assets / f"en16931-{syntax}-1.3.17/xslt/EN16931-{syntax.upper()}-validation.xslt"
        try:
            subprocess.run(["java", "-Xmx1g", "-cp", str(args.saxon), "net.sf.saxon.Transform",
                            "-dtd:off", "-ext:off", "-threads:2", "-s:" + str(output / syntax / "inputs"),
                            "-xsl:" + str(sheet), "-o:" + str(output / syntax / "reports")],
                           check=True, timeout=600)
        except (OSError, subprocess.SubprocessError) as error:
            failures[syntax] = str(error)
    for case in cases:
        case.update(compare(case, output / case["syntax"] / "reports" / case["file"]))
    mismatches = sum(bool(case.get("differences") or case.get("executionError")) for case in cases)
    report = {"release": lock["release"], "sha256": lock["sha256"], "stage": "official-rule-assertions",
              "executionErrors": failures, "caseCount": len(cases), "mismatchCount": mismatches, "cases": cases}
    (output / "comparison.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(f"CEN rule cases: {len(cases)}, differences or incomplete results: {mismatches}")
    return int(bool(failures or mismatches))


if __name__ == "__main__":
    raise SystemExit(main())
