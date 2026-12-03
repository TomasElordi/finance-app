using System.Text.Json.Serialization;

namespace api.Infrastructure;

// Enums travel as their names only. The default JsonStringEnumConverter also accepts numbers,
// and a number that isn't a member (e.g. "type": 5 on an entry line) deserializes as that
// raw value: it would pass the balance check as one kind of line and update balances as
// another. Used on the enum types (the MCP SDK honors those attributes) and in Program.cs
// for the controllers. Services still check Enum.IsDefined, since MCP tools and tests can
// build DTOs without going through JSON.
public sealed class StrictEnumConverter<TEnum>() : JsonStringEnumConverter<TEnum>(namingPolicy: null, allowIntegerValues: false)
    where TEnum : struct, Enum;
