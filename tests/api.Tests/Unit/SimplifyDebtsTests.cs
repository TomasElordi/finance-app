using System.Reflection;
using api.DTOs;
using api.Services;

namespace api.Tests;

// SharedGroupService.SimplifyDebts is private static, so it's reached through reflection.
// If it gets renamed or moved, the lookup below fails with a clear message.
public class SimplifyDebtsTests
{
    private static readonly MethodInfo Method =
        typeof(SharedGroupService).GetMethod("SimplifyDebts", BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new InvalidOperationException("SharedGroupService.SimplifyDebts not found; update this test.");

    private static List<SharedDebtDto> Simplify(params decimal[] balances)
    {
        var members = balances.Select((b, i) => new SharedMemberDto
        {
            UserId = new Guid(i + 1, 0, 0, new byte[8]),
            Name = $"M{i + 1}",
            IsMe = i == 0,
            Paid = 0m,
            Share = 0m,
            Balance = b
        }).ToList();
        return (List<SharedDebtDto>)Method.Invoke(null, [members])!;
    }

    private static Guid Id(int memberNumber) => new(memberNumber, 0, 0, new byte[8]);

    private static void AssertSettles(decimal[] balances, List<SharedDebtDto> debts)
    {
        var remaining = balances.Select((b, i) => (Id: Id(i + 1), b)).ToDictionary(x => x.Id, x => x.b);
        foreach (var d in debts)
        {
            Assert.True(d.Amount > 0m);
            Assert.True(remaining[d.FromUserId] < 0m, "Only debtors pay.");
            Assert.True(remaining[d.ToUserId] > 0m, "Only creditors receive.");
            remaining[d.FromUserId] += d.Amount;
            remaining[d.ToUserId] -= d.Amount;
        }
        Assert.All(remaining.Values, v => Assert.Equal(0m, v));
        var nonZero = balances.Count(b => b != 0m);
        Assert.True(debts.Count <= Math.Max(0, nonZero - 1), $"{debts.Count} payments for {nonZero} non-zero balances");
    }

    [Fact]
    public void SimplifyDebts_AllZero_NoDebts()
    {
        Assert.Empty(Simplify(0m, 0m, 0m));
    }

    [Fact]
    public void SimplifyDebts_NoMembers_NoDebts()
    {
        Assert.Empty(Simplify());
    }

    [Fact]
    public void SimplifyDebts_TwoMembers_SinglePayment()
    {
        var debts = Simplify(35.5m, -35.5m);

        var debt = Assert.Single(debts);
        Assert.Equal((Id(2), Id(1), 35.5m), (debt.FromUserId, debt.ToUserId, debt.Amount));
        Assert.Equal("M2", debt.FromName);
        Assert.Equal("M1", debt.ToName);
    }

    [Fact]
    public void SimplifyDebts_OneCreditorTwoDebtors_BothPayTheCreditor()
    {
        decimal[] balances = [66.65m, -28.32m, -38.33m];
        var debts = Simplify(balances);

        Assert.Equal(2, debts.Count);
        Assert.All(debts, d => Assert.Equal(Id(1), d.ToUserId));
        // Biggest debtor first.
        Assert.Equal(38.33m, debts[0].Amount);
        AssertSettles(balances, debts);
    }

    [Fact]
    public void SimplifyDebts_FourMembers_AtMostThreePayments()
    {
        decimal[] balances = [100m, 50m, -70m, -80m];
        var debts = Simplify(balances);
        AssertSettles(balances, debts);
    }

    [Fact]
    public void SimplifyDebts_MatchingPairs_TwoPayments()
    {
        decimal[] balances = [10m, -10m, 20m, -20m];
        var debts = Simplify(balances);
        Assert.Equal(2, debts.Count);
        AssertSettles(balances, debts);
    }

    [Fact]
    public void SimplifyDebts_CentAmounts_SettleExactly()
    {
        decimal[] balances = [0.01m, 0.01m, -0.02m, 0m];
        var debts = Simplify(balances);
        Assert.Equal(2, debts.Count);
        AssertSettles(balances, debts);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void SimplifyDebts_RandomBalancesSummingToZero_AlwaysSettle(int seed)
    {
        var random = new Random(seed);
        for (var round = 0; round < 200; round++)
        {
            var n = random.Next(2, 21);
            var balances = new decimal[n];
            for (var i = 0; i < n - 1; i++)
                balances[i] = random.Next(-1_000_000, 1_000_001) / 100m;
            balances[n - 1] = -balances.Take(n - 1).Sum();

            AssertSettles(balances, Simplify(balances));
        }
    }

    [Fact]
    public void SimplifyDebts_LargeBalances_DoNotOverflow()
    {
        decimal[] balances = [1e25m, 1e25m, -2e25m];
        var debts = Simplify(balances);
        AssertSettles(balances, debts);
    }
}
