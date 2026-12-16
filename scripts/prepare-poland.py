"""Provision original Ministry FA(3) files without redistributing them."""
import hashlib
from pathlib import Path
import urllib.request
import sys
import time

TYPES = 'https://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/DefinicjeTypy/'
ASSETS = {
    'https://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd': 'b646b6b525f51adf1bb2545f111fc8ca6e7aa6dd2f98948f1667d3695c06d958',
    TYPES+'StrukturyDanych_v10-0E.xsd': '1137ce6e3c11c2b9ef3f05e4e72d6dcd6b4fa94908ea558f2ba15de0259bb2aa',
    TYPES+'ElementarneTypyDanych_v10-0E.xsd': '8a531cb181d3e298d11b28766655ae91fee2d7851440095932ffc82137ed2be1',
    TYPES+'KodyKrajow_v10-0E.xsd': '1d41a1b3184188f2d20a51d3afde26204dda182ec5dacf018204dcc9870dc644',
}
if '--example' in sys.argv:
    ASSETS['https://raw.githubusercontent.com/CIRFMF/ksef-client-csharp/2.11.0/KSeF.Client.Tests.Core/Templates/invoice-template-fa-3.xml'] = '9057355fdf2143415a3f4a6639a0664c203eb5fa7505da8439800802316b876b'

if __name__ == '__main__':
    root = Path(sys.argv[1])
    root.mkdir(exist_ok=True, parents=True)
    for url, digest in ASSETS.items():
        dest = root / url.split('/')[-1]
        if dest.exists() and hashlib.sha256(dest.read_bytes()).hexdigest() == digest:
            continue
        for attempt in range(3):
            try:
                with urllib.request.urlopen(url, timeout=30) as response:
                    data = response.read(2_000_001)
                break
            except OSError:
                if attempt == 2:
                    raise
                time.sleep(3)
        if hashlib.sha256(data).hexdigest() != digest:
            raise SystemExit(f'Unexpected asset digest for {url}')
        dest.write_bytes(data)
