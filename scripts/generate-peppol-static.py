#!/usr/bin/env python3
"""Generate Peppol-only static witnesses; no production dependencies."""
import hashlib
import json
import pathlib
import sys
from copy import deepcopy
from lxml import etree as ET
from saxonche import PySaxonProcessor

rules, out = map(pathlib.Path, sys.argv[1:])
out.mkdir(parents=True, exist_ok=True)
SVRL = "{http://purl.oclc.org/dsdl/svrl}"
CBC = "{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}"
parser = ET.XMLParser(resolve_entities=False, no_network=True, load_dtd=False)
def sha(data):
    return hashlib.sha256(data).hexdigest()
def xml(doc):
    return ET.tostring(doc, encoding="UTF-8", xml_declaration=True)
def diagnostics(proc, executables, data):
    node = proc.parse_xml(xml_text=data.decode("utf-8"))
    result = []
    for source, executable in executables:
        executable.set_global_context_item(xdm_item=node)
        report = ET.fromstring(executable.transform_to_string(xdm_node=node).encode(), parser)
        if report.tag != SVRL + "schematron-output":
            raise ValueError("Unexpected SVRL")
        for item in report.iter(SVRL + "failed-assert"):
            rule = item.get("id")
            if not rule:
                raise ValueError("Missing assertion ID")
            flag = (item.get("flag") or item.get("role") or "fatal").lower()
            level = {"fatal":"error", "error":"error", "warning":"warning", "info":"information", "information":"information"}.get(flag)
            if level is None:
                raise ValueError("Unknown severity: " + flag)
            result.append((source, rule, level))
    return sorted(result)

# Rule-guided phase: derive targets from the actual expanded Schematron, not a
# hand-maintained list of rule IDs. Unsupported expressions remain measurable.
import re
from collections import defaultdict, Counter
SCH = "{http://purl.oclc.org/dsdl/schematron}"
Q = r"[A-Za-z_][\w.-]*:[A-Za-z_][\w.-]*"
PATH = re.compile(r"(?<![\w:])(?:\.\./)*(?:@?" + Q + r"/)*@?" + Q)
EQUALITY = re.compile(r"((?:\.\./)*(?:@?" + Q + r"/)*@?" + Q + r"|@[A-Za-z_][\w.-]*|\.)\s*(?:=|eq)\s*(['\"])(.*?)\2")
PREDICATE = re.compile(r"\[([^\[\]]+)\]")
STEP = re.compile(r"^" + Q + r"$")

def rule_definitions():
    definitions = defaultdict(list)
    for sheet in sorted(rules.glob("*.expanded.xml")):
        doc = ET.parse(str(sheet), parser)
        ns = {n.get("prefix"): n.get("uri") for n in doc.iter(SCH+"ns")}
        ns.update({k:v for k,v in doc.getroot().nsmap.items() if k})
        source = sheet.name.replace(".expanded.xml", ".xslt")
        for rule in doc.iter(SCH+"rule"):
            context = rule.get("context", "")
            for assertion in rule.findall(SCH+"assert"):
                if assertion.get("id"):
                    definitions[source,assertion.get("id")].append((context,assertion.get("test",""),ns))
    return definitions

def qname(name, ns):
    if ":" not in name:
        return name
    prefix, local = name.split(":",1)
    return "{"+ns[prefix]+"}"+local

def ensure_path(node, path, ns, value=None):
    """Construct simple child/attribute paths and activate equality predicates."""
    for step in path.split("/"):
        if step in ("", "."): continue
        if step == "..":
            node = node.getparent()
            if node is None: return None
            continue
        if step.startswith("@"):
            node.set(qname(step[1:],ns), value if value is not None else "1")
            return node
        if not STEP.fullmatch(step): return None
        tag=qname(step,ns)
        if node.tag==tag: continue
        child=node.find(tag)
        if child is None:
            child=ET.SubElement(node,tag)
        node=child
    if value is not None:
        node.text=value
    return node

def xpath_nodes(root, expression, ns):
    try:
        result=root.xpath(expression,namespaces=ns)
        return [n for n in result if isinstance(n,ET._Element) and isinstance(n.tag,str)] if isinstance(result,list) else []
    except (ET.XPathError,ValueError):
        return []

def strip_predicates(expr):
    previous=None
    while previous != expr:
        previous=expr
        expr=PREDICATE.sub("",expr)
    return expr

def select_context(root, context, ns):
    return xpath_nodes(root,context if context.startswith("/") else "//"+context,ns)

