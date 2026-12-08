using System.Reflection;
using System.Text.RegularExpressions;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace BuildingBlocks.Observability;

/// <summary>
/// F-64 (ADR 0012 section 3, D-18, threat model T-43): the code-level redaction of every Serilog event, before either
/// sink (stdout JSON and OTLP) sees it. Two layers:
/// <list type="bullet">
/// <item><see cref="PiiMaskingPolicy"/> - any object destructured into a log event (<c>{@Guest}</c>) has its contact,
/// name and credential properties replaced by <c>***</c>, whatever its type.</item>
/// <item><see cref="PiiMaskingEnricher"/> - a safety net over every property value: e-mail addresses and JWT-shaped
/// strings become <c>***</c>, and properties named like contact data or credentials are masked whole.</item>
/// </list>
/// The collector's <c>transform/redact</c> processor is the second line for OTLP; stdout has only this one.
/// </summary>
public static partial class PiiRedaction
{
    public const string Mask = "***";

    /// <summary>Property names that are personal data or credentials (case-insensitive, also as a suffix: guestEmail).</summary>
    [GeneratedRegex(@"(?i)(email|e-mail|phone|firstname|first_name|lastname|last_name|fullname|full_name|guestname|password|secret|token|authorization|dietary)$", RegexOptions.CultureInvariant)]
    internal static partial Regex SensitiveName();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*", RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();

    /// <summary>Adds both layers to a logger configuration.</summary>
    public static LoggerConfiguration WithPiiRedaction(this LoggerConfiguration logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        return logger.Destructure.With<PiiMaskingPolicy>().Enrich.With<PiiMaskingEnricher>();
    }

    /// <summary>Masks e-mail addresses and JWT-shaped substrings in free text.</summary>
    public static string MaskText(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Jwt().Replace(Email().Replace(value, Mask), Mask);
    }

    internal static LogEventPropertyValue MaskValue(string? name, LogEventPropertyValue value) => value switch
    {
        _ when name is not null && SensitiveName().IsMatch(name) => new ScalarValue(Mask),
        ScalarValue { Value: string text } when MaskText(text) is var masked && masked != text => new ScalarValue(masked),
        StructureValue structure => new StructureValue(structure.Properties.Select(p => new LogEventProperty(p.Name, MaskValue(p.Name, p.Value))), structure.TypeTag),
        SequenceValue sequence => new SequenceValue(sequence.Elements.Select(e => MaskValue(null, e))),
        DictionaryValue dictionary => new DictionaryValue(dictionary.Elements.Select(kv =>
            new KeyValuePair<ScalarValue, LogEventPropertyValue>(kv.Key, MaskValue(kv.Key.Value?.ToString(), kv.Value)))),
        _ => value,
    };
}

/// <summary>Destructures any non-scalar object with its sensitive properties masked (D-18 "destructuring policies").</summary>
public sealed class PiiMaskingPolicy : IDestructuringPolicy
{
    public bool TryDestructure(object value, ILogEventPropertyValueFactory propertyValueFactory, out LogEventPropertyValue result)
    {
        ArgumentNullException.ThrowIfNull(propertyValueFactory);
        var type = value?.GetType();
        if (value is null || type is null || type.IsPrimitive || type.IsEnum || value is string or decimal or DateTime or DateTimeOffset or Guid or TimeSpan
            || value is System.Collections.IEnumerable || type.Namespace?.StartsWith("System", StringComparison.Ordinal) == true)
        {
            result = null!;
            return false;
        }

        var properties = new List<LogEventProperty>();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanRead)
            {
                continue;
            }

            LogEventPropertyValue propertyValue;
            if (PiiRedaction.SensitiveName().IsMatch(property.Name))
            {
                propertyValue = new ScalarValue(PiiRedaction.Mask);
            }
            else
            {
                object? raw;
                try
                {
                    raw = property.GetValue(value);
                }
#pragma warning disable CA1031 // A throwing getter must not break logging.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    raw = $"<{ex.GetType().Name}>";
                }

                propertyValue = PiiRedaction.MaskValue(property.Name, propertyValueFactory.CreatePropertyValue(raw, destructureObjects: true));
            }

            properties.Add(new LogEventProperty(property.Name, propertyValue));
        }

        result = new StructureValue(properties, type.Name);
        return true;
    }
}

/// <summary>Safety net over every property of every event: masks by name, e-mail and JWT patterns.</summary>
public sealed class PiiMaskingEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        foreach (var (name, value) in logEvent.Properties.ToList())
        {
            var masked = PiiRedaction.MaskValue(name, value);
            if (!ReferenceEquals(masked, value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, masked));
            }
        }
    }
}
