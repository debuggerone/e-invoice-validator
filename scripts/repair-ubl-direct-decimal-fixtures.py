"""Activate the pinned UBL decimal selectors for standalone EN 16931 and XRechnung evidence."""
import hashlib
import json
from pathlib import Path
from xml.etree import ElementTree as ET

cbc = "{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}"
cac = "{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}"
for standard in ("en16931", "xrechnung"):
    for kind in ("invoice", "creditnote"):
        folder = Path("tests/Conformance/generated")/f"{standard}-ubl-{kind}"/"rule-complex"
        manifest = folder/"manifest.json"
        doc = json.loads(manifest.read_bytes())
        for case in doc["cases"]:
            rule = case.get("expectedRule")
            if rule not in ("BR-CO-03", "BR-DEC-13", "BR-DEC-15"):
                continue
            path = folder/case["path"]
            root = ET.parse(path).getroot()
            if rule == "BR-CO-03" and kind == "creditnote":
                point=root.find(cbc+"TaxPointDate")
                if point is None:continue
                root.remove(point)
                root.insert(list(root).index(root.find(cbc+"CreditNoteTypeCode")),point)
            elif rule in ("BR-DEC-13","BR-DEC-15") and case["expectedRuleOutcome"] == "error":
                selector = cbc+("DocumentCurrencyCode" if rule=="BR-DEC-13" else "TaxCurrencyCode")
                amount = root.find(cac+"TaxTotal/"+cbc+"TaxAmount")
                # Matching the relative selector requires a schema-invalid child.
                # Its empty string value leaves the amount's string value 19.001.
                amount.set("currencyID","")
                amount.text = "19.001"
                if amount.find(selector) is None: ET.SubElement(amount,selector)
                case["expectedStage"] = "xsd"
            else:continue
            data=ET.tostring(root, encoding="utf-8", xml_declaration=True)
            path.write_bytes(data)
            case["sha256"]=hashlib.sha256(data).hexdigest()
        manifest.write_text(json.dumps(doc,indent=2)+"\n")
