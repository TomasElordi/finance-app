using System.Security.Claims;
using api.Exceptions;
using api.Infrastructure;
using api.Services;

namespace api.Tests.Unit;

public class ValidationHelpersTests
{
    [Theory]
    [InlineData(2000, 1)]
    [InlineData(2100, 12)]
    [InlineData(2026, 6)]
    public void Period_Valid_DoesNotThrow(int year, int month) => Period.Validate(year, month);

    [Theory]
    [InlineData(1999, 1)]
    [InlineData(2101, 1)]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(0, 0)]
    [InlineData(int.MaxValue, int.MinValue)]
    public void Period_Invalid_ThrowsValidation(int year, int month) =>
        Assert.Throws<ValidationException>(() => Period.Validate(year, month));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(1_000_000_000_000)]
    [InlineData(-1_000_000_000_000)]
    public void Money_WithinLimit_DoesNotThrow(decimal value) => Money.EnsureWithinLimit(value);

    [Theory]
    [InlineData(1_000_000_000_000.01)]
    [InlineData(-1_000_000_000_000.01)]
    public void Money_OverLimit_ThrowsValidation(decimal value) =>
        Assert.Throws<ValidationException>(() => Money.EnsureWithinLimit(value));

    [Fact]
    public void Money_DecimalMax_ThrowsValidation() =>
        Assert.Throws<ValidationException>(() => Money.EnsureWithinLimit(decimal.MaxValue));

    [Fact]
    public void GetUserId_ReadsNameIdentifier()
    {
        var id = Guid.NewGuid();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())]));
        Assert.Equal(id, user.GetUserId());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    public void GetUserId_MissingOrInvalid_Throws(string? value)
    {
        var claims = value is null ? Array.Empty<Claim>() : [new Claim(ClaimTypes.NameIdentifier, value)];
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims));
        Assert.Throws<UnauthorizedAccessException>(() => user.GetUserId());
    }
}
