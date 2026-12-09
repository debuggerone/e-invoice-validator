#!/usr/bin/env python3
"""Materialize synthetic CII prohibition candidates using pinned XSD sequences.

Only simple not(child/path) assertions with a simple selected context are
constructed. Unsupported or ambiguous context/type structures remain explicit.
No schema validation or rule execution occurs in this generator.
"""
import collections,copy,hashlib,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
sha=lambda x:hashlib.sha256(x).hexdigest();X='{http://www.w3.org/2001/XMLSchema}';S='{http://purl.oclc.org/dsdl/schematron}'
NS={'rsm':'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100','ram':'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100','udt':'urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100','qdt':'urn:un:unece:uncefact:data:standard:QualifiedDataType:100','xs':'http://www.w3.org/2001/XMLSchema','xsd':'http://www.w3.org/2001/XMLSchema'}
def expand(name,default=None):
 if ':' in name:
  prefix,local=name.split(':',1)
  if prefix not in NS:raise ValueError('unsupported XSD namespace')
  return '{'+NS[prefix]+'}'+local
 return '{'+default+'}'+name if default else name

class Model:
 def __init__(self,assets):
  self.types={};self.roots={};self.asset_hashes=[];self.routes={}
  for name,data in assets:
   root=ET.fromstring(data);namespace=root.get('targetNamespace');self.asset_hashes.append({'path':name,'sha256':sha(data)})
   if not namespace:continue
   for e in root.findall(X+'element'):
    if e.get('name') and e.get('type'):
     try:self.roots['{'+namespace+'}'+e.get('name')]=expand(e.get('type'),namespace)
     except ValueError:pass
   for t in root.findall(X+'complexType'):
    if not t.get('name'):continue
    key='{'+namespace+'}'+t.get('name');simple=t.find(X+'simpleContent/'+X+'extension');seq=t.find(X+'sequence')
    if seq is None:seq=t.find(X+'complexContent/'+X+'extension/'+X+'sequence')
    if simple is not None:
     try:base=expand(simple.get('base','xs:string'),namespace)
     except ValueError:base='{'+NS['xs']+'}string'
     attrs=[x.get('name') for x in simple.findall(X+'attribute') if x.get('use')=='required' and x.get('name')]
     self.types[key]={'kind':'simple','base':base,'required_attrs':attrs};continue
    if seq is None:
     if key.endswith('}DateTimeType'):self.types[key]={'kind':'datechoice'}
     elif key.endswith('}DateType'):self.types[key]={'kind':'datechoice_plain'}
     elif key.endswith('}IndicatorType'):self.types[key]={'kind':'indicatorchoice'}
     else:self.types[key]={'kind':'unsupported'}
     continue
    members=[];unsupported=False
    for e in seq:
     if e.tag==X+'annotation':continue
     if e.tag!=X+'element':
      if e.get('minOccurs','1')!='0':unsupported=True
      continue
     try:
      tag=expand(e.get('ref'),namespace) if e.get('ref') else '{'+namespace+'}'+e.get('name')
      typ=expand(e.get('type'),namespace) if e.get('type') else None
     except (ValueError,TypeError):
      if e.get('minOccurs','1')!='0':unsupported=True
      continue
     members.append({'tag':tag,'type':typ,'min':int(e.get('minOccurs','1')),'max':e.get('maxOccurs','1')})
    self.types[key]={'kind':'sequence','members':members,'unsupported_required':unsupported}
 def info(self,typ):
  if typ and typ.startswith('{'+NS['xs']+'}'):return {'kind':'builtin','base':typ}
  if typ not in self.types:raise ValueError('schema type missing for selected path')
  return self.types[typ]
 def member(self,typ,tag):
  info=self.info(typ)
  if info['kind']!='sequence':raise ValueError('selected context is not an XSD sequence')
  found=[m for m in info['members'] if m['tag']==tag]
  if len(found)!=1:raise ValueError('target element absent or ambiguous in selected profile XSD')
  if found[0]['type'] is None:raise ValueError('target element has anonymous XSD type')
  return found[0]
 def assign(self,node,typ,result):
  result[id(node)]=typ
  try:info=self.info(typ)
  except ValueError:return
  if info['kind']!='sequence':return
  for child in node:
   try:m=self.member(typ,child.tag)
   except ValueError:continue
   self.assign(child,m['type'],result)
 def insert(self,parent,parent_type,tag):
  info=self.info(parent_type)
  if info['kind']!='sequence' or info.get('unsupported_required'):raise ValueError('unsupported required XSD structure')
  member=self.member(parent_type,tag);order={m['tag']:i for i,m in enumerate(info['members'])}
  if any(c.tag not in order for c in parent):raise ValueError('existing sibling not represented in XSD sequence')
  if member['max']=='1' and parent.find(tag) is not None:raise ValueError('maximum XSD occurrence already occupied')
  node=ET.Element(tag);rank=order[tag];index=next((i for i,c in enumerate(list(parent)) if order[c.tag]>rank),len(parent));parent.insert(index,node);return node,member['type']
 def fill(self,node,typ,stack=()):
  if len(stack)>9 or typ in stack:raise ValueError('recursive XSD required-content structure')
  info=self.info(typ);kind=info['kind'];local=node.tag.rsplit('}',1)[-1]
  if kind in ('simple','builtin'):
   base=info.get('base','').lower()
   if 'boolean' in base:node.text='false'
   elif any(x in base for x in ('decimal','integer','double','float')):node.text='0'
   elif 'date' in base:node.text='2026-01-01'
   else:node.text='SYNTHETIC'
   for attr in info.get('required_attrs',[]):node.set(attr,{'format':'102','currencyID':'EUR','unitCode':'C62'}.get(attr,'SYNTHETIC'))
  elif kind=='datechoice':
   child=ET.SubElement(node,'{'+NS['udt']+'}DateTimeString',{'format':'102'});child.text='20260101'
  elif kind=='datechoice_plain':
   child=ET.SubElement(node,'{'+NS['udt']+'}DateString',{'format':'102'});child.text='20260101'
  elif kind=='indicatorchoice':ET.SubElement(node,'{'+NS['udt']+'}Indicator').text='false'
  elif kind=='sequence':
   if info.get('unsupported_required'):raise ValueError('required choice not supported')
   for m in info['members']:
    for _ in range(m['min']):
     child,child_type=self.insert(node,typ,m['tag']);self.fill(child,child_type,stack+(typ,))
  else:raise ValueError('XSD content type requires manual construction')
 def complete(self,node,typ,stack=()):
  if len(stack)>9 or typ in stack:raise ValueError('recursive XSD completion')
  info=self.info(typ)
  if info['kind']!='sequence':return
  if info.get('unsupported_required'):raise ValueError('required choice not supported')
  for m in info['members']:
   existing=node.findall(m['tag'])
   for _ in range(max(0,m['min']-len(existing))):
    child,child_type=self.insert(node,typ,m['tag']);self.fill(child,child_type,stack+(typ,))
  for child in node:
   try:m=self.member(typ,child.tag)
   except ValueError:continue
   self.complete(child,m['type'],stack+(typ,))
 def route(self,context):
  if context in self.routes:return self.routes[context]
  root_tag='{'+NS['rsm']+'}CrossIndustryInvoice';root_type=self.roots[root_tag];queue=collections.deque([(root_type,(),(root_type,))]);solutions=[];shortest=None
  while queue:
   typ,path,visited=queue.popleft()
   if shortest is not None and len(path)>shortest:break
   if len(path)>11:continue
   if len(path)>=len(context) and path[-len(context):]==context:
    shortest=len(path);solutions.append(path)
    if len(solutions)>1:break
    continue
   try:info=self.info(typ)
   except ValueError:continue
   if info['kind']!='sequence' or info.get('unsupported_required'):continue
   for m in info['members']:
    if not m['type'] or m['type'] in visited:continue
    queue.append((m['type'],path+(m['tag'],),visited+(m['type'],)))
  if len(solutions)!=1:raise ValueError('context has no unique shortest XSD route')
  self.routes[context]=solutions[0];return solutions[0]
 def ensure(self,root,steps):
  typ=self.roots[root.tag];node=root
  for tag in steps:
   member=self.member(typ,tag);existing=node.findall(tag)
   if existing:node=existing[0];typ=member['type']
   else:node,typ=self.insert(node,typ,tag)
  self.complete(root,self.roots[root.tag]);return node
 def locate(self,root,steps,descendant):
  if descendant:
   matches=root.findall('.//'+('/'.join(steps)))
  else:
   rest=steps[1:] if steps and steps[0]==root.tag else steps
   matches=[root] if not rest else root.findall('./'+('/'.join(rest)))
  return matches
 def type_for(self,root,node):
  result={};self.assign(root,self.roots[root.tag],result)
  if id(node) not in result:raise ValueError('context type cannot be mapped in selected XSD')
  return result[id(node)]

