"""Send ERP business data to a locally configured API and save only a successful response."""
import os
from pathlib import Path
import sys
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen

api_key = os.environ.get('EINVOICE_API_KEY')
if not api_key:
    raise SystemExit('Set EINVOICE_API_KEY before running this example.')
source = Path(sys.argv[1] if len(sys.argv) > 1 else 'examples/erp/invoice-v2.json')
destination = Path(sys.argv[2] if len(sys.argv) > 2 else 'invoice.xml')
request = Request('http://127.0.0.1:8080/v2/invoices?format=xrechnung-ubl&calculate=true',
                  data=source.read_bytes(), method='POST',
                  headers={'Content-Type': 'application/json', 'Authorization': 'Bearer ' + api_key})
try:
    with urlopen(request, timeout=120) as response:
        result = response.read()
        if response.status != 200 or response.headers.get_content_type() != 'application/xml':
            raise SystemExit('The API did not return invoice XML.')
except HTTPError as error:
    sys.stderr.write(f'Invoice request failed (HTTP {error.code}): {error.read().decode("utf-8", errors="replace")}\n')
    raise SystemExit(1) from error
except URLError as error:
    raise SystemExit(f'Cannot reach the invoice API: {error.reason}') from error
destination.write_bytes(result)
print(f'Validated invoice XML written to {destination}')
