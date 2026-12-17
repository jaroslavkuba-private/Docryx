namespace Docryx.AD;

/// <summary>
/// Central place for permission checks so that every module enforces them the same way.
/// </summary>
public interface IAccessControl
{
    /// <summary>Throws <see cref="DocryxAccessDeniedException"/> when <paramref name="user"/> lacks <paramref name="permission"/>.</summary>
    void Demand(DocryxUser user, string permission);
}

/// <summary>Default permission-set based implementation of <see cref="IAccessControl"/>.</summary>
public sealed class AccessControl : IAccessControl
{
    /// <inheritdoc />
    public void Demand(DocryxUser user, string permission)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (!user.Has(permission))
        {
            throw new DocryxAccessDeniedException(user.Id, permission);
        }
    }
}
