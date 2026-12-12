'use strict';
const form = document.querySelector('#invoice-form');
const language = document.querySelector('#language');
const status = document.querySelector('#status');
const issues = document.querySelector('#issues');
const download = document.querySelector('#download');
let words = {};
let objectUrl;
const lines = document.querySelector('#invoice-lines');
const template = document.querySelector('#line-template');

function addLine() {
  const fragment = template.content.cloneNode(true);
  for (const element of fragment.querySelectorAll('[data-text]')) element.textContent = words[element.dataset.text] || '';
  fragment.querySelector('.remove-line').addEventListener('click', event => {
    if (lines.children.length > 1) event.currentTarget.closest('.invoice-line').remove();
  });
  lines.append(fragment);
}
document.querySelector('#add-line').addEventListener('click', addLine);
addLine();

async function setLanguage(code) {
  const selected = code === 'de' ? 'de' : 'en';
  const response = await fetch(`./locales/${selected}.json`);
  if (!response.ok) throw new Error('Language resource unavailable');
  words = await response.json();
  document.documentElement.lang = selected;
  language.value = selected;
  for (const element of document.querySelectorAll('[data-text]')) element.textContent = words[element.dataset.text];
  localStorage.setItem('einvoice-language', selected);
}
language.addEventListener('change', () => { void setLanguage(language.value); });
void setLanguage(localStorage.getItem('einvoice-language') || (navigator.language.startsWith('de') ? 'de' : 'en'));

form.addEventListener('submit', async event => {
  event.preventDefault();
  const data = new FormData(form);
  const text = name => String(data.get(name) || '').trim() || undefined;
  const number = value => {
    if (!value || !/^-?\d{1,9}(\.\d{1,6})?$/.test(value)) throw new Error(words.numberError);
    return Number(value);
  };
  const party = prefix => ({ name: text(`${prefix}Name`), vatIdentifier: text(`${prefix}Vat`),
    electronicAddress: text(`${prefix}Endpoint`), electronicAddressScheme: text(`${prefix}Scheme`),
    contactName: text(`${prefix}ContactName`), contactTelephone: text(`${prefix}ContactTelephone`), contactEmail: text(`${prefix}ContactEmail`),
    address: { street: text(`${prefix}Street`), postalCode: text(`${prefix}Postal`),
      city: text(`${prefix}City`), countryCode: text(`${prefix}Country`) } });
  status.textContent = words.working;
  issues.replaceChildren();
  download.hidden = true;
  if (objectUrl) { URL.revokeObjectURL(objectUrl); objectUrl = undefined; }
  try {
    const invoice = { version: '2', invoice: { invoiceNumber: text('number'), issueDate: text('issueDate'),
      dueDate: text('dueDate'), invoiceTypeCode: text('documentType'), currencyCode: text('currency'), buyerReference: text('buyerReference'),
      seller: party('seller'), buyer: party('buyer'), paymentTerms: text('paymentTerms'), paymentReference: text('paymentReference'),
      payment: text('paymentMeans') || text('paymentAccount') ? { meansCode: text('paymentMeans'), accountIdentifier: text('paymentAccount') } : undefined, invoiceLines: Array.from(lines.children, (line, index) => {
        const field = name => line.querySelector(`[name="${name}"]`).value.trim();
        return { id: String(index + 1), itemName: field('item'), quantity: number(field('quantity')),
          unitCode: field('unit'), netUnitPrice: number(field('price')),
          vatCategoryCode: field('vatCategory'), vatRate: number(field('vatRate')) };
      }) } };
    const selectedFormat = text('format');
    const format = selectedFormat === 'xrechnung-ubl' && text('documentType') === '381'
      ? 'xrechnung-ubl-creditnote' : selectedFormat;
    const query = new URLSearchParams({ format, calculate: 'true' });
    const response = await fetch(`/v2/invoices?${query}`, { method: 'POST', credentials: 'omit',
      headers: { 'Content-Type': 'application/json', 'Authorization': `Bearer ${text('apiKey')}` }, body: JSON.stringify(invoice) });
    if (!response.ok) {
      status.textContent = words.failed;
      const failure = await response.json().catch(() => ({}));
      const messages = Array.isArray(failure.issues) ? failure.issues : [];
      if (failure.title) messages.unshift({ message: failure.title });
      for (const issue of messages) {
        const item = document.createElement('li');
        item.textContent = [issue.rule, issue.message].filter(Boolean).join(': ');
        issues.append(item);
      }
      return;
    }
    objectUrl = URL.createObjectURL(await response.blob());
    download.href = objectUrl;
    download.download = 'invoice.xml';
    download.hidden = false;
    status.textContent = words.complete;
  } catch (error) {
    status.textContent = error instanceof TypeError ? words.networkError : error.message;
  }
});
