namespace PointsHub.Application.Abstractions;

/// <summary>The name recorded as the actor on audit entries and decisions.</summary>
public interface ICurrentUser
{
    string Name { get; }
}
