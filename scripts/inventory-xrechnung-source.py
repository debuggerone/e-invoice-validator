#!/usr/bin/env python3
"""Capture XRechnung release metadata without running its rules."""
from inventory_metadata import publish, load, compact
import hashlib,json,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
p=Path('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip')
out=Path('docs/validation/inventories'); out.mkdir(parents=True,exist_ok=True)
sha=lambda b:hashlib.sha256(b).hexdigest()
svrl='{http://purl.oclc.org/dsdl/svrl}'
xsl='{http://www.w3.org/1999/XSL/Transform}'
with zipfile.ZipFile(p) as z:
  scenario_ns='{http://www.xoev.de/de/validator/framework/1/scenarios}'
  scenario_tree=ET.fromstring(z.read('scenarios.xml'))
  for syntax,profiles in [('ubl',[('xrechnung-ubl-invoice',30),('xrechnung-ubl-creditnote',31)]),('cii',[('xrechnung-cii',32)])]:
    paths=[f'resources/{syntax}/{"2.1" if syntax=="ubl" else "16b"}/xsl/EN16931-{syntax.upper()}-validation.xsl',f'resources/xrechnung/3.0.2/xsl/XRechnung-{syntax.upper()}-validation.xsl']
    rules=[]
    for path in paths:
      data=z.read(path); tree=ET.fromstring(data)
      def visit(node,context=None):
        if node.tag==xsl+'template': context=node.get('match')
        if node.tag in (svrl+'failed-assert',svrl+'successful-report'):
          rules.append({'id':node.get('id'),'severity':node.get('flag'),'kind':node.tag[len(svrl):],'template_match':context,'asset':path,'asset_sha256':sha(data),'witness_status':'not established'})
        for child in node: visit(child,context)
      visit(tree)
    assets=[{'path':n,'sha256':sha(z.read(n))} for n in z.namelist() if not n.endswith('/') and (n.startswith(f'resources/{syntax}/') and (n.endswith('.xsd') or n.endswith('.xsl')) or n in paths or n=='scenarios.xml')]
    for profile,issue in profiles:
      scenario_name={'xrechnung-ubl-invoice':'EN16931 XRechnung (UBL Invoice)','xrechnung-ubl-creditnote':'EN16931 XRechnung (UBL CreditNote)','xrechnung-cii':'EN16931 XRechnung (CII)'}[profile]
      scenario=next(x for x in scenario_tree.findall(scenario_ns+'scenario') if x.findtext(scenario_ns+'name')==scenario_name)
      scenario_metadata={'name':scenario_name,'match':scenario.findtext(scenario_ns+'match').strip(),'schema':[n.text for n in scenario.findall('.//'+scenario_ns+'validateWithXmlSchema/'+scenario_ns+'resource/'+scenario_ns+'location')],'schematron':[n.text for n in scenario.findall('.//'+scenario_ns+'validateWithSchematron/'+scenario_ns+'resource/'+scenario_ns+'location')],'report_level_overrides':[{'rule_id':n.text,'level':n.get('level')} for n in scenario.findall('.//'+scenario_ns+'customLevel')]}
      doc={'scenario':scenario_metadata,'schema_version':1,'issue':issue,'profile':profile,'version':'v2026-08-31','source_url':'https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/download/v2026-08-31/xrechnung-3.0.2-validator-configuration-2026-08-31.zip','source_archive_sha256':sha(p.read_bytes()),'selection':'All literal SVRL assertion/report nodes from the syntax-specific EN16931 and XRechnung XSLT are candidates; scenario activation, profile applicability, dynamic IDs and code-list parity require reconciliation. No coverage is asserted.','assets':assets,'assertions':rules}
      publish(out / f'{profile}-2026-08-31.json',doc)
