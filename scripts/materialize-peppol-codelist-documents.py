#!/usr/bin/env python3
"""Create project-authored UBL code-list witnesses from pinned list/rule metadata.

This produces static candidates only. It does not execute XML validation or rules.
"""
import copy,hashlib,json,re
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest()
C='urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2';B='urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2';S='{http://purl.oclc.org/dsdl/schematron}';L='{urn:fdc:difi.no:2017:vefa:structure:CodeList-1}'
ET.register_namespace('cac',C);ET.register_namespace('cbc',B)
def q(ns,name):return '{'+ns+'}'+name
def add(parent,ns,name,text=None,**attrs):
 n=ET.SubElement(parent,q(ns,name),attrs)
 if text is not None:n.text=str(text)
 return n

def seed(kind):
 ns='urn:oasis:names:specification:ubl:schema:xsd:'+('Invoice' if kind=='invoice' else 'CreditNote')+'-2';doc=ET.Element(q(ns,'Invoice' if kind=='invoice' else 'CreditNote'))
 for name,value in [('CustomizationID','urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0'),('ProfileID','urn:fdc:peppol.eu:2017:poacc:billing:01:1.0'),('ID','SYNTHETIC-001'),('IssueDate','2026-01-01'),('InvoiceTypeCode' if kind=='invoice' else 'CreditNoteTypeCode','380' if kind=='invoice' else '381'),('DocumentCurrencyCode','EUR'),('BuyerReference','BUYER-1')]:add(doc,B,name,value)
 period=add(doc,C,'InvoicePeriod');add(period,B,'StartDate','2026-01-01');add(period,B,'EndDate','2026-01-31')
 for role,company,ep in [('AccountingSupplierParty','Example Seller GmbH','5790000435968'),('AccountingCustomerParty','Example Buyer GmbH','5790000435975')]:
  party=add(add(doc,C,role),C,'Party');add(party,B,'EndpointID',ep,schemeID='0088');ident=add(party,C,'PartyIdentification');add(ident,B,'ID',ep,schemeID='0088');name=add(party,C,'PartyName');add(name,B,'Name',company);address=add(party,C,'PostalAddress');add(address,B,'StreetName','Example Street 1');add(address,B,'CityName','Berlin');add(address,B,'PostalZone','10115');country=add(address,C,'Country');add(country,B,'IdentificationCode','DE');tax=add(party,C,'PartyTaxScheme');add(tax,B,'CompanyID','DE123456789');scheme=add(tax,C,'TaxScheme');add(scheme,B,'ID','VAT');entity=add(party,C,'PartyLegalEntity');add(entity,B,'RegistrationName',company)
  if role=='AccountingSupplierParty':
   contact=add(party,C,'Contact');add(contact,B,'Name','Example contact');add(contact,B,'Telephone','+49 30 1234567');add(contact,B,'ElectronicMail','contact@example.invalid')
 pay=add(doc,C,'PaymentMeans');add(pay,B,'PaymentMeansCode','30');acct=add(pay,C,'PayeeFinancialAccount');add(acct,B,'ID','DE89370400440532013000')
 taxes=add(doc,C,'TaxTotal');add(taxes,B,'TaxAmount','19.00',currencyID='EUR');sub=add(taxes,C,'TaxSubtotal');add(sub,B,'TaxableAmount','100.00',currencyID='EUR');add(sub,B,'TaxAmount','19.00',currencyID='EUR');category=add(sub,C,'TaxCategory');add(category,B,'ID','S');add(category,B,'Percent','19');scheme=add(category,C,'TaxScheme');add(scheme,B,'ID','VAT')
 total=add(doc,C,'LegalMonetaryTotal');
 for name,val in [('LineExtensionAmount','100.00'),('TaxExclusiveAmount','100.00'),('TaxInclusiveAmount','119.00'),('PayableAmount','119.00')]:add(total,B,name,val,currencyID='EUR')
 line=add(doc,C,'InvoiceLine' if kind=='invoice' else 'CreditNoteLine');add(line,B,'ID','1');add(line,B,'InvoicedQuantity' if kind=='invoice' else 'CreditedQuantity','1',unitCode='C62');add(line,B,'LineExtensionAmount','100.00',currencyID='EUR');item=add(line,C,'Item');add(item,B,'Name','Example consulting service');category=add(item,C,'ClassifiedTaxCategory');add(category,B,'ID','S');add(category,B,'Percent','19');scheme=add(category,C,'TaxScheme');add(scheme,B,'ID','VAT');price=add(line,C,'Price');add(price,B,'PriceAmount','100.00',currencyID='EUR')
 return doc

