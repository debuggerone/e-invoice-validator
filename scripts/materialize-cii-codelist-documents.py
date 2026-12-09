#!/usr/bin/env python3
"""Author complete CII code-list candidates from pinned release assets and local synthetic seeds."""
import copy
import hashlib
import posixpath
import json
import re
import zipfile
from pathlib import Path
from xml.etree import ElementTree as ET

BASE = Path("tests/Conformance/generated")
INVENTORY = Path("docs/validation/inventories")
RULES = Path("var/upstream/zugferd/original-package")
XS = "{http://www.w3.org/2001/XMLSchema}"
XSL = "{http://www.w3.org/1999/XSL/Transform}"
SVRL = "{http://purl.oclc.org/dsdl/svrl}"
SCH = "{http://purl.oclc.org/dsdl/schematron}"
RSM = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100"
RAM = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"
UDT = "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"
QDT = "urn:un:unece:uncefact:data:standard:QualifiedDataType:100"
NAMESPACES = {"rsm": RSM, "ram": RAM, "udt": UDT, "qdt": QDT, "xs": XS[1:-1]}
for prefix, uri in NAMESPACES.items():
    ET.register_namespace(prefix, uri)

def sha(data):
    return hashlib.sha256(data).hexdigest()

def qualified(name):
    prefix, local = name.split(":")
    return "{" + NAMESPACES[prefix] + "}" + local

def sample(name, type_name):
    if name == "DateTimeString": return "20261201"
    if name == "AttachmentBinaryObject": return "U3ludGhldGlj"
    if name == "ConversionRate": return "1"
    if name == "CountryID": return "DE"
    if name == "InvoiceCurrencyCode": return "EUR"
    if "Indicator" in name or type_name.endswith("boolean"): return "false"
    if name.endswith(("Amount", "Quantity", "Percent", "Numeric", "Measure")): return "1"
    if name in ("ChargeIndicator", "AllowanceIndicator"): return "false"
    if name == "TypeCode": return "380"
    if name == "CategoryCode": return "S"
    if name.endswith("Code"): return "1"
    return "SYNTHETIC"

QNAME = r"(?:rsm|ram|udt|qdt):[\w.-]+"
def guarded_path(path):
    """Parse absolute element paths with simple equality guards on attributes or descendants."""
    cursor = 0
    names, guards = [], []
    while cursor < len(path):
        match = re.match(r"/("+QNAME+r")", path[cursor:])
        if not match: return None
        names.append(match.group(1))
        cursor += match.end()
        while cursor < len(path) and path[cursor]=="[":
            end = path.find("]",cursor)
            if end<0: return None
            condition=path[cursor+1:end]
            base="/"+"/".join(names)
            guard=re.fullmatch(r"((?:"+QNAME+r"/)*(?:"+QNAME+r"|@[\w.-]+))\s*=\s*(['\"])([^'\"]*)\2",condition)
            absent=re.fullmatch(r"not\s*\(\s*(@[\w.-]+)\s*\)",condition)
            link=re.fullmatch(r"(@[\w.-]+)\s*=\s*((?:/|(?:\.\./)+)(?:"+QNAME+r"/)*"+QNAME+r")",condition)
            if guard: guards.append((base+"/"+guard.group(1),guard.group(3)))
            elif absent: guards.append((base+"/"+absent.group(1),None))
            elif link: guards.append((base+"/"+link.group(1),("reference",posixpath.normpath(posixpath.join(base,link.group(2))))))
            else:return None
            cursor=end+1
    return "/"+"/".join(names), guards

def activate_guards(root, schema, guards):
    for target,value in guards:
        if isinstance(value,tuple):
            reference=schema.locate(root,value[1])
            if not reference.text or reference.text=="1":reference.text="USD"
            value=reference.text
        if "/@" in target:
            path,attr=target.rsplit("/@",1)
            node=schema.locate(root,path)
            if value is None:node.attrib.pop(attr,None)
            else:node.set(attr,value)
        else:
            schema.locate(root,target).text=value

