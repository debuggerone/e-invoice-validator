#!/usr/bin/env bash
set -euE
trap 'echo "CLI smoke failed at line $LINENO" >&2' ERR

python3 tests/Smoke/cli-routing.py "$(command -v dotnet)" "$PWD/src/EInvoice.Cli/bin/Debug/${EInvoiceTargetFramework:-net10.0}/EInvoice.Cli.dll"
python3 tests/Smoke/France/french-external-evidence-cli.py "$(command -v dotnet)" "$PWD/src/EInvoice.Cli/bin/Debug/${EInvoiceTargetFramework:-net10.0}/EInvoice.Cli.dll"

python3 tests/Smoke/erp-offline-cli.py "$PWD/src/EInvoice.Cli/bin/Debug/${EInvoiceTargetFramework:-net10.0}/EInvoice.Cli.dll"

# Numeric enum values are not part of the CLI contract, including defined values.
for target in 0 999; do
    status=0
    dotnet run --project src/EInvoice.Cli --no-build -- convert "$target" missing.xml output.xml >/dev/null 2>&1 || status=$?
    if [ "$status" -ne 64 ]; then
        echo "Expected usage exit code for target $target, got $status" >&2
        exit 1
    fi
done

# A missing rule package is an operational failure, not a document rejection.
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- validate var/nonexistent-rule-package 1 var/nonexistent-invoice.xml 2>/dev/null) || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected technical failure exit 3, got $status" >&2
    exit 1
fi
printf '%s' "$output" | python3 -c 'import json,sys; assert json.load(sys.stdin)["outcome"] == "incomplete"'

# External group amounts must be an unambiguous string-valued JSON object.
mkdir -p var/ci/cli-context
printf '%s' '<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-12-01</cbc:IssueDate><cac:AccountingSupplierParty><cac:Party><cac:PartyLegalEntity><cbc:CompanyID schemeID="0002">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty></Invoice>' > var/ci/cli-context/identity.xml
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-invoice-1.5-identity-key var/ci/cli-context/identity.xml)
printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin)["identity"]; assert d["InvoiceNumber"] == "INV-1" and d["InvoiceYear"] == 2026 and d["SellerSiren"] == "123456789"'
printf '%s' '<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"/>' > var/ci/cli-context/invoice.xml
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-invoice-1.5-extensions var/ci/cli-context/invoice.xml)
printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["scope"] == "selected-french-extensions-only" and d["extensions"]["Lines"] == []'
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-invoice-1.5-identity-key var/ci/cli-context/invoice.xml >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected missing duplicate-lookup identity to return exit 3, got $status" >&2
    exit 1
fi
printf '%s' '{}' > var/ci/cli-context/gross.json
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-multiseller-1.5-check var/ci/cli-context/invoice.xml --group-gross=var/ci/cli-context/gross.json) || status=$?
if [ "$status" -ne 3 ]; then echo "Expected an unknown process to remain incomplete, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; assert json.load(sys.stdin)["Complete"] is False'
printf '%s' '{"1":"10.00","1":"20.00"}' > var/ci/cli-context/gross.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-multiseller-1.5-check var/ci/cli-context/invoice.xml --group-gross=var/ci/cli-context/gross.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate group gross context to fail with exit 3, got $status" >&2
    exit 1
fi

# Reporting-period context must not silently overwrite duplicate fields or IDs.
printf '%s' '{"inputSha256":"0000000000000000000000000000000000000000000000000000000000000000","byGroup":{"0":{"seller":{"subjectToFrenchVat":true,"subjectToFrenchVat":false}}}}' > var/ci/cli-context/registration-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --seller-declaration --registration-context=var/ci/cli-context/registration-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate registration facts to fail with exit 3, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-payment-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --codelists=var/ci/cli-context/lists.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected a payment code list without a trusted hash to fail with exit 64, got $status" >&2
    exit 1
fi
printf '%s' '{"inputSha256":"0000000000000000000000000000000000000000000000000000000000000000","byGroup":{"0":null,"0":"source-profile"}}' > var/ci/cli-context/source-profiles.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --seller-declaration --source-profiles=var/ci/cli-context/source-profiles.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate source profiles to fail with exit 3, got $status" >&2
    exit 1
fi
printf '%s' '{"inputSha256":"0000000000000000000000000000000000000000000000000000000000000000","byGroup":{"0":{"isServiceOnly":true,"isServiceOnly":false}}}' > var/ci/cli-context/delivery-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2027-09-01 --seller-declaration --delivery-context=var/ci/cli-context/delivery-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate reporting delivery facts to fail with exit 3, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice unused unused --other-processing --schema=unused >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected an invoice schema without a trusted hash to fail with exit 64, got $status" >&2
    exit 1
fi
for precision in 'JPY:-1' 'jpy:0' 'JPY:7' 'JPY:01'; do
    status=0
    dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice unused unused --other-processing "--currency-precision=$precision" >/dev/null 2>&1 || status=$?
    if [ "$status" -ne 64 ]; then
        echo "Expected invalid currency precision to return 64, got $status" >&2
        exit 1
    fi
done
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice unused unused --other-processing --currency-precision=JPY:0 --currency-precision=USD:2 >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected duplicate currency precision to return 64, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice unused unused --other-processing --currency-precision-list=unused >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected a precision list without a trusted hash to return 64, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-cdar unused unused --public-platform --schema=unused >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected a CDAR schema without a trusted hash to fail with exit 64, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-cdar unused unused --public-platform --reference-context=unused >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected CDAR reference context without a subject to fail with exit 64, got $status" >&2
    exit 1
fi
printf '%s' '{"inputSha256":"0000000000000000000000000000000000000000000000000000000000000000","byGroup":{"0":{"sellerOptedForDebits":true,"sellerOptedForDebits":false}}}' > var/ci/cli-context/vat-options.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --seller-declaration --vat-options=var/ci/cli-context/vat-options.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate VAT option facts to fail with exit 3, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-payment-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --schema=var/ci/cli-context/schema >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected payment schema without a trusted hash to fail with exit 64, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --seller-declaration --schema=var/ci/cli-context/schema >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected a schema package without a trusted hash to fail with exit 64, got $status" >&2
    exit 1
