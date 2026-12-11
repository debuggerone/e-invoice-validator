using EInvoice.Testing;
using EInvoice.Validation;

var cases = new[] { new ValidationCase("case-1", [1], ExpectedValidationOutcome.Incomplete) };
var results = ValidationCaseRunner.Run(cases, _ => new Result([], false));
if (results.Count != 1 || !results[0].Matches) throw new InvalidOperationException();
