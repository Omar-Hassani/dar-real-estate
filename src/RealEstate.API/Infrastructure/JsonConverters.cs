using System.Text.Json;
using System.Text.Json.Serialization;

namespace RealEstate.API.Infrastructure;

/// <summary>
/// [Flags] enums as JSON arrays: PowerBackup.Solar | PowerBackup.Amperes  ⇄  ["Solar","Amperes"].
/// Much easier for Angular (multi-select checkboxes) than "Solar, Amperes" or 3.
/// Reading also accepts a number or a comma-separated string.
/// </summary>
public sealed class FlagsEnumArrayConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsEnum && typeToConvert.IsDefined(typeof(FlagsAttribute), false);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(FlagsEnumArrayConverter<>).MakeGenericType(typeToConvert))!;

    private sealed class FlagsEnumArrayConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        private static readonly T[] Values = Enum.GetValues<T>().Where(v => Convert.ToInt64(v) != 0).ToArray();

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Number:
                    return (T)Enum.ToObject(typeof(T), reader.GetInt64());
                case JsonTokenType.String:
                    return Enum.Parse<T>(reader.GetString()!, ignoreCase: true);
                case JsonTokenType.Null:
                    return default;
                case JsonTokenType.StartArray:
                    long result = 0;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType != JsonTokenType.String || !Enum.TryParse<T>(reader.GetString(), true, out var flag))
                            throw new JsonException($"Invalid value for {typeof(T).Name}.");
                        result |= Convert.ToInt64(flag);
                    }
                    return (T)Enum.ToObject(typeof(T), result);
                default:
                    throw new JsonException($"Invalid value for {typeof(T).Name}.");
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var flag in Values)
                if (value.HasFlag(flag)) writer.WriteStringValue(flag.ToString());
            writer.WriteEndArray();
        }
    }
}
