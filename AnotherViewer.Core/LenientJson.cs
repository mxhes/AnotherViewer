using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Reads a string setting but treats any other JSON value as empty instead of failing, so one wrongly typed
    /// value cannot make the whole settings file fail to load (which resets every setting).
    /// </summary>
    public sealed class LenientStringConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
                return reader.GetString() ?? string.Empty;
            reader.Skip();
            return string.Empty;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }

    /// <summary>Reads a JSON array as a list of raw elements; anything that is not an array becomes an empty list.</summary>
    public sealed class LenientElementListConverter : JsonConverter<List<JsonElement>>
    {
        public override List<JsonElement> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var list = new List<JsonElement>();
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                reader.Skip();
                return list;
            }
            using var doc = JsonDocument.ParseValue(ref reader);
            foreach (var item in doc.RootElement.EnumerateArray())
                list.Add(item.Clone());
            return list;
        }

        public override void Write(Utf8JsonWriter writer, List<JsonElement> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var item in value)
                item.WriteTo(writer);
            writer.WriteEndArray();
        }
    }
}
