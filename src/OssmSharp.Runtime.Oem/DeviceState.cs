using System.Collections.Frozen;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace OssmSharp.Runtime.Oem;

/// <summary>
/// Contains complete last-observed firmware controls, without compact protocol metadata or expiry.
/// </summary>
public sealed record DeviceState
{
    private static readonly FrozenSet<string> RequiredFields =
        FrozenSet.ToFrozenSet(["pattern", "speed", "stroke", "depth", "sensation"], StringComparer.Ordinal);

    /// <summary>
    /// Initializes a state representing the quantized firmware result of requested settings.
    /// </summary>
    /// <param name="settings">The requested controls; firmware velocity is rounded down to floor(Speed * Stroke / 100).</param>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> is null.</exception>
    public DeviceState(MotionSettings settings)
        : this(
            (settings ?? throw new ArgumentNullException(nameof(settings))).Pattern,
            settings.DesiredDeviceVelocityPercent,
            settings.Stroke,
            settings.Depth,
            settings.Sensation)
    {
    }

    /// <summary>
    /// Initializes a state from raw firmware controls in one device snapshot.
    /// </summary>
    /// <param name="pattern">The observed pattern.</param>
    /// <param name="currentDeviceVelocityPercent">The finite raw velocity from zero through 100 percent, including decimals; this is not speed.</param>
    /// <param name="stroke">The observed whole-number stroke percentage.</param>
    /// <param name="depth">The observed whole-number depth percentage.</param>
    /// <param name="sensation">The observed whole-number sensation percentage.</param>
    /// <remarks>
    /// Percentages use 50 for 50%, not 0.5. Speed is 100 * currentDeviceVelocityPercent / stroke,
    /// without rounding or limiting it to 100%; zero stroke gives null. Depth and sensation do not affect
    /// the conversion. These percentages do not measure physical speed or strokes per minute.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A control is undefined, outside its range, or firmware velocity is not finite.</exception>
    public DeviceState(StrokePattern pattern, double currentDeviceVelocityPercent, int stroke, int depth, int sensation)
    {
        if (!MotionSettings.IsValidPattern(pattern))
        {
            throw new ArgumentOutOfRangeException(nameof(pattern), pattern, "Pattern must be a defined stroke pattern.");
        }

        if (!double.IsFinite(currentDeviceVelocityPercent) || currentDeviceVelocityPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(currentDeviceVelocityPercent), currentDeviceVelocityPercent, "Firmware velocity must be finite and between zero and 100.");
        }

