"""Complete the business context of project fixtures using KoSIT's pinned schema order."""
import hashlib
import json
from functools import lru_cache
from pathlib import Path
from xml.etree import ElementTree as ET

XS = "{http://www.w3.org/2001/XMLSchema}"
UBL = "urn:oasis:names:specification:ubl:schema:xsd:"
CII = "urn:un:unece:uncefact:data:standard:"
NS = {"cac": UBL+"CommonAggregateComponents-2", "cbc": UBL+"CommonBasicComponents-2",
      "rsm": CII+"CrossIndustryInvoice:100", "ram": CII+"ReusableAggregateBusinessInformationEntity:100",
      "udt": CII+"UnqualifiedDataType:100", "qdt": CII+"QualifiedDataType:100"}
PROCESS = "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0"
ACCOUNT = "DE89370400440532013000"


def qualified(name, owner=None):
    if ":" in name:
        prefix, local = name.split(":")
        return "{"+NS[prefix]+"}"+local
    return "{"+owner+"}"+name


class SchemaOrder:
    def __init__(self, resources):
        self.types = {}
        self.global_types = {}
        directories = ("ubl/2.1/xsd", "cii/16b/xsd")
        for directory in directories:
            for path in sorted((resources/directory).rglob("*.xsd")):
                schema = ET.parse(path).getroot()
                owner = schema.get("targetNamespace")
                for group in schema.findall(XS+"complexType"):
                    fields = {}
                    for child in group.findall(XS+"sequence/"+XS+"element") + group.findall(XS+"choice/"+XS+"element"):
                        if child.get("ref"):
                            prefix = child.get("ref").partition(":")[0]
                            if prefix not in NS:
                                continue
                            tag = qualified(child.get("ref"))
                            fields[tag] = None
                        elif child.get("name"):
                            tag = qualified(child.get("name"), owner)
                            try:
                                fields[tag] = qualified(child.get("type"), owner) if child.get("type") else None
                            except KeyError:
                                fields[tag] = None
                    if fields:
                        self.types[qualified(group.get("name"), owner)] = fields
                for element in schema.findall(XS+"element"):
                    if element.get("name") and element.get("type"):
                        try:
                            self.global_types[qualified(element.get("name"),owner)] = qualified(element.get("type"),owner)
                        except KeyError:
                            pass

    def path(self, root, path, *, match=None, value=None, attrs=None):
        """Add missing children in declaration order. Preserve existing business values."""
        node, typ = root, self.global_types[root.tag]
        for position, name in enumerate(path.split("/")):
            tag = qualified(name)
            fields = self.types[typ]
            local_type = fields[tag]
            child = next((child for child in node.findall(tag)
                          if not match or position != match[0] or match[1](child)), None)
            if child is None:
                child = ET.Element(tag)
                order = list(fields)
                later = set(order[order.index(tag)+1:])
                index = next((i for i, current in enumerate(node) if current.tag in later), len(node))
                node.insert(index, child)
            node = child
            typ = local_type or self.global_types.get(tag)
        if value is not None and not (node.text or "").strip():
            node.text = value
        for key, val in (attrs or {}).items():
            if not node.get(key):
                node.set(key, val)
        return node


