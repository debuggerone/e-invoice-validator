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
seed_ubl = load("materialize-peppol-codelist-documents")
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
    if kind=="cii":
        fields.update({29:settlement+"ram:BillingSpecifiedPeriod/ram:EndDateTime/udt:DateTimeString",
                       30:line+"ram:SpecifiedLineTradeSettlement/ram:BillingSpecifiedPeriod/ram:EndDateTime/udt:DateTimeString",
                       53:total+"ram:TaxTotalAmount",61:payment+"ram:PayeePartyCreditorFinancialAccount/ram:IBANID"})
    else:
        fields.update({29:"cac:InvoicePeriod/cbc:EndDate",30:line+"cac:InvoicePeriod/cbc:EndDate",
                       53:"cac:TaxTotal/cbc:TaxAmount",61:pay+"cac:PayeeFinancialAccount/cbc:ID"})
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
            if kind!='cii' and number in (18,19,20,56):
                # Activating a tax representative also activates the other
                # BR-18/19/20/56 obligations; build the complete party first.
                base='cac:TaxRepresentativeParty/'
                locate(good,base+'cac:PartyName/cbc:Name').text='Example tax representative'
                locate(good,base+'cac:PostalAddress/cac:Country/cbc:IdentificationCode').text='DE'
                locate(good,base+'cac:PartyTaxScheme/cbc:CompanyID').text='DE123456789'
                locate(good,base+'cac:PartyTaxScheme/cac:TaxScheme/cbc:ID').text='VAT'
            if kind=='cii' and number in (18,19,20,56):
                base='rsm:SupplyChainTradeTransaction/ram:ApplicableHeaderTradeAgreement/ram:SellerTaxRepresentativeTradeParty/'
                locate(good,base+'ram:Name').text='Example tax representative'
                locate(good,base+'ram:PostalTradeAddress/ram:CountryID').text='DE'
                vat=locate(good,base+'ram:SpecifiedTaxRegistration/ram:ID');vat.text='DE123456789';vat.set('schemeID','VA')
            if kind!='cii' and number in (31,32,33,36,37,38):
                # Zero-valued allowance/charge activates its complete tax and
                # reason context without changing invoice arithmetic.
                base='cac:AllowanceCharge/'
                locate(good,base+'cbc:ChargeIndicator').text='true' if number in (36,37,38) else 'false'
                locate(good,base+'cbc:AllowanceChargeReason').text='Example adjustment'
                amount_node=locate(good,base+'cbc:Amount');amount_node.text='0.00';amount_node.set('currencyID','EUR')
                total=locate(good,'cac:LegalMonetaryTotal/cbc:'+('ChargeTotalAmount' if number in (36,37,38) else 'AllowanceTotalAmount'));total.text='0.00';total.set('currencyID','EUR')
                locate(good,base+'cac:TaxCategory/cbc:ID').text='S'
                locate(good,base+'cac:TaxCategory/cbc:Percent').text='19'
                locate(good,base+'cac:TaxCategory/cac:TaxScheme/cbc:ID').text='VAT'
            if number in (31,32,33,36,37,38,41,42,43,44):
                base = charge if number<40 else linecharge
                locate(good,base+indicator).text="true" if number in (36,37,38,43,44) else "false"
                if number in (32,37): locate(good,base+("ram:CategoryTradeTax/ram:TypeCode" if kind=="cii" else "cac:TaxCategory/cac:TaxScheme/cbc:ID")).text="VAT"
            if number in (29,30):
                start=locate(good,route.replace("EndDate","StartDate"))
                start.text="20261201" if kind=="cii" else "2026-12-01"
                if kind=="cii":start.set("format","102")
            if number==53:
                currency=route.split("ram:SpecifiedTradeSettlementHeaderMonetarySummation")[0]+"ram:TaxCurrencyCode" if kind=="cii" else "cbc:TaxCurrencyCode"
                locate(good,currency).text="USD"
            if number in (50,61):
                means=route.split("ram:PayeePartyCreditorFinancialAccount")[0]+"ram:TypeCode" if kind=="cii" else "cac:PaymentMeans/cbc:PaymentMeansCode"
                locate(good,means).text="30"
            if number==51 and kind=='cii':
                locate(good,route.split('ram:ApplicableTradeSettlementFinancialCard')[0]+'ram:TypeCode').text='48'
            if number == 56 and kind!="cii": locate(good,"cac:TaxRepresentativeParty/cac:PartyTaxScheme/cac:TaxScheme/cbc:ID").text="VAT"
            if number == 3 and kind=="cii": locate(good,route).set("format","102")
            if number == 54: locate(good,route.rsplit("/",1)[0]+("/ram:Description" if kind=="cii" else "/cbc:Name")).text="Specification"
            elem,sep,attr=route.partition("/@")
            node=locate(good,elem)
            if sep: node.set(attr,node.get(attr) or {"schemeID":"0088","listID":"STI","unitCode":"C62"}.get(attr,"1"))
            elif number in (29,30):
                node.text="20261231" if kind=="cii" else "2026-12-31"
                if kind=="cii":node.set("format","102")
            elif number==53:
                # The accounting-currency total is separate from the invoice-currency total.
                if kind=="cii":
                    parent=locate(good,elem.rsplit("/",1)[0])
                    second=copy.deepcopy(node);parent.insert(list(parent).index(node)+1,second)
                else:
                    parent=good.find(ubl.expand("cac:TaxTotal"))
                    clone=ET.Element(parent.tag);second=copy.deepcopy(node);clone.append(second)
                    good.insert(list(good).index(parent)+1,clone)
                second.set("currencyID","USD");second.text="20.00"
            elif number in (50,61): node.text="DE89370400440532013000"
            elif number==17: node.text="Separate payment recipient"
            elif number in (27,28): node.text="100.00"
            elif number==51: node.text="1234567890"
            elif number==56 and kind=="cii":node.set("schemeID","VA");node.text="DE123456789"
            elif number in (32,37,47):node.text="S"
            elif number==48:node.text="19"
            bad=copy.deepcopy(good);changed=locate(bad,elem)
            if sep: changed.attrib.pop(attr)
            elif number in (29,30):changed.text="20261130" if kind=="cii" else "2026-11-30"
            elif number==53:
                for other in bad.iter(changed.tag):
                    if other.get("currencyID")=="USD":other.set("currencyID","GBP")
            elif number in (50,61):
                parent=locate(bad,elem.rsplit("/",1)[0])
                for child in list(parent):
                    if child.tag in ({cii.qualified("ram:IBANID"),cii.qualified("ram:ProprietaryID")} if kind=="cii" else {ubl.expand("cbc:ID")}):parent.remove(child)
            elif number in (27,28):changed.text="-1.00"
            elif number==51:changed.text="12345678901"
            elif number==17 or (number in (55,56) and kind!='cii'):
                # These UBL assertions test element existence, not its text.
                parent=locate(bad,elem.rsplit('/',1)[0]);parent.remove(changed)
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

