#!/usr/bin/env python3
"""Create project-authored UBL prohibition-rule candidates in XSD sequence order.

Reads pinned sources and schema metadata; emits complete candidate XML documents,
source fingerprints and gaps. Does not execute a schema, validator or any test.
"""
import collections,copy,hashlib,importlib.util,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest(); XS='{http://www.w3.org/2001/XMLSchema}';SCH='{http://purl.oclc.org/dsdl/schematron}'
NS={'cac':'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2','cbc':'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2','ext':'urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2','ubl':'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2','cn':'urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2'}
def expand(name,default=None):
 if ':' in name:
  prefix,local=name.split(':',1)
  if prefix not in NS:raise ValueError('unsupported XSD namespace prefix '+prefix)
  return '{'+NS[prefix]+'}'+local
 return '{'+default+'}'+name if default else name

schema_zip=Path('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip');lock=json.loads(Path('resources/rule-packages.lock.json').read_text());expected=next(x for x in lock['packages'] if x['name']==schema_zip.name)
if sha(schema_zip.read_bytes())!=expected['sha256']:raise ValueError('Pinned KoSIT schema archive mismatch')
elements={};types={};schema_hashes=[]
with zipfile.ZipFile(schema_zip) as z:
 for path in z.namelist():
  if not path.startswith('resources/ubl/2.1/xsd/') or not path.endswith('.xsd'):continue
  data=z.read(path);root=ET.fromstring(data);namespace=root.get('targetNamespace');schema_hashes.append({'path':path,'sha256':sha(data)})
  if not namespace:continue
  for e in root.findall(XS+'element'):
   if e.get('name') and e.get('type'):
    try:elements['{'+namespace+'}'+e.get('name')]=expand(e.get('type'),namespace)
    except ValueError:pass
  for t in root.findall(XS+'complexType'):
   if not t.get('name'):continue
   seq=t.find(XS+'sequence')
   if seq is None:seq=t.find(XS+'complexContent/'+XS+'extension/'+XS+'sequence')
   if seq is None:continue
   members=[];unsupported=False
   for child in seq:
    if child.tag in (XS+'annotation',):continue
    if child.tag!=XS+'element':
     if child.get('minOccurs','1')!='0':unsupported=True
     continue
    ref=child.get('ref')
    if not ref:
     if child.get('minOccurs','1')!='0':unsupported=True
     continue
    try:tag=expand(ref,namespace)
    except ValueError:
     if child.get('minOccurs','1')!='0':unsupported=True
     continue
    members.append({'tag':tag,'min':int(child.get('minOccurs','1')),'max':child.get('maxOccurs','1')})
   types['{'+namespace+'}'+t.get('name')]={'members':members,'unsupported_required':unsupported}

def value(node):
 name=node.tag.rsplit('}',1)[-1]
 if name.endswith(('Date','StartDate','EndDate')):node.text='2026-01-01'
 elif name.endswith('Time'):node.text='12:00:00'
 elif name.endswith('Indicator'):node.text='false'
 elif name.endswith(('Amount','PriceAmount')):node.text='0.00';node.set('currencyID','EUR')
 elif name.endswith(('Quantity','Measure')):node.text='1';node.set('unitCode','C62')
 elif name.endswith(('Numeric','Percent','Rate')):node.text='1'
 elif name.endswith(('BinaryObject',)):node.text='U3ludGhldGlj';node.set('mimeCode','application/pdf')
 elif name.endswith('Code'):node.text='ZZZ'
 else:node.text='SYNTHETIC'

def content_model(node):
 typ=elements.get(node.tag)
 if typ is None or typ not in types:raise ValueError('no deterministic XSD complex type for '+node.tag.rsplit('}',1)[-1])
 model=types[typ]
 if model['unsupported_required']:raise ValueError('required XSD choice or unsupported declaration in '+node.tag.rsplit('}',1)[-1])
 return model['members']

