#!/usr/bin/env python3
"""Materialize source datatype rule candidates using actual XSD attribute declarations.

Produces synthetic complete XML and compact hashes only; no validator is executed.
"""
import collections,copy,hashlib,importlib.util,io,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest();X='{http://www.w3.org/2001/XMLSchema}';S='{http://purl.oclc.org/dsdl/schematron}'
spec=importlib.util.spec_from_file_location('cii_model',Path('scripts/materialize-cii-structural-corpus.py'));cii=importlib.util.module_from_spec(spec);spec.loader.exec_module(cii)
spec=importlib.util.spec_from_file_location('ubl_seed',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl)

class Attributes:
 def __init__(self,assets):
  self.elements={};self.types={};self.hashes=[]
  for name,data in assets:
   prefixes={k or '':v for _,(k,v) in ET.iterparse(io.BytesIO(data),events=('start-ns',))};root=ET.fromstring(data);target=root.get('targetNamespace');self.hashes.append({'path':name,'sha256':sha(data)})
   if not target:continue
   def resolve(q):
    if not q:return None
    if ':' in q:
     p,local=q.split(':',1);return '{'+prefixes[p]+'}'+local if p in prefixes else None
    return '{'+target+'}'+q
   for e in root.findall(X+'element'):
    if e.get('name') and e.get('type'):self.elements['{'+target+'}'+e.get('name')]=resolve(e.get('type'))
   for t in root.findall(X+'complexType'):
    if not t.get('name'):continue
    extension=t.find(X+'simpleContent/'+X+'extension')
    if extension is None:extension=t.find(X+'simpleContent/'+X+'restriction')
    if extension is None:extension=t.find(X+'complexContent/'+X+'extension')
    if extension is None:extension=t.find(X+'complexContent/'+X+'restriction')
    holder=extension if extension is not None else t
    attrs={a.get('name'):a.get('use','optional') for a in holder.findall(X+'attribute') if a.get('name')}
    self.types['{'+target+'}'+t.get('name')]={'base':resolve(holder.get('base')),'attributes':attrs,'wildcard':holder.find(X+'anyAttribute') is not None}
 def allowed(self,typ,attribute):
  seen=set()
  while typ and typ not in seen:
   seen.add(typ);info=self.types.get(typ)
   if not info:return False
   use=info['attributes'].get(attribute)
   if use is not None:return use!='prohibited'
   if info['wildcard']:return True
   typ=info['base']
  return False

def attrs_for_cii(profile):
 if profile.startswith('zugferd-'):
  label=profile.removeprefix('zugferd-');inventory=json.loads(Path(f'docs/validation/inventories/zugferd-{label}-2.5.2.json').read_text());assets=[]
  for x in inventory['assets']:
   if x['path'].endswith('.xsd'):
    data=(Path('var/upstream/zugferd/original-package')/x['path']).read_bytes()
    if sha(data)!=x['sha256']:raise ValueError('FeRD XSD hash mismatch')
    assets.append((x['path'],data))
  return Attributes(assets)
 with zipfile.ZipFile('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip') as z:
  return Attributes([(n,z.read(n)) for n in z.namelist() if n.startswith('resources/cii/16b/xsd/') and n.endswith('.xsd')])
with zipfile.ZipFile('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip') as z:
 ubl_attrs=Attributes([(n,z.read(n)) for n in z.namelist() if n.startswith('resources/ubl/2.1/xsd/') and n.endswith('.xsd')])

