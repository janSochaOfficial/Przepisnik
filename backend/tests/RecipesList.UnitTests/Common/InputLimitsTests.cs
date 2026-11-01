using System.Text;
using RecipesList.Core.Catalog;
using RecipesList.Core.Common;
using RecipesList.Core.Fridges;
using RecipesList.Core.Quantities;

namespace RecipesList.UnitTests.Common;

/// <summary>PROJECT D-51: paging bounds, control characters and arithmetic on amounts above the limit.</summary>
public sealed class InputLimitsTests
{
    [Fact]
    public void Paging_Defaults_WhenNothingIsGiven() =>
        Paging.Validate(null, null).ShouldBe((1, 20));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1_000_000, 100)]
    public void Paging_BoundsAreInclusive(int page, int size) =>
        Paging.Validate(page, size).ShouldBe((page, size));

    [Theory]
    [InlineData(0, null, "page")]
    [InlineData(-1, null, "page")]
    [InlineData(1_000_001, null, "page")]
    [InlineData(int.MaxValue, null, "page")]
    [InlineData(null, 0, "pageSize")]
    [InlineData(null, 101, "pageSize")]
    public void Paging_OutsideTheBounds_Throws(int? page, int? size, string field)
    {
        var e = Should.Throw<DomainValidationException>(() => Paging.Validate(page, size));
        e.Code.ShouldBe(ErrorCodes.ValidationFailed);
        e.Errors[field].ShouldBe(["out_of_range"]);
    }

    [Fact]
    public void Paging_EndpointMaximumCanBeLowerThanTheDefault()
    {
        Paging.Validate(null, null, maxPageSize: 10).ShouldBe((1, 10));
        Should.Throw<DomainValidationException>(() => Paging.Validate(1, 11, maxPageSize: 10));
    }

    [Fact]
    public void Paging_TheLargestOffsetFitsAnInt() =>
        Paging.Offset(Paging.MaxPage, Paging.MaxPageSize).ShouldBe(99_999_900);

    [Theory]
    [InlineData("a\u0000b", true)]
    [InlineData("a\u001Fb", true)]
    [InlineData("a\u007Fb", true)]
    [InlineData("a\tb", true)]
    [InlineData("a\nb", true)]
    [InlineData("zażółć gęślą jaźń", false)]
    [InlineData("", false)]
    public void ControlCharacters_Contains_FindsEveryControlCharacter(string text, bool expected) =>
        ControlCharacters.Contains(text).ShouldBe(expected);

    [Theory]
    [InlineData("""{"a":"x\u0000y"}""", true)]
    [InlineData("""{"a":["ok","x\u001Fy"]}""", true)]
    [InlineData("""{"a\u0000":"x"}""", true)]
    [InlineData("""{"a":{"b":"x\u007Fy"}}""", true)]
    [InlineData("""{"a":"tab\tline\nbreak\r"}""", false)]
    [InlineData("""{"a":"zażółć ą"}""", false)]
    [InlineData("""{"a":1,"b":null,"c":true}""", false)]
    [InlineData("""{"a":""", false)]
    [InlineData("", false)]
    public void ControlCharacters_ContainsInJson_ChecksNamesAndValuesAfterUnescaping(string json, bool expected) =>
        ControlCharacters.ContainsInJson(Encoding.UTF8.GetBytes(json)).ShouldBe(expected);

    [Fact]
    public void ControlCharacters_ContainsInJson_FindsARawDeleteCharacter() =>
        ControlCharacters.ContainsInJson(Encoding.UTF8.GetBytes("{\"a\":\"x\u007Fy\"}")).ShouldBeTrue();

    [Theory]
    [InlineData(1_000_000, false)]
    [InlineData(1_000_000.0001, true)]
    [InlineData(1e27, true)]
    public void AmountLimits_IsTooLarge_IsInclusiveAtOneMillion(double value, bool expected) =>
        AmountLimits.IsTooLarge((decimal)value).ShouldBe(expected);

    [Fact]
    public void Remaining_OfAPackageAboveTheLimit_DoesNotOverflow()
    {
        DeductionAllocator.Remaining(7.9e28m, 100m).ShouldBe(7.9e28m);
        DeductionAllocator.Remaining(7.9e28m, 50m).ShouldBe(3.95e28m);
        DeductionAllocator.Remaining(330m, 70m).ShouldBe(231m);
    }

    [Fact]
    public void Allocate_FromAPackageAboveTheLimit_DoesNotThrow()
    {
        var id = Guid.CreateVersion7();

        var result = DeductionAllocator.Allocate([new AllocatorItem(id, 7.9e28m, 100m)], 100m);

        result.Shortfall.ShouldBe(0m);
        var change = result.Items.ShouldHaveSingleItem();
        change.Removed.ShouldBeFalse();
        change.NewPercent.ShouldBe(100m);
    }

    [Fact]
    public void ToBaseAmount_WithAnAbsurdProductFactor_GivesNullInsteadOfThrowing()
    {
        var product = new Product { Name = "p", NormalizedName = "p", MeasureKind = MeasureKind.Mass, GramsPerMl = 1e20m };
        var converter = new QuantityConverter();

        converter.ToBaseAmount(new Quantity(1_000_000m, Unit.L), product).ShouldBeNull();
        converter.ToBaseAmount(new Quantity(1_000_000m, Unit.Kg), new Product { Name = "p", NormalizedName = "p", MeasureKind = MeasureKind.Mass }).ShouldBe(1_000_000_000m);
    }

    [Fact]
    public void ToBaseAmount_OfTheLargestEnteredValueInEveryBuiltInUnit_NeverThrows()
    {
        var product = new Product { Name = "p", NormalizedName = "p", MeasureKind = MeasureKind.Mass, GramsPerMl = 1m, GramsPerPiece = 1_000_000m, HasSizes = true };
        var converter = new QuantityConverter();

        foreach (var unit in Enum.GetValues<Unit>().Where(u => u != Unit.Custom))
        {
            Should.NotThrow(() => converter.ToBaseAmount(new Quantity(AmountLimits.MaxEntered, unit), product));
        }
    }
}
