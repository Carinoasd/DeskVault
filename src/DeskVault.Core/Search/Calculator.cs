using System.Globalization;

namespace DeskVault.Core.Search;

/// <summary>
/// The Alt+Q calculator ("= 1+2*3"): a small hand-written recursive-descent parser over numbers (decimal, 0x hex,
/// 0b binary, exponents such as 1e3), + - * / % ^ and parentheses. Nothing is ever compiled or evaluated as code;
/// the input length and nesting depth are bounded, and division by zero, overflow and malformed input are reported
/// as errors instead of exceptions.
/// </summary>
public static class Calculator
{
    public const int MaxLength = 256;
    public const int MaxDepth = 64;

    public enum Error { None, Empty, TooLong, Syntax, TooDeep, DivideByZero, Overflow }

    public readonly record struct Result(double Value, Error Error)
    {
        public bool Ok => Error == Error.None;

        /// <summary>Whole numbers without decimals (grouped by the culture), others with up to 12 significant digits.</summary>
        public string Text => Format(Value);
    }

    public static Result Evaluate(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return new Result(0, Error.Empty);
        if (expression.Length > MaxLength) return new Result(0, Error.TooLong);
        var parser = new Parser(expression);
        try
        {
            var value = parser.ParseExpression(0);
            parser.SkipSpace();
            if (!parser.AtEnd) return new Result(0, Error.Syntax);
            return double.IsFinite(value) ? new Result(value, Error.None) : new Result(0, Error.Overflow);
        }
        catch (CalcException ex)
        {
            return new Result(0, ex.Error);
        }
    }

    public static string Format(double value)
    {
        if (value == 0) return "0";
        if (Math.Abs(value) < 1e15 && Math.Abs(value - Math.Round(value)) < 1e-9)
            return Math.Round(value).ToString("#,0", CultureInfo.InvariantCulture);
        return value.ToString("G12", CultureInfo.InvariantCulture);
    }

    private sealed class CalcException : Exception
    {
        public CalcException(Error error) => Error = error;
        public Error Error { get; }
    }

    private sealed class Parser
    {
        private readonly string _s;
        private int _i;

        public Parser(string s) => _s = s;

        public bool AtEnd => _i >= _s.Length;

        public void SkipSpace()
        {
            while (_i < _s.Length && char.IsWhiteSpace(_s[_i])) _i++;
        }

        private bool Take(char c)
        {
            SkipSpace();
            if (_i < _s.Length && _s[_i] == c)
            {
                _i++;
                return true;
            }
            return false;
        }

        private static double Check(double v) => double.IsFinite(v) ? v : throw new CalcException(Error.Overflow);

        // expression := term (('+' | '-') term)*
        public double ParseExpression(int depth)
        {
            if (depth > MaxDepth) throw new CalcException(Error.TooDeep);
            var value = ParseTerm(depth);
            while (true)
            {
                if (Take('+')) value = Check(value + ParseTerm(depth));
                else if (Take('-')) value = Check(value - ParseTerm(depth));
                else return value;
            }
        }

        // term := unary (('*' | '/' | '%' | '×' | '÷') unary)*
        private double ParseTerm(int depth)
        {
            var value = ParseUnary(depth);
            while (true)
            {
                if (Take('*') || Take('×')) value = Check(value * ParseUnary(depth));
                else if (Take('/') || Take('÷'))
                {
                    var d = ParseUnary(depth);
                    if (d == 0) throw new CalcException(Error.DivideByZero);
                    value = Check(value / d);
                }
                else if (Take('%'))
                {
                    var d = ParseUnary(depth);
                    if (d == 0) throw new CalcException(Error.DivideByZero);
                    value = Check(value % d);
                }
                else return value;
            }
        }

        // unary := ('+' | '-') unary | power      (so -2^2 = -(2^2), as in mathematics)
        private double ParseUnary(int depth)
        {
            if (depth > MaxDepth) throw new CalcException(Error.TooDeep);
            if (Take('-')) return -ParseUnary(depth + 1);
            if (Take('+')) return ParseUnary(depth + 1);
            return ParsePower(depth);
        }

        // power := primary ('^' unary)?   (right-associative: 2^3^2 = 2^9; 2^-1 = 0.5)
        private double ParsePower(int depth)
        {
            var value = ParsePrimary(depth);
            if (!Take('^')) return value;
            var exponent = ParseUnary(depth + 1);
            return Check(Math.Pow(value, exponent));
        }

        // primary := number | '(' expression ')'
        private double ParsePrimary(int depth)
        {
            if (Take('('))
            {
                var value = ParseExpression(depth + 1);
                if (!Take(')')) throw new CalcException(Error.Syntax);
                return value;
            }
            SkipSpace();
            return ParseNumber();
        }

        private double ParseNumber()
        {
            if (_i >= _s.Length) throw new CalcException(Error.Syntax);
            if (_s[_i] == '0' && _i + 1 < _s.Length && (_s[_i + 1] is 'x' or 'X' or 'b' or 'B'))
            {
                var hex = _s[_i + 1] is 'x' or 'X';
                _i += 2;
                var start = _i;
                ulong n = 0;
                while (_i < _s.Length && (hex ? Uri.IsHexDigit(_s[_i]) : _s[_i] is '0' or '1'))
                {
                    var digit = (ulong)(hex ? Convert.ToInt32(_s[_i].ToString(), 16) : _s[_i] - '0');
                    if (n > (ulong.MaxValue - digit) / (hex ? 16UL : 2UL)) throw new CalcException(Error.Overflow);
                    n = n * (hex ? 16UL : 2UL) + digit;
                    _i++;
                }
                if (_i == start) throw new CalcException(Error.Syntax);
                return n;
            }
            var begin = _i;
            while (_i < _s.Length && (char.IsAsciiDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == ',' || _s[_i] == '_')) _i++;
            // An exponent: 1e3, 2.5E-4.
            if (_i < _s.Length && _s[_i] is 'e' or 'E' && _i > begin)
            {
                var save = _i;
                _i++;
                if (_i < _s.Length && _s[_i] is '+' or '-') _i++;
                if (_i < _s.Length && char.IsAsciiDigit(_s[_i]))
                    while (_i < _s.Length && char.IsAsciiDigit(_s[_i])) _i++;
                else _i = save;
            }
            if (_i == begin) throw new CalcException(Error.Syntax);
            // Thousands separators (1,024 or 1_024) are allowed and ignored.
            var text = _s[begin.._i].Replace(",", "").Replace("_", "");
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) throw new CalcException(Error.Syntax);
            return Check(value);
        }
    }
}