fi
printf '%s' '{"inputSha256":"0000000000000000000000000000000000000000000000000000000000000000","currencyByGroup":{"0":"EUR","0":"USD"}}' > var/ci/cli-context/tax-currencies.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --seller-declaration --tax-currencies=var/ci/cli-context/tax-currencies.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate tax-currency evidence to fail with exit 3, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --seller-declaration --codelists=var/ci/cli-context/lists.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected a code-list descriptor without a trusted hash to fail with exit 64, got $status" >&2
    exit 1
fi
printf '%s' '[{"invoiceNumber":"INV-1","invoiceNumber":"INV-2","invoiceYear":2026,"sellerSiren":"123456789"}]' > var/ci/cli-context/prior-identities.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/report.xml --control-date=2026-12-11 --seller-declaration --prior-identities=var/ci/cli-context/prior-identities.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate historical identity fields to fail with exit 3, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice unused unused --other-processing --seller-siren-active --seller-siren-inactive >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected contradictory SIREN directory flags to fail with exit 64, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-cdar unused unused --public-platform --status-time-cet --status-time-not-cet >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected contradictory CDAR time-basis flags to fail with exit 64, got $status" >&2
    exit 1
fi
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-cdar unused unused --public-platform --file=invoice.xml --transport-evidence=unused >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected conflicting CDAR transport contexts to fail with exit 64, got $status" >&2
    exit 1
fi
printf '%s' '<Report><ReportDocument><Id>PAPPF_123</Id><IssueDateTime><DateTimeString>20261210120000</DateTimeString></IssueDateTime><TypeCode>IN</TypeCode><Sender><Id schemeId="0238">1234</Id><RoleCode>WK</RoleCode></Sender><Issuer><RoleCode>SE</RoleCode></Issuer><References><ReportId schemeId="IN">ref</ReportId></References></ReportDocument><TransactionsReport><ReportPeriod><StartDate>20261201</StartDate><EndDate>20261209</EndDate></ReportPeriod></TransactionsReport></Report>' > var/ci/cli-context/report.xml
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-reporting-1.5-check var/ci/cli-context/report.xml --control-date=2026-12-11) || { printf '%s\n' "$output" >&2; exit 1; }
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-reporting-1.5-check var/ci/cli-context/report.xml --control-date=2026-12-10 >/dev/null 2>&1 || status=$?
if [ "$status" -ne 2 ]; then
    echo "Expected reporting creation date on control date to fail with exit 2, got $status" >&2
    exit 1
fi
printf '%s' '<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:AcknowledgementDocument><a:ReferenceReferencedDocument><a:IssuerAssignedID>flow-1</a:IssuerAssignedID><a:ValiditySpecifiedPeriod><a:StartDateTime><u:DateTimeString>20261202</u:DateTimeString></a:StartDateTime><a:EndDateTime><u:DateTimeString>20261231</u:DateTimeString></a:EndDateTime></a:ValiditySpecifiedPeriod></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>' > var/ci/cli-context/cdar.xml
printf '%s' '{"flow-1":{"start":"2026-12-02","end":"2026-12-31"}}' > var/ci/cli-context/periods.json
dotnet run --project src/EInvoice.Cli --no-build -- france-cdar-reporting-periods var/ci/cli-context/cdar.xml var/ci/cli-context/periods.json >/dev/null
printf '%s' '{"flow-1":{"start":"2026-12-01","start":"2026-12-02","end":"2026-12-31"}}' > var/ci/cli-context/periods.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-cdar-reporting-periods var/ci/cli-context/cdar.xml var/ci/cli-context/periods.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate reporting period fields to fail with exit 3, got $status" >&2
    exit 1
fi
printf '%s' '{"flow-1":{"start":"2026-11-01","end":"2026-11-30"},"flow-1":{"start":"2026-12-02","end":"2026-12-31"}}' > var/ci/cli-context/periods.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-cdar-reporting-periods var/ci/cli-context/cdar.xml var/ci/cli-context/periods.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate reporting transmission IDs to fail with exit 3, got $status" >&2
    exit 1
fi

# Invoice business context is hash-bound and duplicate-safe at every object level.
printf '%s' '<Report><TransactionsReport><Invoice><TypeCode>386</TypeCode></Invoice></TransactionsReport></Report>' > var/ci/cli-context/context-report.xml
context_hash=$(sha256sum var/ci/cli-context/context-report.xml | cut -d ' ' -f 1)
printf '{"inputSha256":"%s","byGroup":{"0":{"depositDateKnownAndDifferent":true,"sellerOptedForDebits":true,"vatDueDateLegallyRequired":true}}}' "$context_hash" > var/ci/cli-context/invoice-context.json
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/context-report.xml --control-date=2026-12-11 --seller-declaration --invoice-context=var/ci/cli-context/invoice-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then
    echo "Expected invoice-context rule rejection, got $status" >&2
    exit 1
fi
printf '%s' "$output" | python3 -c 'import json,sys; rules={i.get("Rule") for i in json.load(sys.stdin)["Issues"]}; assert {"FR-PPF-G1-18", "FR-PPF-G1-44", "FR-PPF-G6-11"} <= rules'
printf '{"inputSha256":"%s","byGroup":{"0":{"sellerOptedForDebits":true,"sellerOptedForDebits":false}}}' "$context_hash" > var/ci/cli-context/invoice-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/context-report.xml --control-date=2026-12-11 --seller-declaration --invoice-context=var/ci/cli-context/invoice-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate invoice context to fail with exit 3, got $status" >&2
    exit 1
fi
printf '{"inputSha256":"%s","byGroup":{"0":{"isServiceOnly":false,"deliveryDiffersFromBilling":true,"locationLineIndexes":[0,0]}}}' "$context_hash" > var/ci/cli-context/delivery-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/context-report.xml --control-date=2027-09-01 --seller-declaration --delivery-context=var/ci/cli-context/delivery-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate delivery selectors to fail with exit 3, got $status" >&2
    exit 1
