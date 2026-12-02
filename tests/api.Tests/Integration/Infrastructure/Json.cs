using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using api.DTOs;

namespace api.Tests.Integration.Infrastructure;

public static class Json
{
    // Same shape the API writes: camelCase and enums as strings.
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task<ApiResponse<T>> ReadApi<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<T>>(Options))!;

    public static async Task<T> ReadData<T>(this HttpResponseMessage response)
    {
        var body = await response.ReadApi<T>();
        Assert.True(body.Success, $"Expected success, got {(int)response.StatusCode}: {body.Message}");
        return body.Data!;
    }

    public static Task<HttpResponseMessage> PostJson(this HttpClient client, string url, object body) =>
        client.PostAsJsonAsync(url, body, Options);

    public static Task<HttpResponseMessage> PutJson(this HttpClient client, string url, object body) =>
        client.PutAsJsonAsync(url, body, Options);
}
