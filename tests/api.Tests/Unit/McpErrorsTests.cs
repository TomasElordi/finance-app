using api.Exceptions;
using api.Mcp;

namespace api.Tests.Unit;

public class McpErrorsTests
{
    [Fact]
    public async Task Run_Success_ReturnsResult()
    {
        var result = await McpErrors.Run(() => Task.FromResult<object>(42));
        Assert.Equal(42, result);
    }

    public static TheoryData<Exception, string> DomainErrors => new()
    {
        { new ValidationException("bad amount"), "Validation error: bad amount" },
        { new NotFoundException("no account"), "Not found: no account" },
        { new ForbiddenException("not yours"), "Forbidden: not yours" },
        { new ConflictException("already closed"), "Conflict: already closed" },
    };

    [Theory]
    [MemberData(nameof(DomainErrors))]
    public async Task Run_DomainException_ReturnsMessageAsText(Exception exception, string expected)
    {
        var result = await McpErrors.Run(() => throw exception);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task Run_UnexpectedException_Propagates()
    {
        // Anything else is a server error and must not be turned into a "normal" answer.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            McpErrors.Run(() => throw new InvalidOperationException("boom")));
    }

    [Theory]
    [InlineData(2000, 1)]
    [InlineData(2100, 12)]
    [InlineData(2026, 6)]
    public void ValidatePeriod_ValidPeriod_DoesNotThrow(int year, int month)
    {
        McpErrors.ValidatePeriod(year, month);
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(1999, 6)]
    [InlineData(2101, 6)]
    public void ValidatePeriod_InvalidPeriod_ThrowsValidationException(int year, int month)
    {
        Assert.Throws<ValidationException>(() => McpErrors.ValidatePeriod(year, month));
    }
}
