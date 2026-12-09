#!/usr/bin/env python3
"""Create project-authored EXTENDED business and lexical rule hypotheses."""
import copy, hashlib, importlib.util, json
from xml.etree import ElementTree as ET

def load(name,path):
 s=importlib.util.spec_from_file_location(name,path); m=importlib.util.module_from_spec(s); s.loader.exec_module(m); return m
b=load('b','scripts/materialize-business-tax-witnesses.py'); d=load('d','scripts/materialize-remaining-decimal-witnesses.py')
RAM,RSM,UDT=b.RAM,b.RSM,b.UDT


def case(seed,rule,outcome):
    if rule.startswith('BR-DEC-'): return b.decimal_case(seed,'cii',rule[-2:],outcome)
    if rule=='BR-CO-14': return b.arithmetic_case(seed,'cii','14',outcome)
    if rule=='BR-FXEXT-S08b': return b.multi_rate_case(seed,'cii',outcome)
    if rule=='BR-FXEXT-BR-38': doc=b.adjustment_case(seed,'cii',True,'success')
    elif rule=='BR-FXEXT-BR-44': doc=d.construct(seed,'cii','27','success')
    else: doc=copy.deepcopy(seed)
    transaction=doc.find(RSM+'SupplyChainTradeTransaction'); line=transaction.find(RAM+'IncludedSupplyChainTradeLineItem'); line_doc=line.find(RAM+'AssociatedDocumentLineDocument'); line_settle=line.find(RAM+'SpecifiedLineTradeSettlement')
    if rule=='BR-FXEXT-03':
        delivery=transaction.find(RAM+'ApplicableHeaderTradeDelivery'); party=ET.SubElement(delivery,RAM+'ShipToTradeParty'); registration=ET.SubElement(party,RAM+'SpecifiedTaxRegistration'); ET.SubElement(registration,RAM+'ID',{'schemeID':'VA' if outcome=='success' else 'FC'}).text='DE123456789'
    elif rule=='BR-FXEXT-04':
        product=line.find(RAM+'SpecifiedTradeProduct'); prop=ET.SubElement(product,RAM+'ApplicableProductCharacteristic'); ET.SubElement(prop,RAM+'TypeCode').text='COLOR_TEXT' if outcome=='success' else 'INVALID_EXAMPLE_CODE'; ET.SubElement(prop,RAM+'Value').text='Blue'
    elif rule in ('BR-FXEXT-08','BR-FXEXT-12'):
        ET.SubElement(line_doc,RAM+'LineStatusReasonCode').text='GROUP'; child=copy.deepcopy(line); child_doc=child.find(RAM+'AssociatedDocumentLineDocument'); child_doc.find(RAM+'LineID').text='2'; parent=ET.Element(RAM+'ParentLineID'); parent.text='1'; child_doc.insert(list(child_doc).index(child_doc.find(RAM+'LineStatusReasonCode')),parent)
        child_doc.find(RAM+'LineStatusReasonCode').text='GROUP' if rule.endswith('12') else 'DETAIL'; transaction.insert(list(transaction).index(line)+1,child)
        if outcome=='error':
            if rule.endswith('08'): line_settle.find(RAM+'SpecifiedTradeSettlementLineMonetarySummation/'+RAM+'LineTotalAmount').text='101.00'
            else:
                total=child.find(RAM+'SpecifiedLineTradeSettlement/'+RAM+'SpecifiedTradeSettlementLineMonetarySummation'); total.remove(total.find(RAM+'LineTotalAmount'))
    elif rule=='BR-CO-25' and outcome=='error':
        settlement=transaction.find(RAM+'ApplicableHeaderTradeSettlement'); terms=settlement.find(RAM+'SpecifiedTradePaymentTerms')
        if terms is not None: settlement.remove(terms)
    elif rule in ('BR-FXEXT-01','BR-FXEXT-02'):
        parent=doc.find(RSM+'ExchangedDocument') if rule.endswith('01') else line_doc
        note=ET.SubElement(parent,RAM+'IncludedNote'); content=ET.SubElement(note,RAM+'Content'); content.text='Example text'; ET.SubElement(note,RAM+'SubjectCode').text='AAI'
        if outcome=='error': note.remove(content)
    elif rule in ('BR-FXEXT-06','BR-FXEXT-11'):
        second=copy.deepcopy(line); second_doc=second.find(RAM+'AssociatedDocumentLineDocument'); second_doc.find(RAM+'LineID').text='2'
        ET.SubElement(second_doc,RAM+'ParentLineID').text='1' if outcome=='success' or rule.endswith('06') else '999'
        status=ET.SubElement(second_doc,RAM+'LineStatusReasonCode'); status.text='DETAIL'
        second.find(RAM+'SpecifiedLineTradeAgreement/'+RAM+'NetPriceProductTradePrice/'+RAM+'ChargeAmount').text='0.00'; second.find(RAM+'SpecifiedLineTradeSettlement/'+RAM+'SpecifiedTradeSettlementLineMonetarySummation/'+RAM+'LineTotalAmount').text='0.00'
        transaction.insert(list(transaction).index(line)+1,second)
        if rule.endswith('06') and outcome=='error': second_doc.remove(status)
    elif rule in ('BR-FXEXT-BR-22','BR-FXEXT-BR-23','BR-FXEXT-BR-24','BR-FXEXT-BR-26') and outcome=='error':
        if rule.endswith('22') or rule.endswith('23'):
            delivery=line.find(RAM+'SpecifiedLineTradeDelivery'); quantity=delivery.find(RAM+'BilledQuantity')
            if rule.endswith('22'): delivery.remove(quantity)
            else: quantity.attrib.pop('unitCode',None)
        elif rule.endswith('24'):
            total=line_settle.find(RAM+'SpecifiedTradeSettlementLineMonetarySummation'); total.remove(total.find(RAM+'LineTotalAmount'))
        else:
            price=line.find(RAM+'SpecifiedLineTradeAgreement/'+RAM+'NetPriceProductTradePrice'); price.remove(price.find(RAM+'ChargeAmount'))
    elif rule in ('BR-FXEXT-BR-38','BR-FXEXT-BR-44') and outcome=='error':
        parent=transaction.find(RAM+'ApplicableHeaderTradeSettlement') if rule.endswith('38') else line_settle; adj=parent.find(RAM+'SpecifiedTradeAllowanceCharge'); adj.remove(adj.find(RAM+'Reason'))
    elif rule in ('BR-FXEXT-BR-54-1','BR-FXEXT-BR-54-2'):
        product=line.find(RAM+'SpecifiedTradeProduct'); prop=ET.SubElement(product,RAM+'ApplicableProductCharacteristic'); name=ET.SubElement(prop,RAM+'Description'); name.text='Example attribute'; value=ET.SubElement(prop,RAM+'Value'); value.text='Example value'
        if outcome=='error': prop.remove(name if rule.endswith('1') else value)
    elif rule=='BR-FXEXT-CII-DT-097a':
        timestamp=doc.find(RSM+'ExchangedDocument/'+RAM+'IssueDateTime/'+UDT+'DateTimeString'); timestamp.set('format','205'); timestamp.text='20260101120000' if outcome=='success' else '202601011200'
    return doc


