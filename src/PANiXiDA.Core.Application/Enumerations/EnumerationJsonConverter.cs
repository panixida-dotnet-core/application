using System.Text.Json.Serialization;

namespace PANiXiDA.Core.Application.Enumerations;

/// <summary>Configures the standard string enum converter to reject integer representations.</summary>
/// <typeparam name="TEnum">The generated application enum.</typeparam>
public sealed class EnumerationJsonConverter<TEnum>()
    : JsonStringEnumConverter<TEnum>(namingPolicy: null, allowIntegerValues: false)
    where TEnum : struct, Enum;