class Schema:
    """Resolve local element declarations using the parent's type at each step."""
    def __init__(self, directory):
        self.types = {}
        self.root = None
        for path in directory.glob("*.xsd"):
            doc = ET.parse(path).getroot()
            uri = doc.get("targetNamespace")
            for kind in ("complexType", "simpleType"):
                for node in doc.findall(XS + kind):
                    self.types["{" + uri + "}" + node.get("name")] = (uri, node)
            if uri == RSM:
                self.root = doc.find(XS + "element[@name='CrossIndustryInvoice']")

    def definition(self, declaration, namespace):
        type_name = declaration.get("type")
        if type_name:
            return self.types.get(qualified(type_name), (namespace, None))
        return namespace, declaration.find(XS + "complexType")

    def fields(self, declaration, namespace):
        owner, body = self.definition(declaration, namespace)
        if body is None:
            return owner, []
        fields = body.findall(XS + "sequence/" + XS + "element")
        if not fields:
            choices = body.findall(XS + "choice/" + XS + "element")
            if len(choices) == 1: fields = choices
        return owner, fields

    def complete(self, element, declaration, namespace):
        owner, fields = self.fields(declaration, namespace)
        if not fields:
            element.text = sample(declaration.get("name"), declaration.get("type", ""))
            _, body = self.definition(declaration, namespace)
            if body is not None:
                for attr in body.iter(XS + "attribute"):
                    if attr.get("use") == "required":
                        name = attr.get("name")
                        element.set(name, attr.get("fixed") or {"format":"102", "currencyID":"EUR", "unitCode":"C62"}.get(name,"1"))
            return
        for field in fields:
            for _ in range(int(field.get("minOccurs", "1"))):
                tag = "{" + owner + "}" + field.get("name")
                self.complete(ET.SubElement(element, tag), field, owner)

    def locate(self, root, path, *, with_declaration=False):
        parts = path.strip("/").split("/")
        if parts[0] != "rsm:CrossIndustryInvoice":
            raise ValueError("Expected an absolute invoice path")
        node, declaration, namespace = root, self.root, RSM
        for part in parts[1:]:
            tag = qualified(part)
            owner, fields = self.fields(declaration, namespace)
            order = {"{" + owner + "}" + f.get("name"): index for index, f in enumerate(fields)}
            if tag not in order:
                raise KeyError(part)
            position = order[tag]
            declaration, namespace = fields[position], owner
            child = node.find(tag)
            if child is None:
                child = ET.Element(tag)
                self.complete(child, declaration, owner)
                insert = next((i for i, existing in enumerate(node) if order.get(existing.tag, -1) > position), len(node))
                node.insert(insert, child)
            node = child
        return (node, declaration, namespace) if with_declaration else node

def lexical_negative(allowed, value):
    if value.isdigit():
        for number in range(10 ** min(5, len(value))):
            candidate = str(number).zfill(len(value))
            if candidate not in allowed: return candidate
    for candidate in ("XX", "ZZZ", "ZZ", "999", "application/x-invalid", "INVALID"):
        if candidate not in allowed and (len(candidate) == len(value) or "/" in candidate and "/" in value):
            return candidate
    return "INVALID-CODE"

def write_pair(profile, seed, schema, absolute, attribute, allowed, rule, severity, source_hash, cases, prepare=None,
               dependent_path=None, duplicate=False):
    selector="GuidelineSpecifiedDocumentContextParameter" in absolute
    root = copy.deepcopy(seed)
    try:
        node = schema.locate(root, absolute)
    except KeyError:
        return
    if prepare: prepare(root)
    existing = node.get(attribute) if attribute else node.text
    preferred = (existing, "EUR", "DE", "380", "102", "C62", "S", "0088", "VAT", "application/pdf")
    positive = next((v for v in preferred if v in allowed), next(iter(allowed)))
    negative = lexical_negative(allowed, positive)
    dest = BASE / profile / "codelist-static"
    dest.mkdir(parents=True, exist_ok=True)
    for outcome, value in (("success", positive), ("error", negative)):
        if outcome=="error" and duplicate:
            parent=schema.locate(root,absolute.rsplit("/",1)[0])
            cloned=copy.deepcopy(node)
            parent.insert(list(parent).index(node)+1,cloned)
            node=cloned
        if dependent_path:schema.locate(root,dependent_path).text=value
        if attribute: node.set(attribute, value)
        else: node.text = value
        data = ET.tostring(root, encoding="utf-8", xml_declaration=True)
        filename = rule + "-" + outcome + ".xml"
        (dest / filename).write_bytes(data)
        cases.append({"path":filename, "sha256":sha(data), "expectedRule":rule, "expectedRuleOutcome":outcome,
                      "expectedSeverity":severity if outcome=="error" else None, "sourceRuleSha256":source_hash, "verified":False,
                      "expectedStage":("profile" if selector else "rule-or-schema") if outcome=="error" else "schematron"})

