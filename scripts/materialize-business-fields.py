#!/usr/bin/env python3
"""Write targeted CEN business-term pairs with their versioned profile identity."""
import copy
import hashlib
import importlib.util
import json
import re
from pathlib import Path
from xml.etree import ElementTree as ET

def load(name):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(name+".py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module

ubl = load("materialize-ubl-cr-corpus")
cii = load("materialize-cii-codelist-documents")
generated = Path("tests/Conformance/generated")
inventory = Path("docs/validation/inventories")
out = generated / "business-field-corpus/xml"
out.mkdir(parents=True, exist_ok=True)

# Each plan activates the business term in a complete seed, then changes only
# that term (or all legitimate alternatives for a presence rule).
def terms(kind):
    if kind == "cii":
        doc="rsm:ExchangedDocument/"
        tx="rsm:SupplyChainTradeTransaction/"
        agreement=tx+"ram:ApplicableHeaderTradeAgreement/"
        supplier=agreement+"ram:SellerTradeParty/"
        customer=agreement+"ram:BuyerTradeParty/"
        representative=agreement+"ram:SellerTaxRepresentativeTradeParty/"
        settlement=tx+"ram:ApplicableHeaderTradeSettlement/"
        total=settlement+"ram:SpecifiedTradeSettlementHeaderMonetarySummation/"
        line=tx+"ram:IncludedSupplyChainTradeLineItem/"
        item=line+"ram:SpecifiedTradeProduct/"
        tax=settlement+"ram:ApplicableTradeTax/"
        payment=settlement+"ram:SpecifiedTradeSettlementPaymentMeans/"
        fields={1:"rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID",
            2:doc+"ram:ID",3:doc+"ram:IssueDateTime/udt:DateTimeString",4:doc+"ram:TypeCode",
            5:settlement+"ram:InvoiceCurrencyCode",6:supplier+"ram:Name",7:customer+"ram:Name",
            8:supplier+"ram:PostalTradeAddress",9:supplier+"ram:PostalTradeAddress/ram:CountryID",
            10:customer+"ram:PostalTradeAddress",11:customer+"ram:PostalTradeAddress/ram:CountryID",
            12:total+"ram:LineTotalAmount",13:total+"ram:TaxBasisTotalAmount",14:total+"ram:GrandTotalAmount",
            15:total+"ram:DuePayableAmount",16:line.rstrip("/"),17:settlement+"ram:PayeeTradeParty/ram:Name",
            18:representative+"ram:Name",19:representative+"ram:PostalTradeAddress",
            20:representative+"ram:PostalTradeAddress/ram:CountryID",21:line+"ram:AssociatedDocumentLineDocument/ram:LineID",
            22:line+"ram:SpecifiedLineTradeDelivery/ram:BilledQuantity",23:line+"ram:SpecifiedLineTradeDelivery/ram:BilledQuantity/@unitCode",
            24:line+"ram:SpecifiedLineTradeSettlement/ram:SpecifiedTradeSettlementLineMonetarySummation/ram:LineTotalAmount",
            25:item+"ram:Name",26:line+"ram:SpecifiedLineTradeAgreement/ram:NetPriceProductTradePrice/ram:ChargeAmount",
            27:line+"ram:SpecifiedLineTradeAgreement/ram:NetPriceProductTradePrice/ram:ChargeAmount",
            28:line+"ram:SpecifiedLineTradeAgreement/ram:GrossPriceProductTradePrice/ram:ChargeAmount",
            45:tax+"ram:BasisAmount",46:tax+"ram:CalculatedAmount",47:tax+"ram:CategoryCode",48:tax+"ram:RateApplicablePercent",
            49:payment+"ram:TypeCode",50:payment+"ram:PayeePartyCreditorFinancialAccount/ram:IBANID",
            51:payment+"ram:ApplicableTradeSettlementFinancialCard/ram:ID",52:agreement+"ram:AdditionalReferencedDocument/ram:IssuerAssignedID",
            54:item+"ram:ApplicableProductCharacteristic/ram:Value",
            55:settlement+"ram:InvoiceReferencedDocument/ram:IssuerAssignedID",
            56:representative+"ram:SpecifiedTaxRegistration/ram:ID",
            57:tx+"ram:ApplicableHeaderTradeDelivery/ram:ShipToTradeParty/ram:PostalTradeAddress/ram:CountryID",
            62:supplier+"ram:URIUniversalCommunication/ram:URIID/@schemeID",
            63:customer+"ram:URIUniversalCommunication/ram:URIID/@schemeID",64:item+"ram:GlobalID/@schemeID",
            65:item+"ram:DesignatedProductClassification/ram:ClassCode/@listID"}
        charge=settlement+"ram:SpecifiedTradeAllowanceCharge/"
        linecharge=line+"ram:SpecifiedLineTradeSettlement/ram:SpecifiedTradeAllowanceCharge/"
        flag="ram:ChargeIndicator/udt:Indicator"
        amount,reason,code,category="ram:ActualAmount","ram:Reason","ram:ReasonCode","ram:CategoryTradeTax/ram:CategoryCode"
    else:
        supplier="cac:AccountingSupplierParty/cac:Party/"; customer="cac:AccountingCustomerParty/cac:Party/"
        representative="cac:TaxRepresentativeParty/"; total="cac:LegalMonetaryTotal/"
        invoice=kind=="invoice"; line="cac:InvoiceLine/" if invoice else "cac:CreditNoteLine/"
        qty=line+("cbc:InvoicedQuantity" if invoice else "cbc:CreditedQuantity")
        item=line+"cac:Item/";tax="cac:TaxTotal/cac:TaxSubtotal/";pay="cac:PaymentMeans/"
        fields={1:"cbc:CustomizationID",2:"cbc:ID",3:"cbc:IssueDate",4:"cbc:InvoiceTypeCode" if invoice else "cbc:CreditNoteTypeCode",
            5:"cbc:DocumentCurrencyCode",6:supplier+"cac:PartyLegalEntity/cbc:RegistrationName",7:customer+"cac:PartyLegalEntity/cbc:RegistrationName",
            8:supplier+"cac:PostalAddress",9:supplier+"cac:PostalAddress/cac:Country/cbc:IdentificationCode",
            10:customer+"cac:PostalAddress",11:customer+"cac:PostalAddress/cac:Country/cbc:IdentificationCode",
            12:total+"cbc:LineExtensionAmount",13:total+"cbc:TaxExclusiveAmount",14:total+"cbc:TaxInclusiveAmount",15:total+"cbc:PayableAmount",
            16:line.rstrip("/"),17:"cac:PayeeParty/cac:PartyName/cbc:Name",18:representative+"cac:PartyName/cbc:Name",
            19:representative+"cac:PostalAddress",20:representative+"cac:PostalAddress/cac:Country/cbc:IdentificationCode",
            21:line+"cbc:ID",22:qty,23:qty+"/@unitCode",24:line+"cbc:LineExtensionAmount",25:item+"cbc:Name",
            26:line+"cac:Price/cbc:PriceAmount",27:line+"cac:Price/cbc:PriceAmount",28:line+"cac:Price/cac:AllowanceCharge/cbc:BaseAmount",
            45:tax+"cbc:TaxableAmount",46:tax+"cbc:TaxAmount",47:tax+"cac:TaxCategory/cbc:ID",48:tax+"cac:TaxCategory/cbc:Percent",
            49:pay+"cbc:PaymentMeansCode",50:pay+"cac:PayeeFinancialAccount/cbc:ID",51:pay+"cac:CardAccount/cbc:PrimaryAccountNumberID",
            52:"cac:AdditionalDocumentReference/cbc:ID",54:item+"cac:AdditionalItemProperty/cbc:Value",55:"cac:BillingReference/cac:InvoiceDocumentReference/cbc:ID",
            56:representative+"cac:PartyTaxScheme/cbc:CompanyID",57:"cac:Delivery/cac:DeliveryLocation/cac:Address/cac:Country/cbc:IdentificationCode",
            62:supplier+"cbc:EndpointID/@schemeID",63:customer+"cbc:EndpointID/@schemeID",64:item+"cac:StandardItemIdentification/cbc:ID/@schemeID",
            65:item+"cac:CommodityClassification/cbc:ItemClassificationCode/@listID"}
        charge="cac:AllowanceCharge/";linecharge=line+"cac:AllowanceCharge/"; flag="cbc:ChargeIndicator"
        amount,reason,code,category="cbc:Amount","cbc:AllowanceChargeReason","cbc:AllowanceChargeReasonCode","cac:TaxCategory/cbc:ID"
    for number,base,field in [(31,charge,amount),(32,charge,category),(33,charge,reason),(36,charge,amount),(37,charge,category),
                              (38,charge,reason),(41,linecharge,amount),(42,linecharge,reason),(43,linecharge,amount),(44,linecharge,reason)]:
        fields[number]=base+field
    return fields,charge,linecharge,flag,reason,code

def ubl_node(root, route):
    node=root
    for name in route.split("/"):
        tag=ubl.expand(name)
        child=node.find(tag)
        if child is None:
            child=ubl.insert_ordered(node,tag)
            ubl.make_required(child)
        node=child
    return node

def materialize(group, seed, schema, rules, source_hash):
    kind=group["syntax"]; fields,charge,linecharge,indicator,reason,code=terms(kind)
    def locate(root,path):
        return schema.locate(root,"/rsm:CrossIndustryInvoice/"+path) if kind=="cii" else ubl_node(root,path)
    def pathref(name):
        return cii.qualified(name) if kind=="cii" else ubl.expand(name)
    rows=[]
    for number,route in fields.items():
        rid=f"BR-{number:02d}"
        if rid not in rules: continue
        if rules[rid][1].strip() in ("true()","(true())"): continue
        good=copy.deepcopy(seed)
        try:
            if number in (31,32,33,36,37,38,41,42,43,44):
                base = charge if number<40 else linecharge
                locate(good,base+indicator).text="true" if number in (36,37,38,43,44) else "false"
                if number in (32,37): locate(good,base+("ram:CategoryTradeTax/ram:TypeCode" if kind=="cii" else "cac:TaxCategory/cac:TaxScheme/cbc:ID")).text="VAT"
            if number == 56 and kind!="cii": locate(good,"cac:TaxRepresentativeParty/cac:PartyTaxScheme/cac:TaxScheme/cbc:ID").text="VAT"
            if number == 3 and kind=="cii": locate(good,route).set("format","102")
            if number == 54: locate(good,route.rsplit("/",1)[0]+("/ram:Description" if kind=="cii" else "/cbc:Name")).text="Specification"
            elem,sep,attr=route.partition("/@")
            node=locate(good,elem)
            if sep: node.set(attr,node.get(attr) or {"schemeID":"0088","listID":"STI","unitCode":"C62"}.get(attr,"1"))
            elif number==17: node.text="Separate payment recipient"
            elif number in (27,28): node.text="100.00"
            elif number==51: node.text="1234567890"
            elif number==56 and kind=="cii":node.set("schemeID","VA");node.text="DE123456789"
            elif number in (32,37,47):node.text="S"
            elif number==48:node.text="19"
            bad=copy.deepcopy(good);changed=locate(bad,elem)
            if sep: changed.attrib.pop(attr)
            elif number in (27,28):changed.text="-1.00"
            elif number==51:changed.text="12345678901"
            elif number in (1,2,3,4,5,6,7,9,11,17,18,20,21,25,52,55,56):
                changed.text=""
            else:
                parentpath,_,leaf=elem.rpartition("/")
                parent=locate(bad,parentpath) if parentpath else bad
                for child in list(parent.findall(pathref(leaf))):parent.remove(child)
                if number in (33,38,42,44):
                    for child in list(parent.findall(pathref(code))):parent.remove(child)
            if number in (32,37) and kind=="cii":
                # CII checks the VAT category or type depending on the release.
                if "CategoryCode" not in rules[rid][1]: continue
        except (ValueError, KeyError) as error:
            continue
        refs={}
        for label,tree in (("positive",good),("negative",bad)):
            data=ET.tostring(tree,encoding="utf-8",xml_declaration=True)
            digest=hashlib.sha256(data).hexdigest();target=out/(digest+".xml");target.write_bytes(data)
            refs[label]={"path":str(target),"sha256":digest,"severity":rules[rid][0] if label=="negative" else None,
                         "expected_stage":("profile" if number==1 else "rule-or-schema") if label=="negative" else "schematron"}
        rows.append({"id":rid,"status":"pair_materialized_unverified","source_sha256":source_hash,**refs})
    return {"profile":group["folder"],"document_identifier":group["identity"],"rules":rows}

def rule_table(source, overrides, *, compiled=False):
    found={}
    selector=cii.SVRL+"failed-assert" if compiled else cii.SCH+"assert"
    for item in ET.fromstring(source).iter(selector):
        identifier=item.get("id") or item.findtext(cii.XSL+"attribute[@name='id']") or ""
        if not re.fullmatch(r"BR-\d\d",identifier):continue
        flag=overrides.get(identifier) or item.get("flag") or item.findtext(cii.XSL+"attribute[@name='flag']")
        found[identifier]=("warning" if flag=="warning" else "information" if flag=="information" else "error",item.get("test",""))
    return found

def main():
    groups=[]
    for scenario in ubl.scenarios:
        kind=scenario["kind"]; family=scenario["family"]
        seed=ubl.ubl.seed(kind);seed.find(ubl.expand("cbc:CustomizationID")).text=scenario["id"]
        if family=="en16931":seed.find(ubl.expand("cbc:ProfileID")).text="urn:cen.eu:en16931:2017"
        if family=="peppol":
            source=Path("var/upstream/peppol/CEN-EN16931-UBL.sch").read_bytes()
            lock=json.loads(Path("resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json").read_text())
            if cii.sha(source)!=next(v["sha256"] for v in lock["files"] if v["path"].endswith("/CEN-EN16931-UBL.sch")):
                raise ValueError("Peppol source hash mismatch")
        else:source,_=ubl.source_release("ubl",scenario["version"])
        group={"folder":scenario["folder"],"syntax":kind,"identity":scenario["id"]}
        groups.append(materialize(group,seed,None,rule_table(source,scenario.get("overrides",{})),cii.sha(source)))
    cii_scenarios=[("en16931-cii","en16931-cii","urn:cen.eu:en16931:2017",{})]
    for item in json.loads((inventory/"xrechnung-all-scenarios-2026-08-31.json").read_text())["scenarios"]:
        if item["syntax"]=="cii":
            folder=re.sub("[^a-z0-9]+","-",item["name"].lower()).strip("-")
            cii_scenarios.append((folder,"xrechnung-cii",item["document_identifiers"][0],{v["rule_id"]:v["level"] for v in item["severity_overrides"]}))
    for profile in ("minimum","basic-wl","basic","comfort","extended"):
        label="zugferd-"+profile
        info=json.loads((inventory/(label+"-2.5.2.json")).read_text())
        seed=ET.parse(generated/label/"positive.xml").getroot()
        identity=seed.find(".//"+cii.qualified("ram:GuidelineSpecifiedDocumentContextParameter")+"/"+cii.qualified("ram:ID")).text
        cii_scenarios.append((label,label,identity,{}))
    for folder,label,identity,overrides in cii_scenarios:
        ferd=label.startswith("zugferd")
        if ferd:
            info=json.loads((inventory/(label+"-2.5.2.json")).read_text());source=(cii.RULES/info["rule_asset"]).read_bytes()
            if cii.sha(source)!=next(row["sha256"] for row in info["assets"] if row["path"]==info["rule_asset"]):
                raise ValueError("FeRD source hash mismatch")
            model=cii.Schema((cii.RULES/info["rule_asset"]).parents[1]);seed=ET.parse(generated/label/"positive.xml").getroot()
        else:
            model=cii.Schema(cii.RULES/"EN16931")
            seed=ET.parse("tests/fixtures/en16931-cii/reference-candidate.xml" if label=="en16931-cii" else generated/label/"baseline.xml").getroot()
            source,_=ubl.source_release("cii","1.3.17" if label=="en16931-cii" else "1.3.16")
        seed.find(".//"+cii.qualified("ram:GuidelineSpecifiedDocumentContextParameter")+"/"+cii.qualified("ram:ID")).text=identity
        groups.append(materialize({"folder":folder,"syntax":"cii","identity":identity},seed,model,rule_table(source,overrides,compiled=ferd),cii.sha(source)))
    (inventory/"business-field-static-candidates.json").write_text(json.dumps({"profiles":groups},indent=2)+"\n")
    for group in groups:print(group["profile"],len(group["rules"]),"field pairs authored")

if __name__=="__main__":main()
