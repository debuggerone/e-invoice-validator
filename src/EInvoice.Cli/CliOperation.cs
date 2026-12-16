// One description for direct and offline issuance. Indexes include the command argument.
internal readonly record struct CliOperation(string Name, int Input, int Output, bool Batch)
{
    internal bool IssuesFile => Output >= 0;

    internal static CliOperation Describe(string[] args)
    {
        bool offline = args.Length > 4 && args[0] == "offline";
        var name = args.Length == 0 ? "" : args[offline ? 4 : 0];
        var input = offline ? 5 : 3;
        return name switch
        {
            "issue-xml" or "issue-pdf" => new(name, input, input + 1, false),
            "issue-xml-batch" => new(name, input, input + 1, true),
            "issue-existing-pdf" or "embed-pdf" => new(name, input, input + 2, false),
            "compare-pdf" or "extract-pdf" => new(name, offline ? 5 : 1, -1, false),
            "render-html" => new(name, offline ? 6 : 2, -1, false),
            _ when !offline && NationalOptions.IsRegional(name) => new(name, 3, -1, false),
            _ => new(name, -1, -1, false)
        };
    }

    internal string EventName => IssuesFile || Name is "doctor" or "offline" or "provision-offline" or
        "convert" or "inspect" or "render-html" or "compare-pdf" or "extract-pdf"
        ? "cli." + Name : "cli.operation";
}
