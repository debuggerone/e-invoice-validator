#!/usr/bin/env python3
"""Create category-specific tax rule hypotheses from project-authored seeds.

Inventory membership is not proof of execution; all generated entries remain unverified.
"""
import copy
import hashlib
import importlib.util
import json
import re
from pathlib import Path
from xml.etree import ElementTree as ET

spec = importlib.util.spec_from_file_location('business_tax', 'scripts/materialize-business-tax-witnesses.py')
b = importlib.util.module_from_spec(spec); spec.loader.exec_module(b)
RAM, RSM, UDT, CAC, CBC = b.RAM, b.RSM, b.UDT, b.CAC, b.CBC
GROUPS = {'S':'S','AE':'AE','E':'E','Z':'Z','G':'G','IC':'K','IG':'L','IP':'M','AF':'L','AG':'M','O':'O'}
PROFILES = b.PROFILES + ('zugferd-extended',)


def parts(doc, syntax):
    if syntax == 'cii':
        trans = doc.find(RSM+'SupplyChainTradeTransaction'); line = trans.find(RAM+'IncludedSupplyChainTradeLineItem'); settlement = trans.find(RAM+'ApplicableHeaderTradeSettlement')
        agreement = trans.find(RAM+'ApplicableHeaderTradeAgreement')
        return {'line':line, 'line_tax':line.find(RAM+'SpecifiedLineTradeSettlement/'+RAM+'ApplicableTradeTax'), 'tax':settlement.find(RAM+'ApplicableTradeTax'),
                'settlement':settlement, 'seller':agreement.find(RAM+'SellerTradeParty'), 'buyer':agreement.find(RAM+'BuyerTradeParty')}
    line = doc.find(CAC+'InvoiceLine')
    if line is None: line = doc.find(CAC+'CreditNoteLine')
    subtotal = doc.find(CAC+'TaxTotal/'+CAC+'TaxSubtotal')
    return {'line':line,'line_tax':line.find(CAC+'Item/'+CAC+'ClassifiedTaxCategory'),'tax':subtotal.find(CAC+'TaxCategory'),
            'settlement':doc,'seller':doc.find(CAC+'AccountingSupplierParty/'+CAC+'Party'),'buyer':doc.find(CAC+'AccountingCustomerParty/'+CAC+'Party')}


def set_reason(tax, syntax, present):
    name = RAM+'ExemptionReason' if syntax == 'cii' else CBC+'TaxExemptionReason'
    current = tax.find(name)
    if current is not None: tax.remove(current)
    if present:
        node = ET.Element(name); node.text = 'Example tax exemption'
        anchor = tax.find(RAM+'BasisAmount' if syntax == 'cii' else CAC+'TaxScheme')
        tax.insert(list(tax).index(anchor),node)


def remove_vat(party, syntax):
    if syntax == 'cii':
        for node in list(party.findall(RAM+'SpecifiedTaxRegistration')): party.remove(node)
    else:
        for node in list(party.findall(CAC+'PartyTaxScheme')): party.remove(node)


def add_vat(party, syntax):
    if syntax == 'cii':
        registration = ET.SubElement(party,RAM+'SpecifiedTaxRegistration'); ET.SubElement(registration,RAM+'ID',{'schemeID':'VA'}).text = 'DE123456789'
    else:
        registration = ET.Element(CAC+'PartyTaxScheme'); ET.SubElement(registration,CBC+'CompanyID').text = 'DE123456789'
        scheme = ET.SubElement(registration,CAC+'TaxScheme'); ET.SubElement(scheme,CBC+'ID').text = 'VAT'
        legal = party.find(CAC+'PartyLegalEntity'); party.insert(list(party).index(legal) if legal is not None else len(party),registration)


