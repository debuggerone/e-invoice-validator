'use strict';
// Executed in a sandboxed frame with all network access blocked by CSP.
addEventListener('message', async event => {
  if (event.source !== parent || !event.data || typeof event.data.token !== 'string') return;
  const { token, invoice, stylesheets } = event.data;
  try {
    if (typeof SaxonJS === 'undefined') throw new Error('Missing local SaxonJS runtime.');
    const reports = [];
    for (const stylesheet of stylesheets) {
      const output = await SaxonJS.transform({ stylesheetInternal: JSON.parse(stylesheet), sourceText: invoice, destination: 'serialized' }, 'async');
      if (typeof output.principalResult !== 'string' || output.principalResult.length > 4 * 1024 * 1024)
        throw new Error('Invalid rule output.');
      reports.push(output.principalResult);
    }
    parent.postMessage({ token, reports }, '*');
  } catch {
    parent.postMessage({ token, error: 'Business-rule execution failed.' }, '*');
  }
}, { once: true });
