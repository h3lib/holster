namespace Holster;

/// <summary>Versions such as 1.2.3 and ranges such as ^1.2.0, as mods use them for their dependencies.</summary>
public static class VersionRange
{
    /// <summary>Below 0 if a is older than b, null if one of them isn't a version.</summary>
    public static int? Compare(string? a, string? b) =>
        Parse(a) is { } x && Parse(b) is { } y ? x.CompareTo(y) : null;

    /// <summary>Whether a version is in a range. Null if that can't be told.</summary>
    public static bool? Contains(string? range, string version)
    {
        if (Parse(version) is not { } v) return null;
        if (string.IsNullOrWhiteSpace(range)) return true;
        bool? any = false;
        foreach (var part in range.Split("||"))
        {
            bool? all = true;
            foreach (var rule in part.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
            {
                var ok = Matches(rule, v);
                if (ok == false) { all = false; break; }
                if (ok == null) all = null;
            }
            if (all == true) return true;
            if (all == null) any = null;
        }
        return any;
    }

    static bool? Matches(string rule, Ver v)
    {
        if (rule is "*" or "x") return true;
        var op = new string(rule.TakeWhile(c => "<>=^~".Contains(c)).ToArray());
        if (Parse(rule[op.Length..]) is not { } r) return null;
        return op switch
        {
            "" or "=" => v == r,
            ">" => v.CompareTo(r) > 0,
            ">=" => v.CompareTo(r) >= 0,
            "<" => v.CompareTo(r) < 0,
            "<=" => v.CompareTo(r) <= 0,
            "~" => v.CompareTo(r) >= 0 && (v.Major, v.Minor) == (r.Major, r.Minor),
            // The first number that isn't 0 may not change.
            "^" => v.CompareTo(r) >= 0 && v.Major == r.Major
                && (r.Major > 0 || v.Minor == r.Minor && (r.Minor > 0 || v.Patch == r.Patch)),
            _ => null,
        };
    }

    static Ver? Parse(string? text)
    {
        if (text == null) return null;
        text = text.Trim().TrimStart('v').Split('+')[0];
        var dash = text.IndexOf('-');
        var pre = dash < 0 ? "" : text[(dash + 1)..];
        var numbers = (dash < 0 ? text : text[..dash]).Split('.');
        if (numbers.Length > 3) return null;
        var n = new int[3];
        for (var i = 0; i < numbers.Length; i++)
            if (!int.TryParse(numbers[i], System.Globalization.NumberStyles.None, null, out n[i])) return null;
        return new Ver(n[0], n[1], n[2], pre);
    }

    readonly record struct Ver(int Major, int Minor, int Patch, string Pre)
    {
        public int CompareTo(Ver o)
        {
            var c = (Major, Minor, Patch).CompareTo((o.Major, o.Minor, o.Patch));
            if (c != 0 || Pre == o.Pre) return c;
            if (Pre == "") return 1;
            if (o.Pre == "") return -1;
            string[] a = Pre.Split('.'), b = o.Pre.Split('.');
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                bool na = int.TryParse(a[i], out var x), nb = int.TryParse(b[i], out var y);
                c = na && nb ? x.CompareTo(y) : na != nb ? (na ? -1 : 1) : string.CompareOrdinal(a[i], b[i]);
                if (c != 0) return c;
            }
            return a.Length.CompareTo(b.Length);
        }
    }
}
