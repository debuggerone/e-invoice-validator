'use strict';

// Invoice data, verified schemas and business rules remain local to the browser.
const maximumBytes = 5 * 1024 * 1024;
const fileInput = document.getElementById('invoice');
const result = document.getElementById('result');
async function inspect(file, report, native) {
  if (!file || file.size === 0 || file.size > maximumBytes) {
    result.textContent = 'Select a non-empty XML file no larger than 5 MiB.';
    return;
  }
  try {
    let bytes = await file.arrayBuffer();
    if (/\.pdf$/i.test(file.name) || file.type === 'application/pdf') {
      if (!native) {
        result.textContent = 'Select the local API to extract invoice XML from a hybrid PDF.';
        return;
      }
      bytes = await (await local('hybrid/extract', bytes)).arrayBuffer();
      report.stages.push('hybrid-extraction');
    }
    const text = new TextDecoder('utf-8', { fatal: true }).decode(bytes);
    if (/<!\s*(DOCTYPE|ENTITY)\b/i.test(text)) {
      result.textContent = 'Rejected: document type declarations and entities are not supported.';
      return;
    }
    // Parse as detached XML only; invoice nodes must never be inserted into the page.
    const xml = new DOMParser().parseFromString(text, 'application/xml');
    if (xml.querySelector('parsererror') || xml.documentElement.localName === 'parsererror') {
      result.textContent = 'Rejected: the XML is not well formed.';
      return;
    }
    const root = xml.documentElement;
    const supported = (root.localName === 'Invoice' && root.namespaceURI === 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2') ||
      (root.localName === 'CreditNote' && root.namespaceURI === 'urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2') ||
      (root.localName === 'CrossIndustryInvoice' && root.namespaceURI === 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100');
    if (!supported) {
      result.textContent = 'Incomplete: this document format is not supported by this browser inspection.';
      return;
    }
    report.stages.push('xml');
    report.syntax = root.localName;
    report.profile = Array.from(root.getElementsByTagNameNS('*', 'CustomizationID'))[0]?.textContent ||
      root.getElementsByTagNameNS('*', 'GuidelineSpecifiedDocumentContextParameter')[0]?.textContent.trim();
    showFields(root, report);
    if (native) {
      const language = document.getElementById('language').value;
      const data = await (await local('validate?language=' + language, bytes)).json();
      report.stages.push('native-validation');
      report.version = data.ruleVersion;
      report.manifest = data.ruleManifestSha256;
      report.complete = data.complete;
      report.outcome = data.outcome;
      report.findings = data.issues;
      report.guidance = data.guidance;
      result.textContent = data.outcome + ' · ' + data.ruleVersion;
      return;
    }
    const schema = await loadSchemaPackage();
    if (!schema) {
      result.textContent = 'Incomplete: XML is well formed, but schema and business rules have not been checked.';
      return;
    }
    if (schema.rootName !== root.localName || schema.rootNamespace !== root.namespaceURI)
      throw new Error('The selected schema root does not match the invoice.');
    result.textContent = 'Checking the selected schema locally…';
    const assessment = await checkSchema(text, schema);
    if (assessment.error) throw new Error(assessment.error);
    report.stages.push('xsd');
    report.schema = schema.descriptorHash;
    if (!assessment.valid) {
      report.outcome = 'rejected';
      report.findings = assessment.diagnostics;
      result.textContent = 'Rejected by the selected schema:\n' + assessment.diagnostics.map(d => `${d.line ? `Line ${d.line}: ` : ''}${d.message}`).join('\n');
      return;
    }
    const rules = await loadBrowserRules(xml, schema.descriptorHash);
    if (!rules) {
      result.textContent = 'Incomplete: the selected schema passed; business rules have not been checked.';
      return;
    }
    result.textContent = 'Checking business rules locally…';
    const reports = await checkBusinessRules(text, rules.stylesheets);
    const findings = parseSvrl(reports, rules.severityOverrides);
    report.version = rules.version;
    report.manifest = rules.manifest;
    report.stages.push('schematron');
    report.findings = findings;
    report.complete = true;
    const rejected = findings.some(finding => finding.severity === 'error');
    report.outcome = rejected ? 'rejected' : 'valid';
    result.textContent = (rejected ? 'Rejected by business rules' : 'Valid against the selected schema and rules') +
      (findings.length ? ':\n' + findings.map(f => `${f.severity}: ${f.id || 'rule'}: ${f.message}${f.location ? ` (${f.location})` : ''}`).join('\n') : '.');
  } catch {
    result.textContent = 'Incomplete: the invoice or selected schema package could not be assessed.';
  }
}

// Package descriptors and every XSD are authenticated before entering the worker.
async function loadSchemaPackage() {
  const files = Array.from(document.getElementById('package').files || []);
  if (!files.length) return null;
  if (files.length > 200 || files.reduce((total, file) => total + file.size, 0) > 32 * 1024 * 1024)
    throw new Error('Schema package exceeds the browser limits.');
  const expected = document.getElementById('descriptor-hash').value.trim().toLowerCase();
  if (!/^[0-9a-f]{64}$/.test(expected)) throw new Error('Enter the independently trusted descriptor SHA-256.');
  const relative = file => file.webkitRelativePath.split('/').slice(1).join('/');
  const byName = new Map();
  for (const file of files) {
    const name = relative(file);
    if (!name || name.startsWith('/') || name.includes('\\') || name.split('/').some(part => !part || part === '.' || part === '..') || byName.has(name))
      throw new Error('The schema package contains an invalid or duplicate path.');
    byName.set(name, file);
  }
  const descriptor = byName.get('schema-definition.json');
  if (!descriptor || descriptor.size > 4 * 1024 * 1024) throw new Error('The schema descriptor is missing or too large.');
  const raw = await descriptor.arrayBuffer();
  const hex = bytes => Array.from(new Uint8Array(bytes), x => x.toString(16).padStart(2, '0')).join('');
  if (hex(await crypto.subtle.digest('SHA-256', raw)) !== expected) throw new Error('The schema descriptor hash does not match.');
  const definition = JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(raw));
  if (!definition.Manifest || !Array.isArray(definition.Manifest.Assets) || !definition.Entry ||
      definition.TrustedInternalDtdSchemas?.length || definition.PreloadedSchemas?.length)
    throw new Error('This schema package needs features not supported by the browser engine.');
  const assets = {};
  for (const asset of definition.Manifest.Assets) {
    const name = asset.Path;
    if (typeof name !== 'string' || !name.endsWith('.xsd') || Object.hasOwn(assets, name))
      throw new Error('The schema asset list is invalid.');
    const file = byName.get(name);
    if (!file || file.size > 8 * 1024 * 1024) throw new Error('A declared schema asset is missing or too large.');
    const bytes = await file.arrayBuffer();
    if (hex(await crypto.subtle.digest('SHA-256', bytes)) !== String(asset.Sha256).toLowerCase())
      throw new Error('A declared schema asset hash does not match.');
    const text = new TextDecoder('utf-8', { fatal: true }).decode(bytes);
    if (/<!\s*(DOCTYPE|ENTITY)\b/i.test(text)) throw new Error('Schema DTDs and entities are not supported.');
    assets[name] = text;
  }
  if (!Object.hasOwn(assets, definition.Entry)) throw new Error('The schema entry is not declared.');
  for (const [alias, target] of Object.entries(definition.SchemaAliases || {})) {
    if (!alias.endsWith('.xsd') || alias.startsWith('/') || alias.includes('\\') ||
        alias.split('/').some(part => !part || part === '.' || part === '..') ||
        Object.hasOwn(assets, alias) || !Object.hasOwn(assets, target))
      throw new Error('Invalid schema alias.');
    assets[alias] = assets[target];
  }
  return { entry: definition.Entry, files: assets, rootName: definition.RootName, rootNamespace: definition.RootNamespace, descriptorHash: expected };
}

function checkSchema(invoice, selection) {
  return new Promise((resolve, reject) => {
    const worker = new Worker('schema-worker.js', { type: 'module' });
    const timeout = setTimeout(() => { worker.terminate(); reject(new Error('Schema validation exceeded 15 seconds.')); }, 15000);
    worker.onmessage = event => { clearTimeout(timeout); worker.terminate(); resolve(event.data); };
    worker.onerror = () => { clearTimeout(timeout); worker.terminate(); reject(new Error('The browser schema worker failed to start.')); };
    worker.postMessage({ invoice, entry: selection.entry, files: selection.files });
  });
}

async function loadBrowserRules(xml, schemaHash) {
  const files = Array.from(document.getElementById('rules').files || []);
  if (!files.length) return null;
  if (files.length > 100 || files.reduce((total, file) => total + file.size, 0) > 32 * 1024 * 1024)
    throw new Error('Rule package exceeds browser limits.');
  const expected = document.getElementById('rules-hash').value.trim().toLowerCase();
  if (!/^[0-9a-f]{64}$/.test(expected)) throw new Error('A trusted rule descriptor hash is required.');
  const byName = new Map();
  for (const file of files) {
    const name = file.webkitRelativePath.split('/').slice(1).join('/');
    if (!name || name.startsWith('/') || name.includes('\\') || name.split('/').some(part => !part || part === '.' || part === '..') || byName.has(name))
      throw new Error('Invalid rule package path.');
    byName.set(name, file);
  }
  const digest = async bytes => Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', bytes)), b => b.toString(16).padStart(2, '0')).join('');
  const descriptor = byName.get('browser-rules.json');
  if (!descriptor || descriptor.size > 1024 * 1024) throw new Error('Missing rule descriptor.');
  const data = await descriptor.arrayBuffer();
  if (await digest(data) !== expected) throw new Error('Rule descriptor hash mismatch.');
  const manifest = JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(data));
  if (manifest.schemaVersion !== 1 || manifest.schemaDescriptorSha256 !== schemaHash ||
      !Array.isArray(manifest.profiles) || !Array.isArray(manifest.stylesheets) ||
      manifest.stylesheets.length < 1 || manifest.stylesheets.length > 20)
    throw new Error('Invalid rule package descriptor.');
  const root = xml.documentElement;
  const cbc = 'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2';
  const cii = 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100';
  const ram = 'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100';
  function one(parent, namespace, name) {
    const items = Array.from(parent.children).filter(item => item.namespaceURI === namespace && item.localName === name);
    if (items.length !== 1 || items[0].children.length) throw new Error('Missing or ambiguous profile identity.');
    return items[0].textContent;
  }
  function optional(parent, namespace, name) {
    const items = Array.from(parent.children).filter(item => item.namespaceURI === namespace && item.localName === name);
    if (items.length > 1 || items.some(item => item.children.length)) throw new Error('Ambiguous process identity.');
    return items.length ? items[0].textContent : null;
  }
  let documentId, processId;
  if (root.namespaceURI === cii) {
    const contexts = Array.from(root.children).filter(e => e.namespaceURI === cii && e.localName === 'ExchangedDocumentContext');
    if (contexts.length !== 1) throw new Error('Missing invoice context.');
    function parameter(name, required) {
      const nodes = Array.from(contexts[0].children).filter(e => e.namespaceURI === ram && e.localName === name);
      if (!required && nodes.length === 0) return null;
      if (nodes.length !== 1) throw new Error('Missing invoice profile parameter.');
      return one(nodes[0], ram, 'ID');
    }
    documentId = parameter('GuidelineSpecifiedDocumentContextParameter', true);
    processId = parameter('BusinessProcessSpecifiedDocumentContextParameter', false);
  } else {
    documentId = one(root, cbc, 'CustomizationID');
    processId = optional(root, cbc, 'ProfileID');
  }
  if (!manifest.profiles.some(profile => profile.rootName === root.localName && profile.rootNamespace === root.namespaceURI &&
      profile.documentIdentifier === documentId && (profile.processIndependent === true || profile.processIdentifier === processId)))
    throw new Error('Invoice profile is not bound to this rule package.');
  const stylesheets = [];
  const seen = new Set();
  for (const entry of manifest.stylesheets) {
    const name = entry.path;
    if (typeof name !== 'string' || !name.endsWith('.sef.json') || seen.has(name)) throw new Error('Invalid rule asset.');
    seen.add(name);
    const file = byName.get(name);
    if (!file || file.size > 16 * 1024 * 1024) throw new Error('Missing rule asset.');
    const bytes = await file.arrayBuffer();
    if (await digest(bytes) !== String(entry.sha256).toLowerCase()) throw new Error('Rule asset hash mismatch.');
    stylesheets.push(new TextDecoder('utf-8', { fatal: true }).decode(bytes));
  }
  const severityOverrides = manifest.severityOverrides || {};
  if (typeof severityOverrides !== 'object' || Array.isArray(severityOverrides) ||
      Object.entries(severityOverrides).some(([id, value]) => !id || !['error', 'fatal', 'warning', 'information'].includes(value)))
    throw new Error('Invalid rule severity overrides.');
  return { stylesheets, severityOverrides, version: manifest.sourceVersion, manifest: manifest.sourceManifestSha256 };
}