def make(seed, syntax, group, number, outcome):
    if group == 'O' and number in ('11','12','13','14'):
        doc = make(seed,syntax,'O',{'11':'01','12':'01','13':'03','14':'04'}[number],'success'); p = parts(doc,syntax)
        if outcome == 'error':
            if number == '11':
                if syntax == 'cii':
                    extra = copy.deepcopy(p['tax']); extra.find(RAM+'CategoryCode').text = 'S'; extra.find(RAM+'BasisAmount').text = '0.00'; set_reason(extra,syntax,False)
                    p['settlement'].insert(list(p['settlement']).index(p['tax'])+1,extra)
                else:
                    total = doc.find(CAC+'TaxTotal'); extra = copy.deepcopy(total.find(CAC+'TaxSubtotal')); tax = extra.find(CAC+'TaxCategory'); tax.find(CBC+'ID').text = 'S'; set_reason(tax,syntax,False); extra.find(CBC+'TaxableAmount').text = '0.00'; total.append(extra)
            elif number == '12':
                extra = copy.deepcopy(p['line'])
                if syntax == 'cii':
                    extra.find(RAM+'AssociatedDocumentLineDocument/'+RAM+'LineID').text = '2'; extra.find(RAM+'SpecifiedLineTradeSettlement/'+RAM+'ApplicableTradeTax/'+RAM+'CategoryCode').text = 'S'
                    extra.find(RAM+'SpecifiedLineTradeSettlement/'+RAM+'SpecifiedTradeSettlementLineMonetarySummation/'+RAM+'LineTotalAmount').text = '0.00'
                    extra.find(RAM+'SpecifiedLineTradeAgreement/'+RAM+'NetPriceProductTradePrice/'+RAM+'ChargeAmount').text = '0.00'
                    transaction = doc.find(RSM+'SupplyChainTradeTransaction'); transaction.insert(list(transaction).index(p['line'])+1,extra)
                else:
                    extra.find(CBC+'ID').text = '2'; extra.find(CAC+'Item/'+CAC+'ClassifiedTaxCategory/'+CBC+'ID').text = 'S'; extra.find(CBC+'LineExtensionAmount').text = '0.00'; extra.find(CAC+'Price/'+CBC+'PriceAmount').text = '0.00'; doc.insert(list(doc).index(p['line'])+1,extra)
            else:
                adjustment = p['settlement'].find(RAM+'SpecifiedTradeAllowanceCharge' if syntax == 'cii' else CAC+'AllowanceCharge')
                tax = adjustment.find(RAM+'CategoryTradeTax' if syntax == 'cii' else CAC+'TaxCategory')
                tax.find(RAM+'CategoryCode' if syntax == 'cii' else CBC+'ID').text = 'S'
        return doc
    if group == 'S':
        doc = b.adjustment_case(seed,syntax,number in ('04','07'),'success') if number in ('03','04','06','07') else copy.deepcopy(seed)
        p = parts(doc,syntax)
        if outcome == 'error':
            if number == '01':
                if syntax == 'cii': p['tax'].find(RAM+'CategoryCode').text='E'
                else: doc.find(CAC+'TaxTotal').remove(doc.find(CAC+'TaxTotal/'+CAC+'TaxSubtotal'))
            elif number in ('02','03','04'): remove_vat(p['seller'],syntax)
            elif number == '05': p['line_tax'].find(RAM+'RateApplicablePercent' if syntax == 'cii' else CBC+'Percent').text = '0'
            elif number in ('06','07'):
                adjustment = p['settlement'].find(RAM+'SpecifiedTradeAllowanceCharge' if syntax == 'cii' else CAC+'AllowanceCharge')
                tax = adjustment.find(RAM+'CategoryTradeTax' if syntax == 'cii' else CAC+'TaxCategory')
                tax.find(RAM+'RateApplicablePercent' if syntax == 'cii' else CBC+'Percent').text = '0'
            elif number == '10': set_reason(p['tax'],syntax,True)
        return doc
    # The pinned 1.3.17 CII source and compiled stylesheet both select L for BR-IP;
    # the UBL binding selects M. Keep the two source bindings distinct.
    category = {'IP':'L','IG':'M'}.get(group, GROUPS[group]) if syntax == 'cii' else GROUPS[group]
    doc = b.make_case(seed,syntax,category,'01','success'); p = parts(doc,syntax)
    if syntax == 'cii' and group in ('IP','AF'):
        # The pinned CII IP/AF rules require strictly positive rates.
        p['line_tax'].find(RAM+'RateApplicablePercent').text = '19'
        p['tax'].find(RAM+'RateApplicablePercent').text = '19'
        p['tax'].find(RAM+'CalculatedAmount').text = '19.00'
        sums=p['settlement'].find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
        sums.find(RAM+'TaxTotalAmount').text='19.00'
        sums.find(RAM+'GrandTotalAmount').text='119.00'
        sums.find(RAM+'DuePayableAmount').text='119.00'
    if group in ('G','IC','O'): set_reason(p['tax'],syntax,True)
    if group in ('IP','IG','AF','AG','Z'): set_reason(p['tax'],syntax,False)
    cii_identity=(seed.find(RSM+'ExchangedDocumentContext/'+RAM+'GuidelineSpecifiedDocumentContextParameter/'+RAM+'ID').text if syntax=='cii' else None)
    ferd_restricted = cii_identity in ('urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic','urn:cen.eu:en16931:2017') and syntax=='cii'
    if syntax == 'cii' and group in ('AE','E','G','IC','O') and not ferd_restricted:
        header_reason = p['tax'].find(RAM+'ExemptionReason')
        if header_reason is not None:
            line_reason = ET.Element(RAM+'ExemptionReason'); line_reason.text = header_reason.text
            p['line_tax'].insert(list(p['line_tax']).index(p['line_tax'].find(RAM+'CategoryCode')),line_reason)
    if group in ('AE','IC') and syntax == 'cii' and not p['buyer'].findall(RAM+'SpecifiedTaxRegistration'): add_vat(p['buyer'],syntax)
    if group == 'O':
        remove_vat(p['seller'],syntax); remove_vat(p['buyer'],syntax)
        # Removing VAT registrations must not also remove the seller's only
        # business identifier required by BR-CO-26.
        if syntax == 'cii' and p['seller'].find(RAM+'ID') is None:
            identifier=ET.Element(RAM+'ID');identifier.text='SELLER-001';p['seller'].insert(0,identifier)
        for node in (p['line_tax'],p['tax']):
            rate = node.find(RAM+'RateApplicablePercent' if syntax == 'cii' else CBC+'Percent')
            if rate is not None: node.remove(rate)
    if group == 'IC' and syntax == 'cii':
        transaction=doc.find(RSM+'SupplyChainTradeTransaction');delivery=transaction.find(RAM+'ApplicableHeaderTradeDelivery')
        if number!='12' and delivery.find(RAM+'ShipToTradeParty') is None:
            ship=ET.Element(RAM+'ShipToTradeParty');address=ET.SubElement(ship,RAM+'PostalTradeAddress');ET.SubElement(address,RAM+'CountryID').text='DE';delivery.insert(0,ship)
        if number!='11' and delivery.find(RAM+'ActualDeliverySupplyChainEvent') is None:
            event=ET.SubElement(delivery,RAM+'ActualDeliverySupplyChainEvent');date=ET.SubElement(event,RAM+'OccurrenceDateTime');ET.SubElement(date,UDT+'DateTimeString',{'format':'102'}).text='20260101'
    if group == 'IC' and syntax == 'ubl' and number!='12':
        delivery=doc.find(CAC+'Delivery')
        if delivery is None:
            delivery=ET.Element(CAC+'Delivery');anchor=doc.find(CAC+'PaymentMeans');doc.insert(list(doc).index(anchor),delivery)
        location=delivery.find(CAC+'DeliveryLocation')
        if location is None:location=ET.SubElement(delivery,CAC+'DeliveryLocation')
        address=location.find(CAC+'Address')
        if address is None:address=ET.SubElement(location,CAC+'Address')
        country=address.find(CAC+'Country')
        if country is None:country=ET.SubElement(address,CAC+'Country')
        if country.find(CBC+'IdentificationCode') is None:ET.SubElement(country,CBC+'IdentificationCode').text='DE'
    if group == 'IC' and number in ('11','12'):
        if syntax == 'cii':
            transaction = doc.find(RSM+'SupplyChainTradeTransaction'); delivery = transaction.find(RAM+'ApplicableHeaderTradeDelivery')
            if number == '11':
                period = ET.Element(RAM+'BillingSpecifiedPeriod'); start = ET.SubElement(period,RAM+'StartDateTime')
                ET.SubElement(start,UDT+'DateTimeString',{'format':'102'}).text = '20260101'
                anchor = p['settlement'].find(RAM+'SpecifiedTradePaymentTerms')
                if anchor is None: anchor = p['settlement'].find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
                p['settlement'].insert(list(p['settlement']).index(anchor),period)
                if outcome == 'error':
                    for existing in list(p['settlement'].findall(RAM+'BillingSpecifiedPeriod')): p['settlement'].remove(existing)
                    event=delivery.find(RAM+'ActualDeliverySupplyChainEvent')
                    if event is not None: delivery.remove(event)
            else:
                ship = ET.Element(RAM+'ShipToTradeParty'); delivery.insert(0,ship); address = ET.SubElement(ship,RAM+'PostalTradeAddress')
                country = ET.SubElement(address,RAM+'CountryID'); country.text = 'DE'
                if outcome == 'error': delivery.remove(ship)
        else:
            if number == '11':
                period = doc.find(CAC+'InvoicePeriod')
                if period is None: raise ValueError('UBL seed has no invoice period')
                if outcome == 'error': doc.remove(period)
            else:
                delivery = ET.Element(CAC+'Delivery'); location = ET.SubElement(delivery,CAC+'DeliveryLocation')
                address = ET.SubElement(location,CAC+'Address'); country = ET.SubElement(address,CAC+'Country')
                code = ET.SubElement(country,CBC+'IdentificationCode'); code.text = 'DE'
                doc.insert(list(doc).index(doc.find(CAC+'PaymentMeans')),delivery)
                if outcome == 'error': country.remove(code)
        return doc
    if number in ('03','04','06','07'):
        charge = number in ('04','07'); adjustment_doc = b.adjustment_case(seed,syntax,charge,'success'); ap = parts(adjustment_doc,syntax)
        adjustment = ap['settlement'].find(RAM+'SpecifiedTradeAllowanceCharge' if syntax == 'cii' else CAC+'AllowanceCharge')
        adj = copy.deepcopy(adjustment)
        adj_tax = adj.find(RAM+'CategoryTradeTax' if syntax == 'cii' else CAC+'TaxCategory')
        adj_tax.find(RAM+'CategoryCode' if syntax == 'cii' else CBC+'ID').text = category
        rate = adj_tax.find(RAM+'RateApplicablePercent' if syntax == 'cii' else CBC+'Percent')
        if group == 'O': adj_tax.remove(rate)
        else: rate.text = '19' if syntax == 'cii' and group in ('IP','AF') else '0'
        if syntax == 'cii':
            terms = p['settlement'].find(RAM+'SpecifiedTradePaymentTerms'); sums = p['settlement'].find(RAM+'SpecifiedTradeSettlementHeaderMonetarySummation')
            p['settlement'].insert(list(p['settlement']).index(terms if terms is not None else sums),adj)
            value = '110.00' if charge else '90.00'
            p['tax'].find(RAM+'BasisAmount').text = value
            total = ET.Element(RAM+('ChargeTotalAmount' if charge else 'AllowanceTotalAmount')); total.text = '10.00'
            sums.insert(list(sums).index(sums.find(RAM+'TaxBasisTotalAmount')),total)
            for name in ('TaxBasisTotalAmount','GrandTotalAmount','DuePayableAmount'): sums.find(RAM+name).text = value
        else:
            total = doc.find(CAC+'TaxTotal'); doc.insert(list(doc).index(total),adj)
            value = '110.00' if charge else '90.00'; total.find(CAC+'TaxSubtotal/'+CBC+'TaxableAmount').text = value
            sums = doc.find(CAC+'LegalMonetaryTotal'); adjustment_total = ET.Element(CBC+('ChargeTotalAmount' if charge else 'AllowanceTotalAmount'),{'currencyID':'EUR'}); adjustment_total.text = '10.00'
            sums.insert(list(sums).index(sums.find(CBC+'PayableAmount')),adjustment_total)
            for name in ('TaxExclusiveAmount','TaxInclusiveAmount','PayableAmount'): sums.find(CBC+name).text = value
        if outcome == 'error':
            if number in ('03','04'):
                if group == 'O': add_vat(p['seller'],syntax)
                else: remove_vat(p['seller'],syntax)
            elif group == 'O':
                added = ET.Element(RAM+'RateApplicablePercent' if syntax == 'cii' else CBC+'Percent'); added.text = '0'
                if syntax == 'cii': adj_tax.append(added)
                else: adj_tax.insert(list(adj_tax).index(adj_tax.find(CAC+'TaxScheme')),added)
            else: rate.text = '-1' if group in ('IP','IG','AF','AG') else '5'
        return doc
    if outcome == 'error':
        if number == '01':
            if group == 'O':
                if syntax == 'cii':
                    # The CII assertion requires an O breakdown but no O line.
                    p['line_tax'].find(RAM+'CategoryCode').text='S'
                else:
                    # The UBL assertion counts header O breakdowns and requires
                    # exactly one; retain the O line and create a second one.
                    total = doc.find(CAC+'TaxTotal')
                    total.append(copy.deepcopy(total.find(CAC+'TaxSubtotal')))
            elif syntax == 'cii':
                # FeRD requires a header tax group in XSD. Keep it but change
                # its category so the line's category has no matching group.
                p['tax'].find(RAM+'CategoryCode').text='E' if category!='E' else 'Z'
            else: doc.find(CAC+'TaxTotal').remove(doc.find(CAC+'TaxTotal/'+CAC+'TaxSubtotal'))
        elif number == '02':
            if group == 'O': add_vat(p['seller'],syntax)
            else: remove_vat(p['seller'],syntax)
        elif number == '05':
            rate = p['line_tax'].find(RAM+'RateApplicablePercent' if syntax == 'cii' else CBC+'Percent')
            if group == 'O':
                added = ET.Element(RAM+'RateApplicablePercent' if syntax == 'cii' else CBC+'Percent'); added.text = '0'
                if syntax == 'cii': p['line_tax'].append(added)
                else: p['line_tax'].insert(list(p['line_tax']).index(p['line_tax'].find(CAC+'TaxScheme')),added)
            else: rate.text = '-1' if group in ('IP','IG','AF','AG') else '5'
        elif number == '08':
            (p['tax'].find(RAM+'BasisAmount') if syntax == 'cii' else doc.find(CAC+'TaxTotal/'+CAC+'TaxSubtotal/'+CBC+'TaxableAmount')).text = '102.00'
        elif number == '09':
            (p['tax'].find(RAM+'CalculatedAmount') if syntax == 'cii' else doc.find(CAC+'TaxTotal/'+CAC+'TaxSubtotal/'+CBC+'TaxAmount')).text = '1.00'
        elif number == '10': set_reason(p['tax'],syntax,group in ('IP','IG','AF','AG','Z'))
    return doc