q=r'(?:ram|rsm|udt):[\w.-]+';ctx_re=re.compile(r'^(/|//)?('+q+r'(?:/'+q+r')*)$');pred_re=re.compile(r'^not\(('+q+r'(?:/'+q+r')*)\)$')
def source_rules(data):
 rows=[]
 for rule in ET.fromstring(data).iter(S+'rule'):
  for node in rule.findall(S+'assert'):
   rid=node.get('id')
   if rid:rows.append({'id':rid,'context':rule.get('context',''),'test':node.get('test',''),'severity':node.get('flag') or node.get('role') or 'fatal'})
 return rows

def schema_for(profile):
 if profile.startswith('zugferd-'):
  label=profile.removeprefix('zugferd-');inventory=json.loads(Path(f'docs/validation/inventories/zugferd-{label}-2.5.2.json').read_text());assets=[]
  for a in inventory['assets']:
   if not a['path'].endswith('.xsd'):continue
   data=(Path('var/upstream/zugferd/original-package')/a['path']).read_bytes()
   if sha(data)!=a['sha256']:raise ValueError('FeRD XSD hash mismatch')
   assets.append((a['path'],data))
  return Model(assets)
 package=Path('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip');assets=[]
 with zipfile.ZipFile(package) as z:
  for n in z.namelist():
   if n.startswith('resources/cii/16b/xsd/') and n.endswith('.xsd'):assets.append((n,z.read(n)))
 return Model(assets)

