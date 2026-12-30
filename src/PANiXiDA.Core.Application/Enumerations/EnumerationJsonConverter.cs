using System.Text.Json.Serialization;

namespace PANiXiDA.Core.Application.Enumerations;

/// <summary>Serializes generated enumeration values by name and rejects numeric representations.</summary>
/// <typeparam name="TEnum">The generated application enum.</typeparam>
public sealed class EnumerationJsonConverter<TEnum>() : JsonStringEnumConverter<TEnum>(allowIntegerValues: false)
    where TEnum : struct, Enum;
