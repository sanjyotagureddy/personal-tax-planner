using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaxPlanner.Infrastructure.Tests.Characterization;

/// <summary>
/// Minimal approval-testing helper. Compares a value against Snapshots/{name}.approved.{ext} next to this file.
/// On mismatch or missing snapshot a .received file is written for diffing.
/// Set UPDATE_SNAPSHOTS=1 to (re)approve the current output.
/// </summary>
internal static class SnapshotAssert
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(), new NormalizedDecimalConverter() }
    };

    public static void MatchesJson(string name, object value, [CallerFilePath] string callerPath = "") =>
        Matches(name, "json", JsonSerializer.Serialize(value, JsonOptions), callerPath);

    public static void MatchesText(string name, string extension, string text, [CallerFilePath] string callerPath = "") =>
        Matches(name, extension, text, callerPath);

    private static void Matches(string name, string extension, string actual, string callerPath)
    {
        var dir = Path.Combine(Path.GetDirectoryName(callerPath)!, "Snapshots");
        Directory.CreateDirectory(dir);
        var approvedPath = Path.Combine(dir, $"{name}.approved.{extension}");
        var receivedPath = Path.Combine(dir, $"{name}.received.{extension}");
        actual = Normalize(actual);

        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            File.WriteAllText(approvedPath, actual);
            File.Delete(receivedPath);
            return;
        }

        if (!File.Exists(approvedPath))
        {
            File.WriteAllText(receivedPath, actual);
            Assert.Fail($"No approved snapshot for '{name}'. Review {receivedPath} and re-run with UPDATE_SNAPSHOTS=1 to approve.");
        }

        var expected = Normalize(File.ReadAllText(approvedPath));
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            File.WriteAllText(receivedPath, actual);
            Assert.Fail($"Snapshot '{name}' changed. Diff {approvedPath} against {receivedPath}.");
        }

        File.Delete(receivedPath);
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd() + "\n";

    /// <summary>Writes decimals without trailing zeros so 100.00 and 100 compare equal.</summary>
    private sealed class NormalizedDecimalConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
            writer.WriteRawValue((value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture));
    }
}