def ubl_lists(kind, seed, rules, source_hash):
    common = {1:"type",4:"currency",6:"period",7:"document",10:"scheme",13:"classification",14:"country",
              16:"payment",17:"tax_category",19:"allowance",20:"charge",22:"exemption",23:"unit",24:"mime",25:"endpoint"}
    line="cac:InvoiceLine/" if kind=="invoice" else "cac:CreditNoteLine/"
    paths = {3:("cac:TaxTotal/cbc:TaxAmount","currencyID"),5:("cbc:TaxCurrencyCode",None),8:("cbc:Note",None),
             11:("cac:AccountingSupplierParty/cac:Party/cac:PartyLegalEntity/cbc:CompanyID","schemeID"),
             15:(line+"cac:Item/cac:OriginCountry/cbc:IdentificationCode",None),
             18:(line+"cac:Item/cac:ClassifiedTaxCategory/cbc:ID",None),
             21:(line+"cac:Item/cac:StandardItemIdentification/cbc:ID","schemeID"),
             26:("cac:Delivery/cac:DeliveryLocation/cbc:ID","schemeID")}
    result=[]
    for number in sorted(common.keys()|paths.keys()):
        rule=f"BR-CL-{number:02d}"
        if rule not in rules:continue
        severity,expr=rules[rule]
        lists=re.findall(r"contains\(\s*' ([^']+) '",expr,re.I)
        if number==24: values=re.findall(r"@mimeCode\s*=\s*'([^']+)'",expr)
        else:
            if not lists: continue
            values=lists[-1 if number==1 and kind=="creditnote" else 0].split()
        doc=copy.deepcopy(seed)
        if number in common:
            node,attr=seed_ubl.target(doc,kind,common[number])
        else:
            path,attr=paths[number]
            node=ubl_node(doc,path)
        if node is None:continue
        if number in (19,20):
            adjustment=doc.find(ubl.expand('cac:AllowanceCharge'))
            amount=adjustment.find(ubl.expand('cbc:Amount'));amount.text='0.00'
            total=ubl_node(doc,'cac:LegalMonetaryTotal/cbc:'+('ChargeTotalAmount' if number==20 else 'AllowanceTotalAmount'));total.text='0.00';total.set('currencyID','EUR')
        if number==22:
            # A VAT exemption code must accompany an exempt, zero-rated tax
            # breakdown and line rather than a standard-rated transaction.
            total=doc.find(ubl.expand('cac:TaxTotal'));subtotal=total.find(ubl.expand('cac:TaxSubtotal'))
            subtotal.find(ubl.expand('cac:TaxCategory')+'/'+ubl.expand('cbc:ID')).text='E'
            subtotal.find(ubl.expand('cac:TaxCategory')+'/'+ubl.expand('cbc:Percent')).text='0'
            subtotal.find(ubl.expand('cbc:TaxAmount')).text='0.00';total.find(ubl.expand('cbc:TaxAmount')).text='0.00'
            line_node=doc.find(ubl.expand('cac:InvoiceLine' if kind=='invoice' else 'cac:CreditNoteLine'))
            line_node.find('/'.join(map(ubl.expand,('cac:Item','cac:ClassifiedTaxCategory','cbc:ID')))).text='E'
            line_node.find('/'.join(map(ubl.expand,('cac:Item','cac:ClassifiedTaxCategory','cbc:Percent')))).text='0'
            sums=doc.find(ubl.expand('cac:LegalMonetaryTotal'))
            for name in ('TaxInclusiveAmount','PayableAmount'):sums.find(ubl.expand('cbc:'+name)).text='100.00'
        old=node.get(attr) if attr else node.text
        choices=(old, "381" if kind=="creditnote" else "380","EUR","DE","0088","C62","30","S","application/pdf","AAI")
        valid=next((x for x in choices if x in values),values[0])
        invalid=cii.lexical_negative(values,valid)
        if number==8:
            valid="#"+valid+"#Synthetic note"
            invalid="#QQQ#Synthetic note" if "QQQ" not in values else "#0X0#Synthetic note"
        refs={}
        for label,value in (("positive",valid),("negative",invalid)):
            if attr:node.set(attr,value)
            else:node.text=value
            data=ET.tostring(doc,encoding="utf-8",xml_declaration=True)
            digest=cii.sha(data);file=out/(digest+".xml");file.write_bytes(data)
            refs[label]={"path":str(file),"sha256":digest,"severity":severity if label=="negative" else None,
                         "expected_stage":"rule-or-schema" if label=="negative" else "schematron"}
        result.append({"id":rule,"status":"pair_materialized_unverified","source_sha256":source_hash,**refs})
    return result

