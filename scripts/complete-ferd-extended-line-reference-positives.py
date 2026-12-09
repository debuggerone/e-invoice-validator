#!/usr/bin/env python3
"""Complete EXTENDED line-reference positive contexts from CI run 48259993065."""
import hashlib,json
from pathlib import Path
from xml.etree import ElementTree as ET

root=Path('tests/Conformance/generated/zugferd-extended')
ram='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
rules={'FX-SCH-A-'+n for n in ('001019','001020','001021','001022','001023')}
for manifest_path in (root/'rule-structure/manifest.json',root/'codelist-static/manifest.json'):
    data=json.loads(manifest_path.read_text());changed=False
    for case in data['cases']:
        if case.get('expectedRule') not in rules or case.get('expectedRuleOutcome')!='success':continue
        path=manifest_path.parent/case['path'];before=path.read_bytes()
        if hashlib.sha256(before).hexdigest()!=case['sha256']:raise ValueError('Candidate hash mismatch: '+str(path))
        doc=ET.fromstring(before)
        for agreement in doc.iter(ram+'SpecifiedLineTradeAgreement'):
            for reference in agreement.findall(ram+'AdditionalReferencedDocument'):
                ident=reference.find(ram+'IssuerAssignedID')
                if ident is None:
                    ident=ET.Element(ram+'IssuerAssignedID');reference.insert(0,ident)
                ident.text='REFERENCE-1'
                code=reference.find(ram+'TypeCode')
                if code is None:
                    code=ET.Element(ram+'TypeCode')
                    after={'Name','AttachmentBinaryObject','ReferenceTypeCode','FormattedIssueDateTime'}
                    index=next((i for i,n in enumerate(reference) if n.tag.split('}')[-1] in after),len(reference))
                    reference.insert(index,code)
                code.text='130'
                for binary in reference.findall(ram+'AttachmentBinaryObject'):
                    binary.set('mimeCode','application/pdf');binary.set('filename','synthetic.pdf')
                    binary.text='U3ludGhldGlj'
        output=ET.tostring(doc,encoding='utf-8',xml_declaration=True)
        if output!=before:
            path.write_bytes(output);case['sha256']=hashlib.sha256(output).hexdigest();changed=True
            case['qualification']='Line reference has identifier, document type, and valid attachment/date context; outcome requires CI replay.'
    if changed:manifest_path.write_text(json.dumps(data,indent=2)+'\n')