def insert_before(parent,node,tag):
 children=list(parent);index=next((i for i,c in enumerate(children) if c.tag==tag),len(children));parent.insert(index,node)

def target(doc,kind,which):
 invoice=kind=='invoice';cbc=lambda n:q(B,n);cac=lambda n:q(C,n)
 if which=='currency':return doc.find(cbc('DocumentCurrencyCode')),None
 if which=='country':return doc.find('.//'+cac('AccountingSupplierParty')+'/'+cac('Party')+'/'+cac('PostalAddress')+'/'+cac('Country')+'/'+cbc('IdentificationCode')),None
 if which=='unit':return doc.find('.//'+cbc('InvoicedQuantity' if invoice else 'CreditedQuantity')),'unitCode'
 if which=='type':return doc.find(cbc('InvoiceTypeCode' if invoice else 'CreditNoteTypeCode')),None
 if which=='period':return add(doc.find(cac('InvoicePeriod')),B,'DescriptionCode'),None
 if which=='payment':return doc.find('.//'+cbc('PaymentMeansCode')),None
 if which=='tax_category':return doc.find('.//'+cac('TaxSubtotal')+'/'+cac('TaxCategory')+'/'+cbc('ID')),None
 if which=='scheme':return doc.find('.//'+cac('AccountingSupplierParty')+'/'+cac('Party')+'/'+cac('PartyIdentification')+'/'+cbc('ID')),'schemeID'
 if which=='endpoint':return doc.find('.//'+cac('AccountingSupplierParty')+'/'+cac('Party')+'/'+cbc('EndpointID')),'schemeID'
 if which=='exemption':
  cat=doc.find('.//'+cac('TaxSubtotal')+'/'+cac('TaxCategory'));n=ET.Element(cbc('TaxExemptionReasonCode'));insert_before(cat,n,cac('TaxScheme'));return n,None
 if which=='classification':
  item=doc.find('.//'+cac('InvoiceLine' if invoice else 'CreditNoteLine')+'/'+cac('Item'));cc=ET.Element(cac('CommodityClassification'));code=add(cc,B,'ItemClassificationCode','example');insert_before(item,cc,cac('ClassifiedTaxCategory'));return code,'listID'
 if which in ('allowance','charge'):
  node=ET.Element(cac('AllowanceCharge'));add(node,B,'ChargeIndicator','false' if which=='allowance' else 'true');code=add(node,B,'AllowanceChargeReasonCode');add(node,B,'Amount','0.00',currencyID='EUR');cat=add(node,C,'TaxCategory');add(cat,B,'ID','S');add(cat,B,'Percent','19');scheme=add(cat,C,'TaxScheme');add(scheme,B,'ID','VAT');insert_before(doc,node,cac('TaxTotal'));return code,None
 if which in ('document','mime'):
  node=ET.Element(cac('AdditionalDocumentReference'));id=add(node,B,'ID','REFERENCE-1');
  if which=='document':add(node,B,'DocumentTypeCode','130');item=(id,'schemeID')
  else:
   att=add(node,C,'Attachment');binary=add(att,B,'EmbeddedDocumentBinaryObject','U3ludGhldGljIGRhdGE=',filename='example.txt');item=(binary,'mimeCode')
  insert_before(doc,node,cac('AccountingSupplierParty'));return item
 if which=='sepa':
  parties=[doc.find('.//'+cac(role)+'/'+cac('Party')) for role in ('AccountingSupplierParty','AccountingCustomerParty')]
  for party in parties:
   ident=ET.Element(cac('PartyIdentification'));add(ident,B,'ID','SYNTHETIC-CREDITOR',schemeID='SEPA');insert_before(party,ident,cac('PartyName'))
  return parties[1].findall(cac('PartyIdentification'))[-1],None
 raise ValueError(which)