fi
printf '%s' '<Report><TransactionsReport><Invoice><TypeCode>380</TypeCode><Seller><CompanyId schemeId="0227">DEWrong</CompanyId></Seller></Invoice></TransactionsReport></Report>' > var/ci/cli-context/foreign-report.xml
foreign_hash=$(sha256sum var/ci/cli-context/foreign-report.xml | cut -d ' ' -f 1)
printf '{"inputSha256":"%s","byGroup":{"0":{"seller":{"country":"DE","legalName":"Example GmbH"}}}}' "$foreign_hash" > var/ci/cli-context/foreign-context.json
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/foreign-report.xml --control-date=2026-12-11 --seller-declaration --foreign-context=var/ci/cli-context/foreign-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then
    echo "Expected foreign identity rule rejection, got $status" >&2
    exit 1
fi
printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule") == "FR-PPF-G2-19" and "supplied country" in i.get("Message", "") for i in json.load(sys.stdin)["Issues"])'
printf '{"inputSha256":"%s","byGroup":{"0":{"seller":{"country":"DE","country":"FR","legalName":"Example"}}}}' "$foreign_hash" > var/ci/cli-context/foreign-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/foreign-report.xml --control-date=2026-12-11 --seller-declaration --foreign-context=var/ci/cli-context/foreign-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected duplicate foreign identity facts to fail with exit 3, got $status" >&2
    exit 1
fi

# Declarant evidence is shared by payment and transaction flows and cannot contain duplicates.
for report_kind in TransactionsReport PaymentsReport; do
    printf '<Report><ReportDocument><Issuer><Id schemeId="0002">123456789</Id></Issuer></ReportDocument><%s /></Report>' "$report_kind" > var/ci/cli-context/declarant-report.xml
    declarant_hash=$(sha256sum var/ci/cli-context/declarant-report.xml | cut -d ' ' -f 1)
    printf '{"inputSha256":"%s","siren":"123456789","knownToInsee":false}' "$declarant_hash" > var/ci/cli-context/declarant-context.json
    if [ "$report_kind" = TransactionsReport ]; then
        set -- france-transaction-reporting-1.5-composite var/ci/cli-context/declarant-report.xml --control-date=2026-12-11 --seller-declaration --declarant-context=var/ci/cli-context/declarant-context.json
    else
        set -- france-payment-reporting-1.5-composite var/ci/cli-context/declarant-report.xml --control-date=2026-12-11 --declarant-context=var/ci/cli-context/declarant-context.json
    fi
    status=0
    output=$(dotnet run --project src/EInvoice.Cli --no-build -- "$@" 2>/dev/null) || status=$?
    if [ "$status" -ne 2 ]; then echo "Expected declarant rejection for $report_kind, got $status" >&2; exit 1; fi
    printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule") == "FR-PPF-G6-26" and "not known to INSEE" in i.get("Message", "") for i in json.load(sys.stdin)["Issues"])'
    printf '{"inputSha256":"%s","siren":"123456789","knownToInsee":false,"knownToInsee":true}' "$declarant_hash" > var/ci/cli-context/declarant-context.json
    status=0
    dotnet run --project src/EInvoice.Cli --no-build -- "$@" >/dev/null 2>&1 || status=$?
    if [ "$status" -ne 3 ]; then echo "Expected duplicate declarant fact to fail for $report_kind, got $status" >&2; exit 1; fi
done
printf '%s' '<Report><TransactionsReport><Invoice><IncludedNote><Subject>BLU</Subject><Content>Other wording</Content></IncludedNote></Invoice></TransactionsReport></Report>' > var/ci/cli-context/eco-report.xml
eco_hash=$(sha256sum var/ci/cli-context/eco-report.xml | cut -d ' ' -f 1)
printf '{"inputSha256":"%s","isEnvironmentalTaxByNote":{"0":true}}' "$eco_hash" > var/ci/cli-context/eco-context.json
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/eco-report.xml --control-date=2026-12-11 --seller-declaration --eco-note-context=var/ci/cli-context/eco-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then echo "Expected environmental-tax note rejection, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule") == "FR-PPF-G1-52" and "environmental-tax" in i.get("Message", "") for i in json.load(sys.stdin)["Issues"])'
printf '{"inputSha256":"%s","isEnvironmentalTaxByNote":{"0":true,"0":false}}' "$eco_hash" > var/ci/cli-context/eco-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/eco-report.xml --control-date=2026-12-11 --seller-declaration --eco-note-context=var/ci/cli-context/eco-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then echo "Expected duplicate environmental-tax fact to fail, got $status" >&2; exit 1; fi

python3 - <<'PY'
with open('var/ci/cli-context/chorus-many-lines.xml', 'w') as f:
    f.write('<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:c="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">')
    for _ in range(1000000):
        f.write('<c:InvoiceLine/>')
    f.write('</Invoice>')
PY
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-chorus-pro-1.5-check var/ci/cli-context/chorus-many-lines.xml --directory-unknown --large-input 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then
    echo "Expected Chorus line-count rejection, got $status" >&2
    exit 1
fi
printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert not d["Complete"] and any(i.get("Rule") == "BR-FR-CPRO-19" for i in d["Issues"])'

cat > var/ci/cli-context/chorus-buyer.xml <<'XML'
<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"><cac:AccountingCustomerParty><cac:Party><cac:PartyIdentification><cbc:ID schemeID="0009">12345678900001</cbc:ID></cac:PartyIdentification><cac:PartyIdentification><cbc:ID schemeID="0224">SERVICE</cbc:ID></cac:PartyIdentification></cac:Party></cac:AccountingCustomerParty></Invoice>
XML
cat > var/ci/cli-context/chorus-directory.json <<'JSON'
{"buyerSiret":"12345678900001","requiresServiceCode":true,"requiresPurchaseOrder":false,"requiresServiceCodeOrPurchaseOrder":false,"allowedServiceCodes":["OTHER"]}
JSON
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-chorus-pro-1.5-check var/ci/cli-context/chorus-buyer.xml --directory-unknown --directory-evidence=var/ci/cli-context/chorus-directory.json 2>/dev/null) || status=$?
printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert any(i.get("Rule") == "BR-FR-CPRO-11" and i["Severity"] == "error" for i in d["Issues"])'

