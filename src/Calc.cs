// Hallow Find - quick sums: + - * / ^ ( ), % ("200 + 15%" = 230, "15% of 80" = 12), sqrt / sin / cos / tan / log / ln / abs / round,
// pi and e, "2(3+4)", and unit conversions ("10 km to mi", "5 GB in MB", "100 f to c", "70 kg", "3.5 lb"). Enter copies the result.
// Storage units count like Windows does: 1 KB = 1024 bytes.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HallowFind
{
    public class CalcAnswer
    {
        public string Display;   // "6.214 mi" / "1,234.5"
        public string Copy;      // what Enter copies ("6.214", "1234.5")
        public string Expr;      // what was understood ("10 km in mi", "2 * (3 + 4)")
    }

    public static class Calc
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static CalcAnswer Evaluate(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = text.Trim();
            bool forced = t.StartsWith("=");
            if (forced) t = t.Substring(1).Trim();
            if (t.Length == 0 || t.Length > 200) return null;
            var u = Units(t); if (u != null) return u;
            if (!forced && Regex.IsMatch(t, @"^\d{4}-\d{1,2}(-\d{1,2})?$")) return null;   // a date, not a sum
            var p = new Parser(t);
            double v; bool math;
            try { v = p.Run(out math); }
            catch { return null; }
            if (!forced && !math) return null;   // a plain number is a search, not a sum
            if (double.IsNaN(v)) return new CalcAnswer { Display = "Not a number", Copy = null, Expr = t };
            if (double.IsInfinity(v)) return new CalcAnswer { Display = "Can't divide by zero", Copy = null, Expr = t };
            return new CalcAnswer { Display = Show(v), Copy = Plain(v), Expr = t };
        }

        // ---- numbers out: grouped for reading, plain for copying (10 significant digits)
        public static double Round10(double v)
        {
            if (v == 0 || double.IsNaN(v) || double.IsInfinity(v)) return v;
            var d = Math.Floor(Math.Log10(Math.Abs(v))) + 1; int digits = 10 - (int)d;
            if (digits < 0) { var k = Math.Pow(10, -digits); return Math.Round(v / k) * k; }
            return Math.Round(v, Math.Min(15, digits));
        }
        public static string Show(double v)
        {
            v = Round10(v);
            if (Math.Abs(v) >= 1e15 || (v != 0 && Math.Abs(v) < 1e-6)) return v.ToString("0.#########E+0", Inv);
            return v.ToString("#,0.##########", Inv);
        }
        public static string Plain(double v)
        {
            v = Round10(v);
            if (Math.Abs(v) >= 1e15 || (v != 0 && Math.Abs(v) < 1e-6)) return v.ToString("0.#########E+0", Inv);
            return v.ToString("0.##########", Inv);
        }

        // ================================================================ units
        class Unit { public string Name, Cat; public double K, Off; public string Pair; }
        static readonly Dictionary<string, Unit> U = MakeUnits();
        static Dictionary<string, Unit> MakeUnits()
        {
            var d = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
            Action<string, string, double, double, string, string[]> add = (name, cat, k, off, pair, aliases) =>
            {
                var u = new Unit { Name = name, Cat = cat, K = k, Off = off, Pair = pair };
                d[name] = u; foreach (var a in aliases) d[a] = u;
            };
            const double KB = 1024;
            add("bytes", "data", 1, 0, null, new[] { "b", "byte" });
            add("KB", "data", KB, 0, null, new[] { "kib", "kilobyte", "kilobytes" });
            add("MB", "data", KB * KB, 0, null, new[] { "mib", "megabyte", "megabytes" });
            add("GB", "data", KB * KB * KB, 0, null, new[] { "gib", "gigabyte", "gigabytes" });
            add("TB", "data", KB * KB * KB * KB, 0, null, new[] { "tib", "terabyte", "terabytes" });
            add("PB", "data", KB * KB * KB * KB * KB, 0, null, new[] { "pib", "petabyte", "petabytes" });
            add("mm", "length", 0.001, 0, "in", new[] { "millimeter", "millimeters", "millimetre", "millimetres" });
            add("cm", "length", 0.01, 0, "in", new[] { "centimeter", "centimeters", "centimetre", "centimetres" });
            add("m", "length", 1, 0, "ft", new[] { "meter", "meters", "metre", "metres" });
            add("km", "length", 1000, 0, "mi", new[] { "kilometer", "kilometers", "kilometre", "kilometres" });
            add("in", "length", 0.0254, 0, "cm", new[] { "inch", "inches", "\"" });
            add("ft", "length", 0.3048, 0, "m", new[] { "foot", "feet", "'" });
            add("yd", "length", 0.9144, 0, "m", new[] { "yard", "yards" });
            add("mi", "length", 1609.344, 0, "km", new[] { "mile", "miles" });
            add("g", "mass", 0.001, 0, "oz", new[] { "gram", "grams" });
            add("kg", "mass", 1, 0, "lb", new[] { "kilo", "kilos", "kilogram", "kilograms" });
            add("lb", "mass", 0.45359237, 0, "kg", new[] { "lbs", "pound", "pounds" });
            add("oz", "mass", 0.028349523125, 0, "g", new[] { "ounce", "ounces" });
            add("st", "mass", 6.35029318, 0, "kg", new[] { "stone", "stones" });
            add("°C", "temp", 1, 273.15, "°F", new[] { "c", "celsius", "degc", "°c" });
            add("°F", "temp", 5.0 / 9, 459.67 * 5.0 / 9 * 9 / 5, "°C", new[] { "f", "fahrenheit", "degf", "°f" });
            add("K", "temp", 1, 0, "°C", new[] { "kelvin" });
            add("L", "volume", 0.001, 0, "gal", new[] { "l", "liter", "liters", "litre", "litres" });
            add("ml", "volume", 0.000001, 0, "fl oz", new[] { "milliliter", "milliliters", "millilitre", "millilitres" });
            add("gal", "volume", 0.003785411784, 0, "L", new[] { "gallon", "gallons" });
            add("fl oz", "volume", 0.0000295735295625, 0, "ml", new[] { "floz" });
            add("km/h", "speed", 1 / 3.6, 0, "mph", new[] { "kmh", "kph" });
            add("mph", "speed", 0.44704, 0, "km/h", new string[0]);
            add("m/s", "speed", 1, 0, "km/h", new[] { "mps" });
            return d;
        }
        static double ToBase(Unit u, double v)
        {
            if (u.Cat != "temp") return v * u.K;
            if (u.Name == "°C") return v + 273.15;
            if (u.Name == "°F") return (v + 459.67) * 5.0 / 9;
            return v;
        }
        static double FromBase(Unit u, double v)
        {
            if (u.Cat != "temp") return v / u.K;
            if (u.Name == "°C") return v - 273.15;
            if (u.Name == "°F") return v * 9.0 / 5 - 459.67;
            return v;
        }
        static readonly Regex UnitRx = new Regex(@"^(?<n>[-+]?(\d[\d,]*(\.\d+)?|\.\d+)(e[-+]?\d+)?)\s*(?<u>°?[a-z/""'µ]+( oz)?)\s*((to|in|as|into|->|=)\s*(?<t>°?[a-z/""']+( oz)?))?$", RegexOptions.IgnoreCase);
        public static CalcAnswer Units(string t)
        {
            var m = UnitRx.Match(t.Trim()); if (!m.Success) return null;
            Unit from, to = null;
            if (!U.TryGetValue(m.Groups["u"].Value.Trim(), out from)) return null;
            var tn = m.Groups["t"].Success ? m.Groups["t"].Value.Trim() : null;
            if (tn != null && (!U.TryGetValue(tn, out to) || to.Cat != from.Cat)) return null;
            double n; if (!double.TryParse(m.Groups["n"].Value.Replace(",", ""), NumberStyles.Float, Inv, out n)) return null;
            double b = ToBase(from, n);
            if (to == null)
            {
                if (from.Cat == "data") to = BestData(b, from);
                else if (from.Pair != null) U.TryGetValue(from.Pair, out to);
                if (to == null) return null;
            }
            double r = FromBase(to, b);
            var expr = Show(n) + " " + from.Name + " in " + to.Name;
            return new CalcAnswer { Display = Show(r) + " " + to.Name, Copy = Plain(r), Expr = expr };
        }
        // the most readable storage unit for a byte count (not the one it came in)
        static Unit BestData(double bytes, Unit from)
        {
            var order = new[] { "bytes", "KB", "MB", "GB", "TB", "PB" }; Unit best = null;
            foreach (var n in order) { var u = U[n]; if (Math.Abs(bytes) >= u.K) best = u; }
            if (best == null) best = U["bytes"];
            if (best == from) { int i = Array.IndexOf(order, from.Name); best = U[order[i > 0 ? i - 1 : 1]]; }
            return best;
        }

        // ================================================================ the expression parser (recursive descent)
        class Parser
        {
            readonly string s; int i; bool math;
            public Parser(string text) { s = text.Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace("**", "^"); }
            public double Run(out bool usedMath)
            {
                var v = Sum(); Skip();
                if (i < s.Length) throw new FormatException("left over");
                usedMath = math; return v.V;
            }
            struct Val { public double V; public bool Pct; public Val(double v, bool p) { V = v; Pct = p; } }
            void Skip() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
            bool Eat(char c) { Skip(); if (i < s.Length && s[i] == c) { i++; return true; } return false; }
            bool Word(string w)
            {
                Skip();
                if (i + w.Length <= s.Length && string.Compare(s, i, w, 0, w.Length, StringComparison.OrdinalIgnoreCase) == 0 && (i + w.Length == s.Length || !char.IsLetter(s[i + w.Length]))) { i += w.Length; return true; }
                return false;
            }
            Val Sum()
            {
                var a = Product();
                for (; ; )
                {
                    if (Eat('+')) { var b = Product(); math = true; a = new Val(b.Pct ? a.V + a.V * b.V : a.V + b.V, false); }
                    else if (Eat('-')) { var b = Product(); math = true; a = new Val(b.Pct ? a.V - a.V * b.V : a.V - b.V, false); }
                    else return a;
                }
            }
            Val Product()
            {
                var a = Unary();
                for (; ; )
                {
                    if (Eat('*')) { var b = Unary(); math = true; a = new Val(a.V * b.V, false); }
                    else if (Eat('/')) { var b = Unary(); math = true; a = new Val(a.V / b.V, false); }
                    else if (Word("mod")) { var b = Unary(); math = true; a = new Val(a.V % b.V, false); }
                    else if (Word("of") && a.Pct) { var b = Unary(); math = true; a = new Val(a.V * b.V, false); }   // "15% of 80"
                    else
                    {
                        Skip();   // "2(3+4)", "2pi", "3 sqrt 4"
                        if (i < s.Length && (s[i] == '(' || char.IsLetter(s[i]) || s[i] == '√' || s[i] == 'π') && !Peek("mod") && !Peek("of")) { var b = Unary(); math = true; a = new Val(a.V * b.V, false); }
                        else return a;
                    }
                }
            }
            bool Peek(string w) { int save = i; bool r = Word(w); i = save; return r; }
            Val Power()
            {
                var a = Postfix();
                if (Eat('^')) { var b = Unary(); math = true; return new Val(Math.Pow(a.V, b.V), false); }   // right-associative
                return a;
            }
            Val Unary()
            {
                if (Eat('-')) { var v = Unary(); return new Val(-v.V, v.Pct); }
                if (Eat('+')) return Unary();
                return Power();
            }
            Val Postfix()
            {
                var v = Atom();
                for (; ; )
                {
                    if (Eat('%')) { math = true; v = new Val(v.V / 100, true); }
                    else if (Eat('!')) { math = true; v = new Val(Fact(v.V), false); }
                    else return v;
                }
            }
            static double Fact(double n) { if (n < 0 || n != Math.Floor(n) || n > 170) return double.NaN; double r = 1; for (int k = 2; k <= n; k++) r *= k; return r; }
            Val Atom()
            {
                Skip();
                if (i >= s.Length) throw new FormatException("end");
                if (Eat('(')) { var v = Sum(); if (!Eat(')')) throw new FormatException(")"); return new Val(v.V, v.Pct); }
                char c = s[i];
                if (char.IsDigit(c) || c == '.')
                {
                    int st = i;
                    while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || (s[i] == ',' && Thousands(i)))) i++;
                    if (i < s.Length && (s[i] == 'e' || s[i] == 'E') && i + 1 < s.Length && (char.IsDigit(s[i + 1]) || ((s[i + 1] == '-' || s[i + 1] == '+') && i + 2 < s.Length && char.IsDigit(s[i + 2]))))
                    { i += 2; while (i < s.Length && char.IsDigit(s[i])) i++; }
                    double v;
                    if (!double.TryParse(s.Substring(st, i - st).Replace(",", ""), NumberStyles.Float, Inv, out v)) throw new FormatException("number");
                    return new Val(v, false);
                }
                if (c == '√') { i++; math = true; return new Val(Math.Sqrt(Unary().V), false); }
                if (c == 'π') { i++; math = true; return new Val(Math.PI, false); }
                if (char.IsLetter(c))
                {
                    int st = i; while (i < s.Length && char.IsLetter(s[i])) i++;
                    var w = s.Substring(st, i - st).ToLowerInvariant();
                    if (w == "pi") { math = true; return new Val(Math.PI, false); }
                    if (w == "e") { math = true; return new Val(Math.E, false); }
                    Func<double, double> f = null;
                    switch (w)
                    {
                        case "sqrt": f = Math.Sqrt; break; case "cbrt": f = x => Math.Sign(x) * Math.Pow(Math.Abs(x), 1.0 / 3); break;
                        case "sin": f = x => Math.Sin(x * Math.PI / 180); break; case "cos": f = x => Math.Cos(x * Math.PI / 180); break; case "tan": f = x => Math.Tan(x * Math.PI / 180); break;
                        case "asin": f = x => Math.Asin(x) * 180 / Math.PI; break; case "acos": f = x => Math.Acos(x) * 180 / Math.PI; break; case "atan": f = x => Math.Atan(x) * 180 / Math.PI; break;
                        case "ln": f = Math.Log; break; case "log": f = Math.Log10; break; case "exp": f = Math.Exp; break;
                        case "abs": f = Math.Abs; break; case "round": f = x => Math.Round(x, MidpointRounding.AwayFromZero); break; case "floor": f = Math.Floor; break; case "ceil": f = Math.Ceiling; break;
                    }
                    if (f == null) throw new FormatException("word");
                    math = true;
                    return new Val(f(Unary().V), false);
                }
                throw new FormatException("char");
            }
            // "1,000" / "12,345,678" (a comma followed by exactly three digits)
            bool Thousands(int at)
            {
                if (at + 3 >= s.Length + 1) return false;
                for (int k = 1; k <= 3; k++) if (at + k >= s.Length || !char.IsDigit(s[at + k])) return false;
                return at + 4 >= s.Length || !char.IsDigit(s[at + 4]);
            }
        }
    }
}
