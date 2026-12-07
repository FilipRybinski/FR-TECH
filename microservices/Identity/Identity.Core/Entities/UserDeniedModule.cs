namespace Identity.Core.Entities;

/// <summary>A module the user may not open (see <see cref="Modules.ModuleKeys"/>). New modules are allowed for everybody by default.</summary>
public sealed class UserDeniedModule
{
    private UserDeniedModule()
    {
    }

    public UserDeniedModule(Guid userId, string module)
    {
        UserId = userId;
        Module = module;
    }

    public Guid UserId { get; private set; }
    public string Module { get; private set; } = string.Empty;
}