def complete(schema, data, cvd):
    root = ET.fromstring(data)

    def put(path, value=None, **options):
        return schema.path(root, path, value=value, **options)

    if root.tag.startswith("{"+NS["rsm"]+"}"):
        tx = "rsm:SupplyChainTradeTransaction/"
        agreement = tx+"ram:ApplicableHeaderTradeAgreement/"
        settlement = tx+"ram:ApplicableHeaderTradeSettlement/"
        product = tx+"ram:IncludedSupplyChainTradeLineItem/ram:SpecifiedTradeProduct/"
        put("rsm:ExchangedDocumentContext/ram:BusinessProcessSpecifiedDocumentContextParameter/ram:ID", PROCESS)
        put(agreement+"ram:BuyerReference", "BUY-2026")
        for role, identifier in (("SellerTradeParty","5790000435968"),("BuyerTradeParty","5790000435975")):
            put(agreement+"ram:"+role+"/ram:URIUniversalCommunication/ram:URIID", identifier, attrs={"schemeID":"0088"})
        contact = agreement+"ram:SellerTradeParty/ram:DefinedTradeContact/"
        put(contact+"ram:PersonName", "Invoice desk")
        put(contact+"ram:TelephoneUniversalCommunication/ram:CompleteNumber", "+49 30 12345678")
        put(contact+"ram:EmailURIUniversalCommunication/ram:URIID", "billing@example.invalid")
        means = settlement+"ram:SpecifiedTradeSettlementPaymentMeans/"
        method = put(means+"ram:TypeCode", "30")
        if method.text in ("30","58"):
            account = "ram:PayeePartyCreditorFinancialAccount"
            existing = root.find(means+account, NS)
            if existing is None or not any(existing.find("ram:"+key,NS) is not None for key in ("IBANID","ProprietaryID")):
                put(means+account+"/ram:IBANID", ACCOUNT)
        delivery = tx+"ram:ApplicableHeaderTradeDelivery/"
        put(delivery+"ram:ActualDeliverySupplyChainEvent/ram:OccurrenceDateTime/udt:DateTimeString", "20261001", attrs={"format":"102"})
        if cvd:
            put(agreement+"ram:ContractReferencedDocument/ram:IssuerAssignedID", "CON-42")
            doc = agreement+"ram:AdditionalReferencedDocument/"
            tender = (2, lambda node: node.findtext("ram:TypeCode", namespaces=NS) == "50")
            put(doc+"ram:TypeCode", "50", match=tender)
            put(doc+"ram:IssuerAssignedID", "LOT-1", match=tender)
            cls = product+"ram:DesignatedProductClassification/ram:ClassCode"
            vehicle = (3, lambda node: node.find("ram:ClassCode[@listID='CVD']", NS) is not None)
            put(cls, "M1", attrs={"listID":"CVD"}, match=vehicle)
            prop = product+"ram:ApplicableProductCharacteristic/"
            cva = (3, lambda node: node.findtext("ram:Description", namespaces=NS) == "cva")
            put(prop+"ram:Description", "cva", match=cva)
            put(prop+"ram:Value", "clean", match=cva)
    else:
        put("cbc:BuyerReference", "BUY-2026")
        contact = "cac:AccountingSupplierParty/cac:Party/cac:Contact/"
        put(contact+"cbc:Name", "Invoice desk")
        put(contact+"cbc:Telephone", "+49 30 12345678")
        put(contact+"cbc:ElectronicMail", "billing@example.invalid")
        method = put("cac:PaymentMeans/cbc:PaymentMeansCode", "30")
        if method.text in ("30","58"):
            account = put("cac:PaymentMeans/cac:PayeeFinancialAccount/cbc:ID", ACCOUNT)
            if method.text == "58" and account.text == "1234567891234":
                account.text = ACCOUNT
        if cvd:
            put("cac:ContractDocumentReference/cbc:ID", "CON-42")
            put("cac:OriginatorDocumentReference/cbc:ID", "LOT-1")
            line = "cac:InvoiceLine" if root.tag.endswith("}Invoice") else "cac:CreditNoteLine"
            item = line+"/cac:Item/"
            vehicle = (2, lambda n: n.find("cbc:ItemClassificationCode[@listID='CVD']",NS) is not None)
            put(item+"cac:CommodityClassification/cbc:ItemClassificationCode", "M1", attrs={"listID":"CVD"}, match=vehicle)
            prop = item+"cac:AdditionalItemProperty/"
            cva = (2, lambda n: n.findtext("cbc:Name",namespaces=NS) == "cva")
            put(prop+"cbc:Name", "cva", match=cva)
            put(prop+"cbc:Value", "clean", match=cva)
    return ET.tostring(root, encoding="utf-8", xml_declaration=True)


@lru_cache(maxsize=1)
def ci_schema():
    source = Path("var/ci/extracted/xrechnung-3.0.2-validator-configuration-2026-08-31/resources")
    return SchemaOrder(source)


def materialize_examples(resources):
    schema = SchemaOrder(resources)
    for folder in ("xrechnung-ubl-invoice", "xrechnung-ubl-creditnote", "xrechnung-cii"):
        directory = Path("tests/Conformance/generated")/folder
        manifest = directory/"manifest.json"
        document = json.loads(manifest.read_text())
        for original, name in (("baseline.xml","positive-complete.xml"),("invalid-currency.xml","invalid-currency-with-contact.xml"),
                               ("invalid-unit.xml","warning-unit-code.xml")):
            data = complete(schema, (directory/original).read_bytes(), False)
            (directory/name).write_bytes(data)
            row = next(item for item in document["cases"] if item["path"] in (original, name))
            row.update(path=name, xmlSha256=hashlib.sha256(data).hexdigest())
        # KoSIT downgrades BR-CL-23 from fatal to warning in these three scenarios.
        # With the mandatory business context present this finding alone allows acceptance.
        for row in document["cases"]:
            if row.get("expectedRule") == "BR-CL-23":
                row["expectedSeverity"] = "warning"
                row["expectedValid"] = True
        manifest.write_text(json.dumps(document, indent=2)+"\n")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description="Materialize the public XRechnung quickstart examples from their attributed seeds.")
    parser.add_argument("resources", type=Path, help="resources directory of the pinned extracted KoSIT configuration")
    materialize_examples(parser.parse_args().resources)
