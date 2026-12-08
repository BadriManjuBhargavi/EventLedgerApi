using FluentAssertions;

namespace EventLedger.Automation.Helpers;

/// <summary>
/// Polling helpers: wait for an observable condition instead of sleeping for a guessed duration.
/// This is the main tool used to keep asynchronous assertions (logs, circuit recovery) non-flaky.
/// </summary>
public static class Eventually
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(250);

    public static async Task IsTrueAsync(Func<Task<bool>> condition, TimeSpan timeout, string failureMessage, TimeSpan? interval = null)
    {
        var deadline = DateTime.UtcNow + timeout;
        Exception? last = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (await condition())
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                last = ex; // service may still be starting
            }

            await Task.Delay(interval ?? DefaultInterval);
        }

        throw new AssertFailedException($"{failureMessage} (waited {timeout.TotalSeconds:0.#}s){(last is null ? string.Empty : $" Last error: {last.Message}")}");
    }

    public static async Task<T> ResultAsync<T>(Func<Task<T>> action, Func<T, bool> predicate, TimeSpan timeout, string description, TimeSpan? interval = null)
    {
        var deadline = DateTime.UtcNow + timeout;
        T last = default!;
        do
        {
            last = await action();
            if (predicate(last))
            {
                return last;
            }
            await Task.Delay(interval ?? DefaultInterval);
        } while (DateTime.UtcNow < deadline);

        throw new AssertFailedException($"Condition not met within {timeout.TotalSeconds:0.#}s: {description}. Last value: {last}");
    }
}
