using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using TaleWorlds.Library;

namespace LocalAIChat
{
    /// <summary>
    /// Small reflection helpers. TaleWorlds renames and moves members between game
    /// versions (Position2D → Position, Settlement.Prosperity → Town.Prosperity, ...).
    /// Reading version-sensitive members through here means a rename gives an empty
    /// value instead of a crash or a build error.
    /// </summary>
    internal static class R
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly ConcurrentDictionary<string, MemberInfo> Cache = new ConcurrentDictionary<string, MemberInfo>();
        private static readonly Regex Tags = new Regex("<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);

        /// <summary>Value of a property, field or parameterless method, or null.</summary>
        public static object Get(object o, string name)
        {
            if (o == null) return null;
            var type = o.GetType();
            var member = Cache.GetOrAdd(type.FullName + "::" + name, _ => Find(type, name));
            try
            {
                switch (member)
                {
                    case PropertyInfo p: return p.GetValue(o, null);
                    case FieldInfo f: return f.GetValue(o);
                    case MethodInfo m: return m.Invoke(o, null);
                }
            }
            catch
            {
                // Member exists but threw – treat as missing.
            }
            return null;
        }

        private static MemberInfo Find(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                try
                {
                    var p = t.GetProperty(name, Flags | BindingFlags.DeclaredOnly);
                    if (p != null && p.GetIndexParameters().Length == 0) return p;
                }
                catch (AmbiguousMatchException) { }

                var f = t.GetField(name, Flags | BindingFlags.DeclaredOnly);
                if (f != null) return f;

                try
                {
                    var m = t.GetMethod(name, Flags | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (m != null) return m;
                }
                catch (AmbiguousMatchException) { }
            }
            return null;
        }

        public static float? Num(object o, string name)
        {
            var v = Get(o, name);
            if (v == null) return null;
            try { return Convert.ToSingle(v, CultureInfo.InvariantCulture); }
            catch { return null; }
        }

        public static bool Bool(object o, string name, bool fallback = false) =>
            Get(o, name) is bool b ? b : fallback;

        public static IEnumerable<object> List(object o, string name)
        {
            if (Get(o, name) is IEnumerable e && !(e is string))
                foreach (var x in e)
                    if (x != null) yield return x;
        }

        /// <summary>Readable text from a TextObject/string, with the game's link markup removed.</summary>
        public static string Clean(object textLike)
        {
            if (textLike == null) return "";
            string s;
            try { s = textLike.ToString(); } catch { return ""; }
            s = Tags.Replace(s, "");
            s = Spaces.Replace(s, " ").Trim();
            return s;
        }

        public static string Text(object o, string name) => Clean(Get(o, name));

        /// <summary>Map position of a settlement or party, across game versions.</summary>
        public static bool TryPos(object o, out Vec2 pos)
        {
            pos = Vec2.Zero;
            if (o == null) return false;
            foreach (var name in new[] { "Position2D", "GatePosition", "Position", "GetPosition2D" })
            {
                if (ToVec2(Get(o, name), out pos)) return true;
            }
            return false;
        }

        private static bool ToVec2(object v, out Vec2 pos)
        {
            pos = Vec2.Zero;
            switch (v)
            {
                case null: return false;
                case Vec2 v2: pos = v2; break;
                case Vec3 v3: pos = v3.AsVec2; break;
                default:
                    // CampaignVec2 and similar wrappers in newer versions.
                    if (Get(v, "ToVec2") is Vec2 c) { pos = c; break; }
                    if (Get(v, "AsVec2") is Vec2 a) { pos = a; break; }
                    var x = Num(v, "X") ?? Num(v, "x");
                    var y = Num(v, "Y") ?? Num(v, "y");
                    if (x == null || y == null) return false;
                    pos = new Vec2(x.Value, y.Value);
                    break;
            }
            return pos.x != 0f || pos.y != 0f;
        }

        public static string Cap(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max - 1) + "…";
    }
}
