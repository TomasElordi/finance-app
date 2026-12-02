using api.Exceptions;

namespace api.Services;

// Upper bound for any amount, price or quantity a user can type. Postgres numeric and C#
// decimal hold far more, but sums and products of unbounded values overflow (an
// OverflowException is a 500), and in a shared group one member's absurd amount would
// break the balances for everyone. A trillion is far beyond any personal figure.
public static class Money
{
    public const decimal Max = 1_000_000_000_000m;

    public static void EnsureWithinLimit(decimal value, string what = "El monto")
    {
        if (value > Max || value < -Max)
            throw new ValidationException($"{what} no puede superar {Max:N0}.");
    }
}
