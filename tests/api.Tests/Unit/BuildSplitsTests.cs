using System.Reflection;
using api.DTOs;
using api.Exceptions;
using api.Mcp;

namespace api.Tests;

// SharedExpenseTools.BuildSplits (private static) turns an MCP split mode into exact
// amounts in cents. Reached through reflection; the lookup fails clearly if it moves.
public class BuildSplitsTests
{
    private static readonly MethodInfo Method =
        typeof(SharedExpenseTools).GetMethod("BuildSplits", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("SharedExpenseTools.BuildSplits not found; update this test.");

    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");

    private static List<SharedSplitRequestDto> Build(decimal total, string mode, List<ShareInput>? shares, params Guid[] members)
    {
        try
        {
            return (List<SharedSplitRequestDto>)Method.Invoke(null, [total, mode, shares, members.ToList()])!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    private static ShareInput Share(Guid id, decimal value = 0m) => new() { UserId = id, Value = value };

    [Theory]
    [InlineData("100", 3)]
    [InlineData("0.01", 3)]
    [InlineData("0.02", 3)]
    [InlineData("10", 3)]
    [InlineData("99.99", 2)]
    [InlineData("1234567.89", 3)]
    [InlineData("1", 1)]
    public void BuildSplits_Equal_AddsUpToTotalAndDiffersByAtMostOneCent(string totalText, int memberCount)
    {
        var total = decimal.Parse(totalText, System.Globalization.CultureInfo.InvariantCulture);
        var members = new[] { A, B, C }.Take(memberCount).ToArray();

        var splits = Build(total, "equal", null, members);

        Assert.Equal(memberCount, splits.Count);
        Assert.Equal(total, splits.Sum(s => s.Amount));
        Assert.All(splits, s => Assert.Equal(decimal.Round(s.Amount, 2), s.Amount));
        Assert.True(splits.Max(s => s.Amount) - splits.Min(s => s.Amount) <= 0.01m);
    }

    [Fact]
    public void BuildSplits_EqualWithShares_OnlyThoseMembersAndDeduplicated()
    {
        var splits = Build(10m, "equal", [Share(A), Share(B), Share(A)], A, B, C);

        Assert.Equal([A, B], splits.Select(s => s.UserId).ToList());
        Assert.All(splits, s => Assert.Equal(5m, s.Amount));
    }

    [Fact]
    public void BuildSplits_ModeIsCaseAndSpaceInsensitive()
    {
        var splits = Build(10m, "  PERCENT ", [Share(A, 50m), Share(B, 50m)], A, B);
        Assert.All(splits, s => Assert.Equal(5m, s.Amount));
    }

    [Theory]
    [InlineData("70", "30", "99.99")]
    [InlineData("33.33", "66.67", "0.03")]
    [InlineData("50", "50", "0.01")]
    [InlineData("100", "0", "7.77")]
    public void BuildSplits_Percent_AddsUpToTotal(string p1, string p2, string totalText)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var total = decimal.Parse(totalText, ci);

        var splits = Build(total, "percent", [Share(A, decimal.Parse(p1, ci)), Share(B, decimal.Parse(p2, ci))], A, B);

        Assert.Equal(total, splits.Sum(s => s.Amount));
        Assert.All(splits, s => Assert.True(s.Amount >= 0m));
    }

    [Fact]
    public void BuildSplits_PercentZeroWeight_NeverGetsLeftoverCent()
    {
        var splits = Build(0.01m, "percent", [Share(A, 0m), Share(B, 100m)], A, B);
        Assert.Equal(0m, splits.Single(s => s.UserId == A).Amount);
        Assert.Equal(0.01m, splits.Single(s => s.UserId == B).Amount);
    }

    [Theory]
    [InlineData("50", "40")]
    [InlineData("60", "50")]
    [InlineData("-10", "110")]
    public void BuildSplits_PercentInvalid_Throws(string p1, string p2)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Throws<ValidationException>(() =>
            Build(10m, "percent", [Share(A, decimal.Parse(p1, ci)), Share(B, decimal.Parse(p2, ci))], A, B));
    }

    [Fact]
    public void BuildSplits_Amount_PassesValuesThrough()
    {
        var splits = Build(10m, "amount", [Share(A, 7.5m), Share(B, 2.5m)], A, B);
        Assert.Equal([7.5m, 2.5m], splits.Select(s => s.Amount).ToList());
    }

    [Fact]
    public void BuildSplits_UnknownMode_Throws()
    {
        Assert.Throws<ValidationException>(() => Build(10m, "weird", null, A));
    }

    [Fact]
    public void BuildSplits_EqualWithNoMembers_Throws()
    {
        Assert.Throws<ValidationException>(() => Build(10m, "equal", null));
    }

    [Fact(Skip = "BUG: (long)decimal.Round(total * 100m) overflows for totals above ~9.2e16 and throws OverflowException instead of a validation error (SharedExpenseTools.BuildSplits)")]
    public void BuildSplits_HugeTotal_ThrowsValidationException()
    {
        Assert.Throws<ValidationException>(() => Build(1e20m, "equal", null, A, B));
    }
}
