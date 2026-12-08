using EventLedger.Automation.Clients;

namespace EventLedger.Automation.Helpers;

/// <summary>
/// Fires a set of calls "at the same moment" without sleeps or timing guesses: every worker first reports ready,
/// the runner waits until ALL workers are ready, then opens a single start gate. This maximises overlap while
/// keeping the test deterministic - the assertions that follow check invariants (exactly one record, balance
/// changed once), never timing.
/// </summary>
public static class ConcurrentRunner
{
    public static async Task<IReadOnlyList<ApiResponse>> RunSimultaneouslyAsync(IReadOnlyList<Func<Task<ApiResponse>>> calls)
    {
        var total = calls.Count;
        var ready = 0;
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var workers = calls.Select(call => Task.Run(async () =>
        {
            if (Interlocked.Increment(ref ready) == total)
            {
                allReady.TrySetResult();
            }

            await gate.Task;
            return await call();
        })).ToList();

        await allReady.Task.WaitAsync(TimeSpan.FromSeconds(30));
        gate.SetResult();
        return await Task.WhenAll(workers);
    }
}