def italian_vat(seed,kind,rules,source_hash):
    rows=[]
    for rule in ("BR-B-01","BR-B-02"):
        if rule not in rules:continue
        good=copy.deepcopy(seed)
        if kind=="cii":
            countries=list(good.iter(cii.qualified("ram:CountryID")))
            categories=list(good.iter(cii.qualified("ram:CategoryCode")))
        else:
            countries=[node for party in good.iter(ubl.expand("cac:Country")) for node in party.findall(ubl.expand("cbc:IdentificationCode"))]
            categories=[node for parent in good.iter() if parent.tag in (ubl.expand("cac:TaxCategory"),ubl.expand("cac:ClassifiedTaxCategory"))
                        for node in parent.findall(ubl.expand("cbc:ID"))]
        if len(categories)<2 or not countries:continue
        for country in countries:country.text="IT"
        for category in categories:category.text="B"
        refs={}
        for label in ("positive","negative"):
            if label=="negative":
                if rule=="BR-B-01":countries[0].text="DE"
                else:categories[0].text="S"
            data=ET.tostring(good,encoding="utf-8",xml_declaration=True);digest=cii.sha(data)
            file=out/(digest+".xml");file.write_bytes(data)
            refs[label]={"path":str(file),"sha256":digest,"severity":rules[rule][0] if label=="negative" else None,
                         "expected_stage":"rule-or-schema" if label=="negative" else "schematron"}
        rows.append({"id":rule,"status":"pair_materialized_unverified","source_sha256":source_hash,**refs})
    return rows

