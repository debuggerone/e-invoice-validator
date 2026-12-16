<?php
require __DIR__.'/invoice.php';
$url = getenv('INVOICE_URL');
$key = getenv('EINVOICE_API_KEY');
$xml = file_get_contents(getenv('INVOICE_XML'));
[$status, $stream] = invoiceRequest($url, $key, 'convert', $xml, query: ['target' => 'UblInvoice']);
if ($status !== 200 || stream_get_contents($stream) !== $xml) throw new RuntimeException('XML mismatch');
fclose($stream);
$rows = invoiceRows(invoiceRequest($url, $key, 'validateBatch', getenv('BATCH_JSON'), 'application/json'));
if (count(array_column(iterator_to_array($rows), 'outcome')) !== 2) throw new RuntimeException('Incomplete batch');
