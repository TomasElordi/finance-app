using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using api.Infrastructure;
using api.Models.Enums;

namespace api.Tests.Unit;

// The MCP SDK deserializes tool arguments with its own options, so the attribute on each enum
// type is what keeps numbers out there.
public class StrictEnumConverterTests
{
    [Theory]
    [InlineData("\"Debit\"", EntryLineType.Debit)]
    [InlineData("\"credit\"", EntryLineType.Credit)]
    public void Names_AreRead(string json, EntryLineType expected) =>
        Assert.Equal(expected, JsonSerializer.Deserialize<EntryLineType>(json));

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("5")]
    [InlineData("\"5\"")]
    [InlineData("\"1\"")]
    [InlineData("\"Debito\"")]
    [InlineData("\"\"")]
    public void NumbersAndUnknownNames_AreRejected(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<EntryLineType>(json));

    [Fact]
    public void UndefinedValue_IsNotWrittenAsANumber()
    {
        // Writing an undefined value as a number would let it round-trip; it must fail instead.
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize((EntryLineType)5));
    }

    public static TheoryData<Type> ApiEnums => new(
        typeof(EntryLineType).Assembly.GetTypes()
            .Where(t => t.IsEnum && t.Namespace == typeof(EntryLineType).Namespace));

    [Theory]
    [MemberData(nameof(ApiEnums))]
    public void EveryApiEnum_UsesTheStrictConverter(Type enumType)
    {
        var attribute = enumType.GetCustomAttribute<JsonConverterAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(typeof(StrictEnumConverter<>).MakeGenericType(enumType), attribute.ConverterType);
    }
}
