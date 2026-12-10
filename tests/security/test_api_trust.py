import hashlib,json,os,socket,subprocess,tempfile,time,unittest,urllib.request,urllib.error
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]

@unittest.skipIf(os.name=='nt','Worker-wrapper integration runs on Unix')
class ProductionRuleTrust(unittest.TestCase):
 def test_signed_worker_and_fail_closed(self):
  dotnet=os.environ.get('DOTNET_EXECUTABLE')
  if not dotnet: self.skipTest('DOTNET_EXECUTABLE is not configured')
  framework=os.environ.get('EINVOICE_TEST_FRAMEWORK','net10.0')
  configuration=os.environ.get('EINVOICE_TEST_CONFIGURATION','Debug')
  api=Path(os.environ.get('EINVOICE_API_BINARY',str(ROOT/'src/EInvoice.Api/bin'/configuration/framework/'EInvoice.Api.dll')))
  worker=ROOT/'src/EInvoice.Validation.Worker/bin'/configuration/framework/'EInvoice.Validation.Worker.dll'
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   root=Path(td); package=root/'rules';package.mkdir()
   ns='urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100'
   ram='urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100'
   xsd=f'<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="{ns}" elementFormDefault="qualified"><xs:element name="CrossIndustryInvoice"><xs:complexType><xs:sequence><xs:element name="ExchangedDocumentContext"><xs:complexType><xs:sequence><xs:any namespace="{ram}" processContents="skip" maxOccurs="unbounded"/></xs:sequence></xs:complexType></xs:element></xs:sequence></xs:complexType></xs:element></xs:schema>'.encode()
   xsl=b'<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>'
   (package/'schema.xsd').write_bytes(xsd);(package/'rules.xsl').write_bytes(xsl)
   def asset(path,data): return {'path':path,'sha256':hashlib.sha256(data).hexdigest(),'source':'https://example.org/rules','license':'test','distribution':'download'}
   manifest={'schemaVersion':1,'standard':'zugferd','version':'test','artifacts':{'schema':asset('schema.xsd',xsd),'rules':asset('rules.xsl',xsl)},'profiles':{'test':{'syntax':'CrossIndustryInvoice','documentIdentifiers':['test'],'steps':[{'id':'xsd','type':'xsd','artifact':'schema','resultFormat':'schema-diagnostics','onFailure':'stop'},{'id':'rules','type':'xslt','artifact':'rules','resultFormat':'svrl','onFailure':'continue'}]}}}
   manifest_path=package/'manifest.json';manifest_path.write_text(json.dumps(manifest))
   def run(*args): subprocess.run(args,check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
   private=root/'private.pem'; public=root/'public.pem'; proof=root/'manifest.sig'
   run('openssl','genpkey','-algorithm','RSA','-pkeyopt','rsa_keygen_bits:2048','-out',str(private))
   run('openssl','pkey','-in',str(private),'-pubout','-out',str(public))
   run('openssl','dgst','-sha256','-sign',str(private),'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-out',str(proof),str(manifest_path))
   launcher=root/'worker';launcher.write_text('#!/bin/sh\nexec '+__import__('shlex').quote(dotnet)+' '+__import__('shlex').quote(str(worker))+'\n');launcher.chmod(0o700)
   with socket.socket() as sock:
    sock.bind(('127.0.0.1',0));port=sock.getsockname()[1]
   env=os.environ.copy();env.update(ASPNETCORE_URLS=f'http://127.0.0.1:{port}',EINVOICE_API_KEY='synthetic-key',EINVOICE_RULE_PACKAGE_PATH=str(package),EINVOICE_RULE_VERSION='test',EINVOICE_TRUST_MODE='production',EINVOICE_RULE_PUBLIC_KEY_PATH=str(public),EINVOICE_RULE_SIGNATURE_PATH=str(proof),EINVOICE_VALIDATION_WORKER=str(launcher))
   def start(config): return subprocess.Popen([dotnet,str(api)],cwd=ROOT,env=config,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
   def rejects(config):
    p=start(config)
    try: self.assertNotEqual(p.wait(timeout=15),0)
    finally:
     if p.poll() is None: p.kill();p.wait()
   missing=env.copy();missing.pop('EINVOICE_RULE_PUBLIC_KEY_PATH');rejects(missing)
   missing=env.copy();missing.pop('EINVOICE_VALIDATION_WORKER');rejects(missing)
   missing=env.copy();missing.pop('EINVOICE_RULE_SIGNATURE_PATH');rejects(missing)
   in_package=package/'public.pem';in_package.write_bytes(public.read_bytes())
   bad=env.copy();bad['EINVOICE_RULE_PUBLIC_KEY_PATH']=str(in_package);rejects(bad)
   alias=root/'package-alias';alias.symlink_to(package,target_is_directory=True)
   bad=env.copy();bad['EINVOICE_RULE_PUBLIC_KEY_PATH']=str(alias/'public.pem');rejects(bad)
   key_link=root/'public-link.pem';key_link.symlink_to(public)
   bad=env.copy();bad['EINVOICE_RULE_PUBLIC_KEY_PATH']=str(key_link);rejects(bad)
   sig_link=root/'signature-link';sig_link.symlink_to(proof)
   bad=env.copy();bad['EINVOICE_RULE_SIGNATURE_PATH']=str(sig_link);rejects(bad)
   invalid=root/'bad.sig'; data=bytearray(proof.read_bytes());data[0]^=1;invalid.write_bytes(data)
   bad=env.copy();bad['EINVOICE_RULE_SIGNATURE_PATH']=str(invalid);rejects(bad)
   process=start(env)
   try:
    url=f'http://127.0.0.1:{port}'
    for _ in range(150):
     try:
      with urllib.request.urlopen(url+'/readyz',timeout=1) as response:
       if response.status==200: break
     except (urllib.error.URLError,TimeoutError): pass
     if process.poll() is not None: self.fail('Signed API failed to start')
     time.sleep(.1)
    else: self.fail('Signed API did not become ready')
    invoice=f'<r:CrossIndustryInvoice xmlns:r="{ns}" xmlns:a="{ram}"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>test</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext></r:CrossIndustryInvoice>'.encode()
    def validate():
     request=urllib.request.Request(url+'/v1/invoices/validate',data=invoice,headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
     with urllib.request.urlopen(request,timeout=30) as response: return json.load(response)
    valid=validate();self.assertTrue(valid['complete']);self.assertTrue(valid['isValid'])
    original=manifest_path.read_bytes();manifest_path.write_bytes(original+b' ')
    changed=validate();self.assertFalse(changed['complete']);self.assertFalse(changed['isValid'])
    manifest_path.write_bytes(original)
    (package/'schema.xsd').write_bytes(xsd+b' ')
    changed_asset=validate();self.assertFalse(changed_asset['complete']);self.assertFalse(changed_asset['isValid'])
    (package/'schema.xsd').write_bytes(xsd)
    launcher.unlink()
    unavailable=validate();self.assertFalse(unavailable['complete']);self.assertFalse(unavailable['isValid'])
   finally:
    if process.poll() is None: process.terminate();process.wait(timeout=15)