printf '%s' '<Report><TransactionsReport><Invoice><ID>INV-1</ID></Invoice></TransactionsReport></Report>' > var/ci/cli-context/numbering-report.xml
numbering_hash=$(sha256sum var/ci/cli-context/numbering-report.xml | cut -d ' ' -f 1)
printf '{"inputSha256":"%s","byGroup":{"0":{"isMandated":true,"agentRoot":"AGENT-","statutoryNumberingCompliant":true}}}' "$numbering_hash" > var/ci/cli-context/numbering-context.json
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/numbering-report.xml --control-date=2026-12-11 --seller-declaration --numbering-context=var/ci/cli-context/numbering-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then echo "Expected numbering rejection, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule") == "FR-PPF-G1-42" and "agent-specific" in i.get("Message", "") for i in json.load(sys.stdin)["Issues"])'
printf '{"inputSha256":"%s","byGroup":{"0":{"isMandated":true,"isMandated":false}}}' "$numbering_hash" > var/ci/cli-context/numbering-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/numbering-report.xml --control-date=2026-12-11 --seller-declaration --numbering-context=var/ci/cli-context/numbering-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then echo "Expected duplicate numbering fact to fail, got $status" >&2; exit 1; fi

# Time-basis evidence is report-bound for both transaction and payment composites.
for report_kind in TransactionsReport PaymentsReport; do
    printf '<Report><ReportDocument><IssueDateTime><DateTimeString>20261210120000</DateTimeString></IssueDateTime></ReportDocument><%s /></Report>' "$report_kind" > var/ci/cli-context/timestamp-report.xml
    timestamp_hash=$(sha256sum var/ci/cli-context/timestamp-report.xml | cut -d ' ' -f 1)
    printf '{"inputSha256":"%s","localTimestamp":"20261210120000","usesParisTime":false}' "$timestamp_hash" > var/ci/cli-context/timestamp-context.json
    if [ "$report_kind" = TransactionsReport ]; then
        set -- france-transaction-reporting-1.5-composite var/ci/cli-context/timestamp-report.xml --control-date=2026-12-11 --seller-declaration --timestamp-context=var/ci/cli-context/timestamp-context.json
    else
        set -- france-payment-reporting-1.5-composite var/ci/cli-context/timestamp-report.xml --control-date=2026-12-11 --timestamp-context=var/ci/cli-context/timestamp-context.json
    fi
    status=0
    output=$(dotnet run --project src/EInvoice.Cli --no-build -- "$@" 2>/dev/null) || status=$?
    if [ "$status" -ne 2 ]; then echo "Expected time-basis rejection for $report_kind, got $status" >&2; exit 1; fi
    printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule") == "FR-PPF-G7-53" and "does not use Paris time" in i.get("Message", "") for i in json.load(sys.stdin)["Issues"])'
    printf '{"inputSha256":"%s","localTimestamp":"20261210120000","usesParisTime":false,"usesParisTime":true}' "$timestamp_hash" > var/ci/cli-context/timestamp-context.json
    status=0
    dotnet run --project src/EInvoice.Cli --no-build -- "$@" >/dev/null 2>&1 || status=$?
    if [ "$status" -ne 3 ]; then echo "Expected duplicate time-basis fact to fail for $report_kind, got $status" >&2; exit 1; fi
done
printf '%s' '<Report><TransactionsReport><Invoice><Seller><CompanyId>123456789</CompanyId></Seller></Invoice></TransactionsReport></Report>' > var/ci/cli-context/legal-report.xml
legal_hash=$(sha256sum var/ci/cli-context/legal-report.xml | cut -d ' ' -f 1)
printf '{"inputSha256":"%s","byGroup":{"0":{"isInternationalB2B":true,"requiredFields":{"TT-201":true}}}}' "$legal_hash" > var/ci/cli-context/legal-context.json
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/legal-report.xml --control-date=2026-12-11 --seller-declaration --legal-fields-context=var/ci/cli-context/legal-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then echo "Expected legal field rejection, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule") == "FR-PPF-G6-14" and "TT-201" in i.get("Message", "") for i in json.load(sys.stdin)["Issues"])'
printf '{"inputSha256":"%s","byGroup":{"0":{"isInternationalB2B":true,"requiredFields":{"TT-201":true,"TT-201":false}}}}' "$legal_hash" > var/ci/cli-context/legal-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/legal-report.xml --control-date=2026-12-11 --seller-declaration --legal-fields-context=var/ci/cli-context/legal-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then echo "Expected duplicate legal field obligation to fail, got $status" >&2; exit 1; fi
printf '%s' '<Report><TransactionsReport><Invoice><Line><Note><Code>AAI</Code></Note></Line></Invoice></TransactionsReport></Report>' > var/ci/cli-context/legal-occurrences.xml
occurrence_hash=$(sha256sum var/ci/cli-context/legal-occurrences.xml | cut -d ' ' -f 1)
printf '{"inputSha256":"%s","byGroup":{"0":{"isInternationalB2B":true,"occurrences2026Complete":true,"occurrences2027Complete":true,"requiredOccurrences":[{"field":"TT-61-1","index":0,"subIndex":0}]}}}' "$occurrence_hash" > var/ci/cli-context/legal-occurrences.json
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/legal-occurrences.xml --control-date=2027-09-01 --seller-declaration --legal-fields-context=var/ci/cli-context/legal-occurrences.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then echo "Expected required occurrence rejection, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule") == "FR-PPF-G6-15" and "TT-61-1" in i.get("Message", "") for i in json.load(sys.stdin)["Issues"])'
printf '{"inputSha256":"%s","byGroup":{"0":{"isInternationalB2B":true,"requiredOccurrences":[{"field":"TT-61-1","index":0,"index":1,"subIndex":0}]}}}' "$occurrence_hash" > var/ci/cli-context/legal-occurrences.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-transaction-reporting-1.5-composite var/ci/cli-context/legal-occurrences.xml --control-date=2027-09-01 --seller-declaration --legal-fields-context=var/ci/cli-context/legal-occurrences.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then echo "Expected duplicate occurrence index to fail, got $status" >&2; exit 1; fi

