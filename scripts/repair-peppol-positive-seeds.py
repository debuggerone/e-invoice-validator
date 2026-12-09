#!/usr/bin/env python3
"""Materialize the targeted repair for project-authored Peppol positive seeds.

Only positive candidate references are changed. Rule-specific mutations and
all negative candidates remain available for independent replay.
"""
import hashlib,json,xml.etree.ElementTree as ET
from pathlib import Path
inv=Path('docs/validation/inventories');out=Path('tests/Conformance/generated/peppol-positive-repairs/xml');out.mkdir(parents=True,exist_ok=True)
a='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}';b='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
files=('business-field-static-candidates.json','scenario-business-static-candidates.json','ubl-cr-static-candidates.json','ubl-sr-static-candidates.json','ubl-sr-context-static-candidates.json','peppol-national-static-candidates.json','datatype-static-candidates.json','datatype-xsd-first-static-candidates.json')
replacements={}
def repaired(ref,rule=None):
 path=Path(ref['path']);old=ref['sha256']
 if not path.is_file():return ref
 raw=path.read_bytes()
 if hashlib.sha256(raw).hexdigest()!=old:raise ValueError('Source hash mismatch: '+str(path))
 tree=ET.fromstring(raw);changed=False
 for role in ('AccountingSupplierParty','AccountingCustomerParty'):
  party=tree.find('./'+a+role+'/'+a+'Party')
  if party is None:continue
  for ident in party.findall('./'+a+'PartyIdentification/'+b+'ID'):
   if ident.get('schemeID')=='0088' and ident.text=='1234567890123':
    ep=party.find('./'+b+'EndpointID')
    if ep is not None and ep.get('schemeID')=='0088' and ep.text in ('5790000435968','5790000435975'):ident.text=ep.text;changed=True
    else:ident.text='5790000435968';changed=True
  if role=='AccountingSupplierParty' and party.find('./'+a+'Contact') is None:
   contact=ET.Element(a+'Contact');ET.SubElement(contact,b+'Name').text='Example contact';ET.SubElement(contact,b+'Telephone').text='+49 30 1234567';ET.SubElement(contact,b+'ElectronicMail').text='contact@example.invalid';party.append(contact);changed=True
 # Six observed K-category contexts require a complete destination country.
 if rule in ('BR-IC-05','BR-IC-06','BR-IC-07','BR-IC-08','BR-IC-09','BR-IC-10','PEPPOL-EN16931-P0106'):
  delivery=tree.find('./'+a+'Delivery')
  if delivery is None:
   delivery=ET.Element(a+'Delivery');before={'PaymentMeans','PaymentTerms','AllowanceCharge','TaxTotal','LegalMonetaryTotal'};idx=next((i for i,n in enumerate(tree) if n.tag.startswith(a) and n.tag[len(a):] in before),len(tree));tree.insert(idx,delivery);changed=True
  location=delivery.find('./'+a+'DeliveryLocation')
  if location is None:location=ET.SubElement(delivery,a+'DeliveryLocation');changed=True
  address=location.find('./'+a+'Address')
  if address is None:address=ET.SubElement(location,a+'Address');changed=True
  country=address.find('./'+a+'Country')
  # The DE national rules apply when seller and buyer are German, even when
  # the goods destination itself is in another EU country.
  for name,value in (('CityName','Paris'),('PostalZone','75001')):
   if address.find('./'+b+name) is None:
    node=ET.Element(b+name);node.text=value
    before={'PostalZone','Country'} if name=='CityName' else {'Country'}
    index=next((i for i,n in enumerate(address) if n.tag.split('}')[-1] in before),len(address));address.insert(index,node);changed=True
  if country is None:country=ET.SubElement(address,a+'Country');changed=True
  if country.find('./'+b+'IdentificationCode') is None:ET.SubElement(country,b+'IdentificationCode').text='FR';changed=True
 # O-category cannot require German VAT rate when it is explicitly absent.
 if rule in ('BR-O-05','BR-O-06','BR-O-07','BR-O-08','BR-O-09','BR-O-10','PEPPOL-EN16931-P0105'):
  country=tree.find('./'+a+'AccountingCustomerParty/'+a+'Party/'+a+'PostalAddress/'+a+'Country/'+b+'IdentificationCode')
  if country is not None and country.text=='DE':country.text='FR';changed=True
 if rule=='PEPPOL-EN16931-P0105':
  for role in ('AccountingSupplierParty','AccountingCustomerParty'):
   party=tree.find('./'+a+role+'/'+a+'Party')
   if party is not None:
    for tax in party.findall('./'+a+'PartyTaxScheme'):
     if tax.find('./'+a+'TaxScheme/'+b+'ID') is not None and tax.find('./'+a+'TaxScheme/'+b+'ID').text=='VAT':party.remove(tax);changed=True
  for category in tree.findall('.//'+a+'ClassifiedTaxCategory'):
   if category.find('./'+b+'ID') is not None and category.find('./'+b+'ID').text=='O':
    rate=category.find('./'+b+'Percent')
    if rate is not None:category.remove(rate);changed=True
 # German direct debit requires a creditor identifier alongside the mandate.
 if tree.find('./'+a+'PaymentMeans/'+a+'PaymentMandate') is not None:
  supplier=tree.find('./'+a+'AccountingSupplierParty/'+a+'Party')
  payee=tree.find('./'+a+'PayeeParty')
  parties=[p for p in (supplier,payee) if p is not None]
  if supplier is not None and not any(i.get('schemeID')=='SEPA' for p in parties for i in p.findall('./'+a+'PartyIdentification/'+b+'ID')):
   identification=ET.Element(a+'PartyIdentification');ET.SubElement(identification,b+'ID',{'schemeID':'SEPA'}).text='DE98ZZZ09999999999'
   after={'PartyName','Language','PostalAddress','PhysicalLocation','PartyTaxScheme','PartyLegalEntity','Contact','Person','AgentParty','ServiceProviderParty','PowerOfAttorney','FinancialAccount'}
   index=next((i for i,n in enumerate(supplier) if n.tag.startswith(a) and n.tag[len(a):] in after),len(supplier));supplier.insert(index,identification);changed=True
 # Zero-value document adjustments still require a reason, VAT category and
 # corresponding monetary total. Restrict this to their six field witnesses.
 if rule in ('BR-31','BR-32','BR-33','BR-36','BR-37','BR-38','BR-CL-19','PEPPOL-EN16931-CL002','PEPPOL-EN16931-R041','PEPPOL-EN16931-R042'):
  adjustments=tree.findall('./'+a+'AllowanceCharge');total=tree.find('./'+a+'LegalMonetaryTotal')
  for adjustment in adjustments:
   amount=adjustment.find('./'+b+'Amount');indicator=adjustment.find('./'+b+'ChargeIndicator')
   if amount is None or (amount.text or '').strip() not in ('0','0.0','0.00') or indicator is None or total is None:continue
   if rule in ('PEPPOL-EN16931-R041','PEPPOL-EN16931-R042'):
    code=adjustment.find('./'+b+'AllowanceChargeReasonCode')
    if code is not None and not (code.text or '').strip():code.text='41';changed=True
    multiplier=adjustment.find('./'+b+'MultiplierFactorNumeric')
    if multiplier is not None and multiplier.text!='0':multiplier.text='0';changed=True
   reason=adjustment.find('./'+b+'AllowanceChargeReason')
   if reason is None:
    reason=ET.Element(b+'AllowanceChargeReason');reason.text='Adjustment';multiplier=adjustment.find('./'+b+'MultiplierFactorNumeric');adjustment.insert(list(adjustment).index(multiplier if multiplier is not None else amount),reason);changed=True
   multiplier=adjustment.find('./'+b+'MultiplierFactorNumeric')
   if multiplier is not None and list(adjustment).index(reason)>list(adjustment).index(multiplier):adjustment.remove(reason);adjustment.insert(list(adjustment).index(multiplier),reason);changed=True
   category=adjustment.find('./'+a+'TaxCategory')
   if category is None:
    category=ET.SubElement(adjustment,a+'TaxCategory');ET.SubElement(category,b+'ID').text='S';ET.SubElement(category,b+'Percent').text='19';scheme=ET.SubElement(category,a+'TaxScheme');ET.SubElement(scheme,b+'ID').text='VAT';changed=True
   name='ChargeTotalAmount' if (indicator.text or '').strip()=='true' else 'AllowanceTotalAmount'
   if total.find('./'+b+name) is None:
    node=ET.Element(b+name,{'currencyID':amount.get('currencyID','EUR')});node.text='0.00';before={'ChargeTotalAmount','PrepaidAmount','PayableRoundingAmount','PayableAmount'} if name=='AllowanceTotalAmount' else {'PrepaidAmount','PayableRoundingAmount','PayableAmount'};idx=next((i for i,n in enumerate(total) if n.tag.startswith(b) and n.tag[len(b):] in before),len(total));total.insert(idx,node);changed=True
 # Tax representative data must satisfy all accompanying business rules.
 rep=tree.find('./'+a+'TaxRepresentativeParty')
 if rep is not None:
  order=['PartyName','PostalAddress','PartyTaxScheme']
  def component(name):
   nonlocal changed
   node=rep.find('./'+a+name)
   if node is None:
    node=ET.Element(a+name);pos=next((i for i,c in enumerate(rep) if c.tag.startswith(a) and c.tag[len(a):] in order and order.index(c.tag[len(a):])>order.index(name)),len(rep));rep.insert(pos,node);changed=True
   return node
  def value(parent,tag,text):
   nonlocal changed
   node=parent.find('./'+tag)
   if node is None:node=ET.SubElement(parent,tag);changed=True
   if not (node.text or '').strip():node.text=text;changed=True
  name=component('PartyName');value(name,b+'Name','Tax representative')
  address=component('PostalAddress');country=address.find('./'+a+'Country')
  if country is None:country=ET.SubElement(address,a+'Country');changed=True
  value(country,b+'IdentificationCode','DE')
  tax=component('PartyTaxScheme');company=tax.find('./'+b+'CompanyID')
  if company is None:company=ET.Element(b+'CompanyID');tax.insert(0,company);changed=True
  if not (company.text or '').strip():company.text='DE123456789';changed=True
  scheme=tax.find('./'+a+'TaxScheme')
  if scheme is None:scheme=ET.SubElement(tax,a+'TaxScheme');changed=True
  elif list(tax).index(company)>list(tax).index(scheme):tax.remove(company);tax.insert(list(tax).index(scheme),company);changed=True
  value(scheme,b+'ID','VAT')
 if not changed:return ref
 content=ET.tostring(tree,encoding='utf-8',xml_declaration=True);digest=hashlib.sha256(content).hexdigest();target=out/(digest+'.xml');target.write_bytes(content);new=dict(ref);new.update(path=str(target),sha256=digest);replacements[(str(path),old)]=(str(target),digest);return new
for name in files:
 path=inv/name
 if not path.exists():continue
 data=json.loads(path.read_text());changed=False
 for group in data.get('profiles',[]):
  if not group.get('profile','').startswith('peppol-bis-billing-'):continue
  for row in group.get('rules',[]):
   if row.get('status')!='pair_materialized_unverified' or not isinstance(row.get('positive'),dict):continue
   old=row['positive'];new=repaired(old,row.get('id'))
   if new!=old:row['positive']=new;changed=True
 if changed:path.write_text(json.dumps(data,indent=2)+'\n')
index=inv/'peppol-scenario-rule-gaps-3.0.22.json';data=json.loads(index.read_text())
for group in data['profiles'].values():
 for row in group['rules']:
  for ref in row.get('local_positive',[]):
   replacement=replacements.get((ref['path'],ref['sha256']))
   if replacement:ref['path'],ref['sha256']=replacement
   else:
    new=repaired(ref,row.get('id'))
    if new!=ref:ref.update(new)
index.write_text(json.dumps(data,indent=2)+'\n')
