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
    result.textContent = supported
      ? 'Incomplete: XML is well formed, but schema and business rules have not been checked.'
      : 'Incomplete: this document format is not supported by this browser inspection.';
  } catch {
    result.textContent = 'Incomplete: the file could not be decoded as UTF-8 XML.';
  }
});
