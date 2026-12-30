using System.Text.Json;
using System.Text.Json.Serialization;

namespace PANiXiDA.Core.Application.Enumerations;

/// <summary>Serializes a single declared application enum name using the domain's ordinal comparison.</summary>
/// <typeparam name="TEnum">The generated application enum.</typeparam>
public sealed class EnumerationJsonConverter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
{
    /// <inheritdoc />
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var name = reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName ? reader.GetString()!.Trim() : null;
        if (Enum.TryParse<TEnum>(name, out var value) && Enum.GetName(value) == name)
        {
            return value;
        }

        throw new JsonException($"Expected a single declared {typeof(TEnum).Name} name.");
    }

    /// <inheritdoc />
    public override TEnum ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => Read(ref reader, typeToConvert, options);

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(GetName(value));
    }

    /// <inheritdoc />
    public override void WriteAsPropertyName(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WritePropertyName(GetName(value));
    }

    private static string GetName(TEnum value) =>
        Enum.GetName(value) ?? throw new JsonException($"Undefined {typeof(TEnum).Name} value.");
}
