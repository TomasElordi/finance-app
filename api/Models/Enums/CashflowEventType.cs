using api.Infrastructure;
using System.Text.Json.Serialization;

namespace api.Models.Enums;

// Serialized as a string everywhere, including MCP tool schemas and results.
[JsonConverter(typeof(StrictEnumConverter<CashflowEventType>))]
public enum CashflowEventType
{
    Inflow,
    Outflow
}