def save(profile, cases):
    path = BASE / profile / "codelist-static/manifest.json"
    path.write_text(json.dumps({"profile":profile, "provenance":"Project-authored complete CII documents with an explicitly populated code-list context.", "cases":cases},indent=2)+"\n")
    print(profile, len(cases)//2, "static candidate pairs authored")

def ferd(profile):
    inventory = json.loads((INVENTORY / (profile + "-2.5.2.json")).read_text())
    manifest = {row["path"]:row["sha256"] for row in inventory["assets"]}
    def read(name):
        data = (RULES / name).read_bytes()
        if sha(data) != manifest[name]: raise ValueError("Unpinned input: " + name)
        return data
    xml = read(inventory["rule_asset"])
    lists = ET.fromstring(read(inventory["codelist_asset"]))
    schema = Schema((RULES / inventory["rule_asset"]).parents[1])
    seed = ET.parse(BASE / profile / "positive.xml").getroot()
    cases, used = [], set()
    for template in ET.fromstring(xml).iter(XSL+"template"):
        path = template.get("match","")
        parsed = guarded_path(path)
        if not parsed: continue
        absolute, guards = parsed
        variables = {v.get("name"):v.get("select") for v in template.iter(XSL+"variable")}
        for assertion in template.iter(SVRL+"failed-assert"):
            test = assertion.get("test","")
            match = re.search(r"/codedb/cl\[@id=(\d+)\]/enumeration\[@value=\$(\w+)\]",test)
            if not match: continue
            list_id, variable = match.groups()
            rule = assertion.get("id") or assertion.findtext(XSL+"attribute[@name='id']")
            expr = variables.get(variable,"")
            if rule in used or not rule or not re.fullmatch(r"\.|@[\w.-]+",expr): continue
            table = lists.find("cl[@id='"+list_id+"']")
            allowed = [e.get("value") for e in table.findall("enumeration") if e.get("value")]
            if not allowed: continue
            severity = assertion.get("flag") or assertion.findtext(XSL+"attribute[@name='flag']")
            before = len(cases)
            target = absolute if expr=="." else absolute+"/"+expr
            guard_value=next((v for guard_path,v in guards if guard_path==target),None)
            dependent=guard_value[1] if isinstance(guard_value,tuple) else None
            duplicate=guard_value is not None and dependent is None
            if duplicate and path.endswith("]"): continue
            active = copy.deepcopy(seed)
            try: activate_guards(active,schema,guards)
            except KeyError: continue
            write_pair(profile, active, schema, absolute, expr[1:] if expr != "." else None, allowed, rule,
                       "warning" if severity=="warning" else "error", sha(xml), cases, dependent_path=dependent, duplicate=duplicate)
            if len(cases)>before: used.add(rule)
    save(profile,cases)
    structural(profile, seed, schema, xml)

def structural(profile, seed, schema, xml):
    dest = BASE / profile / "rule-structure"
    dest.mkdir(parents=True, exist_ok=True)
    cases = []
    used = set()
    for template in ET.fromstring(xml).iter(XSL+"template"):
        path = template.get("match","")
        parsed = guarded_path(path)
        if not parsed: continue
        path, guards = parsed
        for assertion in template.iter(SVRL+"failed-assert"):
            rule = assertion.get("id") or assertion.findtext(XSL+"attribute[@name='id']")
            if not rule or rule in used: continue
            test = assertion.get("test","").strip()
            count = re.fullmatch(r"count\(("+QNAME+r"(?:\[[^\]]+\])?)\)\s*(=|<=|>=)\s*([12])", test)
            attribute = re.fullmatch(r"@([\w.-]+)", test)
            if not count and not attribute: continue
            good = copy.deepcopy(seed)
            try:
                activate_guards(good,schema,guards)
                node, declaration, namespace = schema.locate(good, path, with_declaration=True)
                if count:
                    child_selector, oper, bound_text = count.groups()
                    bound=int(bound_text)
                    selected=guarded_path(path+"/"+child_selector)
                    if not selected:continue
                    child_path,child_guards=selected
                    activate_guards(good,schema,child_guards)
                    child_name=child_path.rsplit("/",1)[-1]
                    child, child_decl, _ = schema.locate(good, child_path, with_declaration=True)
                    children = node.findall(child.tag)
                    for extra in children[1:]: node.remove(extra)
                    min_occurs = int(child_decl.get("minOccurs","1"))
                    max_text = child_decl.get("maxOccurs","1")
                    max_occurs = float("inf") if max_text=="unbounded" else int(max_text)
                    duplicate = oper=="<=" or (oper=="=" and min_occurs>=1 and max_occurs>1)
                    if not duplicate and any(g==child_path or g.startswith(child_path+"/") for g,_ in guards):
                        if oper=="=": duplicate=True
                        else: continue
                    schema_first = (max_occurs<=bound) if duplicate else (min_occurs>=1)
                else:
                    name = attribute.group(1)
                    keep_qualifier=any(g == path+"/@"+name for g,_ in guards)
                    if keep_qualifier and template.get("match","").endswith("]"): continue
                    _, body = schema.definition(declaration, namespace)
                    if body is None: continue
                    attr = next((a for a in body.iter(XS+"attribute") if a.get("name")==name),None)
                    if attr is None: continue
                    schema_first = attr.get("use")=="required"
                    if name not in node.attrib:
                        node.set(name, attr.get("fixed") or {"schemeID":"0088","format":"102","currencyID":"EUR","unitCode":"C62","mimeCode":"application/pdf","listID":"STI","filename":"synthetic.pdf"}.get(name,"1"))
                bad = copy.deepcopy(good)
                parent = schema.locate(bad, path)
                if count:
                    child = parent.find(qualified(child_name))
                    if duplicate:
                        for _ in range(bound):parent.insert(list(parent).index(child)+1,copy.deepcopy(child))
                    else: parent.remove(child)
                else:
                    if keep_qualifier:
                        container=schema.locate(bad,path.rsplit("/",1)[0])
                        changed=copy.deepcopy(parent);container.insert(list(container).index(parent)+1,changed);parent=changed
                    del parent.attrib[name]
            except KeyError:
                continue
            severity = assertion.get("flag") or assertion.findtext(XSL+"attribute[@name='flag']")
            for outcome, tree in (("success",good),("error",bad)):
                data = ET.tostring(tree, encoding="utf-8", xml_declaration=True)
                filename=rule+"-"+outcome+".xml"
                (dest/filename).write_bytes(data)
                cases.append({"path":filename,"sha256":sha(data),"expectedRule":rule,"expectedRuleOutcome":outcome,
                              "expectedSeverity":("warning" if severity=="warning" else "error") if outcome=="error" else None,
                              "expectedStage":("profile" if count and ("GuidelineSpecifiedDocumentContextParameter" in path or "BusinessProcessSpecifiedDocumentContextParameter" in path or path.endswith("/rsm:ExchangedDocumentContext")) else
                                               "xsd" if schema_first else "rule-or-schema") if outcome=="error" else "schematron",
                              "sourceRuleSha256":sha(xml),"verified":False})
            used.add(rule)
    (dest/"manifest.json").write_text(json.dumps({"profile":profile,"cases":cases},indent=2)+"\n")
    print(profile,len(used),"structural candidate pairs authored")

def cen(profile, version, expected, seed_file):
    archive = Path(f"var/upstream/cen/en16931-cii-{version}.zip")
    if sha(archive.read_bytes()) != expected: raise ValueError("Unexpected CEN release")
    with zipfile.ZipFile(archive) as upstream:
        data = upstream.read("schematron/preprocessed/EN16931-CII-validation-preprocessed.sch")
    root = "/rsm:CrossIndustryInvoice"
    doc = root + "/rsm:ExchangedDocument"
    trade = root + "/rsm:SupplyChainTradeTransaction"
    line = trade + "/ram:IncludedSupplyChainTradeLineItem"
    header = trade + "/ram:ApplicableHeaderTradeSettlement"
    party = trade + "/ram:ApplicableHeaderTradeAgreement/ram:SellerTradeParty"
    ref = trade + "/ram:ApplicableHeaderTradeAgreement/ram:AdditionalReferencedDocument"
    product = line + "/ram:SpecifiedTradeProduct"
    tax = header + "/ram:ApplicableTradeTax"
    allowance = header + "/ram:SpecifiedTradeAllowanceCharge"
    paths = {
        "01":doc+"/ram:TypeCode", "03":header+"/ram:SpecifiedTradeSettlementHeaderMonetarySummation/ram:TaxTotalAmount",
        "04":header+"/ram:InvoiceCurrencyCode", "05":header+"/ram:TaxCurrencyCode", "06":tax+"/ram:DueDateTypeCode",
        "07":ref+"/ram:ReferenceTypeCode", "08":doc+"/ram:IncludedNote/ram:SubjectCode",
        "10":party+"/ram:GlobalID", "11":party+"/ram:ID", "13":product+"/ram:DesignatedProductClassification/ram:ClassCode",
        "14":party+"/ram:PostalTradeAddress/ram:CountryID", "15":product+"/ram:OriginTradeCountry/ram:ID",
        "16":header+"/ram:SpecifiedTradeSettlementPaymentMeans/ram:TypeCode",
        "17":allowance+"/ram:CategoryTradeTax/ram:CategoryCode", "18":tax+"/ram:CategoryCode",
        "19":allowance+"/ram:ReasonCode", "20":allowance+"/ram:ReasonCode", "21":product+"/ram:GlobalID",
        "22":tax+"/ram:ExemptionReasonCode", "23":line+"/ram:SpecifiedLineTradeDelivery/ram:BilledQuantity",
        "24":ref+"/ram:AttachmentBinaryObject", "25":party+"/ram:URIUniversalCommunication/ram:URIID",
        "26":trade+"/ram:ApplicableHeaderTradeDelivery/ram:ShipToTradeParty/ram:GlobalID",
    }
    attr = {"03":"currencyID", "10":"schemeID", "11":"schemeID", "13":"listID", "21":"schemeID",
            "23":"unitCode", "24":"mimeCode", "25":"schemeID", "26":"schemeID"}
    cases = []
    seed = ET.parse(seed_file).getroot()
    schema = Schema(RULES/"EN16931")
    overrides = {}
    if profile == "xrechnung-cii":
        scenario = json.loads((INVENTORY/(profile+"-2026-08-31.json")).read_text())["scenario"]
        overrides = {item["rule_id"]: item["level"] for item in scenario["report_level_overrides"]}
    for assertion in ET.fromstring(data).iter(SCH+"assert"):
        rule = assertion.get("id","")
        suffix = rule.removeprefix("BR-CL-")
        if suffix not in paths or not rule.startswith("BR-CL-"): continue
        test = assertion.get("test","")
        values = re.findall(r"contains\(' ([^']+) ',\s*concat",test)
        allowed = values[0].split() if values else re.findall(r"@mimeCode\s*=\s*'([^']+)'",test)
        if not allowed: continue
        def prepare(document):
            if suffix in ("17","19","20"):
                schema.locate(document, allowance+"/ram:ChargeIndicator/udt:Indicator").text = "true" if suffix=="20" else "false"
                schema.locate(document, allowance+"/ram:ActualAmount").text = "0.00"
                sums = header+"/ram:SpecifiedTradeSettlementHeaderMonetarySummation"
                schema.locate(document, sums+("/ram:ChargeTotalAmount" if suffix=="20" else "/ram:AllowanceTotalAmount")).text = "0.00"
                schema.locate(document, allowance+"/ram:CategoryTradeTax/ram:TypeCode").text = "VAT"
                schema.locate(document, allowance+"/ram:CategoryTradeTax/ram:CategoryCode").text = "S"
                schema.locate(document, allowance+"/ram:CategoryTradeTax/ram:RateApplicablePercent").text = "19"
            if suffix=="07":
                schema.locate(document,ref+"/ram:IssuerAssignedID").text="REFERENCE-1"
                schema.locate(document,ref+"/ram:TypeCode").text="130"
            if suffix=="22":
                schema.locate(document,tax+"/ram:CategoryCode").text="E"
                schema.locate(document,tax+"/ram:RateApplicablePercent").text="0"
                schema.locate(document,tax+"/ram:CalculatedAmount").text="0.00"
                schema.locate(document,line+"/ram:SpecifiedLineTradeSettlement/ram:ApplicableTradeTax/ram:CategoryCode").text="E"
                schema.locate(document,line+"/ram:SpecifiedLineTradeSettlement/ram:ApplicableTradeTax/ram:RateApplicablePercent").text="0"
                sums=header+"/ram:SpecifiedTradeSettlementHeaderMonetarySummation"
                schema.locate(document,sums+"/ram:TaxTotalAmount").text="0.00"
                schema.locate(document,sums+"/ram:GrandTotalAmount").text="100.00"
                schema.locate(document,sums+"/ram:DuePayableAmount").text="100.00"
            if suffix=="24":
                part = schema.locate(document, paths[suffix])
                part.text="U1lOVEhFVElD"
                part.set("filename","synthetic.pdf")
        write_pair(profile, seed, schema, paths[suffix], attr.get(suffix), allowed, rule, overrides.get(rule,"error"), sha(data), cases, prepare)
    save(profile,cases)

if __name__=="__main__":
    for name in ("minimum","basic-wl","basic","comfort","extended"):
        ferd("zugferd-"+name)
    cen("en16931-cii","1.3.17","e5f3235824b6b38454b1d54cf3f14e01efb5b33971fbefc4e64997d0ef619e89",
        "tests/fixtures/en16931-cii/reference-candidate.xml")
    cen("xrechnung-cii","1.3.16","1cd53cb8a84d38aedc82c0caede217da983a7934dd663f793a092fd66443c561",
        BASE/"xrechnung-cii/baseline.xml")
