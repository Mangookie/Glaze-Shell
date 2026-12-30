using System.Globalization;

namespace GlazeShell.Core.Glance;

public static class GlanceCalculator
{
    private static readonly Dictionary<string, (string Dimension, decimal Scale)> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mm"] = ("length", .001m), ["cm"] = ("length", .01m), ["m"] = ("length", 1),
        ["km"] = ("length", 1000), ["inch"] = ("length", .0254m), ["in"] = ("length", .0254m),
        ["ft"] = ("length", .3048m), ["mi"] = ("length", 1609.344m),
        ["g"] = ("mass", 1), ["kg"] = ("mass", 1000), ["lb"] = ("mass", 453.59237m),
        ["s"] = ("time", 1), ["min"] = ("time", 60), ["h"] = ("time", 3600),
        ["мм"] = ("length", .001m), ["см"] = ("length", .01m), ["м"] = ("length", 1),
        ["км"] = ("length", 1000), ["г"] = ("mass", 1), ["кг"] = ("mass", 1000)
    };

    public static string? Evaluate(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > 160) return null;
        var text = query.Trim().Replace(',', '.');
        try
        {
            decimal result;
            if (text.StartsWith('='))
            {
                var parser = new Parser(text[1..]);
                result = parser.Expression();
                if (!parser.End) return null;
            }
            else
            {
                var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 4 || parts[2] is not ("in" or "to" or "в") ||
                    !Units.TryGetValue(parts[1], out var from) || !Units.TryGetValue(parts[3], out var to) ||
                    from.Dimension != to.Dimension) return null;
                result = decimal.Parse(parts[0], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture) * from.Scale / to.Scale;
            }
            return result.ToString("0.############", CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is ArithmeticException or FormatException) { return null; }
    }

    private sealed class Parser(string text)
    {
        private int _index;
        private char Current
        {
            get
            {
                while (_index < text.Length && char.IsWhiteSpace(text[_index])) _index++;
                return _index < text.Length ? text[_index] : '\0';
            }
        }

        public bool End => Current == '\0' && _index == text.Length;

        public decimal Expression(int precedence = 0)
        {
            var op = Current;
            decimal value;
            if (op is '+' or '-' or '(')
            {
                _index++;
                value = Expression(op == '(' ? 0 : 2);
                if (op == '-') value = -value;
                if (op == '(')
                {
                    if (Current != ')') throw new FormatException();
                    _index++;
                }
            }
            else
            {
                var start = _index;
                while (_index < text.Length && (char.IsAsciiDigit(text[_index]) || text[_index] == '.')) _index++;
                value = decimal.Parse(text.AsSpan(start, _index - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
            }
            while (true)
            {
                op = Current;
                var priority = op switch { '+' or '-' => 1, '*' or '/' => 2, _ => 0 };
                if (priority <= precedence) return value;
                _index++;
                var right = Expression(priority);
                value = op switch { '+' => value + right, '-' => value - right, '*' => value * right, _ => value / right };
            }
        }
    }
}