function checkBusinessRules(invoice, stylesheets) {
  return new Promise((resolve, reject) => {
    const frame = document.createElement('iframe');
    frame.hidden = true;
    frame.sandbox = 'allow-scripts';
    frame.src = 'rules-runner.html';
    const token = crypto.randomUUID();
    const finish = () => { clearTimeout(timeout); removeEventListener('message', receive); frame.remove(); };
    const timeout = setTimeout(() => { finish(); reject(new Error('Business rules timed out.')); }, 15000);
    function receive(event) {
      if (event.source !== frame.contentWindow || event.data?.token !== token) return;
      finish();
      if (event.data.error || !Array.isArray(event.data.reports)) reject(new Error('Business rules failed.'));
      else resolve(event.data.reports);
    }
    addEventListener('message', receive);
    frame.onload = () => frame.contentWindow.postMessage({ token, invoice, stylesheets }, '*');
    document.body.append(frame);
  });
}

function parseSvrl(reports, overrides = {}) {
  const namespace = 'http://purl.oclc.org/dsdl/svrl';
  const findings = [];
  for (const [stylesheetIndex, report] of reports.entries()) {
    const xml = new DOMParser().parseFromString(report, 'application/xml');
    if (xml.documentElement.namespaceURI !== namespace || xml.documentElement.localName !== 'schematron-output')
      throw new Error('Invalid rule result.');
    for (const node of xml.getElementsByTagNameNS(namespace, '*')) {
      if (node.localName !== 'failed-assert' && node.localName !== 'successful-report') continue;
      if (findings.length >= 100) throw new Error('Too many rule diagnostics.');
      const flag = (node.getAttribute('flag') || node.getAttribute('role') || '').toLowerCase();
      const id = (node.getAttribute('id') || '').slice(0, 256);
      const override = Object.hasOwn(overrides, id) ? overrides[id] : null;
      const severity = override ? (override === 'fatal' ? 'error' : override) : ['warning', 'warn'].includes(flag) ? 'warning' : ['information', 'info'].includes(flag) ? 'information' : 'error';
      findings.push({ severity, id, stylesheetIndex,
        location: (node.getAttribute('location') || '').slice(0, 1024), test: (node.getAttribute('test') || '').slice(0, 1024),
        message: (node.getElementsByTagNameNS(namespace, 'text')[0]?.textContent || node.textContent).slice(0, 1024) });
    }
  }
  return findings;
}

