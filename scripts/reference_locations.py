"""Resolve a deliberately restricted subset of validation XPath against one fixture.

Never compare stripped local names or treat two unresolved locations as a match.
Indices in node keys identify actual element children, regardless of prefixes.
"""
from collections import Counter, defaultdict
from functools import lru_cache
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

REP = "{http://www.xoev.de/de/validator/varl/1}"
SC = "{http://www.xoev.de/de/validator/framework/1/scenarios}"
STEP = re.compile(r"""/(@?)(Q\{[^}]*\}[\w.-]+|(?:[\w.-]+|\*):[\w.-]+|[\w.-]+|\*)
    (?:\[namespace-uri\(\)\s*=\s*(['"])(.*?)\3\])?(?:\[([1-9][0-9]{0,7})\])?(?=/|$)""", re.X)


class Locations:
    def __init__(self, path):
        self.prefixes = {}
        parser = ET.iterparse(path, events=("start-ns", "end"))
        for event, item in parser:
            if event == "start-ns":
                prefix, uri = item
                if self.prefixes.setdefault(prefix, uri) != uri:
                    self.prefixes[prefix] = None
        self.root = parser.root

    def resolve(self, expression):
        if not expression or len(expression) > 16384:
            return None
        if expression == "/":
            return "/"
        current = None
        key = ""
        pos = 0
        while pos < len(expression):
            match = STEP.match(expression, pos)
            if not match:
                return None
            attribute, token, _, namespace, index = match.groups()
            pos = match.end()
            if token.startswith("Q{"):
                if namespace is not None:
                    return None
                token = token[1:].replace("{}", "", 1)
            elif ":" in token:
                prefix, token = token.split(":", 1)
                if prefix != "*":
                    uri = self.prefixes.get(prefix)
                    if not uri or namespace is not None and uri != namespace:
                        return None
                    namespace = uri
                elif namespace is None:
                    token = "*:" + token
            if namespace is not None and token != "*" and namespace:
                token = "{" + namespace + "}" + token
            if attribute:
                if current is None or pos != len(expression) or index or token not in current.attrib:
                    return None
                return key + "/@" + token
            matches = []
            for n, child in enumerate([self.root] if current is None else current, 1):
                if token == "*":
                    uri = child.tag[1:].split("}", 1)[0] if child.tag.startswith("{") else ""
                    if namespace is not None and uri != namespace:
                        continue
                elif token.startswith("*:"):
                    if child.tag.rsplit("}", 1)[-1] != token[2:]:
                        continue
                elif token != child.tag:
                    continue
                matches.append((n, child))
            if not matches or (index is None and len(matches) != 1) or int(index or 1) > len(matches):
                return None
            ordinal, current = matches[int(index or 1) - 1]
            key += "/" + str(ordinal)
        return key


@lru_cache(maxsize=1)
def scenario_names():
    path = Path(__file__).resolve().parents[1] / "docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json"
    return {(s["syntax"], identifier): s["name"] for s in json.loads(path.read_text())["scenarios"]
            for identifier in s["document_identifiers"]}


def location_deltas(expected, observed):
    def group(rows):
        result = defaultdict(list)
        for row in rows:
            result[row["rule"], row["level"]].append(row["node"])
        return result

    left, right = group(expected), group(observed)
    deltas, unknown = [], []
    for key in sorted(left.keys() | right.keys()):
        if None in left[key] or None in right[key]:
            unknown.append(list(key))
        # A partial resolution can still prove a mismatch if the unresolved
        # occurrences cannot account for all missing nodes on either side.
        a, b = Counter(left[key]), Counter(right[key])
        missing_a, missing_b = a.pop(None, 0), b.pop(None, 0)
        if sum((a - b).values()) > missing_b or sum((b - a).values()) > missing_a:
            deltas.append(dict(rule=key[0], level=key[1], referenceOnly=dict(a-b), nativeOnly=dict(b-a)))
    return deltas, unknown


def compare_details(fixture, report, native, severity):
    scenario = ET.parse(report).getroot().find(REP + "scenarioMatched")
    definition = scenario.find(SC + "scenario")
    name = definition.findtext(SC + "name", "").strip()
    overrides = {rule: severity(entry.attrib["level"]) for entry in definition.iter(SC + "customLevel")
                 for rule in (entry.text or "").split()}
    syntax = {"UblInvoice": "ubl-invoice", "UblCreditNote": "ubl-creditnote",
              "CrossIndustryInvoice": "cii"}.get(native.get("syntax"))
    selected = scenario_names().get((syntax, native.get("specificationId")))
    locations = Locations(fixture)
    reference, actual = [], []
    for stage in scenario.iter(REP + "validationStepResult"):
        stage_id = stage.get("id")
        if stage_id in ("val-xml", "val-xsd"):
            continue
        for message in stage.iter(REP + "message"):
            rule, raw = message.attrib["code"], message.attrib["level"]
            xpath = message.get("xpathLocation")
            reference.append(dict(rule=rule, raw=raw, level=overrides.get(rule, severity(raw)),
                                  stage=stage_id, path=xpath, node=locations.resolve(xpath)))
    for issue in native["issues"]:
        if issue["stage"] != "schematron":
            continue
        xpath = issue.get("location")
        index = issue.get("stylesheetIndex")
        actual.append(dict(rule=issue["rule"] or "UNSPECIFIC", raw=issue.get("originalSeverity"),
                           level=severity(issue["severity"]), path=xpath, node=locations.resolve(xpath),
                           stage=None if index is None else f"val-sch.{index + 1}"))
    differences, unresolved = location_deltas(reference, actual)
    def stages(rows):
        return Counter((r["rule"], r["level"], r["stage"]) for r in rows)
    stage_match = None
    if all(re.fullmatch(r"val-sch\.\d+", r["stage"] or "") for r in reference + actual):
        stage_match = stages(reference) == stages(actual)
    return dict(referenceScenario=name, nativeScenario=selected, scenarioMatch=selected == name,
                fallback="fallback" in name.lower(), stageMatch=stage_match,
                referenceOccurrences=reference, nativeOccurrences=actual,
                locationDifferences=differences, unresolvedLocations=unresolved)
