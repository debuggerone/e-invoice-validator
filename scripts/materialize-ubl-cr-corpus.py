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

def main():
 spec=importlib.util.spec_from_file_location('synthetic_ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl)
 scenarios=[]
 for kind in ('invoice','creditnote'):
  scenarios.append({'folder':'en16931-ubl-'+kind,'kind':kind,'family':'en16931','id':'urn:cen.eu:en16931:2017','version':'1.3.17'})
  scenarios.append({'folder':'peppol-bis-billing-'+kind,'kind':kind,'family':'peppol','id':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','version':'3.0.22'})
 for scenario in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
  if scenario['syntax']=='cii':continue
  kind='creditnote' if scenario['syntax']=='ubl-creditnote' else 'invoice';folder=re.sub('[^a-z0-9]+','-',scenario['name'].lower()).strip('-')
  scenarios.append({'folder':folder,'kind':kind,'family':'xrechnung','id':scenario['document_identifiers'][0],'version':'1.3.16','overrides':{v['rule_id']:v['level'] for v in scenario['severity_overrides']}})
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
    if path_spec is None:row.update(status='not_materialized',reason='predicate is not a supported element/attribute absence or a supported special case');entries.append(row);continue
    normalized=' '.join(rule['context'].split())
    if normalized!='/ubl:Invoice | /cn:CreditNote':row.update(status='not_materialized',reason='rule context is not the common invoice/credit-note root');entries.append(row);continue
    try:
     steps,attribute,descendant=path_spec;tags=[expand(step) for step in steps];doc=copy.deepcopy(base)
     if descendant:
      matches=doc.findall('.//'+('/'.join(tags)))
      if len(matches)!=1:raise ValueError('descendant attribute target missing or ambiguous in seed')
      if attribute in matches[0].attrib:raise ValueError('prohibited attribute already occurs in positive seed')
      matches[0].set(attribute,'SYNTHETIC')
     else:put_path(doc,tags,attribute)
     if rule['id']=='UBL-CR-002':doc.find(tags[-1]).text='2.0'
     negative=ET.tostring(doc,encoding='utf-8',xml_declaration=True)
    except (ValueError,TypeError,KeyError) as error:row.update(status='not_materialized',reason=str(error));entries.append(row);continue
    digest=sha(negative);(xml_dir/(digest+'.xml')).write_bytes(negative)
    severity=scenario.get('overrides',{}).get(rule['id'],'warning' if rule['severity']=='warning' else 'error').replace('fatal','error')
    row.update(status='pair_materialized_unverified',positive={'path':str(xml_dir/(positive_hash+'.xml')),'sha256':positive_hash},negative={'path':str(xml_dir/(digest+'.xml')),'sha256':digest,'severity':severity},qualification='Project-authored synthetic complete documents; the rule context is the document root. XSD validity, rule output and overlapping diagnostics await #81.')
    entries.append(row)
   results.append({'profile':folder,'family':family,'kind':kind,'document_identifier':scenario['id'],'rules':entries})
  (Path('docs/validation/inventories')/'ubl-cr-static-candidates.json').write_text(json.dumps({'schema_version':1,'schema_package_sha256':sha(schema_zip.read_bytes()),'schema_assets':schema_hashes,'profiles':results},indent=2)+'\n')

if __name__=='__main__':main()
