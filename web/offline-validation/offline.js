'use strict';

// This stage inspects XML locally. Full invoice validation requires a trusted
// schema and business-rule executor, which this browser target does not supply.
const maximumBytes = 5 * 1024 * 1024;
const fileInput = document.getElementById('invoice');
const result = document.getElementById('result');
document.getElementById('inspect').addEventListener('click', async () => {
  const file = fileInput.files?.[0];
  if (!file || file.size === 0 || file.size > maximumBytes) {
    result.textContent = 'Select a non-empty XML file no larger than 5 MiB.';
    return;
  }
  try {
    const bytes = await file.arrayBuffer();
    const text = new TextDecoder('utf-8', { fatal: true }).decode(bytes);
    if (/<!\s*(DOCTYPE|ENTITY)\b/i.test(text)) {
      result.textContent = 'Rejected: document type declarations and entities are not supported.';
      return;
    }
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
    result.textContent = assessment.valid
      ? 'Incomplete: the selected schema passed; business rules have not been checked.'
      : 'Rejected by the selected schema:\n' + assessment.diagnostics.map(d => `${d.line ? `Line ${d.line}: ` : ''}${d.message}`).join('\n');
  } catch {
    result.textContent = 'Incomplete: the invoice or selected schema package could not be assessed.';
  }
});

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
      definition.SchemaAliases && Object.keys(definition.SchemaAliases).length ||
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
  return { entry: definition.Entry, files: assets, rootName: definition.RootName, rootNamespace: definition.RootNamespace };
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