        ValidatePercentage(stroke, nameof(stroke));
        ValidatePercentage(depth, nameof(depth));
        ValidatePercentage(sensation, nameof(sensation));
        Pattern = pattern;
        CurrentDeviceVelocityPercent = currentDeviceVelocityPercent;
        Stroke = stroke;
        Depth = depth;
        Sensation = sensation;
    }

    /// <summary>
    /// Gets the observed firmware stroke pattern.
    /// </summary>
    public StrokePattern Pattern { get; }

    /// <summary>
    /// Gets the speed calculated from firmware velocity and stroke in this snapshot, or null when stroke is zero.
    /// </summary>
    /// <remarks>
    /// Calculated as 100 * currentDeviceVelocityPercent / stroke without rounding or limiting to 100%.
    /// </remarks>
    public double? Speed => Stroke == 0 ? null : 100 * CurrentDeviceVelocityPercent / Stroke;

    /// <summary>
    /// Gets the observed stroke percentage.
    /// </summary>
    public int Stroke { get; }

    /// <summary>
    /// Gets the observed depth percentage.
    /// </summary>
    public int Depth { get; }

    /// <summary>
    /// Gets the observed sensation percentage.
    /// </summary>
    public int Sensation { get; }

    internal double CurrentDeviceVelocityPercent { get; }

    /// <summary>
    /// Creates a device state from a JSON payload.
    /// </summary>
    /// <param name="data">A serialized JSON object containing pattern, raw firmware speed, stroke, depth, and sensation values; speed may be fractional.</param>
    /// <returns>The device state represented by <paramref name="data"/>.</returns>
    /// <exception cref="InvalidDataException">The payload is null, empty, larger than 512 bytes, or does not contain valid control values.</exception>
    public static DeviceState FromBytes(byte[]? data) =>
        FromBytes(data is null ? ReadOnlySpan<byte>.Empty : data.AsSpan());

    /// <summary>
    /// Creates a device state from a UTF-8 JSON span.
    /// </summary>
    /// <param name="data">A serialized JSON object containing pattern, raw firmware speed, stroke, depth, and sensation values; speed may be fractional.</param>
    /// <returns>The device state represented by <paramref name="data"/>.</returns>
    /// <exception cref="InvalidDataException">The payload is empty, larger than 512 bytes, or does not contain valid control values.</exception>
    public static DeviceState FromBytes(ReadOnlySpan<byte> data)
    {
        if (TryFromBytes(data, out var state, out var errors))
        {
            return state;
        }

        throw new InvalidDataException(string.Join(" ", errors.Select(error => error.ErrorMessage)));
    }

    /// <summary>
    /// Parses observed firmware controls, collecting independently detectable validation errors.
    /// </summary>
    /// <param name="data">A JSON object of at most 512 bytes containing a defined integer pattern, finite raw firmware speed from zero through 100, and integer stroke, depth, and sensation percentages.</param>
    /// <param name="state">The parsed state on success; otherwise, null.</param>
    /// <param name="errors">An empty list on success; otherwise, errors with JSON field names in <see cref="ValidationResult.MemberNames"/>, or "$" for payload-level errors.</param>
    /// <returns>True if the payload contains valid control values; otherwise, false.</returns>
    /// <remarks>
    /// Duplicate fields are rejected. Unknown fields are otherwise ignored. Malformed JSON, excessive nesting,
    /// invalid payload size, or a non-object root produces a payload-level error without field validation.
    /// The speed field is raw velocity, not speed. Its decimals are preserved when
    /// calculating <see cref="Speed"/> from the stroke in the same payload; zero stroke gives null.
    /// </remarks>
    public static bool TryFromBytes(byte[]? data, [NotNullWhen(true)] out DeviceState? state, out IReadOnlyList<ValidationResult> errors) =>
        TryFromBytes(data is null ? ReadOnlySpan<byte>.Empty : data.AsSpan(), out state, out errors);

    /// <summary>
    /// Parses observed firmware controls from a UTF-8 JSON span, collecting independently detectable validation errors.
    /// </summary>
    /// <param name="data">A JSON object of at most 512 bytes containing a defined integer pattern, finite raw firmware speed from zero through 100, and integer stroke, depth, and sensation percentages.</param>
    /// <param name="state">The parsed state on success; otherwise, null.</param>
    /// <param name="errors">An empty list on success; otherwise, errors with JSON field names in <see cref="ValidationResult.MemberNames"/>, or "$" for payload-level errors.</param>
    /// <returns>True if the payload contains valid control values; otherwise, false.</returns>
    public static bool TryFromBytes(ReadOnlySpan<byte> data, [NotNullWhen(true)] out DeviceState? state, out IReadOnlyList<ValidationResult> errors)
    {
        state = null;
        List<ValidationResult> results = [];
        errors = results;
        if (data.IsEmpty || data.Length > 512)
        {
            results.Add(new("Payload must contain between one and 512 bytes.", ["$"]));
            return false;
        }

        try
        {
            var reader = new Utf8JsonReader(data, new JsonReaderOptions { MaxDepth = 8 });
            if (!reader.Read())
            {
                results.Add(new("Payload must contain valid JSON with a maximum depth of eight.", ["$"]));
                return false;
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                results.Add(new("Payload must be a JSON object.", ["$"]));
                return false;
            }

            HashSet<string> names = [with(StringComparer.Ordinal)];
            Dictionary<string, int> controls = [with(StringComparer.Ordinal)];
            double currentDeviceVelocityPercent = 0;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    throw new JsonException();
                }

                string propertyName;
                try
                {
                    propertyName = reader.GetString() ?? string.Empty;
                }
                catch (InvalidOperationException exception)
                {
                    throw new JsonException("JSON property name contains invalid UTF-8 or unpaired surrogates.", exception);
                }
                if (!names.Add(propertyName))
                {
                    results.Add(new($"Field '{propertyName}' must not be duplicated.", [propertyName]));
                }

                if (!reader.Read())
                {
                    throw new JsonException();
                }

                ReadProperty(ref reader, propertyName, controls, ref currentDeviceVelocityPercent, results);
            }

            if (reader.TokenType != JsonTokenType.EndObject || reader.Read())
            {
                throw new JsonException();
            }

            foreach (var name in RequiredFields)
            {
                if (!names.Contains(name))
                {
                    results.Add(new($"Field '{name}' is required.", [name]));
                }
            }

            if (results.Count != 0)
            {
                return false;
            }

            state = new((StrokePattern)controls["pattern"], currentDeviceVelocityPercent, controls["stroke"], controls["depth"], controls["sensation"]);
            return true;
        }
        catch (JsonException)
        {
            results.Clear();
            results.Add(new("Payload must contain valid JSON with a maximum depth of eight.", ["$"]));
            return false;
        }
    }

    private static void ReadProperty(
        ref Utf8JsonReader reader,
        string propertyName,
        Dictionary<string, int> controls,
        ref double currentDeviceVelocityPercent,
        List<ValidationResult> results)
    {
        if (propertyName == "pattern")
        {
            if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var pattern))
            {
                SkipComposite(ref reader);
                results.Add(new("Field 'pattern' must be a 32-bit integer.", [propertyName]));
            }
            else if (!MotionSettings.IsValidPattern((StrokePattern)pattern))
            {
                results.Add(new("Pattern must be a defined stroke pattern.", [propertyName]));
            }
            else
            {
                controls[propertyName] = pattern;
            }
        }
        else if (propertyName == "speed")
        {
            if (reader.TokenType != JsonTokenType.Number
                || !reader.TryGetDouble(out currentDeviceVelocityPercent)
                || !double.IsFinite(currentDeviceVelocityPercent)
                || currentDeviceVelocityPercent is < 0 or > 100)
            {
                SkipComposite(ref reader);
                results.Add(new("Field 'speed' must be finite and between zero and 100.", ["speed"]));
            }
        }
        else if (propertyName is "stroke" or "depth" or "sensation")
        {
            if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out var percentage))
            {
                SkipComposite(ref reader);
                results.Add(new($"Field '{propertyName}' must be a 32-bit integer.", [propertyName]));
            }
            else if (!MotionSettings.IsValidPercentage(percentage))
            {
                results.Add(new($"Field '{propertyName}' must be between zero and 100.", [propertyName]));
            }
            else
            {
                controls[propertyName] = percentage;
            }
        }
        else
        {
            SkipComposite(ref reader);
        }
    }

    private static void SkipComposite(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray)
        {
            reader.Skip();
        }
    }

    private static void ValidatePercentage(int value, string parameterName)
    {
        if (!MotionSettings.IsValidPercentage(value))
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Percentage must be between zero and 100.");
        }
    }
}