cat > var/ci/cli-context/ordinary-report-source.xml <<'XML'
<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:ProfileID>S1</cbc:ProfileID><cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2026-12-05</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:AccountingSupplierParty><cac:Party><cac:PostalAddress><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:PostalAddress><cac:PartyTaxScheme><cbc:CompanyID>FR123</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme><cac:PartyLegalEntity><cbc:RegistrationName>Seller</cbc:RegistrationName><cbc:CompanyID schemeID="0002">123456789</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingSupplierParty><cac:AccountingCustomerParty><cac:Party><cac:PostalAddress><cac:Country><cbc:IdentificationCode>FR</cbc:IdentificationCode></cac:Country></cac:PostalAddress><cac:PartyTaxScheme><cbc:CompanyID>FR987</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme><cac:PartyLegalEntity><cbc:RegistrationName>Buyer</cbc:RegistrationName><cbc:CompanyID schemeID="0002">987654321</cbc:CompanyID></cac:PartyLegalEntity></cac:Party></cac:AccountingCustomerParty><cac:TaxTotal><cbc:TaxAmount currencyID="EUR">0</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount currencyID="EUR">100</cbc:TaxableAmount><cbc:TaxAmount currencyID="EUR">0</cbc:TaxAmount><cac:TaxCategory><cbc:ID>E</cbc:ID><cbc:Percent>0</cbc:Percent><cbc:TaxExemptionReasonCode>VATEX-TEST</cbc:TaxExemptionReasonCode><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal><cac:LegalMonetaryTotal><cbc:LineExtensionAmount currencyID="EUR">100</cbc:LineExtensionAmount><cbc:TaxExclusiveAmount currencyID="EUR">100</cbc:TaxExclusiveAmount><cbc:TaxInclusiveAmount currencyID="EUR">100</cbc:TaxInclusiveAmount><cbc:PayableAmount currencyID="EUR">100</cbc:PayableAmount></cac:LegalMonetaryTotal><cac:InvoiceLine><cbc:ID>1</cbc:ID><cbc:InvoicedQuantity unitCode="C62">1</cbc:InvoicedQuantity><cbc:LineExtensionAmount currencyID="EUR">100</cbc:LineExtensionAmount><cac:Item><cbc:Name>Consulting</cbc:Name><cac:ClassifiedTaxCategory><cbc:ID>E</cbc:ID><cbc:Percent>0</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item><cac:Price><cbc:PriceAmount currencyID="EUR">100</cbc:PriceAmount></cac:Price></cac:InvoiceLine></Invoice>
XML
cat > var/ci/cli-context/ordinary-report-context.json <<'JSON'
{"envelope":{"transmissionId":"REPORT-1","transmissionType":"IN","createdAtParis":"2026-12-09T00:00:00","senderId":"123456789","senderScheme":"0002","senderName":"Sender","senderRole":"SE","issuerSiren":"123456789","issuerName":"Issuer","issuerRole":"SE","periodStart":"2026-12-01","periodEnd":"2026-12-08","controlDate":"2026-12-10"},"vatExemptionDescriptions":{"VATEX-TEST":"Verified exemption"}}
JSON
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-invoice-to-report-1.5 var/ci/cli-context/ordinary-report-source.xml var/ci/cli-context/ordinary-report-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 0 ]; then
    echo "Expected ordinary invoice reporting conversion, got $status" >&2
    exit 1
fi
printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["Complete"] and not d["FullCoverageEstablished"] and "Verified exemption" in d["Xml"]'
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-invoice-to-report-1.5 var/ci/cli-context/ordinary-report-source.xml var/ci/cli-context/ordinary-report-context.json --target-schema=var/ci/cli-context >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected target schema selection to require its trusted identity, got $status" >&2
    exit 1
fi