def context_candidates(root, context, ns):
    """Activate rule contexts, including optional branches and simple predicates."""
    for branch in context.split("|"):
        branch=branch.strip()
        if not branch: continue
        active=select_context(root,branch,ns)
        if active:
            yield root,active[0],"existing-context"
        plain=strip_predicates(branch)
        if not plain: continue
        doc=deepcopy(root)
        targets=select_context(doc,plain,ns)
        if not targets:
            steps=[v for v in plain.split("/") if v and v!="."]
            if not steps or not all(STEP.fullmatch(v) for v in steps): continue
            try:
                # Reuse the deepest existing prefix instead of placing every
                # optional element directly under the invoice.
                anchor=doc
                suffix=steps
                for i in range(len(steps),0,-1):
                    prefix="/".join(steps[:i])
                    existing=select_context(doc,prefix,ns)
                    if existing:
                        anchor=existing[0]; suffix=steps[i:]; break
                target=ensure_path(anchor,"/".join(suffix),ns)
                targets=[target] if target is not None else []
            except (KeyError,ValueError,TypeError):
                continue
        if not targets: continue
        target=targets[0]
        try:
            for predicate in PREDICATE.findall(branch):
                for eq in EQUALITY.finditer(predicate):
                    ensure_path(target,eq.group(1),ns,eq.group(3))
                # A bare child path in a context predicate denotes existence.
                if PATH.fullmatch(predicate.strip()):
                    ensure_path(target,predicate.strip(),ns,"1")
            yield doc,target,"activated-context"
        except (KeyError,ValueError,TypeError):
            continue

def targeted_candidates(root, target, test, ns):
    """Generate boundary, existence, code-list and coupled field mutations."""
    address=root.getroottree().getpath(target)
    # getpath uses the source document's namespace prefixes.
    lookup={k:v for k,v in target.nsmap.items() if k}
    lookup.update({k:v for k,v in root.nsmap.items() if k})
    # Element indexes avoid namespace-prefix differences in getpath.
    original=list(root.iter())
    idx=next(i for i,n in enumerate(original) if n is target)
    paths=list(dict.fromkeys(m.group(0) for m in PATH.finditer(test)))
    paths += [m.group(1) for m in EQUALITY.finditer(test) if m.group(1) not in paths]
    literals=list(dict.fromkeys(re.findall(r"['\"]([^'\"]{1,40})['\"]",test)))
    numbers=re.findall(r"(?<![\w.])-?\d+(?:\.\d+)?(?![\w.])",test)
    values=["", "ZZZ", "0", "-1", "1", "1.001", "999999999", "2024-02-30"]
    for number in numbers[:8]:
        try:
            from decimal import Decimal
            n=Decimal(number)
            values.extend([str(n-1),str(n),str(n+1)])
        except Exception: pass
    values=list(dict.fromkeys(values+literals[:16]))
    yield root,"context-only"
    def copy_target():
        d=deepcopy(root)
        return d,list(d.iter())[idx]
    # Coupled assignments derived from test literals. Also invert one
    # operand at a time after satisfying the others.
    eqs=list(EQUALITY.finditer(test))
    if eqs:
        try:
            d,t=copy_target()
            for eq in eqs: ensure_path(t,eq.group(1),ns,eq.group(3))
            yield d,"coupled-equalities"
            for eq in eqs:
                d,t=copy_target()
                for other in eqs:
                    ensure_path(t,other.group(1),ns,other.group(3))
                ensure_path(t,eq.group(1),ns,"ZZZ")
                yield d,"invert-coupled-equality"
        except (KeyError,ValueError,TypeError): pass
    # Test every referenced field, including fields absent from the baseline.
    for path in paths[:30]+["."]:
        for value in values:
            try:
                d,t=copy_target()
                if ensure_path(t,path,ns,value) is not None:
                    yield d,"assign:"+path+":"+value
            except (KeyError,ValueError,TypeError): pass
        try:
            d,t=copy_target()
            selected=xpath_nodes(t,path,ns)
            for item in selected:
                if item.getparent() is not None:
                    item.getparent().remove(item)
            if selected: yield d,"remove-path:"+path
            d,t=copy_target()
            selected=xpath_nodes(t,path,ns)
            for item in selected:
                if item.getparent() is not None:
                    item.addnext(deepcopy(item))
            if selected: yield d,"duplicate-path:"+path
        except (KeyError,ValueError,TypeError): pass

def discover_targeted(proc, executables, baselines, inventory, witnesses):
    definitions=rule_definitions()
    stats=[]
    for source,item in sorted(inventory.items()):
        own=[pair for pair in executables if pair[0]==source]
        for rid in item["ids"]:
            if any(k[:2]==(source,rid) for k in witnesses): continue
            attempts=0
            seen=set()
            found=False
            errors=0
            for context,test,ns in definitions.get((source,rid),[]):
                if found: break
                for fixture,root,base in baselines:
                    if found: break
                    for contextual,target,operation in context_candidates(root,context,ns):
                        if found: break
                        for candidate,change in targeted_candidates(contextual,target,test,ns):
                            data=xml(candidate)
                            digest=sha(data)
                            if digest in seen: continue
                            seen.add(digest)
                            attempts+=1
                            try:
                                local=diagnostics(proc,own,data)
                            except Exception:
                                errors+=1; continue
                            if not any(x[0]==source and x[1]==rid for x in local): continue
                            try:
                                actual=diagnostics(proc,executables,data)
                            except Exception:
                                errors+=1; continue
                            for key in sorted(set(actual)-set(base)):
                                if key not in witnesses or len(data)<len(witnesses[key][0]):
                                    witnesses[key]=(data,actual,fixture,operation+":"+change,-1)
                            if any(k[:2]==(source,rid) for k in witnesses):
                                found=True; break
            stats.append({"source":source,"rule":rid,"attempts":attempts,"evaluationErrors":errors,
                          "definitions":len(definitions.get((source,rid),[])),"found":found})
            print("Targeted rule",source,rid,"attempts",attempts,"found",found,flush=True)
    (out/"targeted-discovery.json").write_text(json.dumps(stats,indent=2)+"\n")