def main():
 root=Path('var/upstream/peppol/codelists');manifest=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/codelists.lock.json').read_text());rulefile=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes();asserts={n.get('id'):n for n in ET.fromstring(rulefile).iter(S+'assert') if n.get('id')}
 plans=[('ISO4217_2015.xml','BR-CL-04','currency','invoice','EUR'),('ISO3166-1_Alpha2.xml','BR-CL-14','country','invoice','DE'),('UNECERec20-11e.xml','BR-CL-23','unit','invoice','C62'),('UNCL1001-inv.xml','BR-CL-01','type','invoice','380'),('UNCL1001-cn.xml','BR-CL-01','type','creditnote','381'),('UNCL2005.xml','BR-CL-06','period','invoice','3'),('UNCL1153.xml','BR-CL-07','document','invoice',None),('UNCL4461.xml','BR-CL-16','payment','invoice','30'),('UNCL5305.xml','BR-CL-17','tax_category','invoice','S'),('icd.xml','BR-CL-10','scheme','invoice','0088'),('eas.xml','BR-CL-25','endpoint','invoice','0088'),('UNCL7143.xml','BR-CL-13','classification','invoice',None),('UNCL5189.xml','BR-CL-19','allowance','invoice',None),('UNCL7161.xml','BR-CL-20','charge','invoice',None),('VATEX.xml','BR-CL-22','exemption','invoice',None),('MimeCode.xml','BR-CL-24','mime','invoice','application/pdf'),('SEPA.xml','UBL-SR-29','sepa','invoice','SEPA')]
 dest=Path('tests/Conformance/generated/peppol-bis-billing/codelist-static');dest.mkdir(parents=True,exist_ok=True);cases=[]
 for filename,rule,field,kind,preferred in plans:
  info=next(x for x in manifest['files'] if x['path'].endswith('/'+filename));data=(root/filename).read_bytes()
  if sha(data)!=info['sha256']:raise ValueError('List SHA mismatch: '+filename)
  values=[n.text for n in ET.fromstring(data).findall(L+'Code/'+L+'Id') if n.text];expression=asserts[rule].get('test','');allowed=[v for v in values if re.search(r'(?<![A-Za-z0-9])'+re.escape(v)+r'(?![A-Za-z0-9])',expression)]
  valid=preferred or (allowed[0] if allowed else None)
  if valid not in values:raise ValueError('No valid pinned value for '+filename)
  for outcome in ('success','error'):
   doc=seed(kind);node,attribute=target(doc,kind,field)
   if field=='sepa':
    if outcome=='success':party=doc.find('.//'+q(C,'AccountingCustomerParty')+'/'+q(C,'Party'));party.remove(node)
   else:
    value=valid if outcome=='success' else 'ZZZ_INVALID'
    if attribute:node.set(attribute,value)
    else:node.text=value
   content=ET.tostring(doc,encoding='utf-8',xml_declaration=True);name=filename.removesuffix('.xml')+'-'+outcome+'.xml';(dest/name).write_bytes(content)
   cases.append({'path':name,'sha256':sha(content),'syntax':kind,'listPath':info['path'],'listSha256':info['sha256'],'sourceRuleSha256':sha(rulefile),'expectedRule':rule,'expectedRuleOutcome':outcome,'expectedSeverity':'error' if outcome=='error' else None,'verified':False,'qualification':'Independently authored full XML; the expected rule outcome, XSD validity and interactions require native replay. SEPA tests maximum occurrence rather than an invalid SEPA code.'})
 (dest/'manifest.json').write_text(json.dumps({'profile':'peppol-bis-billing','cases':cases},indent=2)+'\n')

if __name__=='__main__':main()
