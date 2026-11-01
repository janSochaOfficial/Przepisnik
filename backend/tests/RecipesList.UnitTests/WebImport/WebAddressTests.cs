using RecipesList.Core.WebImport;

namespace RecipesList.UnitTests.WebImport;

public sealed class WebAddressTests
{
    [Theory]
    [InlineData("https://example.com/przepis")]
    [InlineData("http://example.com")]
    [InlineData("https://example.com:443/a?b=c#d")]
    [InlineData("http://example.com:80/")]
    [InlineData("  https://example.com/  ")]
    [InlineData("https://przepisy.example.pl/naleśniki")]
    public void Accepts_http_and_https_on_the_standard_ports(string text)
    {
        WebAddress.TryParse(text, out var uri).ShouldBeTrue();
        uri.ShouldNotBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("example.com")]
    [InlineData("/relative/path")]
    [InlineData("ftp://example.com/a")]
    [InlineData("file:///etc/passwd")]
    [InlineData("/etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("gopher://example.com/")]
    [InlineData("https://user:secret@example.com/")]
    [InlineData("https://user@example.com/")]
    [InlineData("https://example.com:8080/")]
    [InlineData("http://example.com:22/")]
    [InlineData("http://127.0.0.1:5432/")]
    public void Refuses_everything_else(string? text)
    {
        WebAddress.TryParse(text, out var uri).ShouldBeFalse();
        uri.ShouldBeNull();
    }

    [Fact]
    public void Refuses_an_address_over_the_length_limit()
    {
        var path = new string('a', WebAddress.MaxLength);
        WebAddress.TryParse("https://example.com/" + path, out _).ShouldBeFalse();
    }
}
