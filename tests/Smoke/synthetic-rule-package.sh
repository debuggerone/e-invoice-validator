# Generate a local single-profile package for an ephemeral test server.
mkdir -p "$work/package" "$work/worker"
cat > "$work/package/schema.xsd" <<'XSD'
<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:string"/></xs:schema>
XSD
cat > "$work/package/rules.xsl" <<'XSL'
<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>
XSL
schema_hash=$(sha256sum "$work/package/schema.xsd" | cut -d' ' -f1)
rule_hash=$(sha256sum "$work/package/rules.xsl" | cut -d' ' -f1)
cat > "$work/package/manifest.json" <<JSON
{"schemaVersion":1,"standard":"zugferd","version":"1","artifacts":{"schema":{"path":"schema.xsd","sha256":"$schema_hash","source":"https://example.org/schema","license":"test","distribution":"bundled"},"rules":{"path":"rules.xsl","sha256":"$rule_hash","source":"https://example.org/rules","license":"test","distribution":"bundled"}},"profiles":{"test":{"syntax":"CrossIndustryInvoice","documentIdentifiers":["test"],"steps":[{"id":"schema","type":"xsd","artifact":"schema","resultFormat":"schema-diagnostics","onFailure":"stop"},{"id":"rules","type":"xslt","artifact":"rules","resultFormat":"svrl","onFailure":"continue"}]}}}
JSON
