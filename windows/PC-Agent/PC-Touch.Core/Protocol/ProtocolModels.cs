using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCTouch.Core.Protocol;

public sealed class ProtocolEnvelope
{
    [JsonPropertyName("v")] public int V { get; set; } = 1;
    [JsonPropertyName("type")] public required string Type { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    [JsonPropertyName("ts")] public long Ts { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    [JsonPropertyName("payload")] public JsonElement Payload { get; set; }

    public static string Serialize<T>(string type, T payload)
    {
        var obj = new
        {
            v = 1,
            type,
            id = Guid.NewGuid().ToString("N")[..12],
            ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            payload
        };
        return JsonSerializer.Serialize(obj);
    }
}

public sealed record StreamConfig(int Width = 1920, int Height = 1080, int Fps = 60, int MaxBitrateKbps = 8000);

public sealed record MonitorDescriptor(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("isPrimary")] bool IsPrimary,
    [property: JsonPropertyName("isVirtual")] bool IsVirtual,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("dpiScale")] double DpiScale,
    [property: JsonPropertyName("refreshRate")] int RefreshRate
);
