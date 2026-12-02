namespace PointsHub.Domain.Common;

public abstract class Entity
{
    public int Id { get; protected set; }

    /// <summary>
    /// Whether <paramref name="other"/> is this record: the same object, or a separately loaded copy with the
    /// same id. Two records not yet saved both have id 0, so they are only the same when they are one object.
    /// </summary>
    public bool IsSameAs(Entity other) => ReferenceEquals(this, other) || (Id != 0 && Id == other.Id);
}
