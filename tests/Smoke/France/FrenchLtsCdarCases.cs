// Keeps CDAR reason scopes, time-basis evidence and invoice transition policies independent.
using System.Security.Cryptography;
using System.Text;
using EInvoice.SDK.France;

namespace SmokeCases.France;

internal static class FrenchLtsCdarCases
{
    internal static void Run(Action<bool, string> check)
    {
        PublicReasons(check);
        StatusTimes(check);
        InvoiceTransitions(check);
    }

    private static void PublicReasons(Action<bool, string> check)
    {
        var cases = new (FrenchStatusSubject Subject, string Type, string Status, string Allowed, string OtherScope)[]
        {
            (FrenchStatusSubject.TransportFlow, "303", "501", "IRR_TAILLE", "REJ_PER"),
            (FrenchStatusSubject.MandatoryInvoiceData, "304", "251", "REJ_SEMAN", "REJ_PER"),
            (FrenchStatusSubject.EReportingIn, "304", "301", "REJ_PER", "REJ_INEX"),
            (FrenchStatusSubject.EReportingRe, "304", "301", "REJ_UNI", "REJ_VAL_INC"),
            (FrenchStatusSubject.LifecycleMessage, "305", "601", "REJ_INC", "REJ_COH"),
            (FrenchStatusSubject.DirectoryData, "306", "401", "REJ_VAL_INC", "REJ_ENCAISSEMENT")
        };
        foreach (var (subject, type, status, allowed, otherScope) in cases)
        {
            var flow = subject == FrenchStatusSubject.TransportFlow;
            var rule = flow ? "FR-PPF-G7-18" : "FR-PPF-G7-19";
            FrenchCdar15SupplementResult Assess(string? reason, bool? isPublic)
            {
                var detail = reason is null ? "" :
                    $"<a:SpecifiedDocumentStatus><a:ReasonCode>{reason}</a:ReasonCode></a:SpecifiedDocumentStatus>";
                var xml = Message($"""
                    <a:ReferenceReferencedDocument>
                      <a:TypeCode>{type}</a:TypeCode>
                      <a:ProcessConditionCode>{status}</a:ProcessConditionCode>{detail}
                    </a:ReferenceReferencedDocument>
                    """);
                return FrenchCdarPublicStatuses.CheckWithEvidence(xml, subject,
                    emittedByPublicPlatform: flow ? null : isPublic,
                    addressedToPublicPlatform: flow ? isPublic : null, eventEvidence: null);
            }

            var valid = Assess(allowed, true);
            check(!valid.Issues.Any(i => i.Severity == "error"), $"{subject} accepts {allowed} for status {status}");
            var wrong = Assess(otherScope, true);
            check(wrong.Issues.Count(i => i.Rule == rule && i.Severity == "error") == 1,
                $"{subject} rejects the out-of-scope reason {otherScope} under {rule}");
            var missing = Assess(null, true);
            check(missing.Issues.Any(i => i.Rule == "FR-PPF-G7-08" && i.Severity == "error"),
                $"{subject} requires a reason for status {status}");
            var unknown = Assess(otherScope, null);
            check(!unknown.Complete && !unknown.Issues.Any(i => i.Severity == "error"),
                $"{subject} cannot impose the public reason list without the applicable platform context");
        }
    }

    private static void StatusTimes(Action<bool, string> check)
    {
        foreach (var (timestamp, format, valid) in new[]
        {
            ("20280229235959", "204", true),
            ("20280301000000", "204", true),
            ("20280229236000", "204", false),
            ("20280229240001", "204", false),
            ("20270229235959", "204", false),
            ("20280229240000", "204", false),
            ("20280229235960", "204", false),
            ("20280229235959", "102", false),
            ("20280229235959Z", "204", false)
        })
        {
            var xml = Message($"<a:IssueDateTime><u:DateTimeString format=\"{format}\">{timestamp}</u:DateTimeString></a:IssueDateTime>");
            var evidence = new FrenchCdarStatusTime15Evidence(Hash(xml), timestamp, true, true, true);
            var agreed = FrenchCdar15StatusTimeEvidence.Check(xml, evidence);
            check(agreed.Complete == valid && !agreed.Issues.Any(i => i.Severity == "error"),
                $"CDAR status time {timestamp} with format {format} binds only to a valid calendar timestamp");
            var failed = FrenchCdar15StatusTimeEvidence.Check(xml, evidence with { UsesCet = false, UsesParisTime = false });
            check(failed.Complete == valid && failed.Issues.Any(i => i.Rule == "BR-FR-CDV-18" && i.Severity == "error") == valid,
                $"CDAR time basis cannot reject an unbound timestamp {timestamp} with format {format}");
        }
    }