# Synthetic descriptors exercise CLI source/target schema selection and temporal binding.
python3 - <<'PY'
import hashlib, json
from pathlib import Path
base = Path('var/ci/cli-context')
source = base / 'ordinary-report-source.xml'
source.write_text(source.read_text().replace('<cbc:ProfileID>S1</cbc:ProfileID>', '<cbc:CustomizationID>urn:cen.eu:en16931:2017</cbc:CustomizationID><cbc:ProfileID>S1</cbc:ProfileID>'))
context = json.loads((base / 'ordinary-report-context.json').read_text())
context['sourceSchemaAssessmentDate'] = '2026-12-05'
context['targetSchemaAssessmentDate'] = '2026-12-05'
(base / 'ordinary-bound-context.json').write_text(json.dumps(context))
for folder, name, ns in [('ordinary-source-schema', 'Invoice', 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2'), ('ordinary-target-schema', 'Report', '')]:
    root = base / folder
    root.mkdir(exist_ok=True)
    target_ns = f' targetNamespace="{ns}"' if ns else ''
    xsd = f'<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"{target_ns}><xs:element name="{name}" type="xs:anyType"/></xs:schema>'.encode()
    (root / 'schema.xsd').write_bytes(xsd)
    descriptor = {'Manifest': {'Version': 'fixture', 'Source': 'https://example.org', 'License': 'fixture', 'Assets': [{'Path': 'schema.xsd', 'Sha256': hashlib.sha256(xsd).hexdigest()}]}, 'Entry': 'schema.xsd', 'RootName': name, 'RootNamespace': ns, 'PreloadedSchemas': [], 'TrustedInternalDtdSchemas': [], 'ValidFrom': '2026-01-01', 'ValidThrough': '2026-12-31'}
    if name == 'Invoice':
        descriptor.update(DocumentIdentifiers=['urn:cen.eu:en16931:2017'], ProcessIdentifiers=['S1'])
    data = json.dumps(descriptor).encode()
    (root / 'schema-definition.json').write_bytes(data)
    (root / 'fixture-sha256').write_text(hashlib.sha256(data).hexdigest())
PY
source_hash=$(cat var/ci/cli-context/ordinary-source-schema/fixture-sha256)
target_hash=$(cat var/ci/cli-context/ordinary-target-schema/fixture-sha256)
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-invoice-to-report-1.5 var/ci/cli-context/ordinary-report-source.xml var/ci/cli-context/ordinary-bound-context.json --source-schema=var/ci/cli-context/ordinary-source-schema "--source-schema-sha256=$source_hash" --target-schema=var/ci/cli-context/ordinary-target-schema "--target-schema-sha256=$target_hash")
printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["Complete"] and d["SourceSchemaChecked"] and d["TargetSchemaChecked"]'
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-invoice-to-report-1.5 var/ci/cli-context/ordinary-report-source.xml var/ci/cli-context/ordinary-report-context.json --source-schema=var/ci/cli-context/ordinary-source-schema "--source-schema-sha256=$source_hash" >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then echo "Expected missing schema assessment date to leave conversion incomplete, got $status" >&2; exit 1; fi

printf '%s' '{"sourceSha256":"0000000000000000000000000000000000000000000000000000000000000000","envelopesByInvoice":{}}' > var/ci/cli-context/grouped-report-context.json
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-grouped-invoice-to-report-1.5 var/ci/cli-context/ordinary-report-source.xml var/ci/cli-context/grouped-report-context.json >/dev/null 2>&1 || status=$?
if [ "$status" -ne 3 ]; then
    echo "Expected grouped reporting to reject mismatched source context as incomplete, got $status" >&2
    exit 1
fi

# Bounded report schemas use a distinct assessment date, not the reporting control date.
for report_command in france-payment-reporting-1.5-composite france-transaction-reporting-1.5-composite; do
    report_options=(--control-date=2026-12-11)
    if [ "$report_command" = france-transaction-reporting-1.5-composite ]; then report_options+=(--seller-declaration); fi
    for schema_date in 2026-01-01 2026-12-31 2027-01-01 missing; do
        schema_options=(--schema=var/ci/cli-context/ordinary-target-schema "--schema-sha256=$target_hash")
        if [ "$schema_date" != missing ]; then schema_options+=("--schema-date=$schema_date"); fi
        status=0
        output=$(dotnet run --project src/EInvoice.Cli --no-build -- "$report_command" var/ci/cli-context/report.xml "${report_options[@]}" "${schema_options[@]}" 2>/dev/null) || status=$?
        if [ "$status" -ne 2 ] && [ "$status" -ne 3 ]; then echo "Unexpected report schema date exit $status" >&2; exit 1; fi
        printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["SelectedSchemaChecked"] == (sys.argv[1] in ("2026-01-01", "2026-12-31"))' "$schema_date"
    done
done
for report_command in france-payment-reporting-1.5-composite france-transaction-reporting-1.5-composite; do
    report_options=(--control-date=2026-12-11)
    if [ "$report_command" = france-transaction-reporting-1.5-composite ]; then report_options+=(--seller-declaration); fi
    status=0
    dotnet run --project src/EInvoice.Cli --no-build -- "$report_command" var/ci/cli-context/report.xml "${report_options[@]}" --schema-date=2026-12-01 >/dev/null 2>&1 || status=$?
    if [ "$status" -ne 64 ]; then echo "Expected schema date without schema to fail, got $status" >&2; exit 1; fi
done
for invoice_command in france-1.5-invoice france-1.5-cdar; do
    recipient=--other-processing
    if [ "$invoice_command" = france-1.5-cdar ]; then recipient=--other-recipient; fi
    status=0
    dotnet run --project src/EInvoice.Cli --no-build -- "$invoice_command" unused unused "$recipient" --schema-date=2026-12-01 >/dev/null 2>&1 || status=$?
    if [ "$status" -ne 64 ]; then echo "Expected schema date without schema to fail, got $status" >&2; exit 1; fi
done

# Real pinned historical packages and independent synthetic schemas exercise schema-date routing.
python3 - <<'PY'
import hashlib, json
from pathlib import Path
base = Path('var/ci/cli-context')
cdar_ns = 'urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100'
ram = 'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100'
cdar_profile = 'urn.cpro.gouv.fr:1p0:CDV:einvoicingF2'
(base / 'bounded-cdar.xml').write_text(f'<r:CrossDomainAcknowledgementAndResponse xmlns:r="{cdar_ns}" xmlns:a="{ram}"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>{cdar_profile}</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext></r:CrossDomainAcknowledgementAndResponse>')
for kind, name, ns, profile in [('invoice', 'Invoice', 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2', 'urn:cen.eu:en16931:2017'), ('cdar', 'CrossDomainAcknowledgementAndResponse', cdar_ns, cdar_profile)]:
    root = base / ('bounded-' + kind)
    root.mkdir(exist_ok=True)
    xsd = f'<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="{ns}"><xs:element name="{name}" type="xs:anyType"/></xs:schema>'.encode()
    (root / 'schema.xsd').write_bytes(xsd)
    descriptor = {'Manifest': {'Version':'fixture','Source':'https://example.org','License':'fixture','Assets':[{'Path':'schema.xsd','Sha256':hashlib.sha256(xsd).hexdigest()}]},'Entry':'schema.xsd','RootName':name,'RootNamespace':ns,'PreloadedSchemas':[],'TrustedInternalDtdSchemas':[],'DocumentIdentifiers':[profile],'ValidFrom':'2026-01-01','ValidThrough':'2026-12-31'}
    data = json.dumps(descriptor).encode()
    (root / 'schema-definition.json').write_bytes(data)
    (root / 'schema-sha256').write_text(hashlib.sha256(data).hexdigest())
PY
for kind in invoice cdar; do
    package=var/ci/cli-context/bounded-$kind
    if [ "$kind" = invoice ]; then baseline=var/ci/france-smoke/invoice-ubl; manifest_hash=15274e72f079a3463357d84e54addb375ffea878cdcda13557f46aaa7f2944e0
    else baseline=var/ci/france-smoke/cdar; manifest_hash=6cddca1367d1d5b276f41c3d3ff0d292f53d50a62644ccae565f2ba4c366be69; fi
    schema_hash=$(cat "$package/schema-sha256")
    if [ "$kind" = invoice ]; then command=france-1.5-invoice; source=var/ci/cli-context/ordinary-report-source.xml; recipient=--other-processing
    else command=france-1.5-cdar; source=var/ci/cli-context/bounded-cdar.xml; recipient=--other-recipient; fi
    for schema_date in 2026-12-31 2027-01-01 missing; do
        schema_options=("--manifest-sha256=$manifest_hash" "--schema=$package" "--schema-sha256=$schema_hash")
        if [ "$schema_date" != missing ]; then schema_options+=("--schema-date=$schema_date"); fi
        status=0
        output=$(dotnet run --project src/EInvoice.Cli --no-build -- "$command" "$baseline" "$source" "$recipient" "${schema_options[@]}" 2>/dev/null) || status=$?
        if [ "$status" -ne 2 ] && [ "$status" -ne 3 ]; then echo "Unexpected invoice/CDAR schema date exit $status" >&2; exit 1; fi
        printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert d["SelectedSchemaChecked"] == (sys.argv[1] == "2026-12-31")' "$schema_date"
    done
done

# Grouped CLI uses separate authenticated assessment dates from the source-bound context.
python3 - <<'PY'
import hashlib, json
from pathlib import Path
base = Path('var/ci/cli-context')
source = base / 'ordinary-report-source.xml'
context = {'sourceSha256': hashlib.sha256(source.read_bytes()).hexdigest(), 'envelopesByInvoice': {},
           'sourceSchemaAssessmentDate': '2026-12-31', 'targetSchemaAssessmentDate': '2026-12-31'}
(base / 'grouped-report-dated-context.json').write_text(json.dumps(context))
context.pop('sourceSchemaAssessmentDate')
(base / 'grouped-report-undated-context.json').write_text(json.dumps(context))
PY
for date_case in dated undated; do
    status=0
    output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-grouped-invoice-to-report-1.5 var/ci/cli-context/ordinary-report-source.xml "var/ci/cli-context/grouped-report-$date_case-context.json" --source-schema=var/ci/cli-context/ordinary-source-schema "--source-schema-sha256=$source_hash" --target-schema=var/ci/cli-context/ordinary-target-schema "--target-schema-sha256=$target_hash" 2>/dev/null) || status=$?
    if [ "$status" -ne 3 ]; then echo "Expected incomplete grouped mapping, got $status" >&2; exit 1; fi
    printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert not d["Complete"] and not d["Documents"]; assert any(i["Stage"] == "schema-selection" for i in d["Issues"]) == (sys.argv[1] == "undated")' "$date_case"
done
python3 - <<'PY'
import hashlib,json,xml.etree.ElementTree as ET
p='var/ci/cli-context/ordinary-report-source.xml'
root=ET.parse(p).getroot()
cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
profile=root.find(cbc+'CustomizationID')
if profile is None:
    profile=ET.Element(cbc+'CustomizationID')
    root.insert(0, profile)
profile.text='urn:cen.eu:en16931:2017'
line=root.find(cac+'InvoiceLine')
adjustment=ET.Element(cac+'AllowanceCharge')
for name,value in [('ChargeIndicator','true'),('AllowanceChargeReasonCode','ZZZ'),('AllowanceChargeReason','different meaning'),('Amount','1')]:
    ET.SubElement(adjustment,cbc+name).text=value
line.insert(2,adjustment)
data=ET.tostring(root, encoding='utf-8', xml_declaration=True)
open('var/ci/cli-context/meaning-invoice.xml','wb').write(data)
json.dump({'inputSha256':hashlib.sha256(data).hexdigest(),'lines':{'1':{'0':False}}},open('var/ci/cli-context/meaning-evidence.json','w'))
PY
status=0
manifest_hash=15274e72f079a3463357d84e54addb375ffea878cdcda13557f46aaa7f2944e0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice var/ci/france-smoke/invoice-ubl var/ci/cli-context/meaning-invoice.xml --other-processing "--manifest-sha256=$manifest_hash" --adjustment-meaning-evidence=var/ci/cli-context/meaning-evidence.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then
    echo "Expected reviewed adjustment mismatch rejection, got $status" >&2
    exit 1
fi
printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule")=="BR-CO-08" and i.get("Severity")=="error" for i in json.load(sys.stdin)["Issues"])'
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice unused unused --other-processing --typed-price-vat-evidence=one --typed-price-vat-evidence=two >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected duplicate typed-price VAT evidence options to fail usage, got $status" >&2
    exit 1
fi

# Bind independently supplied BR-FR-14 facts to header and line delivery occurrences.
python3 - <<'PY'
import hashlib,json,xml.etree.ElementTree as ET
p='var/ci/cli-context/ordinary-report-source.xml'
root=ET.parse(p).getroot()
cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
def delivery(parent, street):
 d=ET.SubElement(parent,cac+'Delivery'); loc=ET.SubElement(d,cac+'DeliveryLocation'); addr=ET.SubElement(loc,cac+'Address')
 if street: ET.SubElement(addr,cbc+'StreetName').text=street
 ET.SubElement(addr,cbc+'CityName').text='Paris'; ET.SubElement(addr,cbc+'PostalZone').text='75001'
 country=ET.SubElement(addr,cac+'Country'); ET.SubElement(country,cbc+'IdentificationCode').text='FR'
delivery(root,'Main')
line=root.find(cac+'InvoiceLine'); delivery(line,None)
data=ET.tostring(root,encoding='utf-8',xml_declaration=True)
open('var/ci/cli-context/delivery-invoice.xml','wb').write(data)
hash_value=hashlib.sha256(data).hexdigest()
context={'validationDate':'2027-09-01','isGoodsSupply':True,'deliveryAddresses':[{'inputSha256':hash_value,'lineId':'1','occurrence':1,'addressDiffers':True,'requiresOwnAddress':True}]}
json.dump(context,open('var/ci/cli-context/delivery-context-multi.json','w'))
PY
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice var/ci/france-smoke/invoice-ubl var/ci/cli-context/delivery-invoice.xml --other-processing "--manifest-sha256=$manifest_hash" --business-context=var/ci/cli-context/delivery-context-multi.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then echo "Expected independently established delivery violation, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert any(i.get("Rule")=="BR-FR-14" and i.get("Severity")=="error" for i in d["Issues"]) and any(i.get("Rule")=="BR-FR-14" and i.get("Severity")=="information" for i in d["Issues"])'
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice unused unused --other-processing --vat-breakdown-evidence=one --vat-breakdown-evidence=two >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected duplicate VAT breakdown evidence options to fail usage, got $status" >&2
    exit 1
fi

# Delivery-date evidence names the actual date and stays bound to the exact source.
python3 - <<'PY'
import hashlib,json
p='var/ci/cli-context/delivery-invoice.xml'
data=open(p,'rb').read()
facts={'inputSha256':hashlib.sha256(data).hexdigest(),'allDeliveriesProvided':False,'deliveries':[{'lineId':'1','date':'2026-12-01'}]}
json.dump({'validationDate':'2027-09-01','isGoodsSupply':False,'deliveryDates':facts},open('var/ci/cli-context/delivery-date-context.json','w'))
PY
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice var/ci/france-smoke/invoice-ubl var/ci/cli-context/delivery-invoice.xml --other-processing "--manifest-sha256=$manifest_hash" --business-context=var/ci/cli-context/delivery-date-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then echo "Expected independently established delivery-date violation, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; d=json.load(sys.stdin); assert any(i.get("Rule")=="BR-FR-CO-17" and i.get("Severity")=="error" for i in d["Issues"]) and any(i.get("Rule")=="BR-FR-CO-17" and i.get("Severity")=="information" for i in d["Issues"])'
status=0
dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice unused unused --other-processing --vat-inclusive-adjustments=one --vat-inclusive-adjustments=two >/dev/null 2>&1 || status=$?
if [ "$status" -ne 64 ]; then
    echo "Expected duplicate VAT-inclusive adjustment evidence options to fail usage, got $status" >&2
    exit 1
fi

# Bind independently established advance-payment evidence to the exact invoice.
python3 - <<'PY'
import hashlib,json
source='var/ci/cli-context/ordinary-report-source.xml'
data=open(source,'rb').read().replace(b'<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>',b'<cbc:InvoiceTypeCode>386</cbc:InvoiceTypeCode>')
open('var/ci/cli-context/deposit-evidence-invoice.xml','wb').write(data)
context={'validationDate':'2027-09-01','isGoodsSupply':False,'depositPaymentEvidence':{'inputSha256':hashlib.sha256(data).hexdigest(),'isDetermined':True,'paymentDate':'2026-12-01'}}
json.dump(context,open('var/ci/cli-context/deposit-evidence-context.json','w'))
PY
manifest_hash=15274e72f079a3463357d84e54addb375ffea878cdcda13557f46aaa7f2944e0
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice var/ci/france-smoke/invoice-ubl var/ci/cli-context/deposit-evidence-invoice.xml --other-processing "--manifest-sha256=$manifest_hash" --business-context=var/ci/cli-context/deposit-evidence-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then echo "Expected bound advance-payment violation, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule")=="BR-FR-CO-06" and i.get("Severity")=="error" for i in json.load(sys.stdin)["Issues"])'

