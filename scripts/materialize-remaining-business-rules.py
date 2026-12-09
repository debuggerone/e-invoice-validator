#!/usr/bin/env python3
"""Generate bounded arithmetic and context witnesses from project-authored seeds."""
import copy, hashlib, importlib.util, json
from xml.etree import ElementTree as ET

def module(name,path):
 s=importlib.util.spec_from_file_location(name,path); m=importlib.util.module_from_spec(s); s.loader.exec_module(m); return m
b=module('b','scripts/materialize-business-tax-witnesses.py'); d=module('d','scripts/materialize-remaining-decimal-witnesses.py')
RAM,RSM,UDT,CAC,CBC=b.RAM,b.RSM,b.UDT,b.CAC,b.CBC


def construct(seed,syntax,n,outcome):
    if n in ('21','22'): doc=b.adjustment_case(seed,syntax,n=='22','success')
    elif n in ('23','24'): doc=d.construct(seed,syntax,'24' if n=='23' else '27','success')
    else: doc=copy.deepcopy(seed)
    if syntax=='cii':
        transaction=doc.find(RSM+'SupplyChainTradeTransaction'); agreement=transaction.find(RAM+'ApplicableHeaderTradeAgreement'); settlement=transaction.find(RAM+'ApplicableHeaderTradeSettlement'); tax=settlement.find(RAM+'ApplicableTradeTax'); sums=settlement.find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation'); line=transaction.find(RAM+'IncludedSupplyChainTradeLineItem'); line_settle=line.find(RAM+'SpecifiedLineTradeSettlement') if line is not None else None
        if n=='03':
            date=ET.Element(RAM+'TaxPointDate'); ET.SubElement(date,UDT+'DateString',{'format':'102'}).text='20260101'; tax.insert(list(tax).index(tax.find(RAM+'RateApplicablePercent')),date)
            if outcome=='error':
                code=ET.Element(RAM+'DueDateTypeCode'); code.text='5'; tax.insert(list(tax).index(tax.find(RAM+'RateApplicablePercent')),code)
        elif n=='04' and outcome=='error':
            lt=line_settle.find(RAM+'ApplicableTradeTax'); lt.remove(lt.find(RAM+'CategoryCode'))
        elif n=='09' and outcome=='error': agreement.find(RAM+'SellerTradeParty/'+RAM+'SpecifiedTaxRegistration/'+RAM+'ID').text='ZZ123456789'
        elif n=='18' and outcome=='error': settlement.remove(tax)
        elif n in ('19','20'):
            parent=settlement if n=='19' else line_settle; anchor=parent.find(RAM+'SpecifiedTradePaymentTerms') if n=='19' else parent.find(RAM+'SpecifiedTradeSettlementLineMonetarySummation')
            if anchor is None: anchor=sums
            period=ET.Element(RAM+'BillingSpecifiedPeriod'); start=ET.SubElement(period,RAM+'StartDateTime'); ET.SubElement(start,UDT+'DateTimeString',{'format':'102'}).text='20260101'; parent.insert(list(parent).index(anchor),period)
            if outcome=='error': period.remove(start)
        elif n in ('21','22','23','24') and outcome=='error':
            parent=settlement if n in ('21','22') else line_settle; adjustment=parent.find(RAM+'SpecifiedTradeAllowanceCharge'); adjustment.remove(adjustment.find(RAM+'Reason'))
        elif n=='26' and outcome=='error':
            seller=agreement.find(RAM+'SellerTradeParty')
            for name in ('ID','GlobalID','SpecifiedTaxRegistration','SpecifiedLegalOrganization'):
                for node in list(seller.findall(RAM+name)): seller.remove(node)
    else:
        period=doc.find(CAC+'InvoicePeriod'); line=doc.find(CAC+'InvoiceLine')
        if line is None: line=doc.find(CAC+'CreditNoteLine')
        if n=='03':
            date=ET.Element(CBC+'TaxPointDate'); date.text='2026-01-01'; anchor=doc.find(CBC+'CreditNoteTypeCode'); anchor=anchor if anchor is not None else doc.find(CBC+'DocumentCurrencyCode'); doc.insert(list(doc).index(anchor),date)
            if outcome=='error':
                code=ET.Element(CBC+'DescriptionCode'); code.text='3'; period.append(code)
        elif n=='04' and outcome=='error':
            tax=line.find(CAC+'Item/'+CAC+'ClassifiedTaxCategory'); tax.remove(tax.find(CBC+'ID'))
        elif n=='09' and outcome=='error': doc.find(CAC+'AccountingSupplierParty/'+CAC+'Party/'+CAC+'PartyTaxScheme/'+CBC+'CompanyID').text='ZZ123456789'
        elif n=='18' and outcome=='error':
            total=doc.find(CAC+'TaxTotal'); total.remove(total.find(CAC+'TaxSubtotal'))
        elif n=='19' and outcome=='error':
            for tag in ('StartDate','EndDate','DescriptionCode'):
                for child in list(period.findall(CBC+tag)): period.remove(child)
        elif n=='20':
            period=ET.Element(CAC+'InvoicePeriod'); start=ET.SubElement(period,CBC+'StartDate'); start.text='2026-01-01'; line.insert(list(line).index(line.find(CAC+'Item')),period)
            if outcome=='error': period.remove(start)
        elif n in ('21','22','23','24') and outcome=='error':
            parent=doc if n in ('21','22') else line; adjustment=parent.find(CAC+'AllowanceCharge'); adjustment.remove(adjustment.find(CBC+'AllowanceChargeReason'))
        elif n=='26' and outcome=='error':
            seller=doc.find(CAC+'AccountingSupplierParty/'+CAC+'Party')
            for name in ('PartyIdentification','PartyTaxScheme'):
                for node in list(seller.findall(CAC+name)): seller.remove(node)
            legal=seller.find(CAC+'PartyLegalEntity'); identifier=legal.find(CBC+'CompanyID') if legal is not None else None
            if identifier is not None: legal.remove(identifier)
    return doc


