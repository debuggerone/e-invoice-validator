// Keep process isolation ahead of all argument and file handling.
if (args.Length > 0 && args[0] == CliIsolation.WorkerFlag)
{
    if (Environment.GetEnvironmentVariable("EINVOICE_CLI_WORKER") != "1") return 64;
    args = args[1..];
}
else if (CliIsolation.Applies(args))
    return await CliIsolation.RunAsync(args);
var dispatcher = new CliDispatcher(args);
try
{
    return await dispatcher.Run();
}
catch (Exception ex) when (CliErrors.Handles(dispatcher.Arguments, ex))
{
    return CliErrors.Report(dispatcher.Arguments, ex);
}