def insert_ordered(parent,tag):
 members=content_model(parent);order={x['tag']:i for i,x in enumerate(members)}
 if tag not in order:raise ValueError('requested child not declared in XSD for '+parent.tag.rsplit('}',1)[-1])
 if any(c.tag not in order for c in parent):raise ValueError('existing sibling lacks a deterministic XSD order')
 entry=next(x for x in members if x['tag']==tag)
 if entry['max']=='1' and parent.find(tag) is not None:raise ValueError('XSD maximum occurrence already occupied')
 node=ET.Element(tag);rank=order[tag];children=list(parent);index=next((i for i,c in enumerate(children) if order[c.tag]>rank),len(children));parent.insert(index,node);return node

def make_required(node,stack=()):
 if node.tag.startswith('{'+NS['cbc']+'}'):
  value(node);return
 if node.tag in stack or len(stack)>9:raise ValueError('recursive XSD required-content structure')
 members=content_model(node)
 for member in members:
  for _ in range(member['min']):
   child=insert_ordered(node,member['tag']);make_required(child,stack+(node.tag,))

def put_path(root,steps,attribute=None):
 parent=root
 for index,tag in enumerate(steps):
  existing=parent.findall(tag)
  if index==len(steps)-1 and existing and not attribute:raise ValueError('prohibited target already occurs in positive seed')
  if existing:
   parent=existing[0]
   if index==len(steps)-1 and attribute:
    if attribute in parent.attrib:raise ValueError('prohibited attribute already occurs in positive seed')
    parent.set(attribute,'SYNTHETIC')
   continue
  child=insert_ordered(parent,tag)
  if index==len(steps)-1:
   make_required(child)
   if attribute:child.set(attribute,'SYNTHETIC')
  else:
   # Delay mandatory completion until the desired child exists; otherwise a
   # required path element could be duplicated and violate maxOccurs.
   parent=child;continue
  parent=child
 # Complete mandatory siblings throughout newly created aggregates.
 def complete(node,stack=()):
  if node.tag.startswith('{'+NS['cbc']+'}'):return
  if node.tag in stack or len(stack)>9:raise ValueError('recursive XSD completion')
  for member in content_model(node):
   existing=node.findall(member['tag'])
   for _ in range(max(0,member['min']-len(existing))):
    child=insert_ordered(node,member['tag']);make_required(child,stack+(node.tag,))
  for child in node:
   if not child.tag.startswith('{'+NS['cbc']+'}') and child.tag in elements:complete(child,stack+(node.tag,))
 complete(root)

Q=r'(?:cac|cbc|ext):[A-Za-z_][\w.-]*';simple=re.compile(r'^not\(('+Q+r'(?:/'+Q+r')*)\)$');line=re.compile(r'^not\(\(cac:InvoiceLine\|cac:CreditNoteLine\)/('+Q+r'(?:/'+Q+r')*)\)$');attribute_rule=re.compile(r'^not\(((?://)?'+Q+r'(?:/'+Q+r')*)/@([A-Za-z_][\w.-]*)\)$')
def path_for(expr,kind):
 expr=expr.strip();m=simple.fullmatch(expr)
 if m:return (m.group(1).split('/'),None,False)
 m=line.fullmatch(expr)
 if m:return ([('cac:InvoiceLine' if kind=='invoice' else 'cac:CreditNoteLine')]+m.group(1).split('/'),None,False)
 m=attribute_rule.fullmatch(expr)
 if m:return (m.group(1).lstrip('/').split('/'),m.group(2),m.group(1).startswith('//'))
 if expr=="not(cbc:UBLVersionID) or cbc:UBLVersionID = '2.1'":return (['cbc:UBLVersionID'],None,False)
 if expr=='not(cac:PaymentMeans/cbc:PaymentDueDate) or ../cn:CreditNote' and kind=='invoice':return (['cac:PaymentMeans','cbc:PaymentDueDate'],None,False)
 return None

def source_rules(data):
 root=ET.fromstring(data);rows=[]
 for rule in root.iter(SCH+'rule'):
  context=rule.get('context','')
  for n in rule.findall(SCH+'assert'):
   rid=n.get('id') or ''
   if rid.startswith('UBL-CR-'):rows.append({'id':rid,'context':context,'test':n.get('test',''),'severity':n.get('flag') or n.get('role') or 'fatal'})
 return rows