    private static void InvoiceTransitions(Action<bool, string> check)
    {
        // This is a caller-provided example policy, independent of the status reason lists.
        var policy = new FrenchCdarTransitionPolicy15("example", "1",
            new Dictionary<string, IReadOnlySet<string>> { ["200"] = new HashSet<string> { "201" } });
        var history = new Dictionary<int, FrenchCdarPriorStatus15>
        {
            [1] = new("A", "200"),
            [2] = new("B", "200")
        };
        var xml = Message(Reference("A", "201") + Reference("B", "201"));
        var evidence = new FrenchCdarTransitionEvidence15(Hash(xml), FrenchStatusSubject.Invoice, history);
        var accepted = FrenchCdar15Transitions.Check(xml, evidence, policy);
        check(accepted.Complete && accepted.Issues.Count == 0, "Both invoice references satisfy the supplied successor policy");
        var switched = Message(Reference("B", "201") + Reference("A", "201"));
        var rebound = FrenchCdar15Transitions.Check(switched, evidence with { InputSha256 = Hash(switched) }, policy);
        check(!rebound.Complete && !rebound.Issues.Any(i => i.Severity == "error"),
            "Recomputing a CDAR digest does not reassign the reference positions of authenticated history");

        foreach (var (name, statusFields) in new[]
        {
            ("missing", ""),
            ("repeated", "<a:ProcessConditionCode>201</a:ProcessConditionCode><a:ProcessConditionCode>202</a:ProcessConditionCode>"),
            ("qualified", "<a:ProcessConditionCode schemeID=\"foreign\">202</a:ProcessConditionCode>"),
            ("mixed", "<a:ProcessConditionCode><a:ID>202</a:ID></a:ProcessConditionCode>")
        })
        {
            var partial = Message($"<a:ReferenceReferencedDocument><a:IssuerAssignedID>A</a:IssuerAssignedID>{statusFields}</a:ReferenceReferencedDocument>" +
                Reference("B", "202"));
            var result = FrenchCdar15Transitions.Check(partial, evidence with { InputSha256 = Hash(partial) }, policy);
            check(!result.Complete && result.Issues.Count(i => i.Rule == "FRANCE-CDAR-TRANSITION" && i.Severity == "error") == 1,
                $"A {name} status on A leaves the independently disallowed transition on B visible");
            var stale = FrenchCdar15Transitions.Check(partial, evidence, policy);
            check(!stale.Complete && !stale.Issues.Any(i => i.Severity == "error"),
                $"A stale history digest cannot reject either invoice with a {name} first status");
        }

        foreach (var unbound in new[] { policy with { PolicyId = "" }, policy with { Version = " " } })
        {
            var rejected = Message(Reference("A", "202") + Reference("B", "202"));
            var result = FrenchCdar15Transitions.Check(rejected, evidence with { InputSha256 = Hash(rejected) }, unbound);
            check(!result.Complete && !result.Issues.Any(i => i.Severity == "error"),
                "A transition policy must identify both its issuer-defined policy and version before rejecting invoices");
        }
    }

    private static string Hash(byte[] xml) => Convert.ToHexString(SHA256.HashData(xml));

    private static string Reference(string id, string status) => $"""
        <a:ReferenceReferencedDocument>
          <a:IssuerAssignedID>{id}</a:IssuerAssignedID>
          <a:ProcessConditionCode>{status}</a:ProcessConditionCode>
        </a:ReferenceReferencedDocument>
        """;

    private static byte[] Message(string body) => Encoding.UTF8.GetBytes($"""
        <r:CrossDomainAcknowledgementAndResponse
            xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100"
            xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100"
            xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100">
          <r:AcknowledgementDocument>{body}</r:AcknowledgementDocument>
        </r:CrossDomainAcknowledgementAndResponse>
        """);
}
