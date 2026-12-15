"""Independent preconditions for the pinned French annex replay. Never publish XML values."""
import xml.etree.ElementTree as ET

RAM = '{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
CAC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
CBC = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'


def expected_finding(number, case, root):
    # The recipient list omits the very role required by the platform identity rule.
    if case == 'cdar-supplement' and number in {0, 1, 7, 8}:
        if not any(p.findtext(RAM + 'RoleCode') == 'DFH' and
                   p.findtext(RAM + 'GlobalID[@schemeID="0238"]') == '0000'
                   for p in root.iter(RAM + 'RecipientTradeParty')):
            raise ValueError('Expected platform identity missing')
        return 3, 'information', 'BR-FR-CDV-CL-04', 'incomplete-role-conflict'
    # Directory membership alone cannot authenticate a representative relationship.
    if case == 'invoice-supplement' and number in {11, 12, 13, 14, 15}:
        if not any(e.get('schemeID') == '0231' and e.text for e in root.iter()):
            raise ValueError('Expected single taxable entity missing')
        return 3, 'information', 'BR-FR-CO-15', 'incomplete-representative-evidence'
    # In these examples DETAIL lines carry the mandatory prefix, but GROUP lines omit it.
    if case == 'multiseller-supplement' and 27 <= number <= 35:
        cii = root.tag.endswith('}CrossIndustryInvoice')
        return 2 if cii else 3, 'error', 'BR-FR-MV-08', 'rejected-group-prefix' if cii else 'incomplete-gross-and-rejected-prefix'
    return None


def supply_group_tags(root):
    """Build a positive control for MV-08 without changing any detail line or original file."""
    changed = 0
    for line in root.iter(RAM + 'IncludedSupplyChainTradeLineItem'):
        if line.findtext(RAM + 'AssociatedDocumentLineDocument/' + RAM + 'LineStatusReasonCode') != 'GROUP':
            continue
        settlement = line.find(RAM + 'SpecifiedLineTradeSettlement')
        ids = [r.findtext(RAM + 'IssuerAssignedID') for r in settlement.findall(RAM + 'AdditionalReferencedDocument')
               if r.findtext(RAM + 'ReferenceTypeCode') == 'AFL']
        tax = settlement.find(RAM + 'ApplicableTradeTax')
        if tax is None:
            tax = ET.SubElement(settlement, RAM + 'ApplicableTradeTax')
        add_tag(tax, RAM + 'ExemptionReason', ids)
        changed += 1
    for line in root.findall(CAC + 'InvoiceLine'):
        if not any(s.text == 'GROUP' for s in line.iter(CBC + 'DocumentStatusCode')):
            continue
        ids = [ref.text for ref in line.findall(CAC + 'DocumentReference/' + CBC + 'ID[@schemeID="AFL"]')]
        item = line.find(CAC + 'Item')
        tax = item.find(CAC + 'ClassifiedTaxCategory')
        if tax is None:
            tax = ET.SubElement(item, CAC + 'ClassifiedTaxCategory')
        add_tag(tax, CBC + 'TaxExemptionReason', ids)
        changed += 1
    if changed != 2:
        raise ValueError('Unexpected group count')


def add_tag(tax, field, ids):
    if len(ids) != 1 or not ids[0] or tax.find(field) is not None:
        raise ValueError('Unexpected group tax data')
    ET.SubElement(tax, field).text = '#' + ids[0] + '#'
