using System.Globalization;
using System.Text.RegularExpressions;

namespace Holster;

public enum SettingKind { Switch, Choice, Number, Text }

public sealed record Option(string Value, string Label);

/// <summary>One key=value line of a mod's settings file. What it can be set to is worked out from the value and the
/// comment after it: "1 = yes, 0 = no" lists the options, "(0-300)" is a range.</summary>
public sealed partial record Setting(string Key, string Value)
{
    static readonly string[][] Words = [["0", "1"], ["off", "on"], ["false", "true"], ["no", "yes"]];

    public string Label { get; init; } = "";
    public string Help { get; init; } = "";
    public string Section { get; init; } = "";
    public SettingKind Kind { get; init; }
    public IReadOnlyList<Option> Options { get; init; } = [];
    public int? Min { get; init; }
    public int? Max { get; init; }
    /// <summary>0 has a meaning of its own, below <see cref="Min"/>.</summary>
    public bool ZeroToo { get; init; }
    /// <summary>False if the mod uses its default because the file doesn't have the key.</summary>
    public bool InFile { get; init; } = true;

    internal static Setting Of(string key, string value, string comment, KnownSetting? known)
    {
        var found = OptionPattern().Matches(comment);
        var options = known?.Options ?? found.Select((m, i) =>
            {
                var end = i + 1 < found.Count ? found[i + 1].Index : comment.Length;
                var label = comment[(m.Index + m.Length)..end].Trim(' ', ',', ';', '.', '\t');
                return new Option(m.Groups[1].Value, label.Length is > 0 and <= 60 ? label : m.Groups[1].Value);
            }).DistinctBy(o => o.Value).OrderBy(o => o.Value.Length).ThenBy(o => o.Value, StringComparer.Ordinal).ToList();
        var range = RangePattern().Match(comment);
        var (min, max) = known is { Max: { } to } ? (known.Min, to)
            : range.Success ? (int.Parse(range.Groups[1].Value), int.Parse(range.Groups[2].Value)) : ((int?)null, (int?)null);
        var s = new Setting(key, value)
        {
            Label = known?.Label ?? char.ToUpperInvariant(key[0]) + key[1..].Replace('_', ' '),
            Help = known?.Help ?? comment,
            Section = known?.Section ?? "",
        };

        var number = decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n);
        if (number && min < max && (n == 0 || (n >= min && n <= max)))
            return s with { Kind = SettingKind.Number, Min = min, Max = max, ZeroToo = min > 0 && (known?.ZeroToo ?? (n == 0 || options.Any(o => o.Value == "0"))) };
        if (options.Count is >= 3 and <= 8 && options.Any(o => o.Value == value) || known?.Options != null)
            // A value the list doesn't know stays there to be seen.
            return s with { Kind = SettingKind.Choice, Options = options.Any(o => o.Value == value) ? options : [new(value, value), .. options] };
        if (Words.Any(w => w.Contains(value, StringComparer.OrdinalIgnoreCase)) && known is not { IsText: true }) return s with { Kind = SettingKind.Switch };
        return s with { Kind = number && known is not { IsText: true } ? SettingKind.Number : SettingKind.Text };
    }

    public bool IsOn => Words.Any(w => w[1].Equals(Value, StringComparison.OrdinalIgnoreCase));

    /// <summary>The value for on or off, in the words the file uses: a mod that reads "on" may not understand "1".</summary>
    public string Switched(bool on) =>
        (Words.FirstOrDefault(w => w.Contains(Value, StringComparer.OrdinalIgnoreCase)) ?? Words[0])[on ? 1 : 0];

    /// <summary>What was typed, made fit for the file, or null if it can't be used.</summary>
    public string? Fit(string typed)
    {
        typed = typed.Trim();
        if (Kind != SettingKind.Number)
            // A # after a space would turn the rest into a comment.
            return typed.Any(char.IsControl) || typed.StartsWith('#') || typed.Contains(" #") ? null : typed;
        typed = typed.Replace(',', '.');
        if (!decimal.TryParse(typed, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)) return null;
        if (ZeroToo && n == 0) return "0";
        if (Max != null) n = Math.Clamp(Math.Round(n), Min!.Value, Max.Value);
        return n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The next value up or down, in a step that suits its size.</summary>
    public string Stepped(int direction)
    {
        if (!decimal.TryParse(Value, CultureInfo.InvariantCulture, out var n)) return Value;
        if (ZeroToo && n == 0) return direction > 0 ? $"{Min}" : "0";
        if (ZeroToo && direction < 0 && n <= Min) return "0";
        var step = Value.Contains('.') ? 0.1m : Max >= 1000 ? 10 : Max >= 100 ? 5 : 1;
        if (Max == null) while (Math.Abs(n) >= step * 100) step *= 10;
        var next = n + direction * step;
        if (n >= 0 && next < 0) next = 0;
        return Fit(next.ToString(CultureInfo.InvariantCulture))!;
    }

    [GeneratedRegex(@"(?<![\w.,–-])(\d{1,6}) = ")]
    private static partial Regex OptionPattern();

    [GeneratedRegex(@"\((\d{1,6})\s?[–-]\s?(\d{1,6})\)")]
    private static partial Regex RangePattern();
}
