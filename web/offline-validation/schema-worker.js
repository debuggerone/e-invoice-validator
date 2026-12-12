import { validateXML } from './node_modules/xmllint-wasm/index-browser.mjs';

self.onmessage = async ({ data }) => {
  try {
    const result = await validateXML({
      xml: [{ fileName: 'invoice.xml', contents: data.invoice }],
      schema: [{ fileName: data.entry, contents: data.files[data.entry] }],
      preload: Object.entries(data.files).filter(([name]) => name !== data.entry)
        .map(([fileName, contents]) => ({ fileName, contents })),
      initialMemoryPages: 256,
      maxMemoryPages: 1024,
      modifyArguments: args => ['--nonet', ...args],
    });
    self.postMessage({ valid: result.valid, diagnostics: result.errors.slice(0, 100).map(e => ({
      message: String(e.message || '').slice(0, 1024), line: e.loc?.lineNumber || null,
    })) });
  } catch {
    self.postMessage({ error: 'The schema could not be evaluated with this browser engine.' });
  }
};
