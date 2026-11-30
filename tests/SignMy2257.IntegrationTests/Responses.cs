namespace SignMy2257.IntegrationTests;

/// <summary>Response headers a test expects to be present.</summary>
internal static class Responses
{
    public static Uri Location(this HttpResponseMessage response) => response.Headers.Location
        ?? throw new InvalidOperationException($"The {(int)response.StatusCode} response is not a redirect.");

    public static string? MediaType(this HttpResponseMessage response) => response.Content.Headers.ContentType?.MediaType;
}