def main():
 scenarios=[]
 for kind in ('invoice','creditnote'):
  scenarios.append({'folder':'en16931-ubl-'+kind,'profile':'en16931-ubl-'+kind,'syntax':'ubl','kind':kind,'identity':'urn:cen.eu:en16931:2017','version':'1.3.17'})
  scenarios.append({'folder':'peppol-bis-billing-'+kind,'profile':'peppol-bis-billing','syntax':'ubl','kind':kind,'identity':'urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0','version':'3.0.22'})
 scenarios.append({'folder':'en16931-cii','profile':'en16931-cii','syntax':'cii','identity':'urn:cen.eu:en16931:2017','version':'1.3.17'})
 for label,identity in [('basic-wl','urn:factur-x.eu:1p0:basicwl'),('basic','urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic'),('comfort','urn:cen.eu:en16931:2017'),('extended','urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended')]:scenarios.append({'folder':'zugferd-'+label,'profile':'zugferd-'+label,'syntax':'cii','identity':identity,'version':'2.5.2'})
 for s in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
  kind=s['syntax'];syntax='cii' if kind=='cii' else 'ubl';folder=re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-');scenarios.append({'folder':folder,'profile':'xrechnung-'+kind,'syntax':syntax,'kind':'creditnote' if kind=='ubl-creditnote' else 'invoice','identity':s['document_identifiers'][0],'version':'1.3.16','overrides':{x['rule_id']:x['level'] for x in s['severity_overrides']}})
 xml_dir=Path('tests/Conformance/generated/datatype-shared-rule-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);results=[];model_cache={};attr_cache={}
 attr_pred=re.compile(r'^not\(\s*@([A-Za-z_][\w.-]*)\s*\)$');attr_exists=re.compile(r'^exists\(\s*@([A-Za-z_][\w.-]*)\s*\)$');global_attr=re.compile(r'^not\(\s*//@([A-Za-z_][\w.-]*)\s*\)$')
 for scenario in scenarios:
  profile=scenario['profile'];syntax=scenario['syntax'];folder=scenario['folder'];version=scenario['version'];overrides=scenario.get('overrides',{})
  if syntax=='cii':
   if profile not in model_cache:model_cache[profile]=cii.schema_for(profile);attr_cache[profile]=attrs_for_cii(profile)
   model=model_cache[profile];attrs=attr_cache[profile];source_path,source_data=cii.source_for(profile)
   seed_path=Path('tests/fixtures/en16931-cii/reference-candidate.xml') if profile=='en16931-cii' else Path('tests/Conformance/generated')/profile/('baseline.xml' if profile=='xrechnung-cii' else 'positive.xml');seed=ET.fromstring(seed_path.read_bytes());seed.find('./{'+cii.NS['rsm']+'}ExchangedDocumentContext/{'+cii.NS['ram']+'}GuidelineSpecifiedDocumentContextParameter/{'+cii.NS['ram']+'}ID').text=scenario['identity']
  else:
   attrs=ubl_attrs
   if profile=='peppol-bis-billing':source_path='rules/sch/CEN-EN16931-UBL.sch';source_data=Path('var/upstream/peppol/CEN-EN16931-UBL.sch').read_bytes()
   else:
    source_path='schematron/preprocessed/EN16931-UBL-validation-preprocessed.sch'
    with zipfile.ZipFile(f'var/upstream/cen/en16931-ubl-{version}.zip') as z:source_data=z.read(source_path)
   seed=ubl.seed(scenario['kind']);seed.find(ubl.q(ubl.B,'CustomizationID')).text=scenario['identity'];seed.find(ubl.q(ubl.B,'ProfileID')).text='urn:cen.eu:en16931:2017' if profile.startswith('en16931') else 'urn:fdc:peppol.eu:2017:poacc:billing:01:1.0'
   # Optional schema-valid candidates for text and binary supplemental attributes.
   note=ET.Element(ubl.q(ubl.B,'Note'));note.text='Synthetic note';ubl.insert_before(seed,note,ubl.q(ubl.B,'DocumentCurrencyCode'));binary,_=ubl.target(seed,scenario['kind'],'mime');binary.set('mimeCode','application/pdf')
  grouped=collections.defaultdict(list)
  for rule in ET.fromstring(source_data).iter(S+'rule'):
   for n in rule.findall(S+'assert'):
    rid=n.get('id') or ''
    if rid.startswith('CII-DT-' if syntax=='cii' else 'UBL-DT-'):grouped[rid].append({'id':rid,'context':rule.get('context',''),'test':n.get('test',''),'severity':n.get('flag') or n.get('role') or 'fatal'})
  entries=[]
  for rid,options in sorted(grouped.items()):
   chosen=None;reasons=[]
   for rule in options:
    test=rule['test'].strip();m=attr_pred.fullmatch(test);e=attr_exists.fullmatch(test);g=global_attr.fullmatch(test)
    is_amount=syntax=='ubl' and rid=='UBL-DT-01';is_name=syntax=='ubl' and rid=='UBL-DT-18';is_binary=syntax=='ubl' and rid in ('UBL-DT-06','UBL-DT-07')
    if syntax=='cii' and not (m or e):reasons.append('predicate is not direct attribute absence or presence');continue
    if syntax=='ubl' and not (g or is_amount or is_name or is_binary):reasons.append('datatype predicate requires unsupported expression');continue
    attr=(m.group(1) if m else e.group(1) if e else g.group(1) if g else 'name' if is_name else 'mimeCode' if rid=='UBL-DT-06' else 'filename' if rid=='UBL-DT-07' else None)
    try:
     pos=copy.deepcopy(seed)
     if syntax=='cii':
      context_text=rule['context'].strip();wild=None
      if context_text=="//ram:*[ends-with(name(), 'ID')]":wild='ID'
      elif context_text=="//ram:*[ends-with(name(), 'Quantity')]":wild='Quantity'
      elif context_text=="//ram:*[ends-with(name(), 'Amount') and not (self::ram:TaxTotalAmount)]":wild='Amount'
      branches=[cii.ctx_re.fullmatch(x.strip()) for x in context_text.split('|')]
      if wild:
       nodes=[x for x in pos.iter() if x.tag.startswith('{'+cii.NS['ram']+'}') and x.tag.rsplit('}',1)[-1].endswith(wild) and (wild!='Amount' or x.tag.rsplit('}',1)[-1]!='TaxTotalAmount')]
      elif branches and all(branches):
       nodes=[]
       for cm in branches:
        ctx=tuple(cii.expand(v) for v in cm.group(2).split('/'));desc=cm.group(1)=='//';nodes.extend(model.locate(pos,ctx,desc))
       if not nodes:
        cm=branches[0];ctx=tuple(cii.expand(v) for v in cm.group(2).split('/'));desc=cm.group(1)=='//';route=model.route(ctx) if desc else (ctx[1:] if ctx and ctx[0]==pos.tag else ctx);model.ensure(pos,route);nodes=model.locate(pos,ctx,desc)
      else:raise ValueError('context requires unsupported selector')
      candidates=[]
      for node in nodes:
       try:typ=model.type_for(pos,node)
       except ValueError:continue
       if attrs.allowed(typ,attr):candidates.append(node)
      if rid in ('CII-DT-101','CII-DT-102','CII-DT-103','CII-DT-104'):
       # The generic ID template is shadowed on these four specific paths;
       # use another schema-declared ID such as a tax-registration ID.
       shadowed=set()
       for path in ('rsm:ExchangedDocumentContext/ram:GuidelineSpecifiedDocumentContextParameter/ram:ID','rsm:ExchangedDocument/ram:ID','rsm:SupplyChainTradeTransaction/ram:IncludedSupplyChainTradeLineItem/ram:AssociatedDocumentLineDocument/ram:LineID','rsm:SupplyChainTradeTransaction/ram:IncludedSupplyChainTradeLineItem/ram:SpecifiedTradeProduct/ram:SellerAssignedID'):
        shadowed.update(pos.findall('./'+'/'.join(cii.expand(part) for part in path.split('/'))))
       candidates=[node for node in candidates if node not in shadowed]
      if not candidates:raise ValueError('no active schema-declared context node permits target attribute')
      if m:
       for node in nodes:
        if attr in node.attrib:del node.attrib[attr]
       target=candidates[0]
      else:
       target=candidates[0];target.set(attr,{'mimeCode':'application/pdf','filename':'synthetic.pdf'}.get(attr,'SYNTHETIC'))
     else:
      if is_amount:target=pos.find(ubl.q(ubl.C,'TaxTotal')+'/'+ubl.q(ubl.B,'TaxAmount'))
      elif is_binary:
       target=pos.find('.//'+ubl.q(ubl.B,'EmbeddedDocumentBinaryObject'));target.set('mimeCode','application/pdf');target.set('filename','synthetic.pdf')
      else:
       candidates=[x for x in pos.iter() if attrs.allowed(attrs.elements.get(x.tag),attr) and (not is_name or x.tag!=ubl.q(ubl.B,'PaymentMeansCode'))]
       if not candidates:raise ValueError('no seed element declares the attribute in pinned UBL XSD')
       for node in pos.iter():
        if attr in node.attrib:del node.attrib[attr]
       target=candidates[0]
     if target is None:raise ValueError('target context missing')
     index=next(i for i,n in enumerate(pos.iter()) if n is target);neg=copy.deepcopy(pos);target_neg=list(neg.iter())[index]
     if is_amount:target_neg.text='19.001'
     elif e or is_binary:target_neg.attrib.pop(attr,None)
     else:target_neg.set(attr,'SYNTHETIC')
     p=ET.tostring(pos,encoding='utf-8',xml_declaration=True);n=ET.tostring(neg,encoding='utf-8',xml_declaration=True);chosen=(rule,p,n);break
    except (ValueError,KeyError,AttributeError,TypeError,StopIteration) as error:reasons.append(str(error))
   if chosen is None:entries.append({'id':rid,'status':'not_materialized','reasons':sorted(set(reasons))});continue
   rule,p,n=chosen;ph=sha(p);nh=sha(n);(xml_dir/(ph+'.xml')).write_bytes(p);(xml_dir/(nh+'.xml')).write_bytes(n);severity=overrides.get(rid,'warning' if rule['severity']=='warning' else 'error').replace('fatal','error')
   schema_first=(syntax=='ubl' and rid in ('UBL-DT-06','UBL-DT-19')) or (syntax=='cii' and profile in ('en16931-cii','xrechnung-cii') and rid in ('CII-DT-010','CII-DT-011','CII-DT-045','CII-DT-046'))
   entries.append({'id':rid,'status':'pair_materialized_unverified','source_path':source_path,'source_sha256':sha(source_data),'context_sha256':sha(rule['context'].encode()),'predicate_sha256':sha(rule['test'].encode()),'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph},'negative':{'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':severity,'expected_stage':'xsd' if schema_first else 'schematron'},'qualification':'Synthetic full-document datatype candidate with selected source context and pinned XSD attribute declaration; full schema validity and actual diagnostics require #81.'})
  results.append({'profile':folder,'inventory_profile':profile,'document_identifier':scenario['identity'],'schema_assets':attrs.hashes,'rules':entries})
 Path('docs/validation/inventories/datatype-static-candidates.json').write_text(json.dumps({'schema_version':1,'profiles':results},indent=2)+'\n')

if __name__=='__main__':main()