def source_release(syntax,version):
 f=Path(f'var/upstream/cen/en16931-{syntax}-{version}.zip');z=zipfile.ZipFile(f);name=f'schematron/preprocessed/EN16931-{syntax.upper()}-validation-preprocessed.sch';data=z.read(name);z.close();return data,name

def remaining_witness(base,rid,kind):
 """Construct an explicit negative for predicates the generic path builder cannot express."""
 doc=copy.deepcopy(base);C='{'+NS['cac']+'}';B='{'+NS['cbc']+'}';X='{'+NS['ext']+'}'
 line=doc.find(C+('InvoiceLine' if kind=='invoice' else 'CreditNoteLine'))
 def add(parent,tag,text=None):
  node=ET.SubElement(parent,tag)
  if text is not None:node.text=text
  return node
 def item_id(tag):
  item=line.find(C+'Item');obj=add(item,C+tag);return add(obj,B+'ID','SYNTHETIC')
 def document_ref(code=None):
  obj=ET.Element(C+'AdditionalDocumentReference');add(obj,B+'ID','SYNTHETIC')
  if code:add(obj,B+'DocumentTypeCode',code)
  doc.insert(list(doc).index(doc.find(C+'AccountingSupplierParty')),obj);return obj
 if rid=='UBL-CR-001':
  extensions=ET.Element(X+'UBLExtensions');extension=add(extensions,X+'UBLExtension');add(extension,X+'ExtensionContent').append(ET.Element('{urn:synthetic:extension}Data'));doc.insert(0,extensions)
 elif rid in ('UBL-CR-195','UBL-CR-259'):
  party=doc.find(C+('AccountingSupplierParty' if rid.endswith('195') else 'AccountingCustomerParty')+'/'+C+'Party');provider=add(party,C+'ServiceProviderParty');child=add(provider,C+'Party');name=add(child,C+'PartyName');add(name,B+'Name','Example provider')
 elif rid in ('UBL-CR-629','UBL-CR-630'):
  add(line.find(C+'Price'),B+('ValidityPeriod' if rid.endswith('629') else 'PriceList'),'SYNTHETIC')
 elif rid in ('UBL-CR-134','UBL-CR-135','UBL-CR-136'):
  project=add(doc,C+'ProjectReference');add(project,B+'ID','PROJECT');tag={'UBL-CR-134':B+'UUID','UBL-CR-135':B+'IssueDate','UBL-CR-136':C+'WorkPhaseReference'}[rid];add(project,tag,'2026-01-01' if rid.endswith('135') else 'SYNTHETIC')
 elif rid in ('UBL-CR-470','UBL-CR-513','UBL-CR-562','UBL-CR-646','UBL-CR-680'):
  parent=line if rid in ('UBL-CR-562','UBL-CR-646') else doc.find(C+'PaymentMeans') if rid.endswith('680') else doc
  tag={'UBL-CR-470':'PrepaidPayment','UBL-CR-513':'WithholdingTaxTotal','UBL-CR-562':'WithholdingTaxTotal','UBL-CR-646':'SubInvoiceLine','UBL-CR-680':'PayerFinancialAccount'}[rid];add(parent,C+tag)
 elif rid in ('UBL-CR-651','UBL-CR-656','UBL-CR-672'):
  tag={'UBL-CR-651':'SalesOrderID','UBL-CR-656':'InvoiceTypeCode','UBL-CR-672':'CreditNoteTypeCode'}[rid];node=doc.find(B+tag)
  if node is None:node=add(doc,B+tag,'SYNTHETIC')
  node.set('schemeID' if rid.endswith('651') else 'listID','SYNTHETIC')
 elif rid=='UBL-CR-652': doc.find('.//'+C+'PartyTaxScheme/'+B+'CompanyID').set('schemeID','SYNTHETIC')
 elif rid=='UBL-CR-660': doc.find('.//'+C+'Country/'+B+'IdentificationCode').set('listID','SYNTHETIC')
 elif rid=='UBL-CR-662':
  adjustment=ET.Element(C+'AllowanceCharge');add(adjustment,B+'ChargeIndicator','false');add(adjustment,B+'AllowanceChargeReasonCode','95').set('listID','SYNTHETIC');add(adjustment,B+'Amount','0.00').set('currencyID','EUR');doc.insert(list(doc).index(doc.find(C+'TaxTotal')),adjustment)
 elif rid=='UBL-CR-663':
  quantity=line.find(B+('InvoicedQuantity' if kind=='invoice' else 'CreditedQuantity'));quantity.set('unitCodeListID','SYNTHETIC')
 elif rid=='UBL-CR-664':
  branch=doc.find('.//'+C+'PayeeFinancialAccount');add(branch,C+'FinancialInstitution')
 elif rid=='UBL-CR-665': document_ref().find(B+'ID').set('schemeID','SYNTHETIC')
 elif rid in ('UBL-CR-666','UBL-CR-673'):
  ref=document_ref('130')
  if rid.endswith('666'):
   attachment=add(ref,C+'Attachment');external=add(attachment,C+'ExternalReference');add(external,B+'URI','https://example.invalid/document')
  else:add(ref,B+'DocumentDescription','Example')
 elif rid in ('UBL-CR-667','UBL-CR-668'):item_id('BuyersItemIdentification' if rid.endswith('667') else 'SellersItemIdentification').set('schemeID','SYNTHETIC')
 elif rid in ('UBL-CR-669','UBL-CR-670','UBL-CR-671'):
  adjustment=add(line.find(C+'Price'),C+'AllowanceCharge');add(adjustment,B+'ChargeIndicator','false');add(adjustment,B+'Amount','0.00').set('currencyID','EUR');tag={'UBL-CR-669':'AllowanceChargeReasonCode','UBL-CR-670':'AllowanceChargeReason','UBL-CR-671':'MultiplierFactorNumeric'}[rid];add(adjustment,B+tag,'1' if rid.endswith('671') else 'SYNTHETIC')
 elif rid in ('UBL-CR-674','UBL-CR-675'):
  card=add(doc.find(C+'PaymentMeans'),C+'CardAccount');number=add(card,B+'PrimaryAccountNumberID','4111111111111111');network=add(card,B+'NetworkID','VISA');(number if rid.endswith('674') else network).set('schemeID','SYNTHETIC')
 elif rid in ('UBL-CR-676','UBL-CR-677'):
  mandate=add(doc.find(C+'PaymentMeans'),C+'PaymentMandate');identifier=add(mandate,B+'ID','MANDATE')
  if rid.endswith('677'):
   account=add(mandate,C+'PayerFinancialAccount');identifier=add(account,B+'ID','DE89370400440532013000')
  identifier.set('schemeID','SYNTHETIC')
 else:raise ValueError('no explicit construction for '+rid)
 return ET.tostring(doc,encoding='utf-8',xml_declaration=True)