# Already-paid date evidence is bound to the exact invoice without hiding monetary errors.
python3 - <<'PY'
import hashlib,json,xml.etree.ElementTree as ET
p='var/ci/cli-context/ordinary-report-source.xml'
root=ET.parse(p).getroot()
cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
root.find(cbc+'ProfileID').text='B2'
ET.SubElement(root,cbc+'DueDate').text='2026-12-04'
totals=root.find(cac+'LegalMonetaryTotal')
ET.SubElement(totals,cbc+'PrepaidAmount').text='100.00'
totals.find(cbc+'PayableAmount').text='0.00'
data=ET.tostring(root,encoding='utf-8',xml_declaration=True)
open('var/ci/cli-context/paid-invoice.xml','wb').write(data)
context={'validationDate':'2027-09-01','isGoodsSupply':False,'paidPaymentEvidence':{'inputSha256':hashlib.sha256(data).hexdigest(),'paymentDate':'2026-12-04'}}
json.dump(context,open('var/ci/cli-context/paid-context.json','w'))
totals.find(cbc+'PayableAmount').text='5.00'
open('var/ci/cli-context/paid-nonzero.xml','wb').write(ET.tostring(root,encoding='utf-8',xml_declaration=True))
PY
manifest_hash=15274e72f079a3463357d84e54addb375ffea878cdcda13557f46aaa7f2944e0
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice var/ci/france-smoke/invoice-ubl var/ci/cli-context/paid-invoice.xml --other-processing "--manifest-sha256=$manifest_hash" --business-context=var/ci/cli-context/paid-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ] && [ "$status" -ne 3 ]; then echo "Unexpected paid invoice result $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; assert not any(i.get("Rule")=="BR-FR-CO-09" and i.get("Severity")=="error" for i in json.load(sys.stdin)["Issues"])'
status=0
output=$(dotnet run --project src/EInvoice.Cli --no-build -- france-1.5-invoice var/ci/france-smoke/invoice-ubl var/ci/cli-context/paid-nonzero.xml --other-processing "--manifest-sha256=$manifest_hash" --business-context=var/ci/cli-context/paid-context.json 2>/dev/null) || status=$?
if [ "$status" -ne 2 ]; then echo "Expected independently established nonzero payable, got $status" >&2; exit 1; fi
printf '%s' "$output" | python3 -c 'import json,sys; assert any(i.get("Rule")=="BR-FR-CO-09" and i.get("Severity")=="error" for i in json.load(sys.stdin)["Issues"])'