def main():
    for profile in tuple(x for x in b.PROFILES if x!='zugferd-basic-wl')+('zugferd-extended',):
        syntax='ubl' if '-ubl-' in profile else 'cii'; folder=b.ROOT/profile/'rule-complex'; seed_file=folder/('BR-FXEXT-S-09b-success.xml' if profile=='zugferd-extended' else 'BR-S-09-success.xml'); seed=b.select_profile(ET.parse(seed_file).getroot(),profile)
        source_file=next(b.INV.glob(profile+'-source-runtime-*.json')); source=json.loads(source_file.read_text()); rows=source.get('rule_ids',source.get('cen_rule_ids',[]))+source.get('xrechnung_rule_ids',[]); by_id={x['id']:x for x in rows}; overrides={x['rule_id']:x['level'] for x in source.get('scenario',{}).get('report_level_overrides',[])}; manifest_path=folder/'manifest.json'; manifest=json.loads(manifest_path.read_text()); cases=[]
        for n in ('03','04','09','18','19','20','21','22','23','24','26'):
            rule='BR-FXEXT-CO-04' if profile=='zugferd-extended' and n=='04' else 'BR-CO-'+n; info=by_id.get(rule)
            if not info or not info.get('runtime'): continue
            severity=(overrides.get(rule) or info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
            for outcome in ('success','error'):
                xml=ET.tostring(construct(seed,syntax,n,outcome),encoding='utf-8',xml_declaration=True); name=rule+'-active-business-'+outcome+'.xml'; (folder/name).write_bytes(xml)
                cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome=='error' else None,'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),'seed':str(seed_file),'verified':False,'qualification':'Positive and negative activate the target context; XSD, rule outcome, and unrelated diagnostics remain unverified.'})
                if profile.startswith('zugferd-') and rule=='BR-CO-18' and outcome=='error':cases[-1]['expectedStage']='xsd'
        paths={x['path'] for x in cases}; manifest['cases']=[x for x in manifest['cases'] if x['path'] not in paths]+cases; manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')

if __name__=='__main__': main()