def ubl_scenarios():
 scenarios=[]
 for kind in ('invoice','creditnote'):
  scenarios.append({'folder':'en16931-ubl-'+kind,'kind':kind,'family':'en16931','id':'urn:cen.eu:en16931:2017','version':'1.3.17'})
  scenarios.append({'folder':'peppol-bis-billing-'+kind,'kind':kind,'family':'peppol','id':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','version':'3.0.22'})
 for scenario in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
  if scenario['syntax']=='cii':continue
  kind='creditnote' if scenario['syntax']=='ubl-creditnote' else 'invoice';folder=re.sub('[^a-z0-9]+','-',scenario['name'].lower()).strip('-')
  scenarios.append({'folder':folder,'kind':kind,'family':'xrechnung','id':scenario['document_identifiers'][0],'version':'1.3.16','overrides':{v['rule_id']:v['level'] for v in scenario['severity_overrides']}})
 return scenarios

def main():
 spec=importlib.util.spec_from_file_location('synthetic_ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl)
 scenarios=ubl_scenarios()
 if __name__ == '__main__':
  shared=Path('tests/Conformance/generated/ubl-shared-rule-corpus');xml_dir=shared/'xml';xml_dir.mkdir(parents=True,exist_ok=True);results=[]
  for scenario in scenarios:
   family=scenario['family'];version=scenario['version'];kind=scenario['kind'];folder=scenario['folder']
   if family=='peppol':
    source_path='rules/sch/CEN-EN16931-UBL.sch';source_data=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes();source_lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());expected=next(f['sha256'] for f in source_lock['files'] if f['path']==source_path)
    if sha(source_data)!=expected:raise ValueError('Peppol source SHA mismatch')
   else:source_data,source_path=source_release('ubl',version)
   base=ubl.seed(kind);base.find('{'+NS['cbc']+'}CustomizationID').text=scenario['id']
   base.find('{'+NS['cbc']+'}ProfileID').text='urn:cen.eu:en16931:2017' if family=='en16931' else 'urn:fdc:peppol.eu:2017:poacc:billing:01:1.0'
   positive=ET.tostring(base,encoding='utf-8',xml_declaration=True);positive_hash=sha(positive);(xml_dir/(positive_hash+'.xml')).write_bytes(positive);entries=[]
   for rule in source_rules(source_data):
    path_spec=path_for(rule['test'],kind);row={'id':rule['id'],'source_path':source_path,'source_sha256':sha(source_data),'context_sha256':sha(rule['context'].encode()),'predicate_sha256':sha(rule['test'].encode())}
    if rule['id']=='UBL-CR-412' and kind=='creditnote':
     row.update(status='negative_unreachable',reason='The pinned assertion explicitly permits CreditNote; no CreditNote instance can falsify this branch.');entries.append(row);continue
    normalized=' '.join(rule['context'].split())
    if normalized!='/ubl:Invoice | /cn:CreditNote':row.update(status='not_materialized',reason='rule context is not the common invoice/credit-note root');entries.append(row);continue
    try:
     if path_spec is None:raise ValueError('complex source predicate requires a targeted construction')
     steps,attribute,descendant=path_spec;tags=[expand(step) for step in steps];doc=copy.deepcopy(base)
     if descendant:
      matches=doc.findall('.//'+('/'.join(tags)))
      if len(matches)!=1:raise ValueError('descendant attribute target missing or ambiguous in seed')
      if attribute in matches[0].attrib:raise ValueError('prohibited attribute already occurs in positive seed')
      matches[0].set(attribute,'SYNTHETIC')
     else:put_path(doc,tags,attribute)
     if rule['id']=='UBL-CR-002':doc.find(tags[-1]).text='2.0'
     negative=ET.tostring(doc,encoding='utf-8',xml_declaration=True);stage='schematron'
    except (ValueError,TypeError,KeyError,AttributeError) as error:
     try:negative=remaining_witness(base,rule['id'],kind);stage='rule-or-schema'
     except (ValueError,TypeError,KeyError,AttributeError) as fallback_error:row.update(status='not_materialized',reason=str(error)+'; '+str(fallback_error));entries.append(row);continue
    digest=sha(negative);(xml_dir/(digest+'.xml')).write_bytes(negative)
    severity=scenario.get('overrides',{}).get(rule['id'],'warning' if rule['severity']=='warning' else 'error').replace('fatal','error')
    row.update(status='pair_materialized_unverified',positive={'path':str(xml_dir/(positive_hash+'.xml')),'sha256':positive_hash,'expected_stage':'schematron'},negative={'path':str(xml_dir/(digest+'.xml')),'sha256':digest,'severity':severity,'expected_stage':stage},qualification='Project-authored synthetic documents; target context is the document root. A rule-or-schema negative can be rejected by XSD before Schematron. Rule output and overlapping diagnostics await #81.')
    entries.append(row)
   results.append({'profile':folder,'family':family,'kind':kind,'document_identifier':scenario['id'],'rules':entries})
  (Path('docs/validation/inventories')/'ubl-cr-static-candidates.json').write_text(json.dumps({'schema_version':1,'schema_package_sha256':sha(schema_zip.read_bytes()),'schema_assets':schema_hashes,'profiles':results},indent=2)+'\n')

if __name__=='__main__':main()
