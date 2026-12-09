#!/usr/bin/env python3
"""Author CII trade, payment and supplementary-reference pairs from the exact profile XSLT."""
import copy
import hashlib
import importlib.util
import json
from pathlib import Path
import re
from xml.etree import ElementTree as ET

spec=importlib.util.spec_from_file_location("cii_cases",Path(__file__).with_name("materialize-cii-codelist-documents.py"))
cii=importlib.util.module_from_spec(spec); spec.loader.exec_module(cii)
base=Path("tests/Conformance/generated")
root="/rsm:CrossIndustryInvoice"
trade=root+"/rsm:SupplyChainTradeTransaction"
agreement=trade+"/ram:ApplicableHeaderTradeAgreement"
settlement=trade+"/ram:ApplicableHeaderTradeSettlement"
allow=settlement+"/ram:SpecifiedTradeAllowanceCharge"
pm=settlement+"/ram:SpecifiedTradeSettlementPaymentMeans"
ref=agreement+"/ram:AdditionalReferencedDocument"
def raw(root,path):
    node=root
    for step in path.split("/")[2:]:
        tag=cii.qualified(step);child=node.find(tag)
        if child is None:child=ET.SubElement(node,tag)
        node=child
    return node

def author(folder):
    inv=json.loads((cii.INVENTORY/(folder+"-2.5.2.json")).read_text())
    path=cii.RULES/inv["rule_asset"];data=path.read_bytes()
    if cii.sha(data)!=next(x["sha256"] for x in inv["assets"] if x["path"]==inv["rule_asset"]):
        raise ValueError("Unpinned rule source")
    schema=cii.Schema(path.parents[1]);seed=ET.parse(base/folder/"positive.xml").getroot()
    dest=base/folder/"rule-supplemental";dest.mkdir(parents=True,exist_ok=True)
    expressions={}
    for template in ET.fromstring(data).iter(cii.XSL+"template"):
        for finding in template.iter(cii.SVRL+"failed-assert"):
            rule=finding.get("id") or finding.findtext(cii.XSL+"attribute[@name='id']")
            expr=finding.get("test","").strip()
            flag=finding.get("flag") or finding.findtext(cii.XSL+"attribute[@name='flag']")
            if rule:expressions.setdefault(rule,[]).append((template.get("match",""),expr,flag))
    cases=[];proofs=[]
    conditions={463:(allow,"ram:ChargeIndicator"),469:(settlement,"ram:PaymentReference"),471:(allow,"ram:CategoryTradeTax"),
                472:(allow,"ram:RateApplicablePercent"),473:(allow,"ram:ActualAmount"),475:(ref,"ram:Name"),476:(ref,"ram:AttachmentBinaryObject")}
    for rule,entries in expressions.items():
        predicates=[entry[1] for entry in entries]
        tautology=r"\(([^()]+) or ([^()]+)\) or \(not\(\1\) and not\(\2\)\)"
        if all(re.sub(r"\s+","",e) in ("true()","(true())") or re.fullmatch(tautology,e) for e in predicates):
            proofs.append({"id":rule,"sourceSha256":cii.sha(data),"predicateSha256":[cii.sha(p.encode()) for p in predicates],
                           "reason":"Every emitted assertion for this ID is constant true or exhausts both presence and absence of the same two node sets."})
            continue
        if not (re.fullmatch(r"CII-SR-4(?:6[3-9]|7[0-6])",rule) or rule in {"PEPPOL-EN16931-R008","BR-B-01","BR-B-02","CII-DT-097"}): continue
        good=copy.deepcopy(seed)
        def locate(tree,path):
            try:return schema.locate(tree,path)
            except KeyError:return raw(tree,path)
        number=rule.rsplit("-",1)[1]
        if rule.startswith("BR-B-"):
            category=settlement+"/ram:ApplicableTradeTax/ram:CategoryCode"
            locate(good,category).text="B"
            for elem in good.iter(cii.qualified("ram:CategoryCode")): elem.text="B"
            for country in good.iter(cii.qualified("ram:CountryID")):country.text="IT"
            bad=copy.deepcopy(good)
            if rule=="BR-B-01":locate(bad,agreement+"/ram:SellerTradeParty/ram:PostalTradeAddress/ram:CountryID").text="DE"
            else:
                first=locate(bad,settlement+"/ram:ApplicableTradeTax");second=copy.deepcopy(first)
                second.find(cii.qualified("ram:CategoryCode")).text="S"
                parent=locate(bad,settlement);parent.insert(list(parent).index(first)+1,second)
        elif rule=="CII-DT-097":
            field=root+"/rsm:ExchangedDocument/ram:IssueDateTime/udt:DateTimeString"
            date=locate(good,field);date.text="20261201";date.set("format","102")
            bad=copy.deepcopy(good);locate(bad,field).text="20261301"
        elif number=="474":
            line=trade+"/ram:IncludedSupplyChainTradeLineItem/ram:SpecifiedLineTradeSettlement"
            additional=line+"/ram:AdditionalReferencedDocument"
            locate(good,additional+"/ram:TypeCode").text="130"
            locate(good,additional+"/ram:IssuerAssignedID").text="SYNTHETIC-01"
            bad=copy.deepcopy(good);one=locate(bad,additional);two=copy.deepcopy(one)
            two.find(cii.qualified("ram:IssuerAssignedID")).text="SYNTHETIC-02"
            parent=locate(bad,line);parent.insert(list(parent).index(one)+1,two)
        elif number=="R008":
            path=root+"/rsm:ExchangedDocument/ram:ID"; good_node=locate(good,path);good_node.text="SYNTHETIC-01"
            bad=copy.deepcopy(good); locate(bad,path).text=None
        elif int(number) in conditions:
            n=int(number);parent,leaf=conditions[n]
            if n in (475,476):
                locate(good,ref+"/ram:TypeCode").text="916"
                locate(good,ref+"/ram:IssuerAssignedID").text="SYNTHETIC-ATTACHMENT"
            target=locate(good,parent+"/"+leaf)
            if n==463:locate(good,allow+"/ram:ChargeIndicator/udt:Indicator").text="false"
            elif n==471:locate(good,parent+"/"+leaf+"/ram:TypeCode").text="VAT";locate(good,parent+"/"+leaf+"/ram:CategoryCode").text="S"
            elif n in (472,473):target.text="0.00"
            elif n==476:target.text="U1lOVEhFVElD";target.set("mimeCode","application/pdf");target.set("filename","synthetic.pdf")
            else:target.text="SYNTHETIC"
            bad=copy.deepcopy(good);container=locate(bad,parent);node=locate(bad,parent+"/"+leaf)
            if n==463:container.remove(node)
            else:container.insert(list(container).index(node)+1,copy.deepcopy(node))
        elif number in ("465","466"):
            contact=agreement+"/ram:"+("Seller" if number=="465" else "Buyer")+"TradeParty/ram:DefinedTradeContact"
            locate(good,contact+"/ram:PersonName").text="Example person"
            parent=locate(good,contact);other=parent.find(cii.qualified("ram:DepartmentName"))
            if other is not None:parent.remove(other)
            bad=copy.deepcopy(good);locate(bad,contact+"/ram:DepartmentName").text="Accounts"
        elif number in ("467","468"):
            leaf="ram:TypeCode" if number=="467" else "ram:Information"
            locate(good,pm+"/"+leaf).text="30" if number=="467" else "Transfer"
            bad=copy.deepcopy(good);one=locate(bad,pm);two=copy.deepcopy(one)
            child=two.find(cii.qualified(leaf));child.text="58" if number=="467" else "Other"
            parent=locate(bad,settlement);parent.insert(list(parent).index(one)+1,two)
        elif number=="470":
            locate(good,pm+"/ram:TypeCode").text="30"
            account=pm+"/ram:PayeePartyCreditorFinancialAccount"
            locate(good,account+"/ram:IBANID").text="DE89370400440532013000"
            bad=copy.deepcopy(good);locate(bad,account+"/ram:ProprietaryID").text="SECOND-ID"
        else:continue
        # These optional contexts are prohibited by the selected FeRD XSD.
        # Keep the surrounding rule context active in the positive witness;
        # the negative remains the explicit schema-first counterexample.
        forbidden = None
        if number == "472": forbidden = ("SpecifiedTradeAllowanceCharge", "RateApplicablePercent")
        elif folder in ("zugferd-basic-wl", "zugferd-basic") and number in ("465", "466"):
            forbidden = (("SellerTradeParty" if number == "465" else "BuyerTradeParty"), "DefinedTradeContact")
        elif folder in ("zugferd-basic-wl", "zugferd-basic") and number == "468":
            forbidden = ("SpecifiedTradeSettlementPaymentMeans", "Information")
        if forbidden:
            for parent in good.iter(cii.qualified("ram:" + forbidden[0])):
                for child in list(parent):
                    if child.tag == cii.qualified("ram:" + forbidden[1]): parent.remove(child)
        for outcome,doc in (("success",good),("error",bad)):
            xml=ET.tostring(doc,encoding="utf-8",xml_declaration=True);filename=rule+"-"+outcome+".xml";(dest/filename).write_bytes(xml)
            cases.append({"path":filename,"sha256":cii.sha(xml),"expectedRule":rule,"expectedRuleOutcome":outcome,
                          "expectedStage":"rule-or-schema","expectedSeverity":("warning" if entries[0][2]=="warning" else "error") if outcome=="error" else None,
                          "sourceRuleSha256":cii.sha(data),"verified":False})
    (dest/"manifest.json").write_text(json.dumps({"profile":folder,"cases":cases,"unreachableFailures":proofs},indent=2)+"\n")
    print(folder,len(cases)//2,"pairs",len(proofs),"constant predicates")
if __name__=="__main__":
    for name in ("minimum","basic-wl","basic","comfort","extended"):author("zugferd-"+name)
