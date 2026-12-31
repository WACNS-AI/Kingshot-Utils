using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>
/// The <c>troops</c> block of a player read with <c>include=troops</c>. The API docs (2026-12-30) show an object per type,
/// <c>{"tier":11,"truegold":true,"truegold_level":4}</c>, but no real response is recorded in the repo yet, so the block is kept as the raw JSON it
/// arrived as and read by name in <c>TroopsMapper</c>, which skips what it cannot read.
/// A real response must be saved as a test fixture before <c>api.include_troops</c> is switched on.
/// </summary>
[JsonConverter(typeof(TroopsDtoConverter))]
public sealed record TroopsDto(JsonElement Raw);

public sealed class TroopsDtoConverter : JsonConverter<TroopsDto>
{
    public override TroopsDto? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        return new TroopsDto(doc.RootElement.Clone());
    }

    public override void Write(Utf8JsonWriter writer, TroopsDto value, JsonSerializerOptions options) => value.Raw.WriteTo(writer);
}
