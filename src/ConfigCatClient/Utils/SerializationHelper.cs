using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ConfigCat.Client.Models;
using ConfigCat.Client.Override;

#if !NETCOREAPP3_0_OR_GREATER
using System.Buffers;
using System.Text;
#endif

namespace ConfigCat.Client.Utils;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(Config))]
[JsonSerializable(typeof(LocalFileDataSource.SimplifiedConfig))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, JsonNode>))]
internal partial class SourceGenSerializationContext : JsonSerializerContext
{
    public static readonly SourceGenSerializationContext Tolerant = new SourceGenSerializationContext(new JsonSerializerOptions
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    // Implemented by System.Text.Json source generator.
    // See also:
    // * https://devblogs.microsoft.com/dotnet/try-the-new-system-text-json-source-generator/
    // * https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/source-generation
}

internal static partial class SerializationHelper
{
    public static Config? DeserializeConfig(ReadOnlySpan<char> json, bool tolerant = false, bool throwOnError = true)
    {
        try
        {
            return JsonSerializer.Deserialize(json, (tolerant ? SourceGenSerializationContext.Tolerant : SourceGenSerializationContext.Default).Config);
        }
        catch when (!throwOnError)
        {
            return default;
        }
    }

    public static LocalFileDataSource.SimplifiedConfig? DeserializeSimplifiedConfig(ReadOnlySpan<char> json, bool tolerant = false, bool throwOnError = true)
    {
        try
        {
            return JsonSerializer.Deserialize(json, (tolerant ? SourceGenSerializationContext.Tolerant : SourceGenSerializationContext.Default).SimplifiedConfig);
        }
        catch when (!throwOnError)
        {
            return default;
        }
    }

    public static string[]? DeserializeStringArray(ReadOnlySpan<char> json, bool tolerant = false, bool throwOnError = true)
    {
        try
        {
            return JsonSerializer.Deserialize(json, (tolerant ? SourceGenSerializationContext.Tolerant : SourceGenSerializationContext.Default).StringArray);
        }
        catch when (!throwOnError)
        {
            return default;
        }
    }

    public static string SerializeStringArray(string[] obj, bool unescapeAstral = false)
    {
        var json = JsonSerializer.Serialize(obj, SourceGenSerializationContext.Tolerant.StringArray);
        return unescapeAstral ? UnescapeAstralCodePoints(json) : json;
    }

    public static string SerializeStringList(IReadOnlyList<string> obj, bool unescapeAstral = false)
    {
        var json = JsonSerializer.Serialize(obj, SourceGenSerializationContext.Tolerant.IReadOnlyListString);
        return unescapeAstral ? UnescapeAstralCodePoints(json) : json;
    }

    public static string SerializeUser(User obj, bool unescapeAstral = false)
    {
        // NOTE: When using System.Text.Json source generation, polymorphic types can't be serialized unless
        // all the possible concrete type are listed using JsonSerializableAttribute.
        // However, we allow consumers to pass values of any type in custom user attributes, so obviously
        // there is no way to list all the possible types. As a best effort, we can approximate the output of
        // the non-source generated serialization by building a JSON DOM and serializing that.
        var attributes = obj.GetAllAttributes(value =>
        {
            HashSet<object>? visitedCollections = null;
            return UnknownValueToJsonNode(value, ref visitedCollections);
        });

        var json = JsonSerializer.Serialize(attributes!, SourceGenSerializationContext.Tolerant.DictionaryStringJsonNode);
        return unescapeAstral ? UnescapeAstralCodePoints(json) : json;
    }

