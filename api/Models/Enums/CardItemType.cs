using api.Infrastructure;
using System.Text.Json.Serialization;

namespace api.Models.Enums;

// Serialized as a string everywhere, including MCP tool schemas and results
// (the MCP SDK doesn't use the controllers' JsonStringEnumConverter).
[JsonConverter(typeof(StrictEnumConverter<CardItemType>))]
public enum CardItemType
{
    Expense,
    Tax,
    Credit
}