const nativeOption = document.getElementById('native');
const localOrigin = location.protocol === 'http:' && location.hostname === '127.0.0.1';
document.getElementById('local-option').hidden = !localOrigin;
const documents = document.getElementById('documents');
const download = document.getElementById('download');
const reports = [];
const fieldViews = new WeakMap();

async function local(path, bytes) {
  if (!localOrigin || !nativeOption.checked) throw new Error('Local API disabled');
  const response = await fetch('/native/' + path, { method: 'POST', body: bytes, redirect: 'error',
    cache: 'no-store', credentials: 'omit', signal: AbortSignal.timeout(95000) });
  if (!response.ok) throw new Error('Local operation failed');
  return response;
}

function element(parent, tag, text) {
  const item = document.createElement(tag);
  item.textContent = text;
  parent.append(item);
  return item;
}

function showFields(root, report) {
  const details = document.createElement('details');
  element(details, 'summary', 'Invoice fields');
  const fields = [];
  const walker = root.ownerDocument.createTreeWalker(root, NodeFilter.SHOW_ELEMENT);
  let node;
  while ((node = walker.nextNode()) && fields.length < 1500) {
    if (node.childElementCount) continue;
    const path = [];
    let current = node;
    while (current && path.length < 64) {
      path.unshift(current.localName);
      current = current.parentElement;
    }
    const label = path.join('/');
    const row = element(details, 'p', label + ' — ' + node.textContent.slice(0, 256));
    row.tabIndex = -1;
    fields.push({label, row});
  }
  fieldViews.set(report, {details, fields});
}