def main():
    for profile in PROFILES:
        syntax = 'ubl' if '-ubl-' in profile else 'cii'; folder = b.ROOT/profile/'rule-complex'
        seed_file = folder/('BR-FXEXT-S-09b-success.xml' if profile == 'zugferd-extended' else 'BR-S-09-success.xml')
        seed = b.select_profile(ET.parse(seed_file).getroot(),profile); source_file = next(b.INV.glob(profile+'-source-runtime-*.json')); source = json.loads(source_file.read_text())
        if profile == 'zugferd-basic-wl':
            # A temporary line drives shared construction; remove it from every
            # output because BASIC WL does not represent invoice line groups.
            line_seed = ET.parse(b.ROOT/'zugferd-basic'/'rule-complex'/'BR-S-09-success.xml').getroot()
            line = line_seed.find(RSM+'SupplyChainTradeTransaction/'+RAM+'IncludedSupplyChainTradeLineItem')
            seed.find(RSM+'SupplyChainTradeTransaction').insert(0,copy.deepcopy(line))
        rows = source.get('rule_ids',source.get('cen_rule_ids',[])) + source.get('xrechnung_rule_ids',[]); by_id = {x['id']:x for x in rows}
        overrides = {x['rule_id']:x['level'] for x in source.get('scenario',{}).get('report_level_overrides',[])}
        manifest_path = folder/'manifest.json'; manifest = json.loads(manifest_path.read_text()); cases = []
        for group in GROUPS:
            for number in ('01','02','03','04','05','06','07','08','09','10','11','12','13','14'):
                if number in ('11','12') and group not in ('IC','O'): continue
                if number in ('13','14') and group != 'O': continue
                if profile == 'zugferd-basic-wl' and number not in ('03','04','06','07','09','10','11','12','13','14'): continue
                if group == 'S' and number in ('08','09'): continue
                variants = ['BR-'+group+'-'+number]
                if profile == 'zugferd-extended' and number == '01': variants = ['BR-FXEXT-'+group+'-01']
                if profile == 'zugferd-extended' and number == '08': variants = ['BR-FXEXT-'+group+'-08ini','BR-FXEXT-'+group+'-08rev','BR-FXEXT-'+group+'-08b']
                for rule_id in variants:
                    info = by_id.get(rule_id)
                    if not info or not info.get('runtime'): continue
                    severity = (overrides.get(rule_id) or info['runtime'][0].get('severity') or 'fatal').replace('fatal','error')
                    for outcome in ('success','error'):
                        document = make(seed,syntax,group,number,outcome)
                        if profile == 'zugferd-basic-wl':
                            transaction = document.find(RSM+'SupplyChainTradeTransaction')
                            for line in list(transaction.findall(RAM+'IncludedSupplyChainTradeLineItem')): transaction.remove(line)
                        xml = ET.tostring(document,encoding='utf-8',xml_declaration=True)
                        name = rule_id+'-active-'+outcome+'.xml'; (folder/name).write_bytes(xml)
                        cases.append({'path':name,'sha256':hashlib.sha256(xml).hexdigest(),'expectedRule':rule_id,'expectedRuleOutcome':outcome,
                            'expectedSeverity':severity if outcome == 'error' else None,'sourceInventory':str(source_file),
                            'sourceRuntimeSha256':source.get('runtime_asset',source.get('cen_bundled_runtime',{})).get('sha256'),
                            'seed':str(seed_file),'verified':False,'qualification':'Target category and required line or document adjustment are present; negative changes the assertion condition. Independent synthetic hypothesis; XSD, rule outcome and unrelated diagnostics are unverified.'})
        paths = {x['path'] for x in cases}; manifest['cases'] = [x for x in manifest['cases'] if x['path'] not in paths] + cases
        manifest_path.write_text(json.dumps(manifest,indent=2)+'\n')

    # This is an inventory of candidates, not an assertion that the cases pass or
    # that an uncovered rule is unreachable. Include line-free profiles as well.
    for profile in PROFILES + ('zugferd-minimum',):
        source_file = next(b.INV.glob(profile+'-source-runtime-*.json')); source = json.loads(source_file.read_text())
        rows = source.get('rule_ids',source.get('cen_rule_ids',[])) + source.get('xrechnung_rule_ids',[])
        ids = sorted({row['id'] for row in rows if row.get('runtime') and re.match(r'^BR-(?:FXEXT-)?(?:S|AE|E|Z|G|IC|IG|IP|AF|AG|L|M|O|K)-',row['id'])})
        folder = b.ROOT/profile
        covered = set()
        for manifest_path in folder.glob('rule-complex/manifest.json'):
            manifest = json.loads(manifest_path.read_text())
            by_rule = {}
            for case in manifest.get('cases',[]):
                rule = case.get('expectedRule'); outcome = case.get('expectedRuleOutcome')
                if rule and outcome in ('success','error'): by_rule.setdefault(rule,set()).add(outcome)
            covered.update(rule for rule,outcomes in by_rule.items() if outcomes == {'success','error'})
        report = {'profile':profile,'sourceInventory':str(source_file),'qualification':'Candidate pairs listed by the rule-complex manifest only; no rule execution or reachability proof.',
                  'pairedCandidates':sorted(set(ids)&covered),'withoutCandidatePair':sorted(set(ids)-covered)}
        (b.INV/(profile+'-tax-group-candidate-gaps.json')).write_text(json.dumps(report,indent=2)+'\n')

if __name__ == '__main__': main()