def source_for(profile):
 if profile.startswith('zugferd-'):
  labels={'basic-wl':(1,'BASICWL','BASIC-WL'),'basic':(2,'BASIC','BASIC'),'comfort':(3,'EN16931','EN16931'),'extended':(4,'EXTENDED','EXTENDED')};i,folder,label=labels[profile.removeprefix('zugferd-')];name=f'Schema/{i}_Factur-X_1.09.2_{folder}/FACTUR-X_{label}.sch'
  with zipfile.ZipFile('var/ZUGFeRD_2.5.2_DE.zip') as z:return name,z.read(name)
 version='1.3.16' if profile.startswith('xrechnung-') else '1.3.17';name='schematron/preprocessed/EN16931-CII-validation-preprocessed.sch'
 with zipfile.ZipFile(f'var/upstream/cen/en16931-cii-{version}.zip') as z:return name,z.read(name)

def remaining_sr(seed,rid):
 """Hand-built CII-SR contexts; malformed alternatives may be stopped by XSD."""
 R='{'+NS['ram']+'}';U='{'+NS['udt']+'}';Q='{'+NS['qdt']+'}';S='{'+NS['rsm']+'}'
 positive=copy.deepcopy(seed);trans=positive.find(S+'SupplyChainTradeTransaction');agreement=trans.find(R+'ApplicableHeaderTradeAgreement');settle=trans.find(R+'ApplicableHeaderTradeSettlement');delivery=trans.find(R+'ApplicableHeaderTradeDelivery');line=trans.find(R+'IncludedSupplyChainTradeLineItem');line_doc=line.find(R+'AssociatedDocumentLineDocument') if line is not None else None;product=line.find(R+'SpecifiedTradeProduct') if line is not None else None;line_ag=line.find(R+'SpecifiedLineTradeAgreement') if line is not None else None;line_set=line.find(R+'SpecifiedLineTradeSettlement') if line is not None else None
 def add(parent,name,text=None):
  if parent is None:raise ValueError('required business context is absent from profile seed')
  x=ET.SubElement(parent,R+name)
  if text is not None:x.text=text
  return x
 def date(parent,name):
  x=add(parent,name);ET.SubElement(x,U+'DateTimeString',{'format':'102'}).text='20260101';return x
 def reference(parent,code):
  x=add(parent,'AdditionalReferencedDocument');add(x,'IssuerAssignedID','SYNTHETIC');add(x,'TypeCode',code);return x
 def adjustment(parent):
  x=add(parent,'SpecifiedTradeAllowanceCharge');ind=add(x,'ChargeIndicator');ET.SubElement(ind,U+'Indicator').text='false';add(x,'ActualAmount','0.00');return x
 def payment():
  x=add(settle,'SpecifiedTradeSettlementPaymentMeans');add(x,'TypeCode','30');account=add(x,'PayeePartyCreditorFinancialAccount');add(account,'IBANID','DE89370400440532013000');return x
 def posneg():return positive,copy.deepcopy(positive)
 if rid in ('CII-SR-015','CII-SR-322','CII-SR-400'):
  if rid.endswith('015'):holder=positive.find(S+'ExchangedDocument/'+R+'IssueDateTime')
  elif rid.endswith('322'):
   event=add(delivery,'ActualDeliverySupplyChainEvent');holder=date(event,'OccurrenceDateTime')
  else:
   terms=settle.find(R+'SpecifiedTradePaymentTerms')
   if terms is None:terms=add(settle,'SpecifiedTradePaymentTerms')
   holder=date(terms,'DueDateDateTime')
  p,n=posneg();path={ 'CII-SR-015':'.//'+S+'ExchangedDocument/'+R+'IssueDateTime', 'CII-SR-322':'.//'+R+'ActualDeliverySupplyChainEvent/'+R+'OccurrenceDateTime', 'CII-SR-400':'.//'+R+'SpecifiedTradePaymentTerms/'+R+'DueDateDateTime'}[rid];h=n.find(path);existing=h.find(U+'DateTimeString');h.remove(existing);ET.SubElement(h,U+'DateTime').text='2026-01-01T00:00:00';return p,n
 if rid in ('CII-SR-04','CII-SR-05'):
  parameter=positive.find(S+'ExchangedDocumentContext/'+R+'GuidelineSpecifiedDocumentContextParameter');p,n=posneg();add(n.find(S+'ExchangedDocumentContext/'+R+'GuidelineSpecifiedDocumentContextParameter'),'Value' if rid.endswith('04') else 'SpecifiedDocumentVersion','SYNTHETIC');return p,n
 if rid in ('CII-SR-035','CII-SR-221','CII-SR-438'):
  p,n=posneg();parent=n if rid.endswith('438') else n.find('.//'+R+'AssociatedDocumentLineDocument');add(parent,{'CII-SR-035':'DescriptionCode','CII-SR-221':'IncludedSubordinateTradeLineItem','CII-SR-438':'ValuationBreakdownStatement'}[rid],'SYNTHETIC');return p,n
 if rid in ('CII-SR-036','CII-SR-037','CII-SR-038'):
  if line is None:raise ValueError('line group absent from selected profile seed')
  p,n=posneg();add(n.find('.//'+R+'IncludedSupplyChainTradeLineItem'),{'CII-SR-036':'ParentLineID','CII-SR-037':'LineStatusCode','CII-SR-038':'LineStatusReasonCode'}[rid],'SYNTHETIC');return p,n
 if rid in ('CII-SR-065','CII-SR-066'):
  p,n=posneg();node=add(n.find('.//'+R+'SpecifiedTradeProduct'),'FormattedCancellationAnnouncedLaunchDateTime' if rid.endswith('065') else 'FormattedLatestProductDataChangeDateTime');ET.SubElement(node,Q+'DateTimeString',{'format':'102'}).text='20260101';return p,n
 if rid=='CII-SR-046':
  node=add(product,'GlobalID','SYNTHETIC');node.set('schemeID','0160');p,n=posneg();n.find('.//'+R+'SpecifiedTradeProduct/'+R+'GlobalID').attrib.pop('schemeID');return p,n
 if rid=='CII-SR-090':
  country=add(product,'OriginTradeCountry');add(country,'ID','DE');p,n=posneg();x=n.find('.//'+R+'SpecifiedTradeProduct/'+R+'OriginTradeCountry');x.remove(x.find(R+'ID'));return p,n
 if rid=='CII-SR-119':
  gross=add(line_ag,'GrossPriceProductTradePrice');adj=add(gross,'AppliedTradeAllowanceCharge');ind=add(adj,'ChargeIndicator');ET.SubElement(ind,U+'Indicator').text='false';add(adj,'ActualAmount','0.00');p,n=posneg();n.find('.//'+R+'GrossPriceProductTradePrice/'+R+'AppliedTradeAllowanceCharge/'+R+'ChargeIndicator/'+U+'Indicator').text='true';return p,n
 if rid in ('CII-SR-183','CII-SR-186'):
  x=adjustment(line_set)
  if rid.endswith('186'):add(x,'CalculationPercent','1')
  p,n=posneg();a=n.find('.//'+R+'SpecifiedLineTradeSettlement/'+R+'SpecifiedTradeAllowanceCharge')
  if rid.endswith('183'):
   ind=a.find(R+'ChargeIndicator');ind.remove(ind.find(U+'Indicator'));ET.SubElement(ind,U+'IndicatorString').text='false'
  else:a.find(R+'CalculationPercent').set('format','SYNTHETIC')
  return p,n
 if rid in ('CII-SR-449','CII-SR-450','CII-SR-451'):
  if rid.endswith('449'):party=add(delivery,'ShipToTradeParty');path='.//'+R+'ShipToTradeParty'
  elif rid.endswith('450'):party=agreement.find(R+'BuyerTradeParty');path='.//'+R+'BuyerTradeParty'
  else:party=add(settle,'PayeeTradeParty');path='.//'+R+'PayeeTradeParty'
  add(party,'ID','LOCAL');p,n=posneg();x=add(n.find(path),'GlobalID','GLOBAL');x.set('schemeID','0088');return p,n
 if rid in ('CII-SR-457','CII-SR-458','CII-SR-474'):
  parent=line_set if rid.endswith('474') else agreement;code='50' if rid.endswith('457') else '130';reference(parent,code);p,n=posneg();parent=n.find('.//'+(R+'SpecifiedLineTradeSettlement' if rid.endswith('474') else R+'ApplicableHeaderTradeAgreement'));reference(parent,code);return p,n
 if rid in ('CII-SR-465','CII-SR-466'):
  party=agreement.find(R+('SellerTradeParty' if rid.endswith('465') else 'BuyerTradeParty'));contact=add(party,'DefinedTradeContact');add(contact,'PersonName','Example');p,n=posneg();party=n.find('.//'+R+('SellerTradeParty' if rid.endswith('465') else 'BuyerTradeParty'));add(party.find(R+'DefinedTradeContact'),'DepartmentName','Accounts');return p,n
 if rid=='CII-SR-463':
  adjustment(settle);p,n=posneg();x=n.find('.//'+R+'SpecifiedTradeAllowanceCharge');x.remove(x.find(R+'ChargeIndicator'));return p,n
 if rid in ('CII-SR-467','CII-SR-468','CII-SR-470','CII-SR-495','CII-SR-496'):
  first=payment()
  if rid.endswith('468'):add(first,'Information','Reference A')
  if rid in ('CII-SR-495','CII-SR-496'):
   card=add(first,'ApplicableTradeSettlementFinancialCard') if rid.endswith('495') else add(first,'PayerPartyDebtorFinancialAccount');add(card,'ID' if rid.endswith('495') else 'IBANID','SYNTHETIC')
  p,n=posneg();parent=n.find('.//'+R+'ApplicableHeaderTradeSettlement');first=parent.find(R+'SpecifiedTradeSettlementPaymentMeans')
  if rid.endswith('470'):first.remove(first.find(R+'PayeePartyCreditorFinancialAccount'))
  else:
   second=copy.deepcopy(first);parent.append(second)
   if rid.endswith('467'):second.find(R+'TypeCode').text='58'
   if rid.endswith('468'):second.find(R+'Information').text='Reference B'
  return p,n
 if rid=='CII-SR-469':
  add(settle,'PaymentReference','A');p,n=posneg();add(n.find('.//'+R+'ApplicableHeaderTradeSettlement'),'PaymentReference','B');return p,n
 if rid in ('CII-SR-475','CII-SR-476'):
  ref=reference(agreement,'916');name='Name' if rid.endswith('475') else 'AttachmentBinaryObject';one=add(ref,name,'Example' if rid.endswith('475') else 'U3ludGhldGlj')
  if rid.endswith('476'):one.set('mimeCode','application/pdf');one.set('filename','example.pdf')
  p,n=posneg();ref=n.find('.//'+R+'AdditionalReferencedDocument');ref.append(copy.deepcopy(ref.find(R+name)));return p,n
 if rid in ('CII-SR-461','CII-SR-462'):
  tax=settle.find(R+'ApplicableTradeTax')
  if rid.endswith('461'):
   point=add(tax,'TaxPointDate');ET.SubElement(point,U+'DateString',{'format':'102'}).text='20260101'
  else:
   add(tax,'DueDateTypeCode','5');settle.append(copy.deepcopy(tax))
  p,n=posneg();s=n.find('.//'+R+'ApplicableHeaderTradeSettlement')
  if rid.endswith('461'):s.append(copy.deepcopy(s.find(R+'ApplicableTradeTax')))
  else:s.findall(R+'ApplicableTradeTax')[-1].find(R+'DueDateTypeCode').text='29'
  return p,n
 if rid=='CII-SR-375':
  means=payment();card=add(means,'ApplicableTradeSettlementFinancialCard');add(card,'ID','4111111111111111');p,n=posneg();card=n.find('.//'+R+'ApplicableTradeSettlementFinancialCard');date(card,'ExpiryDate');return p,n
 raise ValueError('no targeted construction for '+rid)

