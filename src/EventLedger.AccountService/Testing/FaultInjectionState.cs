namespace EventLedger.AccountService.Testing;

/// <summary>Thread-safe store of active fault rules (per account) and a bounded journal of received requests.</summary>
public sealed class FaultInjectionState
{
    private const int JournalCapacity = 5000;

    private readonly object _gate = new();
    private readonly Dictionary<string, FaultRule> _rules = new(StringComparer.Ordinal);
    private readonly Queue<RecordedRequest> _journal = new();

    public void Set(FaultRule rule)
    {
        lock (_gate)
        {
            _rules[rule.AccountId!] = rule.Clone();
        }
    }

    public void Clear(string accountId)
    {
        lock (_gate)
        {
            _rules.Remove(accountId);
        }
    }

    public void ClearAll()
    {
        lock (_gate)
        {
            _rules.Clear();
        }
    }

    /// <summary>Returns the rule to apply to this request (consuming one use), or null for normal processing.</summary>
    public FaultRule? TryConsume(string accountId, string operation)
    {
        lock (_gate)
        {
            if (!_rules.TryGetValue(accountId, out var rule))
            {
                return null;
            }

            var target = rule.Operation ?? "any";
            if (!target.Equals("any", StringComparison.OrdinalIgnoreCase) &&
                !target.Equals(operation, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var snapshot = rule.Clone();
            if (rule.Remaining > 0)
            {
                rule.Remaining--;
                if (rule.Remaining == 0)
                {
                    _rules.Remove(accountId);
                }
            }

            return snapshot;
        }
    }

    public void Record(RecordedRequest request)
    {
        lock (_gate)
        {
            _journal.Enqueue(request);
            while (_journal.Count > JournalCapacity)
            {
                _journal.Dequeue();
            }
        }
    }

    public IReadOnlyList<RecordedRequest> Query(string? accountId)
    {
        lock (_gate)
        {
            return _journal
                .Where(r => accountId is null || r.AccountId == accountId)
                .ToList();
        }
    }

    public void ClearJournal()
    {
        lock (_gate)
        {
            _journal.Clear();
        }
    }
}
