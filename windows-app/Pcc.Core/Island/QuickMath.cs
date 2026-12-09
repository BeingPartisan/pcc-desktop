// The island's little calculator: sums typed the way people say them.
//   "12*(3+4)", "2^10", "18% of 2400", "2400 + 18%", "2400 - 10%", "15% off 999", "sqrt 81", "1,200 / 3"
//   "100 usd to inr", "50 eur in gbp" (currency needs today's rates: see Currency below)
// Everything except currency is worked out locally.
using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Pcc.Core.Island;

public static class QuickMath
{
    /// <summary>A currency question ("100 usd to inr"), or null.</summary>
    public static (double Amount, string From, string To)? Currency(string text)
    {
        var m = Regex.Match(text.Trim().ToLowerInvariant(), @"^([\d.,]+)\s*([a-z]{3})\s+(?:to|in|into|as)\s+([a-z]{3})$");
        if (!m.Success || !TryNumber(m.Groups[1].Value, out var amount)) return null;
        return (amount, m.Groups[2].Value.ToUpperInvariant(), m.Groups[3].Value.ToUpperInvariant());
    }

    /// <summary>The answer, or null when it isn't a sum.</summary>
    public static double? Eval(string text) => Eval(text, sumOnly: true);

    static double? Eval(string text, bool sumOnly)
    {
        var s = text.Trim().ToLowerInvariant().TrimEnd('=', '?').Trim();
        if (s == "") return null;
        s = s.Replace("×", "*").Replace("÷", "/").Replace("−", "-").Replace(" x ", " * ");
        s = Regex.Replace(s, @"(?<=\d),(?=\d{3}\b)", "");   // 1,200 → 1200
        s = Regex.Replace(s, @"^what\s+is\s+", "");

        // "18% of 2400"
        var m = Regex.Match(s, @"^([\d.]+)\s*%\s*of\s+(.+)$");
        if (m.Success && TryNumber(m.Groups[1].Value, out var pc) && Eval(m.Groups[2].Value, false) is double of) return pc / 100 * of;
        // "15% off 999"
        m = Regex.Match(s, @"^([\d.]+)\s*%\s*off\s+(.+)$");
        if (m.Success && TryNumber(m.Groups[1].Value, out pc) && Eval(m.Groups[2].Value, false) is double off) return off * (1 - pc / 100);
        // "2400 + 18%" / "2400 - 10%"
        m = Regex.Match(s, @"^(.+?)\s*([+-])\s*([\d.]+)\s*%$");
        if (m.Success && Eval(m.Groups[1].Value, false) is double b && TryNumber(m.Groups[3].Value, out pc)) return m.Groups[2].Value == "+" ? b * (1 + pc / 100) : b * (1 - pc / 100);

        try
        {
            var p = new Parser(s);
            double v = p.Expr();
            if (!p.Done || sumOnly && !p.SawOperator && !p.SawFunction) return null;   // a bare number isn't a sum
            return double.IsFinite(v) ? v : null;
        }
        catch { return null; }
    }

    /// <summary>Tidy for showing: no long tails, thousands separated.</summary>
    public static string Format(double v)
    {
        if (Math.Abs(v - Math.Round(v)) < 1e-9 && Math.Abs(v) < 1e15) return Math.Round(v).ToString("#,0", CultureInfo.InvariantCulture);
        return v.ToString(Math.Abs(v) >= 1 ? "#,0.####" : "0.######", CultureInfo.InvariantCulture);
    }

    static bool TryNumber(string s, out double v) => double.TryParse(s.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    // A small recursive-descent parser: + - * / ^ %, brackets, sqrt/sin/cos/tan/log/ln, pi and e.
    sealed class Parser(string s)
    {
        int _i;
        public bool SawOperator, SawFunction;
        public bool Done { get { Skip(); return _i >= s.Length; } }

        void Skip() { while (_i < s.Length && s[_i] == ' ') _i++; }
        bool Eat(char c) { Skip(); if (_i < s.Length && s[_i] == c) { _i++; return true; } return false; }

        public double Expr()
        {
            double v = Term();
            while (true)
            {
                if (Eat('+')) { SawOperator = true; v += Term(); }
                else if (Eat('-')) { SawOperator = true; v -= Term(); }
                else return v;
            }
        }

        double Term()
        {
            double v = Power();
            while (true)
            {
                if (Eat('*')) { SawOperator = true; v *= Power(); }
                else if (Eat('/')) { SawOperator = true; v /= Power(); }
                else return v;
            }
        }

        double Power()
        {
            double v = Unary();
            if (Eat('^')) { SawOperator = true; v = Math.Pow(v, Power()); }
            return v;
        }

        double Unary()
        {
            if (Eat('-')) return -Unary();
            if (Eat('+')) return Unary();
            double v = Atom();
            if (Eat('%')) { SawOperator = true; v /= 100; }
            return v;
        }

        double Atom()
        {
            Skip();
            if (Eat('(')) { double v = Expr(); if (!Eat(')')) throw new FormatException(); return v; }
            int start = _i;
            if (_i < s.Length && char.IsLetter(s[_i]))
            {
                while (_i < s.Length && char.IsLetter(s[_i])) _i++;
                string name = s[start.._i];
                if (name == "pi") return Math.PI;
                if (name == "e") return Math.E;
                SawFunction = true;
                double a = Unary();
                return name switch
                {
                    "sqrt" => Math.Sqrt(a),
                    "sin" => Math.Sin(a * Math.PI / 180),
                    "cos" => Math.Cos(a * Math.PI / 180),
                    "tan" => Math.Tan(a * Math.PI / 180),
                    "log" => Math.Log10(a),
                    "ln" => Math.Log(a),
                    "abs" => Math.Abs(a),
                    _ => throw new FormatException(),
                };
            }
            while (_i < s.Length && (char.IsDigit(s[_i]) || s[_i] == '.')) _i++;
            if (start == _i) throw new FormatException();
            return double.Parse(s[start.._i], CultureInfo.InvariantCulture);
        }
    }
}
