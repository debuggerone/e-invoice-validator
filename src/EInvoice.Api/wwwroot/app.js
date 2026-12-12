'use strict';
const messages = {
  de: { language: 'Sprache', heading: 'E-Rechnung auslesen', description: 'XML oder Hybrid-PDF auswählen und die Rechnungsdaten als JSON anzeigen.', token: 'API-Zugriffsschlüssel', file: 'Rechnungsdatei', read: 'Auslesen', result: 'Ergebnis', download: 'JSON herunterladen', processing: 'Wird ausgelesen …', complete: 'Die Rechnung wurde ausgelesen.', failed: 'Die Rechnung konnte nicht ausgelesen werden.' },
  en: { language: 'Language', heading: 'Read an electronic invoice', description: 'Select XML or a hybrid PDF to view invoice data as JSON.', token: 'API access token', file: 'Invoice file', read: 'Read invoice', result: 'Result', download: 'Download JSON', processing: 'Reading…', complete: 'The invoice was read.', failed: 'The invoice could not be read.' }
};
const language = document.querySelector('#language');
const status = document.querySelector('#status');
const output = document.querySelector('#result');
const download = document.querySelector('#download');
let url;
function translate() {
  document.documentElement.lang = language.value;
  for (const element of document.querySelectorAll('[data-i18n]')) element.textContent = messages[language.value][element.dataset.i18n];
  localStorage.setItem('einvoice-language', language.value);
}
language.value = localStorage.getItem('einvoice-language') || (navigator.language.startsWith('de') ? 'de' : 'en');
if (!messages[language.value]) language.value = 'en';
language.addEventListener('change', translate);
translate();
document.querySelector('#inspect').addEventListener('submit', async event => {
  event.preventDefault();
  if (url) URL.revokeObjectURL(url);
  download.hidden = true;
  output.textContent = '';
  status.textContent = messages[language.value].processing;
  const file = document.querySelector('#file').files[0];
  const authorization = `Bearer ${document.querySelector('#token').value}`;
  try {
    let xml = file;
    if (file.type === 'application/pdf' || file.name.toLowerCase().endsWith('.pdf')) {
      const extracted = await fetch('/v1/invoices/hybrid/extract', { method: 'POST', credentials: 'omit', headers: { Authorization: authorization, 'Content-Type': 'application/pdf' }, body: file });
      if (!extracted.ok) throw new Error(await extracted.text());
      xml = await extracted.blob();
    }
    const response = await fetch('/v1/invoices/inspect', { method: 'POST', credentials: 'omit', headers: { Authorization: authorization, 'Content-Type': 'application/xml' }, body: xml });
    const text = await response.text();
    if (!response.ok) throw new Error(text);
    const result = JSON.stringify(JSON.parse(text), null, 2);
    output.textContent = result;
    url = URL.createObjectURL(new Blob([result], { type: 'application/json' }));
    download.href = url;
    download.download = 'invoice.json';
    download.hidden = false;
    status.textContent = messages[language.value].complete;
  } catch (error) {
    status.textContent = messages[language.value].failed;
    output.textContent = error.message;
  }
});