def main():
    manifest, unresolved, witnesses = [], [], {}
    inventory = {}
    baselines = []
    with PySaxonProcessor(license=False) as proc:
        compiler = proc.new_xslt30_processor()
        executables = []
        for sheet in sorted(rules.glob("*.xslt")):
            source = sheet.name
            executable = compiler.compile_stylesheet(stylesheet_file=str(sheet.resolve()))
            executables.append((source, executable))
            doc = ET.parse(str(sheet), parser)
            ids = set()
            for item in doc.iter(SVRL + "failed-assert"):
                rid = item.get("id")
                if not rid:
                    for child in item:
                        if child.tag == "{http://www.w3.org/1999/XSL/Transform}attribute" and child.get("name") == "id":
                            rid = child.text
                if rid and "{" not in rid:
                    ids.add(rid.strip())
            inventory[source] = {"sha256":sha(sheet.read_bytes()), "ids":sorted(ids)}
        if len(executables) != 2:
            raise ValueError("Expected exactly two Peppol rule layers")
        for fixture in sorted(pathlib.Path("tests/Conformance/downloads").glob("*")):
            if fixture.suffix.lower() != ".xml":
                continue
            root = ET.parse(str(fixture), parser).getroot()
            if root.tag not in ("{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice", "{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote"):
                continue
            custom = root.find(CBC + "CustomizationID")
            profile = root.find(CBC + "ProfileID")
            if custom is None or profile is None:
                continue
            custom.text = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0"
            profile.text = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0"
            baseline = xml(root)
            base = diagnostics(proc, executables, baseline)
            if any(level == "error" for _, _, level in base):
                print("Rejected baseline:", fixture.name, base, flush=True)
                continue
            baselines.append((fixture.name,deepcopy(root),base))
            pos = "positive-" + fixture.stem + ".xml"
            (out / pos).write_bytes(baseline)
            manifest.append({"path":pos,"sha256":sha(baseline),"expectedValid":True,"expectedDiagnostics":base,"fixture":fixture.name})
            nodes = list(root.iterdescendants())
            for idx, node in enumerate(nodes):
                if not isinstance(node.tag, str):
                    continue
                operations = ["remove", "duplicate"]
                if len(node) == 0:
                    operations += ["empty","invalid-code","zero","negative","fraction"]
                for attr in sorted(node.attrib):
                    operations += [("remove-attribute",attr),("invalid-attribute",attr)]
                for op in operations:
                    candidate = deepcopy(root)
                    target = list(candidate.iterdescendants())[idx]
                    if op == "remove": target.getparent().remove(target)
                    elif op == "duplicate": target.addnext(deepcopy(target))
                    elif isinstance(op, tuple):
                        if op[0] == "remove-attribute": del target.attrib[op[1]]
                        else: target.attrib[op[1]] = "ZZZ"
                    else: target.text = {"empty":"","invalid-code":"ZZZ","zero":"0","negative":"-1","fraction":"1.001"}[op]
                    data = xml(candidate)
                    try:
                        actual = diagnostics(proc, executables, data)
                    except Exception:
                        continue
                    for key in sorted(set(actual) - set(base)):
                        if key not in witnesses or len(data) < len(witnesses[key][0]):
                            witnesses[key] = (data, actual, fixture.name, str(op), idx)
            print("Finished", fixture.name, "unique rule witnesses", len(witnesses), flush=True)
        discover_targeted(proc, executables, baselines, inventory, witnesses)
        if not manifest or not witnesses:
            raise ValueError("No validated baseline or mutation witnesses")
        for (source, rule, level), (data, actual, fixture, op, idx) in sorted(witnesses.items()):
            path = "negative-" + sha((source+"|"+rule+"|"+level).encode())[:24] + ".xml"
            (out / path).write_bytes(data)
            reread = (out / path).read_bytes()
            if diagnostics(proc, executables, reread) != actual:
                raise ValueError("Static replay mismatch: " + path)
            manifest.append({"path":path,"sha256":sha(data),"target":{"source":source,"rule":rule,"severity":level},"expectedValid":not any(x[2]=="error" for x in actual),"expectedDiagnostics":actual,"fixture":fixture,"operation":op,"elementIndex":idx})
        for source, item in inventory.items():
            for rule in item["ids"]:
                if not any(k[:2] == (source, rule) for k in witnesses):
                    unresolved.append({"source":source,"rule":rule})
    (out / "manifest.json").write_text(json.dumps({"standard":"Peppol BIS Billing","scope":"Schematron only; XSD and independent native replay not yet verified","rules":inventory,"cases":manifest,"unresolved":unresolved},indent=2)+"\n")
    print("Static cases:",len(manifest),"unresolved:",len(unresolved),flush=True)
if __name__ == "__main__":
    main()
