"""Exercise the annex layout without distributing any workbook data."""
import io
from pathlib import Path
import runpy
import zipfile

ROOT = Path(__file__).resolve().parents[3]
audit = runpy.run_path(str(ROOT / "scripts/audit-france-rule-references.py"))
NS = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"


def extract(cdar_column):
    content = io.BytesIO()
    with zipfile.ZipFile(content, "w") as archive:
        strings = ["BR-FR-01", "BR-FR-CPRO-11", "BR-FR-CDV-01", "See BR-FR-CPRO-00", "BR-FR-CPRO-00"]
        archive.writestr("xl/sharedStrings.xml", f'<sst xmlns="{NS}">' +
                         "".join(f"<si><t>{s}</t></si>" for s in strings) + "</sst>")
        for sheet, column, index in [(4, "A", 0), (5, "A", 1), (20, cdar_column, 2)]:
            archive.writestr(f"xl/worksheets/sheet{sheet}.xml", f"""
                <worksheet xmlns="{NS}"><sheetData><row r="2">
                  <c r="{column}2" t="s"><v>{index}</v></c>
                  <c r="D2" t="s"><v>3</v></c>
                  <c r="K2" t="s"><v>4</v></c>
                </row></sheetData></worksheet>""")
    with zipfile.ZipFile(content) as workbook:
        return audit["rule_texts"](workbook)


rules, ambiguous, groups = extract("B")
if ambiguous or len(rules) != 3 or groups != {
    "invoice": ["BR-FR-01"], "chorus-pro": ["BR-FR-CPRO-11"], "cdar": ["BR-FR-CDV-01"]
}:
    raise AssertionError("Only rule ID columns may contribute to the inventory")
try:
    extract("C")
except ValueError as exc:
    if "cdar" not in str(exc):
        raise
else:
    raise AssertionError("A missing CDAR identifier column must interrupt the inventory")