def rule_table(source, overrides, *, compiled=False):
    found={}
    selector=cii.SVRL+"failed-assert" if compiled else cii.SCH+"assert"
    for item in ET.fromstring(source).iter(selector):
        identifier=item.get("id") or item.findtext(cii.XSL+"attribute[@name='id']") or ""
        if not re.fullmatch(r"BR-(?:(?:CL|B)-)?\d\d",identifier):continue
        flag=overrides.get(identifier) or item.get("flag") or item.findtext(cii.XSL+"attribute[@name='flag']")
        found[identifier]=("warning" if flag=="warning" else "information" if flag=="information" else "error",item.get("test",""))
    return found

def main():
    groups=[]
    for scenario in ubl.ubl_scenarios():
        kind=scenario["kind"]; family=scenario["family"]
        seed=seed_ubl.seed(kind);seed.find(ubl.expand("cbc:CustomizationID")).text=scenario["id"]
        if family=="en16931":seed.find(ubl.expand("cbc:ProfileID")).text="urn:cen.eu:en16931:2017"
        if family=="peppol":
            source=Path("var/upstream/peppol/CEN-EN16931-UBL.sch").read_bytes()
            lock=json.loads(Path("resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json").read_text())
            if cii.sha(source)!=next(v["sha256"] for v in lock["files"] if v["path"].endswith("/CEN-EN16931-UBL.sch")):
                raise ValueError("Peppol source hash mismatch")
        else:source,_=ubl.source_release("ubl",scenario["version"])
        group={"folder":scenario["folder"],"syntax":kind,"identity":scenario["id"]}
        rule_map=rule_table(source,scenario.get("overrides",{}))
        result=materialize(group,seed,None,rule_map,cii.sha(source))
        result["rules"].extend(ubl_lists(kind,seed,rule_map,cii.sha(source)))
        result["rules"].extend(italian_vat(seed,kind,rule_map,cii.sha(source)))
        groups.append(result)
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
        rule_map=rule_table(source,overrides,compiled=ferd)
        result=materialize({"folder":folder,"syntax":"cii","identity":identity},seed,model,rule_map,cii.sha(source))
        result["rules"].extend(italian_vat(seed,"cii",rule_map,cii.sha(source)))
        groups.append(result)
    (inventory/"business-field-static-candidates.json").write_text(json.dumps({"profiles":groups},indent=2)+"\n")
    for group in groups:print(group["profile"],len(group["rules"]),"field pairs authored")

if __name__=="__main__":main()