def remaining_sr_count(seed,row):
 """Use the source predicate itself to choose the cardinality target."""
 m=re.fullmatch(r'\s*count\(ram:([\w.-]+)\)\s*<=\s*1\s*',row['test'])
 if not m or row['id'] not in ('CII-SR-471','CII-SR-472','CII-SR-473'):raise ValueError('no supported residual cardinality predicate')
 R='{'+NS['ram']+'}';U='{'+NS['udt']+'}';S='{'+NS['rsm']+'}'
 p=copy.deepcopy(seed);settle=p.find(S+'SupplyChainTradeTransaction/'+R+'ApplicableHeaderTradeSettlement');adjustment=ET.SubElement(settle,R+'SpecifiedTradeAllowanceCharge');indicator=ET.SubElement(adjustment,R+'ChargeIndicator');ET.SubElement(indicator,U+'Indicator').text='false';name=m.group(1)
 if name=='CategoryTradeTax':
  node=ET.SubElement(adjustment,R+name);ET.SubElement(node,R+'TypeCode').text='VAT';ET.SubElement(node,R+'CategoryCode').text='S'
 else:node=ET.SubElement(adjustment,R+name);node.text='0.00'
 n=copy.deepcopy(p);target=n.find('.//'+R+'SpecifiedTradeAllowanceCharge');target.append(copy.deepcopy(target.find(R+name)));return p,n

