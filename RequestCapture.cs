using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

namespace KeyFlare;

public sealed record RequestCapture(string Method, string Target, string UserAgent, string? Model, string Input,
    string Headers, byte[] Body, string? PeerIp, string? ClientIp)
{
    public static async Task<(RequestCapture Capture, JsonElement Json)> Read(HttpContext context, ClientIpResolver clientIps)
    {
        var request = context.Request;
        using var stream = new MemoryStream();
        await request.Body.CopyToAsync(stream, context.RequestAborted);
        var bytes = stream.ToArray();
        JsonElement json = default;
        if (bytes.Length > 0)
        {
            try { json = JsonSerializer.Deserialize<JsonElement>(bytes); }
            catch (JsonException) { /* Keep malformed bodies available for inspection. */ }
        }
        var model = request.RouteValues["model"] as string;
        var text = new List<string>();
        if (json.ValueKind == JsonValueKind.Object)
        {
            if (json.TryGetProperty("model", out var field) && field.ValueKind == JsonValueKind.String)
                model ??= field.GetString();
            foreach (var name in new[] { "instructions", "system", "systemInstruction", "messages", "input", "contents" })
                if (json.TryGetProperty(name, out var content)) CollectText(content, text);
        }
        var headers = new StringBuilder();
        foreach (var (name, values) in request.Headers)
            foreach (var value in values) headers.Append(name).Append(": ").AppendLine(value);
        var peer = context.Connection.RemoteIpAddress;
        var target = context.Features.Get<IHttpRequestFeature>()?.RawTarget ?? request.Path + request.QueryString;
        return (new(request.Method, target, request.Headers.UserAgent.ToString(), model, string.Join("\n", text),
            headers.ToString(), bytes, peer?.ToString(), clientIps.Resolve(peer, request.Headers)?.ToString()), json);
    }

    private static void CollectText(JsonElement element, List<string> result)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                result.Add(element.GetString()!);
                break;
            case JsonValueKind.Array:
                foreach (var child in element.EnumerateArray()) CollectText(child, result);
                break;
            case JsonValueKind.Object:
                foreach (var field in element.EnumerateObject())
                    if (field.Name is "text" or "content" or "parts") CollectText(field.Value, result);
                break;
        }
    }
}
