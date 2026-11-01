using RecipesList.Core.Fridges;

namespace RecipesList.Core.Users;

/// <summary>How liquid amounts between 62.5 and 1000 ml are shown (PROJECT §5.4).</summary>
public enum LiquidUnits
{
    Kitchen,
    Metric,
}

/// <summary>A person signed in with Google (PROJECT §2).</summary>
public sealed class User
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Google <c>sub</c>; unique. Dev-login users get a <c>dev|</c> prefixed value.</summary>
    public required string GoogleSubject { get; set; }

    /// <summary>Never exposed to other users.</summary>
    public required string Email { get; set; }

    /// <summary>Null until onboarding is finished.</summary>
    public string? Nickname { get; set; }

    /// <summary><see cref="Common.NameNormalizer"/> form of <see cref="Nickname"/>; unique.</summary>
    public string? NormalizedNickname { get; set; }

    public string? AvatarUrl { get; set; }

    /// <summary>The effective flag, the only one to read: configured at the last login, or <see cref="AdminGranted"/>.</summary>
    public bool IsAdmin { get; set; }

    /// <summary>Promoted by another admin (PROJECT §2.1). Kept apart from the configured list, so logins don't wipe it.</summary>
    public bool AdminGranted { get; set; }

    public LiquidUnits LiquidUnits { get; set; } = LiquidUnits.Kitchen;

    public Guid? DefaultFridgeId { get; set; }

    public Fridge? DefaultFridge { get; set; }

    /// <summary>Carried by the session cookie; raising it ends all of the user's sessions (PROJECT D-53).</summary>
    public int SessionVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
