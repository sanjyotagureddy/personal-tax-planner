using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using TaxPlanner.Domain;

namespace TaxPlanner.Infrastructure.Persistence;

/// <summary>
/// Maps planning enums to the exact string codes persisted in SQLite and backup files (e.g. "TDS", "HRA-Form124"),
/// so existing databases and integrity-hashed backups keep working. Parsing is tolerant of case, hyphens and legacy free text.
/// </summary>
internal static class StorageCodes
{
    private static readonly FrozenDictionary<Enum, string> CodeOverrides = new Dictionary<Enum, string>
    {
        [TaxPaymentType.Tds] = "TDS",
        [AttachmentCategory.HraForm124] = "HRA-Form124",
        [AttachmentCategory.TdsForm16] = "TDS-Form16",
    }.ToFrozenDictionary();

    public static readonly FrozenSet<Type> SupportedTypes = new[]
    {
        typeof(RegimePreference), typeof(TaxPaymentType), typeof(PlanningStatus), typeof(ProofStatus),
        typeof(LandlordRelationship), typeof(AttachmentCategory), typeof(RecommendationStatus),
    }.ToFrozenSet();

    public static string ToCode<TEnum>(TEnum value) where TEnum : struct, Enum =>
        CodeOverrides.TryGetValue(value, out var code) ? code : value.ToString();

    public static TEnum Parse<TEnum>(string? code, TEnum fallback) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(code))
            return fallback;

        var trimmed = code.Trim();
        foreach (var (key, value) in CodeOverrides)
        {
            if (key is TEnum typed && string.Equals(value, trimmed, StringComparison.OrdinalIgnoreCase))
                return typed;
        }

        if (Enum.TryParse<TEnum>(trimmed.Replace("-", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        return typeof(TEnum) == typeof(LandlordRelationship)
            ? (TEnum)(object)ParseLegacyRelationship(trimmed)
            : fallback;
    }

    /// <summary>Seed files and early versions stored free text such as "Father" or "Wife".</summary>
    private static LandlordRelationship ParseLegacyRelationship(string text)
    {
        static bool Has(string source, params string[] words) =>
            words.Any(w => source.Contains(w, StringComparison.OrdinalIgnoreCase));

        if (Has(text, "parent", "father", "mother")) return LandlordRelationship.Parent;
        if (Has(text, "spouse", "wife", "husband")) return LandlordRelationship.Spouse;
        if (Has(text, "relative", "brother", "sister", "uncle", "aunt", "son", "daughter")) return LandlordRelationship.Relative;
        if (Has(text, "unrelated", "landlord", "owner", "third")) return LandlordRelationship.Unrelated;
        return LandlordRelationship.Unspecified;
    }

    /// <summary>JSON converter writing/reading the same storage codes, registered for backups and seeds.</summary>
    internal sealed class JsonConverterFactory : System.Text.Json.Serialization.JsonConverterFactory
    {
        public override bool CanConvert(Type typeToConvert) => SupportedTypes.Contains(typeToConvert);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert))!;

        private sealed class Converter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
        {
            public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                Parse(reader.GetString(), default(TEnum));

            public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) =>
                writer.WriteStringValue(ToCode(value));
        }
    }
}
