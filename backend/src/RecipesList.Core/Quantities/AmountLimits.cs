namespace RecipesList.Core.Quantities;

/// <summary>
/// The one limit on entered amounts (PROJECT D-51): a quantity value, a package amount or a shopping amount is at most
/// <see cref="MaxEntered"/> in the unit it was entered in. Every write path checks it before any conversion, so a
/// conversion cannot overflow <see cref="decimal"/>.
/// </summary>
public static class AmountLimits
{
    /// <summary>The largest accepted entered amount (inclusive), in the entered unit.</summary>
    public const decimal MaxEntered = 1_000_000m;

    /// <summary>The field-error code for an amount above the limit.</summary>
    public const string TooLarge = "too_large";

    /// <summary>
    /// The largest base amount a conversion may give (g, ml or pieces). It is far above <see cref="MaxEntered"/> times
    /// the biggest built-in factor (1 000), so it only trips on absurd product data; the converter then answers "cannot convert".
    /// </summary>
    public const decimal MaxBase = 1e15m;

    /// <summary>Whether <paramref name="value"/> is above <see cref="MaxEntered"/>.</summary>
    public static bool IsTooLarge(decimal value) => value > MaxEntered;
}
