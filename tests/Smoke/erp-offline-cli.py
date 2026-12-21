#!/usr/bin/env python3
"""Exercise local-only CLI provisioning with synthetic assets."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

if len(sys.argv) not in (2, 4):
    raise SystemExit('Usage: erp-offline-cli.py <absolute-cli.dll> [absolute-worker invoice.json]')
root = Path(__file__).resolve().parents[2]
environment = dict(os.environ)
for name in ('EINVOICE_RULE_PUBLIC_KEY_PATH', 'EINVOICE_RULE_SIGNATURE_PATH', 'EINVOICE_IDEMPOTENCY_KEY', 'EINVOICE_IDEMPOTENCY_MODE',
             'EINVOICE_ACTIVATION_SCOPE', 'EINVOICE_ACTIVATION_METADATA_PATH', 'EINVOICE_ACTIVATION_SIGNATURE_PATH',
             'EINVOICE_ACTIVATION_KEY_PATH', 'EINVOICE_ACTIVATION_STATE_PATH'):
    environment.pop(name, None)
scratch_root = root / 'var/ci/tmp'
scratch_root.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(prefix='erp-offline-', dir=scratch_root) as temporary:
    scratch = Path(temporary)
    if os.name != 'nt': scratch.chmod(0o700)
    sha = lambda data: hashlib.sha256(data).hexdigest()
    schema = b'<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:string"/></xs:schema>'
    rules = b'<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform"><xsl:template match="/"/></xsl:stylesheet>'
    standard, syntax, identifier = 'zugferd', 'CrossIndustryInvoice', 'test'
    if len(sys.argv) == 4:
        invoice = json.loads(Path(sys.argv[3]).read_text(encoding='utf-8'))
        if invoice['document']['syntax'] != 'UblInvoice': raise SystemExit('Expected a UBL invoice fixture')
        identifier = invoice['document']['customizationId']
        standard, syntax = 'xrechnung', 'UblInvoice'
        schema = b'<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" elementFormDefault="qualified"><xs:element name="Invoice"><xs:complexType><xs:sequence><xs:any minOccurs="0" maxOccurs="unbounded" processContents="skip"/></xs:sequence></xs:complexType></xs:element></xs:schema>'
        rules = b'<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>'
    def artifact(name, data):
        return {'path': name, 'sha256': sha(data), 'source': 'https://example.invalid/' + name, 'license': 'synthetic', 'distribution': 'bundled'}
    rule_manifest = {'schemaVersion': 1, 'standard': standard, 'version': '1',
        'artifacts': {'schema': artifact('schema.xsd', schema), 'rules': artifact('rules.xsl', rules)},
        'profiles': {'test': {'syntax': syntax, 'documentIdentifiers': [identifier], 'steps': [
            {'id': 'schema', 'type': 'xsd', 'artifact': 'schema', 'resultFormat': 'schema-diagnostics', 'onFailure': 'stop'},
            {'id': 'rules', 'type': 'xslt', 'artifact': 'rules', 'resultFormat': 'svrl', 'onFailure': 'continue'}]}}}
    profile = {'schemaVersion': 1, 'rulePackage': 'rules/example', 'ruleVersion': '1', 'qpdf': 'tools/example'}
    files = {'tools/example': b'synthetic executable', 'licenses/example.txt': b'synthetic license notice',
             'rules/example/schema.xsd': schema, 'rules/example/rules.xsl': rules,
             'rules/example/manifest.json': json.dumps(rule_manifest).encode('utf-8'),
             'profiles/runtime.json': json.dumps(profile).encode('utf-8')}
    entries = []
    for name, data in files.items():
        kind = 'tool' if name.startswith('tools/') else 'rule' if name.startswith('rules/') else 'data' if name.startswith('profiles/') else 'notice'
        item = {'path': name, 'sha256': sha(data), 'kind': kind}
        if kind != 'notice': item.update(license='synthetic', notice='licenses/example.txt')
        if kind == 'tool': item['executable'] = True
        entries.append(item)
    inventory = {'schemaVersion': 1, 'files': entries, 'rulePackages': ['rules/example']}
    source = scratch / 'source'
    for name, value in files.items():
        asset = source / name
        asset.parent.mkdir(parents=True, exist_ok=True)
        asset.write_bytes(value)
    manifest = scratch / 'manifest.json'
    manifest.write_text(json.dumps(inventory), encoding='utf-8')
    archive = scratch / 'bundle.zip'
    build = subprocess.run([sys.executable, str(root / 'scripts/build-offline-assets.py'), str(source), str(manifest), str(archive)],
                           stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=45, check=False)
    if build.returncode != 0 or not archive.is_file():
        raise SystemExit('Offline bundle construction failed: ' + build.stderr.decode('utf-8', 'replace'))
    digest = sha(archive.read_bytes())
    cache = scratch / 'cache'
    def cached(operation, *args, status=0, settings=environment):
        proc = subprocess.run(['dotnet', sys.argv[1], operation, str(cache), *args],
                              env=settings, capture_output=True, timeout=60)
        assert proc.returncode == status, (operation, proc.returncode, proc.stderr[:300])
        assert not (proc.stdout if status else proc.stderr)
        return json.loads(proc.stderr if status else proc.stdout)

    assert cached('rollback', status=3)['reason'] == 'No previous installation.'
    assert cached('setup', str(archive), digest, 'profiles/runtime.json')['ArchiveSha256'] == digest
    lock = cache / 'rules.lock.json'
    original = lock.read_bytes()
    assert cached('doctor')[0]['Version'] == '1'
    assert cached('doctor', status=3, settings=dict(environment, EINVOICE_ACTIVATION_SCOPE='test'))['outcome'] == 'incomplete'
    assert cached('validate', str(scratch / 'missing.xml'), status=3)['outcome'] == 'incomplete'
    assert cached('update', str(archive), '0' * 64, 'profiles/runtime.json', status=3)['outcome'] == 'incomplete'
    assert lock.read_bytes() == original
    cached('update', str(archive), digest, 'profiles/runtime.json')
    cached('rollback')
    assert lock.read_bytes() == original

    installed = scratch / 'installed'
    result = subprocess.run(['dotnet', sys.argv[1], 'provision-offline', str(archive), digest, str(installed)],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=45, check=False)
    if result.returncode != 0 or json.loads(result.stdout)['fileCount'] != len(files) or (installed / 'tools/example').read_bytes() != files['tools/example']:
        raise SystemExit('Offline CLI installation failed: ' + result.stderr.decode('utf-8', 'replace'))
    result = subprocess.run(['dotnet', sys.argv[1], 'offline', str(installed), 'profiles/runtime.json', str(scratch / 'work'), 'doctor'],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=45, check=False)
    if result.returncode != 0 or not json.loads(result.stdout)['pdfTools']['qpdf']:
        raise SystemExit('Offline runtime profile failed: ' + result.stderr.decode('utf-8', 'replace'))
    # File existence and absolute configuration are separate facts; none of the values may be echoed.
    marker = 'private-capability-marker'
    missing = str(scratch / marker)
    doctor_env = dict(environment, EINVOICE_VALIDATION_WORKER=missing,
                      EINVOICE_API_KEY=marker, EINVOICE_IDEMPOTENCY_KEY=marker,
                      EINVOICE_QPDF_PATH=str(installed / 'tools/example'),
                      EINVOICE_VERAPDF_PATH=missing, EINVOICE_HYBRID_WORK_PATH=str(scratch / 'missing-work'))
    doctor = subprocess.run(['dotnet', sys.argv[1], 'doctor', str(installed / 'rules/example')],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=doctor_env, timeout=45, check=False)
    if doctor.returncode != 0:
        raise SystemExit('Doctor failed with partial configuration: ' + doctor.stderr.decode('utf-8', 'replace'))
    report = json.loads(doctor.stdout)
    if (report['validationWorkerConfigured'] or not report['pdfTools']['qpdf'] or report['pdfTools']['veraPdf'] or
            report['pdfTools']['workDirectory'] or not report['hybridHtmlRenderingConfigured'] or report['transport'] or
            report['probesExecuted'] or marker.encode() in doctor.stdout or str(scratch).encode() in doctor.stdout):
        raise SystemExit('Doctor misreported partial configuration or disclosed a path or secret')
    doctor_env['EINVOICE_VERAPDF_PATH'] = 'relative-tool'
    doctor = subprocess.run(['dotnet', sys.argv[1], 'doctor', str(installed / 'rules/example')],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=doctor_env, timeout=45, check=False)
    if doctor.returncode != 0 or json.loads(doctor.stdout)['hybridHtmlRenderingConfigured']:
        raise SystemExit('Doctor accepted a relative hybrid tool configuration')
    bad_usage = subprocess.run(['dotnet', sys.argv[1], 'offline', str(installed), 'profiles/runtime.json', str(scratch / 'work'), 'unknown'],
                               stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=45, check=False)
    if bad_usage.returncode != 64 or bad_usage.stdout:
        raise SystemExit('Offline CLI did not return the usage exit code')
    if len(sys.argv) == 4:
        environment['EINVOICE_VALIDATION_WORKER'] = sys.argv[2]
        wrapped = subprocess.run(['dotnet', sys.argv[1], 'offline', str(installed), 'profiles/runtime.json', str(scratch / 'work'),
                                  'issue-xml', sys.argv[3], '-'], stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=90, check=False)
        direct = subprocess.run(['dotnet', sys.argv[1], 'issue-xml', str(installed / 'rules/example'), '1', sys.argv[3], '-'],
                                stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=90, check=False)
        if wrapped.returncode != 0 or direct.returncode != 0 or wrapped.stdout != direct.stdout or not wrapped.stdout.lstrip().startswith(b'<'):
            raise SystemExit('Offline issuance did not match direct issuance: ' + wrapped.stderr.decode('utf-8', 'replace'))
        streamed = subprocess.run(['dotnet', sys.argv[1], 'offline', str(installed), 'profiles/runtime.json', str(scratch / 'work'),
                                   'issue-xml', '-', '-'], input=Path(sys.argv[3]).read_bytes(), stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                  env=environment, timeout=90, check=False)
        if streamed.returncode != 0 or streamed.stdout != direct.stdout or json.loads(streamed.stderr).get('outcome') != 'valid':
            raise SystemExit('Offline stdin issuance did not match direct issuance')
        invalid = subprocess.run(['dotnet', sys.argv[1], 'offline', str(installed), 'profiles/runtime.json', str(scratch / 'work'),
                                  'issue-xml'], stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=45, check=False)
        if invalid.returncode != 64 or invalid.stdout or json.loads(invalid.stderr).get('error') != 'usage':
            raise SystemExit('Offline issuance usage did not produce JSON diagnostics')
    (installed / 'tools/example').write_bytes(b'modified')
    result = subprocess.run(['dotnet', sys.argv[1], 'offline', str(installed), 'profiles/runtime.json', str(scratch / 'work'), 'doctor'],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=45, check=False)
    if result.returncode != 3 or result.stdout:
        raise SystemExit('Offline runtime accepted a modified tool')
    failed = scratch / 'failed'
    result = subprocess.run(['dotnet', sys.argv[1], 'provision-offline', str(archive), '0' * 64, str(failed)],
                            stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=environment, timeout=45, check=False)
    if result.returncode != 3 or failed.exists():
        raise SystemExit('Offline CLI accepted a wrong archive digest')
    inventory['files'][0]['notice'] = 'licenses/missing.txt'
    manifest.write_text(json.dumps(inventory), encoding='utf-8')
    rejected_archive = scratch / 'unlicensed.zip'
    build = subprocess.run([sys.executable, str(root / 'scripts/build-offline-assets.py'), str(source), str(manifest), str(rejected_archive)],
                           stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=45, check=False)
    if build.returncode == 0 or rejected_archive.exists():
        raise SystemExit('Offline bundle builder accepted a missing license notice')
print('Offline CLI provisioning verified using synthetic assets.')
