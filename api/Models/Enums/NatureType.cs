using api.Infrastructure;
using System.Text.Json.Serialization;

namespace api.Models.Enums;

// Serialized as a string in MCP tool schemas and results too.
[JsonConverter(typeof(StrictEnumConverter<NatureType>))]
public enum NatureType
{
    Asset ,
    Liability, 
    Equity,
    Income, 
    Expense
}