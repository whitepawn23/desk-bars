using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using DesktopBars.WidgetSdk;

namespace DesktopBars;

/// <summary>The validated settings snapshot and polling interval supplied to a widget.</summary>
internal sealed record WidgetConfiguration(IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, object?> Parameters, int RefreshSeconds, bool Ready)
{
    /// <summary>The reserved setting key for the automatic refresh interval.</summary>
    internal const string RefreshKey = WidgetRefresh.SettingKey;
    internal static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm";

    /// <summary>Returns the allowed input length, shared by validation and the editor control.</summary>
    internal static int MaxInputLength(WidgetSetting field) =>
        Math.Clamp(field.MaxLength, 1, field.Kind == WidgetSettingKind.Url ? 2048 : 160);

    /// <summary>Validates the declared form and adds the refresh field for automatic widgets.</summary>
    internal static WidgetSetting[] Fields(IDeskBarsWidget widget, bool automatic)
    {
        if (!widget.IsConfigurable) return [];
        var fields = widget.Settings.ToList();
        if (fields.Any(field => string.IsNullOrWhiteSpace(field.Key) || field.Key.Length > 60 || field.Key.StartsWith('$')) ||
            fields.Select(field => field.Key).Distinct(StringComparer.Ordinal).Count() != fields.Count)
            throw new InvalidDataException("Use unique settings keys and reserve keys beginning with $ for DeskBars.");
        if (fields.Any(field => field.Kind == WidgetSettingKind.Dropdown &&
            (field.Options.Count == 0 && field.Lookup is null || field.Options.Any(option => string.IsNullOrWhiteSpace(option.Value)) ||
            field.Options.Select(option => option.Value).Distinct(StringComparer.Ordinal).Count() != field.Options.Count)))
            throw new InvalidDataException("Dropdown fields need options with unique nonempty values.");

        if (automatic)
        {
            var refresh = widget.Refresh;
            if (refresh.MinimumSeconds < 1 || refresh.MaximumSeconds > 86400 ||
                refresh.DefaultSeconds < refresh.MinimumSeconds || refresh.DefaultSeconds > refresh.MaximumSeconds)
                throw new InvalidDataException("Refresh settings must be between 1 second and 1 day.");
            fields.Add(new WidgetSetting(RefreshKey, "Refresh every", refresh.DefaultSeconds.ToString(Invariant), Required: true)
            {
                Kind = WidgetSettingKind.Range, Minimum = refresh.MinimumSeconds, Maximum = refresh.MaximumSeconds,
                Step = 1, Unit = "seconds", Options = refresh.Options
            });
        }
        return fields.ToArray();
    }

    /// <summary>Combines saved values with defaults and resolves their typed representations.</summary>
    internal static WidgetConfiguration Resolve(IReadOnlyList<WidgetSetting> fields, int defaultSeconds,
        IReadOnlyDictionary<string, string>? saved)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
        var interval = defaultSeconds;
        var ready = true;
        foreach (var field in fields)
        {
            var source = saved?.GetValueOrDefault(field.Key) ?? field.DefaultValue;
            var error = Validate(field, source, out var normalized, out var value);
            // A widget update can invalidate an older saved value. Try the new default before blocking reads.
            if (error is not null)
                error = Validate(field, field.DefaultValue, out normalized, out value);
            ready &= error is null;
            values.Add(field.Key, normalized);
            if (field.Key == RefreshKey && value is decimal seconds && seconds is >= 1 and <= 86400)
                interval = (int)seconds;
            else if (field.Key != RefreshKey)
                parameters.Add(field.Key, value);
        }

        return new(new ReadOnlyDictionary<string, string>(values),
            new ReadOnlyDictionary<string, object?>(parameters), interval, ready);
    }

    /// <summary>Normalizes and validates one submitted field and reports any displayable error.</summary>
    internal static string? Validate(WidgetSetting field, string? input, out string canonical, out object? value)
    {
        canonical = input?.Trim() ?? "";
        value = null;
        if (canonical.Length == 0 && field.Kind == WidgetSettingKind.Boolean && !field.Required)
            canonical = "false";
        if (canonical.Length == 0)
            return field.Required ? $"{field.Label} is required." : null;
        if (canonical.Length > MaxInputLength(field))
            return $"{field.Label} is too long.";
        var chosen = canonical;
        if (field.Options.Count > 0 && !field.Options.Any(option => option.Value == chosen))
            return $"Select an available value for {field.Label}.";

        switch (field.Kind)
        {
            case WidgetSettingKind.Number:
            case WidgetSettingKind.Range:
                if (!decimal.TryParse(canonical, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Invariant, out var number))
                    return $"Enter a number for {field.Label}.";
                if ((field.Minimum is { } min && number < min) || (field.Maximum is { } max && number > max))
                    return $"{field.Label} is outside the allowed range.";
                // The step grid starts at the configured minimum, as it does in a native range input.
                if (field.Step is > 0 && (number - (field.Minimum ?? 0)) % field.Step.Value != 0)
                    return $"{field.Label} must use increments of {field.Step.Value.ToString(Invariant)}.";
                canonical = number.ToString(Invariant);
                value = number;
                return null;
            case WidgetSettingKind.Boolean:
                if (!bool.TryParse(canonical, out var enabled)) return $"Choose on or off for {field.Label}.";
                canonical = enabled ? "true" : "false";
                value = enabled;
                return null;
            case WidgetSettingKind.DateTime:
                if (!DateTime.TryParseExact(canonical, DateTimeFormat, Invariant, DateTimeStyles.None, out var date))
                    return $"Enter a valid date and time for {field.Label}.";
                value = date;
                return null;
            case WidgetSettingKind.Url:
                if (!Uri.TryCreate(canonical, UriKind.Absolute, out var url) || !url.IsWellFormedOriginalString() ||
                    url.Scheme is not ("http" or "https") || url.Host.Length == 0 || url.UserInfo.Length != 0)
                    return $"Enter a complete HTTP or HTTPS URL for {field.Label}.";
                value = url;
                return null;
            default:
                if (field.Pattern is { Length: > 0 } pattern)
                {
                    try
                    {
                        if (!Regex.IsMatch(canonical, $"\\A(?:{pattern})\\z", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
                            return field.ValidationMessage ?? $"Enter a valid value for {field.Label}.";
                    }
                    catch (Exception error) when (error is ArgumentException or RegexMatchTimeoutException)
                    {
                        return $"Could not validate {field.Label}.";
                    }
                }
                value = canonical;
                return null;
        }
    }
}
