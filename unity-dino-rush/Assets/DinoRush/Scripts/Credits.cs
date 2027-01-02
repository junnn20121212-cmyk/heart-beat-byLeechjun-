// Model credits (CC Attribution needs the author's name shown).
// Stored in Assets/DinoRush/Resources/DinoRushCredits.txt, one "key|credit" per line,
// written by the model linker (menu DinoRush > 3) and shown on the title screen.
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace DinoRush
{
    public static class Credits
    {
        public const string ResourceName = "DinoRushCredits";
        public const string AssetPath = "Assets/DinoRush/Resources/DinoRushCredits.txt";

        public static Dictionary<string, string> Parse(string text)
        {
            var d = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(text)) return d;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int bar = line.IndexOf('|');
                if (bar <= 0) d["line" + d.Count] = line;
                else d[line.Substring(0, bar).Trim()] = line.Substring(bar + 1).Trim();
            }
            return d;
        }

        // Sketchfab's "Copy credits" text, without the long links, for the screen
        public static string Short(string credit) => Regex.Replace(credit, @"\s*\(https?://[^)]*\)", "").Trim();

        public static List<string> Load()
        {
            var ta = Resources.Load<TextAsset>(ResourceName);
            var list = new List<string>();
            if (ta) foreach (var kv in Parse(ta.text)) if (kv.Value.Length > 0) list.Add(Short(kv.Value));
            return list;
        }
    }
}