    private static JsonNode? UnknownValueToJsonNode(object? value, ref HashSet<object>? visitedCollections)
    {
        if (value is null)
        {
            return null;
        }

        var typeCode = Type.GetTypeCode(value.GetType());
        switch (typeCode)
        {
            case TypeCode.Boolean: return JsonValue.Create((bool)value);
            case TypeCode.Char: return JsonValue.Create((char)value);
            case TypeCode.SByte: return JsonValue.Create((sbyte)value);
            case TypeCode.Byte: return JsonValue.Create((byte)value);
            case TypeCode.Int16: return JsonValue.Create((short)value);
            case TypeCode.UInt16: return JsonValue.Create((ushort)value);
            case TypeCode.Int32: return JsonValue.Create((int)value);
            case TypeCode.UInt32: return JsonValue.Create((uint)value);
            case TypeCode.Int64: return JsonValue.Create((long)value);
            case TypeCode.UInt64: return JsonValue.Create((ulong)value);
#if NETCOREAPP3_0_OR_GREATER
            case TypeCode.Single: return JsonValue.Create((float)value);
            case TypeCode.Double: return JsonValue.Create((double)value);
#else
            // On older frameworks, System.Text.Json doesn't serialize float and double values using the shortest
            // round-trip format. E.g. 3.14 -> 3.1400000000000001. We need to manually work around this.
            case TypeCode.Single:
            case TypeCode.Double:
                var s = typeCode == TypeCode.Double
                    ? ((double)value).ToShortestRoundtripString()
                    : ((float)value).ToShortestRoundtripString();

                var byteCount = Encoding.UTF8.GetByteCount(s);
                var bytes = ArrayPool<byte>.Shared.Rent(byteCount);
                try
                {
                    Encoding.UTF8.GetBytes(s, 0, s.Length, bytes, 0);
                    var utf8Reader = new Utf8JsonReader(bytes.AsSpan(0, byteCount));
                    var jsonElement = JsonElement.ParseValue(ref utf8Reader);
                    return JsonValue.Create(jsonElement);
                }
                finally { ArrayPool<byte>.Shared.Return(bytes); }
#endif
            case TypeCode.Decimal: return JsonValue.Create((decimal)value);
            case TypeCode.DateTime: return JsonValue.Create((DateTime)value);
            case TypeCode.String: return JsonValue.Create((string)value);
        }

        if (value is DateTimeOffset dateTimeOffset)
        {
            return JsonValue.Create(dateTimeOffset);
        }

        if (value is Guid guid)
        {
            return JsonValue.Create(guid);
        }

        if (value is IEnumerable enumerable)
        {
            visitedCollections ??= new HashSet<object>();
            if (!visitedCollections.Add(enumerable))
            {
                // NOTE: We need to check for circular references because that would result in a StackOverflowException, which would bring down the process.
                throw new InvalidOperationException("A circular reference was detected in the serialized object graph.");
            }

            JsonNode jsonNode;
            if (value is IDictionary dictionary)
            {
                var jsonObject = new JsonObject();
                var enumerator = dictionary.GetEnumerator();
                using (enumerator as IDisposable)
                {
                    while (enumerator.MoveNext())
                    {
                        var entry = enumerator.Entry;
                        jsonObject.Add(entry.Key?.ToString() ?? "", UnknownValueToJsonNode(entry.Value, ref visitedCollections));
                    }
                }
                jsonNode = jsonObject;
            }
            else
            {
                var jsonArray = new JsonArray();
                foreach (var item in enumerable)
                {
                    jsonArray.Add(UnknownValueToJsonNode(item, ref visitedCollections));
                }
                jsonNode = jsonArray;
            }

            visitedCollections!.Remove(enumerable);
            return jsonNode;
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }

#if NET7_0_OR_GREATER
    [GeneratedRegex(@"\\u[dD][89abAB][0-9a-fA-F]{2}\\u[dD][c-fC-F][0-9a-fA-F]{2}", RegexOptions.CultureInvariant, 5000)]
    private static partial Regex EscapedSurrogatePairsRegex();
#else
    private static readonly Regex EscapedSurrogatePairsRegexCached = new Regex(@"\\u[dD][89abAB][0-9a-fA-F]{2}\\u[dD][c-fC-F][0-9a-fA-F]{2}", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
    private static Regex EscapedSurrogatePairsRegex() => EscapedSurrogatePairsRegexCached;
#endif

    private static string UnescapeAstralCodePoints(string json)
    {
        // NOTE: There's no easy way to configure System.Text.Json not to encode surrogate pairs (i.e. Unicode code points above U+FFFF).
        // The only way of doing it during serialization (https://github.com/dotnet/runtime/issues/54193#issuecomment-861155179) needs unsafe code,
        // which we want to avoid in this project. So, we resort to the following regex-based workaround:
        return EscapedSurrogatePairsRegex().Replace(json, match =>
        {
            // Ignore possible matches that aren't really escaped ('\\uD800\uDC00', '\\\\uD800\uDC00', etc.)
            var isEscaped = true;
            for (var i = match.Index - 1; i >= 0; i--)
            {
                if (json[i] != '\\')
                {
                    break;
                }
                isEscaped = !isEscaped;
            }
            if (!isEscaped)
            {
                return match.Value;
            }

            var highSurrogate = ushort.Parse(match.Value.AsSpan(2, 4).ToParsable(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            var lowSurrogate = ushort.Parse(match.Value.AsSpan(8, 4).ToParsable(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            return char.ConvertFromUtf32(char.ConvertToUtf32((char)highSurrogate, (char)lowSurrogate));
        });
    }
}
