using EInvoice.SDK.RuleUpdates;

internal static class RuleStateCommand
{
    internal static int? Run(string[] args)
    {
        if (args.Length == 3 && args[0] == "rules-init-state")
        {
            FileRuleActivationState.Initialize(Path.GetFullPath(args[2]), args[1]);
            Console.WriteLine("Rule activation state initialized.");
            return 0;
        }
        return null;
    }
}
