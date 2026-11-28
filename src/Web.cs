// Hallow Find - web search: "g cats" (Google), "ddg cats" (DuckDuckGo), "b cats" (Bing), "br cats" (Brave), "? cats" (your
// engine), and "Search the web for ..." at the end of every search. Opens in your default browser; nothing is sent anywhere
// until you pick it.
using System;
using System.Collections.Generic;

namespace HallowFind
{
    public static class Web
    {
        // id -> name, URL template ({0} = the escaped query)
        public static readonly Dictionary<string, string[]> Engines = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
            { "google", new[] { "Google", "https://www.google.com/search?q={0}" } },
            { "duckduckgo", new[] { "DuckDuckGo", "https://duckduckgo.com/?q={0}" } },
            { "bing", new[] { "Bing", "https://www.bing.com/search?q={0}" } },
            { "brave", new[] { "Brave Search", "https://search.brave.com/search?q={0}" } },
        };
        public static readonly string[] Order = { "google", "duckduckgo", "bing", "brave" };
        static readonly Dictionary<string, string> Prefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "g", "google" }, { "google", "google" }, { "ddg", "duckduckgo" }, { "d", "duckduckgo" }, { "b", "bing" }, { "bing", "bing" }, { "br", "brave" }, { "brave", "brave" } };

        public static string Name(string engine) { string[] e; return Engines.TryGetValue(engine ?? "", out e) ? e[0] : "Google"; }
        public static string Url(string engine, string query)
        {
            string[] e; if (!Engines.TryGetValue(engine ?? "", out e)) e = Engines["google"];
            return string.Format(e[1], Uri.EscapeDataString((query ?? "").Trim()));
        }
        // "g cats" -> google + "cats"; "? cats" -> your engine. false = no web prefix
        public static bool Prefix(string text, string defaultEngine, out string engine, out string query)
        {
            engine = null; query = null;
            var t = (text ?? "").TrimStart();
            if (t.StartsWith("?")) { engine = defaultEngine; query = t.Substring(1).Trim(); return query.Length > 0; }
            int sp = t.IndexOf(' '); if (sp <= 0) return false;
            string id; if (!Prefixes.TryGetValue(t.Substring(0, sp), out id)) return false;
            var rest = t.Substring(sp + 1).Trim(); if (rest.Length == 0) return false;
            engine = id; query = rest; return true;
        }
    }
}
