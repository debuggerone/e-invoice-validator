// Coordinates waiting for Peppol processing to stop.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Peppol.Client.Tests")]

namespace Peppol.Client;

internal static class ShutdownWait
{
    // A non-cooperative callback cannot be forcibly stopped. Observe any later
    // fault even after the caller has received the shutdown timeout.
    internal static async Task WaitAsync(Task work, TimeSpan timeout)
    {
        try
        {
            await work.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!work.IsCompleted)
        {
            _ = work.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }
}
