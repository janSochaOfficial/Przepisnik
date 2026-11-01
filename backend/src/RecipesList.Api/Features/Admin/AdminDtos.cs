using System.Text.Json.Serialization;
using RecipesList.Core.Catalog;
using RecipesList.Core.Quantities;
using RecipesList.Core.Units;
using RecipesList.Core.Users;

namespace RecipesList.Api.Features.Admin;

/// <summary>A registered user in the admin panel (API.md §1 <c>AdminUser</c>). Never an email (PROJECT §2.1).</summary>
public sealed record AdminUserDto(Guid Id, string Nickname, string? AvatarUrl, bool IsAdmin, DateTimeOffset CreatedAt)
{
    public static AdminUserDto From(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new(user.Id, user.Nickname!, user.AvatarUrl, user.IsAdmin, user.CreatedAt);
    }
}

/// <summary>The stored amount of a unit in its base unit (API.md §2.1 <c>AdminUnit.equals</c>).</summary>
public sealed record AdminUnitEqualsDto(decimal Value, Unit Unit);

/// <summary>A custom unit in the admin panel (API.md §2.1 <c>AdminUnit</c>).</summary>
public sealed record AdminUnitDto(
    Guid Id,
    string Name,
    PluralForms Forms,
    Guid? ProductId,
    string? ProductName,
    MeasureKind MeasureKind,
    decimal Amount,
    [property: JsonPropertyName("equals")] AdminUnitEqualsDto EqualTo)
{
    public static AdminUnitDto From(CustomUnit unit, string? productName)
    {
        ArgumentNullException.ThrowIfNull(unit);
        var baseUnit = unit.MeasureKind switch
        {
            MeasureKind.Mass => Unit.G,
            MeasureKind.Volume => Unit.Ml,
            _ => Unit.Piece,
        };
        return new(unit.Id, unit.Name, unit.Forms, unit.ProductId, productName, unit.MeasureKind, unit.Amount, new AdminUnitEqualsDto(unit.Amount, baseUnit));
    }
}