def main():
    profile='zugferd-extended'; folder=b.ROOT/profile/'rule-complex'; seed_file=folder/'BR-FXEXT-S-09b-success.xml'; seed=ET.parse(seed_file).getroot(); source_file=next(b.INV.glob(profile+'-source-runtime-*.json')); source=json.loads(source_file.read_text()); rows=source.get('rule_ids',source.get('cen_rule_ids',[])); by_id={x['id']:x for x in rows}; manifest_path=folder/'manifest.json'; manifest=json.loads(manifest_path.read_text()); cases=[]
    rules=('BR-FXEXT-01','BR-FXEXT-02','BR-FXEXT-03','BR-FXEXT-04','BR-FXEXT-06','BR-FXEXT-08','BR-FXEXT-11','BR-FXEXT-12','BR-FXEXT-BR-22','BR-FXEXT-BR-23','BR-FXEXT-BR-24','BR-FXEXT-BR-26','BR-FXEXT-BR-38','BR-FXEXT-BR-44','BR-FXEXT-BR-54-1','BR-FXEXT-BR-54-2','BR-FXEXT-CII-DT-097a','BR-CO-14','BR-CO-25','BR-FXEXT-S08b') + tuple('BR-DEC-'+n for n in ('09','12','13','14','18','19','20','23'))
    for rule in rules:
        info=by_id.get(rule)
        if not info or not info.get('runtime'): continue
        severity=(info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
        for outcome in ('success','error'):
            xml=ET.tostring(case(seed,rule,outcome),encoding='utf-8',xml_declaration=True); name=rule+'-active-business-'+outcome+'.xml'; (folder/name).write_bytes(xml)
            cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':severity if outcome=='error' else None,'sourceInventory':str(source_file),'sourceRuntimeSha256':source.get('runtime_asset',{}).get('sha256'),'seed':str(seed_file),'verified':False,'qualification':'Independently authored active rule context. Required schema presence or lexical type may stop processing before Schematron; overall validity and rule outcome are unverified.'})
    paths={x['path'] for x in cases}; manifest['cases']=[x for x in manifest['cases'] if x['path'] not in paths]+cases; manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')

if __name__=='__main__': main()
