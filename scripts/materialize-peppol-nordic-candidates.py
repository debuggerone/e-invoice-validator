#!/usr/bin/env python3
"""Generate synthetic Nordic Peppol pairs from the pinned Schematron."""
import json,hashlib,copy,importlib.util,xml.etree.ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest();spec=importlib.util.spec_from_file_location('ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl);s='{http://purl.oclc.org/dsdl/schematron}';source_path=Path('var/upstream/peppol/PEPPOL-EN16931-UBL.sch');data=source_path.read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/PEPPOL-EN16931-UBL.sch'))
if sha(data)!=source['sha256']:raise ValueError('Pinned source hash mismatch')
rules={}
for node in ET.fromstring(data).iter(s+'rule'):
 for x in node.findall(s+'assert'):
  if x.get('id'):rules[x.get('id')]=(node,x)
C=ubl.C;B=ubl.B;cac=lambda x:ubl.q(C,x);cbc=lambda x:ubl.q(B,x);plans=['NO-R-001','NO-R-002','DK-R-002','DK-R-003','DK-R-004','DK-R-005','DK-R-006','DK-R-007','DK-R-008','DK-R-009','DK-R-010','DK-R-011','DK-R-013','DK-R-014','DK-R-016','DK-R-017']+['SE-R-'+str(n).zfill(3) for n in range(1,14)]
path=Path('docs/validation/inventories/peppol-national-static-candidates.json');report=json.loads(path.read_text());xml_dir=Path('tests/Conformance/generated/peppol-national-rule-corpus/xml')
for group in report['profiles']:
 kind=group['kind']
 for rid in plans:
  if kind=='creditnote' and rid in ('DK-R-005','DK-R-006','DK-R-007','DK-R-008','DK-R-009','DK-R-010','DK-R-011'):continue
  if kind=='invoice' and rid=='DK-R-016':continue
  pos=ubl.seed(kind);supplier=pos.find(cac('AccountingSupplierParty')+'/'+cac('Party'));buyer=pos.find(cac('AccountingCustomerParty')+'/'+cac('Party'));payment=pos.find(cac('PaymentMeans'));line=pos.find(cac('InvoiceLine' if kind=='invoice' else 'CreditNoteLine'));country=rid[:2]
  for party in (supplier,buyer):party.find(cac('PostalAddress')+'/'+cac('Country')+'/'+cbc('IdentificationCode')).text=country
  tax=supplier.find(cac('PartyTaxScheme'));tax.find(cbc('CompanyID')).text={'SE':'SE556016068001','NO':'NO123456785MVA','DK':'DK12345678'}[country]
  legal=supplier.find(cac('PartyLegalEntity'));company=legal.find(cbc('CompanyID'))
  if company is None:company=ubl.add(legal,B,'CompanyID','5560160680' if country=='SE' else '12345678',schemeID='0184')
  if country=='DK':company.text='12345678';company.set('schemeID','0184')
  if country=='SE':
   company.text='5560160680';company.set('schemeID','0007')
   for category in pos.iter(cac('ClassifiedTaxCategory')):category.find(cbc('Percent')).text='25'
   for category in pos.iter(cac('TaxCategory')):category.find(cbc('Percent')).text='25'
   for amount in pos.findall(cac('TaxTotal')+'/'+cbc('TaxAmount'))+pos.findall(cac('TaxTotal')+'/'+cac('TaxSubtotal')+'/'+cbc('TaxAmount')):amount.text='25.00'
   totals=pos.find(cac('LegalMonetaryTotal'));totals.find(cbc('TaxInclusiveAmount')).text='125.00';totals.find(cbc('PayableAmount')).text='125.00'
  if country=='DK':payment.find(cbc('PaymentMeansCode')).text='58'
  if rid in ('DK-R-017',):
   legal2=buyer.find(cac('PartyLegalEntity'));node=legal2.find(cbc('CompanyID'))
   if node is None:node=ubl.add(legal2,B,'CompanyID','87654321',schemeID='0184')
   node.set('schemeID','0184')
  if rid=='NO-R-002':
   other=ET.Element(cac('PartyTaxScheme'));ubl.add(other,B,'CompanyID','Foretaksregisteret');ubl.add(ubl.add(other,C,'TaxScheme'),B,'ID','TAX');ubl.insert_before(supplier,other,cac('PartyLegalEntity'))
  if rid=='SE-R-005':
   other=ET.Element(cac('PartyTaxScheme'));ubl.add(other,B,'CompanyID','GODKÄND FÖR F-SKATT');ubl.add(ubl.add(other,C,'TaxScheme'),B,'ID','TAX');ubl.insert_before(supplier,other,cac('PartyLegalEntity'))
  if rid=='SE-R-006':
   for category in pos.iter(cac('ClassifiedTaxCategory')):category.find(cbc('Percent')).text='25'
   for category in pos.iter(cac('TaxCategory')):category.find(cbc('Percent')).text='25'
  if rid in ('SE-R-007','SE-R-008','SE-R-009','SE-R-010'):
   payment.find(cbc('PaymentMeansCode')).text='30';account=payment.find(cac('PayeeFinancialAccount'));account.find(cbc('ID')).text='12345678';branch=ubl.add(account,C,'FinancialInstitutionBranch');ubl.add(branch,B,'ID','SE:PLUSGIRO' if rid in ('SE-R-007','SE-R-010') else 'SE:BANKGIRO')
  if rid in ('DK-R-006','DK-R-007','DK-R-008','DK-R-009','DK-R-010','DK-R-011'):
   code={'DK-R-006':'31','DK-R-007':'49','DK-R-008':'50','DK-R-009':'50','DK-R-010':'93','DK-R-011':'93'}[rid];payment.find(cbc('PaymentMeansCode')).text=code;account=payment.find(cac('PayeeFinancialAccount'))
   if rid=='DK-R-006':branch=ubl.add(account,C,'FinancialInstitutionBranch');ubl.add(branch,B,'ID','1234')
   if rid=='DK-R-007':mandate=ubl.add(payment,C,'PaymentMandate');ubl.add(mandate,B,'ID','M-1');ubl.add(ubl.add(mandate,C,'PayerFinancialAccount'),B,'ID','DE89370400440532013000')
   if rid in ('DK-R-008','DK-R-009','DK-R-010','DK-R-011'):
    account.find(cbc('ID')).text='12345678';node=ET.Element(cbc('PaymentID'));node.text=('04#' if code=='50' else '71#')+'1234567890123456';ubl.insert_before(payment,node,cac('PayeeFinancialAccount'))
  if rid=='DK-R-003':
   item=line.find(cac('Item'));cc=ET.Element(cac('CommodityClassification'));ubl.add(cc,B,'ItemClassificationCode','X',listID='TST',listVersionID='19.05.01');ubl.insert_before(item,cc,cac('ClassifiedTaxCategory'))
  if rid=='DK-R-004':
   ubl.target(pos,kind,'allowance');allowance=pos.find(cac('AllowanceCharge'));allowance.find(cbc('ChargeIndicator')).text='true';allowance.find(cbc('AllowanceChargeReasonCode')).text='ZZZ';allowance.find(cbc('Amount')).text='0.00';node=ET.Element(cbc('AllowanceChargeReason'));node.text='1234';ubl.insert_before(allowance,node,cbc('Amount'));total=pos.find(cac('LegalMonetaryTotal'));charge=ET.Element(cbc('ChargeTotalAmount'),{'currencyID':'EUR'});charge.text='0.00';ubl.insert_before(total,charge,cbc('PayableAmount'))
  neg=copy.deepcopy(pos);supplier=neg.find(cac('AccountingSupplierParty')+'/'+cac('Party'));buyer=neg.find(cac('AccountingCustomerParty')+'/'+cac('Party'));payment=neg.find(cac('PaymentMeans'));line=neg.find(cac('InvoiceLine' if kind=='invoice' else 'CreditNoteLine'));tax=supplier.find(cac('PartyTaxScheme'));company=supplier.find(cac('PartyLegalEntity')+'/'+cbc('CompanyID'))
  if rid=='NO-R-001':tax.find(cbc('CompanyID')).text='NO123MVA'
  elif rid=='NO-R-002':supplier.findall(cac('PartyTaxScheme'))[-1].find(cbc('CompanyID')).text='wrong'
  elif rid=='DK-R-002':supplier.find(cac('PartyLegalEntity')).remove(company)
  elif rid=='DK-R-014':company.set('schemeID','0088')
  elif rid=='DK-R-016':neg.find(cac('LegalMonetaryTotal')+'/'+cbc('PayableAmount')).text='-1.00'
  elif rid=='DK-R-013':supplier.find(cac('PartyIdentification')+'/'+cbc('ID')).attrib.pop('schemeID',None)
  elif rid=='DK-R-017':buyer.find(cac('PartyLegalEntity')+'/'+cbc('CompanyID')).set('schemeID','0088')
  elif rid=='DK-R-005':payment.find(cbc('PaymentMeansCode')).text='99'
  elif rid=='DK-R-006':payment.find(cac('PayeeFinancialAccount')+'/'+cac('FinancialInstitutionBranch')+'/'+cbc('ID')).text=''
  elif rid=='DK-R-007':payment.find(cac('PaymentMandate')).remove(payment.find(cac('PaymentMandate')+'/'+cbc('ID')))
  elif rid in ('DK-R-008','DK-R-010'):payment.find(cac('PayeeFinancialAccount')+'/'+cbc('ID')).text='12'
  elif rid in ('DK-R-009','DK-R-011'):payment.find(cbc('PaymentID')).text='04#1' if rid=='DK-R-009' else '71#1'
  elif rid=='DK-R-003':line.find('.//'+cbc('ItemClassificationCode')).set('listVersionID','INVALID')
  elif rid=='DK-R-004':neg.find(cac('AllowanceCharge')+'/'+cbc('AllowanceChargeReason')).text='bad'
  elif rid in ('SE-R-001','SE-R-002'):tax.find(cbc('CompanyID')).text='SE12' if rid.endswith('001') else 'SEABCDEFGHIJKL'
  elif rid in ('SE-R-003','SE-R-004','SE-R-013'):company.text={'SE-R-003':'ABC','SE-R-004':'123','SE-R-013':'5560160681'}[rid]
  elif rid=='SE-R-005':supplier.findall(cac('PartyTaxScheme'))[-1].find(cbc('CompanyID')).text='wrong'
  elif rid=='SE-R-006':line.find(cac('Item')+'/'+cac('ClassifiedTaxCategory')+'/'+cbc('Percent')).text='19'
  elif rid in ('SE-R-007','SE-R-008','SE-R-009','SE-R-010'):payment.find(cac('PayeeFinancialAccount')+'/'+cbc('ID')).text='ABC' if rid in ('SE-R-007','SE-R-008') else '1'
  elif rid in ('SE-R-011','SE-R-012'):payment.find(cbc('PaymentMeansCode')).text='50' if rid.endswith('011') else '31'
  context,assertion=rules[rid];refs=[]
  for doc in (pos,neg):
   content=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(content);target=xml_dir/(digest+'.xml');target.write_bytes(content);refs.append({'path':str(target),'sha256':digest})
  refs[1]['severity']='warning' if assertion.get('flag')=='warning' else 'error';row={'id':rid,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':sha(context.get('context','').encode()),'predicate_sha256':sha(assertion.get('test','').encode()),'positive':refs[0],'negative':refs[1],'qualification':'Project-authored Nordic context candidate; schema validity, selector activation, checksums and actual diagnostics await CI (#81).'};group['rules']=[r for r in group['rules'] if r['id']!=rid];group['rules'].append(row)
path.write_text(json.dumps(report,indent=2)+'\n')
