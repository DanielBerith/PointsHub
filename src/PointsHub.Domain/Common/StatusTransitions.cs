namespace PointsHub.Domain.Common;

/// <summary>Table of allowed status changes for one kind of entity.</summary>
public sealed class StatusTransitions<TStatus>
    where TStatus : struct, Enum
{
    private readonly Dictionary<TStatus, HashSet<TStatus>> _allowed = [];
    private readonly string _entityName;

    public StatusTransitions(string entityName)
    {
        _entityName = entityName;
    }

    public StatusTransitions<TStatus> Allow(TStatus from, params TStatus[] to)
    {
        if (!_allowed.TryGetValue(from, out var targets))
        {
            targets = [];
            _allowed[from] = targets;
        }

        targets.UnionWith(to);
        return this;
    }

    public bool CanTransition(TStatus from, TStatus to) =>
        _allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public IReadOnlyList<TStatus> AllowedFrom(TStatus from) =>
        _allowed.TryGetValue(from, out var targets) ? targets.OrderBy(t => t).ToList() : [];

    public bool IsFinal(TStatus status) => AllowedFrom(status).Count == 0;

    public void EnsureCanTransition(TStatus from, TStatus to)
    {
        if (!CanTransition(from, to))
        {
            throw new InvalidStatusTransitionException(_entityName, from.ToString(), to.ToString());
        }
    }
}