def main():
 scenarios=[{'folder':'en16931-cii','profile':'en16931-cii','identity':'urn:cen.eu:en16931:2017'}]
 for name,identity in [('basic-wl','urn:factur-x.eu:1p0:basicwl'),('basic','urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic'),('comfort','urn:cen.eu:en16931:2017'),('extended','urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended')]:scenarios.append({'folder':'zugferd-'+name,'profile':'zugferd-'+name,'identity':identity})
 for s in json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']:
  if s['syntax']!='cii':continue
  folder=re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-');scenarios.append({'folder':folder,'profile':'xrechnung-cii','identity':s['document_identifiers'][0],'overrides':{x['rule_id']:x['level'] for x in s['severity_overrides']}})
 xml_dir=Path('tests/Conformance/generated/cii-shared-rule-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True);results=[];models={}
 for scenario in scenarios:
  profile=scenario['profile'];folder=scenario['folder'];model=models.setdefault(profile,schema_for(profile));source_path,data=source_for(profile);grouped=collections.defaultdict(list)
  for row in source_rules(data):grouped[row['id']].append(row)
  if profile=='en16931-cii':seed_path=Path('tests/fixtures/en16931-cii/reference-candidate.xml')
  elif profile=='xrechnung-cii':seed_path=Path('tests/Conformance/generated/xrechnung-cii/baseline.xml')
  else:seed_path=Path('tests/Conformance/generated')/profile/'positive.xml'
  seed=ET.fromstring(seed_path.read_bytes());identity=seed.find('./{'+NS['rsm']+'}ExchangedDocumentContext/{'+NS['ram']+'}GuidelineSpecifiedDocumentContextParameter/{'+NS['ram']+'}ID');identity.text=scenario['identity'];results_rules=[]
  for rid,options in sorted(grouped.items()):
   if rid=='CII-SR-464' and all(re.sub(r'\s+','',x['test'])=='(ram:PayeeSpecifiedCreditorFinancialInstitutionorram:PayerSpecifiedDebtorFinancialInstitution)or(not(ram:PayeeSpecifiedCreditorFinancialInstitution)andnot(ram:PayerSpecifiedDebtorFinancialInstitution))' for x in options):
    results_rules.append({'id':rid,'status':'negative_unreachable','source_path':source_path,'source_sha256':sha(data),'context_sha256':sha(options[0]['context'].encode()),'predicate_sha256':sha(options[0]['test'].encode()),'reason':'The pinned predicate covers both the presence and absence of either financial institution; it cannot fail.'});continue
   selected=None;reasons=[]
   for row in options:
    text=row['context'].strip();cm=ctx_re.fullmatch(text);wild=re.fullmatch(r"//ram:\*\[ends-with\(name\(\),\s*'([^']+)'\)\]",text);pm=pred_re.fullmatch(row['test'].strip())
    if not (cm or wild) or not pm:reasons.append('context or absence predicate requires unsupported XPath semantics');continue
    context=tuple(expand(s) for s in cm.group(2).split('/')) if cm else ();target=tuple(expand(s) for s in pm.group(1).split('/'));descendant=bool(cm and cm.group(1)=='//')
    def locate(document):
     if not wild:return model.locate(document,context,descendant)
     suffix=wild.group(1);return [n for n in document.iter() if n.tag.startswith('{'+NS['ram']+'}') and n.tag.rsplit('}',1)[-1].endswith(suffix)]
    try:
     positive=copy.deepcopy(seed);matches=locate(positive)
     if not matches:
      if wild:
       name={'ReferencedDocument':'InvoiceReferencedDocument','TradeTax':'ApplicableTradeTax'}.get(wild.group(1))
       if not name:raise ValueError('wildcard context has no supported synthetic anchor')
       if wild.group(1)=='ReferencedDocument':
        route=('{'+NS['rsm']+'}SupplyChainTradeTransaction','{'+NS['ram']+'}ApplicableHeaderTradeSettlement','{'+NS['ram']+'}InvoiceReferencedDocument')
       else:route=model.route(('{'+NS['ram']+'}'+name,))
      else:route=model.route(context) if descendant else (context[1:] if context and context[0]==positive.tag else context)
      model.ensure(positive,route);matches=locate(positive)
     if not matches:raise ValueError('context could not be activated in synthetic seed')
     if wild and wild.group(1)=='ReferencedDocument':
      # The generic wildcard is shadowed on header AdditionalReferencedDocument
      # by a higher-priority template. An invoice reference is not shadowed.
      for ref in matches:
       if ref.tag.endswith('}InvoiceReferencedDocument') and ref.find('{'+NS['ram']+'}IssuerAssignedID') is None:
        ref_type=model.type_for(positive,ref);child,_=model.insert(ref,ref_type,'{'+NS['ram']+'}IssuerAssignedID');child.text='REFERENCE-1'
     if any(n.findall('./'+'/'.join(target)) for n in matches):raise ValueError('prohibited target already occurs in a positive context')
     active=matches[0];active_type=model.type_for(positive,active);negative=copy.deepcopy(positive);negative_matches=locate(negative);node=negative_matches[0];typ=active_type
     for tag in target:
      member=model.member(typ,tag);existing=node.findall(tag)
      if existing:node=existing[0];typ=member['type']
      else:node,typ=model.insert(node,typ,tag)
     model.fill(node,typ);model.complete(negative,model.roots[negative.tag])
     p=ET.tostring(positive,encoding='utf-8',xml_declaration=True);n=ET.tostring(negative,encoding='utf-8',xml_declaration=True)
     selected=(row,p,n);break
    except (ValueError,KeyError,AttributeError,TypeError) as error:reasons.append(str(error))
   stage='schematron'
   if selected is None and rid.startswith('CII-SR-'):
    try:
     positive,negative=remaining_sr_count(seed,options[0]) if rid in ('CII-SR-471','CII-SR-472','CII-SR-473') else remaining_sr(seed,rid);selected=(options[0],ET.tostring(positive,encoding='utf-8',xml_declaration=True),ET.tostring(negative,encoding='utf-8',xml_declaration=True));stage='rule-or-schema'
    except (ValueError,KeyError,AttributeError,TypeError) as error:reasons.append(str(error))
   if selected is None:results_rules.append({'id':rid,'status':'not_materialized','reasons':sorted(set(reasons))});continue
   if rid=='CII-SR-325' and profile in ('en16931-cii','xrechnung-cii'):stage='xsd'
   row,p,n=selected;ph=sha(p);nh=sha(n);(xml_dir/(ph+'.xml')).write_bytes(p);(xml_dir/(nh+'.xml')).write_bytes(n);severity=scenario.get('overrides',{}).get(rid,'warning' if row['severity']=='warning' else 'error').replace('fatal','error')
   results_rules.append({'id':rid,'status':'pair_materialized_unverified','source_path':source_path,'source_sha256':sha(data),'context_sha256':sha(row['context'].encode()),'predicate_sha256':sha(row['test'].encode()),'positive':{'path':str(xml_dir/(ph+'.xml')),'sha256':ph,'expected_stage':'schematron'},'negative':{'path':str(xml_dir/(nh+'.xml')),'sha256':nh,'severity':severity,'expected_stage':stage},'qualification':'Synthetic full-document candidate; rule-or-schema negatives may be rejected before Schematron. Schema validity, interactions and outcomes require #81 replay.'})
  results.append({'profile':folder,'inventory_profile':profile,'document_identifier':scenario['identity'],'schema_assets':model.asset_hashes,'rules':results_rules})
 # KoSIT ships a distinct, SHA-pinned CII-SR-282 predicate.
 import importlib.util
 spec=importlib.util.spec_from_file_location('kosit_cii_sr282',Path('scripts/materialize-kosit-cii-sr282.py'));binding=importlib.util.module_from_spec(spec);spec.loader.exec_module(binding)
 corpus=binding.apply({'schema_version':1,'profiles':results})
 Path('docs/validation/inventories/cii-structural-static-candidates.json').write_text(json.dumps(corpus,indent=2)+'\n')

if __name__=='__main__':main()
