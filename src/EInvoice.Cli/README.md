# CLI contributor guide

Start in `CliDispatcher.Run`. Keep the worker guard in Program ahead of dispatch.
National and Polish commands run first. Offline expansion replaces the arguments
used for dispatch and error reporting. Help and country discovery precede cache
selection. A lock file selects cache doctor and validate. Ordinary packages fall
through to installation and validation handlers.

1. Add a focused handler under Commands. Return null only for an unclaimed
   invocation. Preserve 0 for success, 2 for rejection, 3 for incomplete
   validation and 64 for usage. Use CliErrors for stream selection.
2. Register it once in the dispatcher and document syntax in Output/CliOutput.
   Register shared country routes in NationalOptions. The countries command
   uses the same lookup for the ISO code and executable route.
3. Put bounded reads and safe output in IO, evidence parsing in Inputs and
   external process settings in Adapters. Leave invoice rules in the libraries.
   Check CliIsolation, CliOperation and CliOffline for new worker and file modes.
4. Add protocol cases in tests/Smoke/cli-routing.py or cli-syntax.sh. Exercise
   both output streams, status and file effects. Add offline cases to
   erp-offline-cli.py, French inputs to France/french-external-evidence-cli.py
   and tool-backed cases to erp-pdf-parity.sh. Run the validation batch in CI.