function showReport(report) {
  const section = element(documents, 'section', '');
  element(section, 'h2', report.file);
  element(section, 'p', [report.outcome, report.syntax, report.profile, report.version, report.stages.join(' → ')].filter(Boolean).join(' · '));
  const view = fieldViews.get(report);
  for (const issue of report.findings.slice(0, 100)) {
    const id = issue.id || issue.rule;
    const advice = report.guidance?.find(item => item.rule === id);
    element(section, 'p', [id, issue.message, advice?.hint].filter(Boolean).join(' — '));
    if (!view || !issue.location) continue;
    const pieces = issue.location.replace(/\[[^\]]*\]/g, '').split('/').filter(Boolean).map(part => part.split(':').pop());
    const matches = view.fields.filter(field => field.label === pieces.join('/'));
    if (matches.length === 1) {
      const navigate = element(section, 'button', 'Go to field');
      navigate.onclick = () => { view.details.open = true; matches[0].row.focus(); };
    }
  }
  if (view) section.append(view.details);
}

const inspectButton = document.getElementById('inspect');
inspectButton.onclick = async () => {
  const files = Array.from(fileInput.files);
  documents.replaceChildren();
  reports.length = 0;
  download.hidden = true;
  if (!files.length || files.length > 20 || files.reduce((size, f) => size + f.size, 0) > 20 * 1024 * 1024) {
    result.textContent = 'Choose up to 20 files, 20 MiB in total.';
    return;
  }
  inspectButton.disabled = true;
  try {
    for (const file of files) {
      const report = {file: file.name, stages: [], findings: [], complete: false, outcome: 'incomplete'};
      await inspect(file, report, nativeOption.checked);
      report.summary = result.textContent;
      if (report.summary.startsWith('Rejected:')) report.outcome = 'rejected';
      reports.push(report);
      showReport(report);
    }
    if (files.length > 1) result.textContent = files.length + ' files processed.';
    download.hidden = false;
  } finally { inspectButton.disabled = false; }
};
document.querySelector('main').ondragover = event => event.preventDefault();
document.querySelector('main').ondrop = event => {
  event.preventDefault();
  if (!inspectButton.disabled) fileInput.files = event.dataTransfer.files;
};
download.onclick = () => {
  const link = document.createElement('a');
  link.href = URL.createObjectURL(new Blob([JSON.stringify(reports, null, 2)], {type: 'application/json'}));
  link.download = 'invoice-report.json';
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
};
