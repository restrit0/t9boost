using System.Globalization;

namespace T9Boost.Core.Search;

/// <summary>Contas digitadas na pesquisa. Um analisador próprio e pequeno: nada do que é digitado é executado.</summary>
public static class Calculator
{
    private const int MaximumLength = 200, MaximumDepth = 40;
    private static readonly CultureInfo Portuguese = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Só há resultado quando existe mesmo uma conta: um número sozinho é uma pesquisa comum.</summary>
    public static double? Evaluate(string text)
    {
        if (text.Length > MaximumLength) return null;
        try
        {
            var parser = new Parser(text);
            var value = parser.Sum(0);
            return parser.AtEnd && parser.Operations > 0 && double.IsFinite(value) ? value : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string Format(double value)
    {
        var magnitude = Math.Abs(value);
        if (magnitude is > 0 and < 1e-6 or >= 1e15) return value.ToString("0.######E+0", Portuguese);
        var text = Math.Round(value, 8).ToString("#,0.########", Portuguese);
        return text == "-0" ? "0" : text;
    }

    /// <summary>Aceita 1.234,56, 1234,56 e 1234.56. Um único ponto seguido de três dígitos e sem vírgula é decimal: "1.500" vale 1,5.</summary>
    public static bool TryNumber(string text, out double value)
    {
        value = 0;
        if (text.Length == 0 || !text.All(c => char.IsAsciiDigit(c) || c is '.' or ',')) return false;
        int commas = text.Count(c => c == ','), dots = text.Count(c => c == '.');
        if (commas > 1) return false;
        if (commas == 1)
        {
            if (dots > 0 && text.LastIndexOf('.') > text.IndexOf(',')) return false;
            text = text.Replace(".", "").Replace(',', '.');
        }
        else if (dots > 1)
        {
            if (text.Split('.').Skip(1).Any(g => g.Length != 3)) return false;
            text = text.Replace(".", "");
        }

        return double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    private sealed class Parser(string text)
    {
        private int _at;

        public int Operations { get; private set; }

        public bool AtEnd
        {
            get
            {
                Skip();
                return _at == text.Length;
            }
        }

        public double Sum(int depth)
        {
            if (depth > MaximumDepth) throw new FormatException();
            var value = Product(depth);
            while (true)
            {
                if (Take('+')) value = Step(value, Product(depth), 1);
                else if (Take('-') || Take('−')) value = Step(value, Product(depth), -1);
                else return value;
            }

            // Como em uma calculadora de mesa: 200 + 10% é 220.
            double Step(double left, double right, int sign)
            {
                Operations++;
                return left + (sign * (_percent ? left * right : right));
            }
        }

        private bool _percent;

        private double Product(int depth)
        {
            var value = Power(depth);
            while (true)
            {
                if (Take('*') || Take('×') || TakeWord("x")) value *= Power(depth);
                else if (Take('/') || Take('÷')) value /= Power(depth);
                else if (_percent && TakeWord("de")) value *= Power(depth);
                else return value;
                Operations++;
                _percent = false;
            }
        }

        private double Power(int depth)
        {
            if (depth > MaximumDepth) throw new FormatException();
            if (Take('-') || Take('−')) return -Power(depth + 1);
            var value = Atom(depth);
            if (Take('^'))
            {
                Operations++;
                value = Math.Pow(value, Power(depth + 1));
            }

            _percent = Take('%');
            if (!_percent) return value;
            Operations++;
            return value / 100;
        }

        private double Atom(int depth)
        {
            if (Take('('))
            {
                var inside = Sum(depth + 1);
                if (!Take(')')) throw new FormatException();
                _percent = false;
                return inside;
            }

            if (TakeWord("raiz") || TakeWord("sqrt") || Take('√'))
            {
                _ = TakeWord("de");
                Operations++;
                return Math.Sqrt(Atom(depth + 1));
            }

            if (TakeWord("pi") || Take('π')) return Math.PI;
            Skip();
            var start = _at;
            while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] is '.' or ',')) _at++;
            return TryNumber(text[start.._at], out var value) ? value : throw new FormatException();
        }

        private void Skip()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++;
        }

        private bool Take(char expected)
        {
            Skip();
            if (_at >= text.Length || text[_at] != expected) return false;
            _at++;
            return true;
        }

        private bool TakeWord(string word)
        {
            Skip();
            if (string.Compare(text, _at, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0) return false;
            var end = _at + word.Length;
            if (end < text.Length && char.IsLetter(text[end])) return false;
            _at = end;
            return true;
        }
    }
}
