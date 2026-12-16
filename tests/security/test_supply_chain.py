import base64, importlib.util, json, subprocess, sys, tempfile, unittest, zipfile
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
def load(name):
 spec=importlib.util.spec_from_file_location('sbom',ROOT/'scripts'/name); module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module);return module
class SupplyChain(unittest.TestCase):
 def test_sbom_resolves_packages_and_dependency_edges(self):
  module=load('build-dependency-sbom.py')
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   root=Path(td);digest=base64.b64encode(b'a'*64).decode()
   data={'libraries':{'One/1.0':{'type':'package','sha512':digest},'Two/2.0':{'type':'package','sha512':digest}},'targets':{'net10.0':{'One/1.0':{'dependencies':{'Two':'2.0'}},'Two/2.0':{}}}}
   for name in module.PROJECTS:
    path=root/'src'/name/'obj';path.mkdir(parents=True);(path/'project.assets.json').write_text(json.dumps(data))
   output=module.build(root)
   self.assertEqual(len(output['components']),2)
   self.assertIn({'ref':'pkg:nuget/One@1.0','dependsOn':['pkg:nuget/Two@2.0']},output['dependencies'])
   self.assertEqual(output,module.build(root))
 def test_edifact_release_package_is_version_scoped(self):
  module=load('publish-nuget-idempotent.py')
  self.assertNotIn('EInvoice.Edifact',module.package_ids('0.5.0'))
  self.assertIn('EInvoice.Edifact',module.package_ids('0.6.0-rc.1'))
  self.assertEqual(len(module.package_ids('1.0.0')),17)
  self.assertEqual(set(module.package_ids('1.1.0-rc.1'))-set(module.package_ids('1.0.0')),{'EInvoice.Countries.Poland','EInvoice.KSeF','EInvoice.Countries.Norway','EInvoice.Countries.Denmark','EInvoice.Countries.Belgium','EInvoice.Countries.Netherlands','EInvoice.Countries.Switzerland','EInvoice.Countries.Austria','EInvoice.FACe','EInvoice.Countries.Spain','EInvoice.ANAF','EInvoice.Countries.Romania','EInvoice.SdI','EInvoice.Countries.Italy','EInvoice.NAV','EInvoice.Countries.Hungary'})
  self.assertEqual(set(module.package_ids('1.2.0'))-set(module.package_ids('1.1.0')), {'EInvoice.KoSIT', 'EInvoice.Repair'})
  policy = json.loads((ROOT/'resources/compatibility/packages.json').read_text())
  self.assertCountEqual(module.package_ids('1.2.0'), [*policy['packages'], *policy['additions']])
 def test_release_artifacts_require_version_specific_edifact_package(self):
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   folder=Path(td);script=ROOT/'scripts'/'verify-release-artifacts.py'
   ids=['EInvoice.Validation','Peppol.Core','Peppol.Discovery','Peppol.Client','EInvoice.Validator.SDK']
   for name in ('SHA256SUMS','dependency-license-inventory.json','dependency-sbom.cdx.json','vulnerabilities.json','validation-worker-linux-x64.tar.gz','einvoice-cli.tar.gz'):
    (folder/name).write_bytes(b'')
   def write_package(name,version):
    with zipfile.ZipFile(folder/f'{name}.{version}.nupkg','w') as archive:
     archive.writestr(f'{name}.nuspec',f'<package><metadata><id>{name}</id><version>{version}</version></metadata></package>')
    (folder/f'{name}.{version}.snupkg').write_bytes(b'')
   for name in ids:write_package(name,'0.6.0')
   command=[sys.executable,str(script),str(folder),'0.6.0']
   self.assertNotEqual(subprocess.run(command,capture_output=True).returncode,0)
   write_package('EInvoice.Edifact','0.6.0')
   for name in ('EInvoice.Core','EInvoice.Pdf','EInvoice.Countries.France','EInvoice.Countries.France.Pdf', 'EInvoice.Validation.Abstractions', 'EInvoice.Validation.Engine', 'EInvoice.Schematron', 'EInvoice.Formats.Xml', 'EInvoice.Erp', 'EInvoice.Profiles', 'EInvoice.Testing'):
    write_package(name,'0.6.0')
   self.assertEqual(subprocess.run(command,capture_output=True).returncode,0)
 def test_advisories_and_malformed_report_are_rejected(self):
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   path=Path(td)/'report.json';script=ROOT/'scripts'/'check-vulnerability-report.py'
   report={'version':1,'parameters':'--vulnerable --include-transitive','sources':['https://api.nuget.org/v3/index.json'],'projects':[{'path':'x'}]}
   def run():
    path.write_text(json.dumps(report));return subprocess.run([sys.executable,str(script),str(path)],capture_output=True).returncode
   self.assertEqual(run(),0)
   report['projects'][0]['frameworks']=[{'topLevelPackages':[{'id':'Bad','vulnerabilities':[{'severity':'High'}]}]}]
   self.assertNotEqual(run(),0)
   del report['sources'];self.assertNotEqual(run(),0)
 def test_action_pin_gate_rejects_mutable_refs(self):
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   root=Path(td);wf=root/'.github'/'workflows';wf.mkdir(parents=True)
   file=wf/'test.yml';script=ROOT/'scripts'/'check-action-pins.py'
   def run(): return subprocess.run([sys.executable,str(script),str(root)],capture_output=True).returncode
   file.write_text('steps:\n  - uses: actions/checkout@v4\n');self.assertNotEqual(run(),0)
   file.write_text('steps:\n  - uses: actions/checkout@'+'a'*40+' # v4\n  - uses: ./.github/actions/local\n');self.assertEqual(run(),0)
 def test_rebuild_comparison_rejects_modified_package(self):
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   one=Path(td)/'one';two=Path(td)/'two';one.mkdir();two.mkdir()
   policy = json.loads((ROOT/'resources/compatibility/packages.json').read_text())
   for folder in (one,two):
    for i in range(len(policy['packages']) + len(policy['additions'])):
     with zipfile.ZipFile(folder/(str(i)+'.nupkg'),'w') as archive: archive.writestr('lib/item.dll',str(i))
   command=[sys.executable,str(ROOT/'scripts'/'check-reproducible-packages.py'),str(one),str(two)]
   self.assertEqual(subprocess.run(command,capture_output=True).returncode,0)
   with zipfile.ZipFile(two/'0.nupkg','w') as archive: archive.writestr('lib/item.dll','tampered')
   self.assertNotEqual(subprocess.run(command,capture_output=True).returncode,0)
 def test_conformance_identity_and_unverified_claims(self):
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   path=Path(td)/'matrix.json';script=ROOT/'scripts'/'verify-conformance-matrix.py'
   profiles=[{'standard':s,'rules':[{'status':'unresolved','fixtures':[{'verified':False}]}]} for s in (['en16931']*3+['xrechnung']*8+['zugferd']*5+['peppol']*2)]
   doc={'schema_version':1,'ci_run':'123','commit':'abc','profiles':profiles,'status_counts':{'verified':0,'replay_matched':0,'unsupported':0,'unresolved':18,'unreachable':0,'not_applicable':0}}
   def run(commit='abc'):
    path.write_text(json.dumps(doc));return subprocess.run([sys.executable,str(script),str(path),'123',commit],capture_output=True).returncode
   self.assertEqual(run(),0);self.assertNotEqual(run('wrong'),0)
   doc['profiles'][0]['rules'][0]['fixtures'][0]['verified']=True
   self.assertNotEqual(run(),0)
if __name__=='__main__': unittest.main()
