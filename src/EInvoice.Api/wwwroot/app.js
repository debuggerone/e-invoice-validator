'use strict';
const form = document.querySelector('#invoice-form');
const language = document.querySelector('#language');
const status = document.querySelector('#status');
const issues = document.querySelector('#issues');
const download = document.querySelector('#download');
let words = {};
let objectUrl;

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
  const number = name => {
    const value = text(name);
    if (!value || !/^-?\d{1,9}(\.\d{1,6})?$/.test(value)) throw new Error(words.numberError);
    return Number(value);
  };
  const party = prefix => ({ name: text(`${prefix}Name`), vatIdentifier: text(`${prefix}Vat`),
    electronicAddress: text(`${prefix}Endpoint`), electronicAddressScheme: text(`${prefix}Scheme`),
    address: { street: text(`${prefix}Street`), postalCode: text(`${prefix}Postal`),
      city: text(`${prefix}City`), countryCode: text(`${prefix}Country`) } });
  status.textContent = words.working;
  issues.replaceChildren();
  download.hidden = true;
  if (objectUrl) { URL.revokeObjectURL(objectUrl); objectUrl = undefined; }
  try {
    const invoice = { version: '2', invoice: { invoiceNumber: text('number'), issueDate: text('issueDate'),
      dueDate: text('dueDate'), invoiceTypeCode: '380', currencyCode: text('currency'), buyerReference: text('buyerReference'),
      seller: party('seller'), buyer: party('buyer'), invoiceLines: [{ id: '1', itemName: text('item'),
        quantity: number('quantity'), unitCode: text('unit'), netUnitPrice: number('price'),
        vatCategoryCode: text('vatCategory'), vatRate: number('vatRate') }] } };
    const query = new URLSearchParams({ format: text('format'), calculate: 'true' });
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
