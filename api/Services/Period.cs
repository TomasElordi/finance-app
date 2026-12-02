using api.Exceptions;

namespace api.Services;

// Year/month pairs come straight from query strings and MCP arguments. Validating them in
// the service keeps `new DateTime(year, month, 1)` from throwing (a 500) and gives REST and
// MCP the same rule.
public static class Period
{
    public const int MinYear = 2000;
    public const int MaxYear = 2100;

    public static void Validate(int year, int month)
    {
        if (month is < 1 or > 12 || year is < MinYear or > MaxYear)
            throw new ValidationException($"Invalid period: month must be 1-12 and year between {MinYear} and {MaxYear}.");
    }

    public static void ValidateYear(int year) => Validate(year, 1);
}
