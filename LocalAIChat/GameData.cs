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
    // TaleWorlds renames and moves members between game versions. Members likely to change are
    // read by name at runtime, so a rename drops one detail from the prompt instead of breaking
    // the build or crashing the game.
    internal static class GameData
    {
        private const BindingFlags AnyInstanceMember = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        // Lookups are cached because the prompt builder reads members on every party on the map.
        private static readonly ConcurrentDictionary<string, MemberInfo> _knownMembers = new ConcurrentDictionary<string, MemberInfo>();
        private static readonly Regex LinkMarkup = new Regex("<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex RunsOfWhitespace = new Regex(@"\s+", RegexOptions.Compiled);

        public static object Read(object o, string name)
        {
            if (o == null) return null;
            var type = o.GetType();
            var member = _knownMembers.GetOrAdd(type.FullName + "::" + name, _ => FindMember(type, name));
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
                // One getter failing shouldn't take the whole prompt down with it.
            }
            return null;
        }

        // Walks one type at a time because a derived type that hides a member with `new`
        // makes a single flattened lookup throw AmbiguousMatchException.
        private static MemberInfo FindMember(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                try
                {
                    var p = t.GetProperty(name, AnyInstanceMember | BindingFlags.DeclaredOnly);
                    if (p != null && p.GetIndexParameters().Length == 0) return p;
                }
                catch (AmbiguousMatchException) { }

                var f = t.GetField(name, AnyInstanceMember | BindingFlags.DeclaredOnly);
                if (f != null) return f;

                try
                {
                    var m = t.GetMethod(name, AnyInstanceMember | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    if (m != null) return m;
                }
                catch (AmbiguousMatchException) { }
            }
            return null;
        }

        public static float? ReadNumber(object o, string name)
        {
            var v = Read(o, name);
            if (v == null) return null;
            try { return Convert.ToSingle(v, CultureInfo.InvariantCulture); }
            catch { return null; }
        }

        public static bool ReadFlag(object o, string name, bool fallback = false) =>
            Read(o, name) is bool b ? b : fallback;

        public static IEnumerable<object> ReadAll(object o, string name)
        {
            if (Read(o, name) is IEnumerable e && !(e is string))
                foreach (var x in e)
                    if (x != null) yield return x;
        }

        // Game text carries UI link markup; the model reads it as noise and it costs tokens.
        public static string PlainText(object gameText)
        {
            if (gameText == null) return "";
            string s;
            try { s = gameText.ToString(); } catch { return ""; }
            s = LinkMarkup.Replace(s, "");
            s = RunsOfWhitespace.Replace(s, " ").Trim();
            return s;
        }

        public static string ReadText(object o, string name) => PlainText(Read(o, name));

        // Positions have changed both name and type across versions (Vec2, then wrapper structs),
        // so every known spelling and shape is tried.
        public static bool TryGetMapPosition(object o, out Vec2 point)
        {
            point = Vec2.Zero;
            if (o == null) return false;
            foreach (var name in new[] { "Position2D", "GatePosition", "Position", "GetPosition2D" })
            {
                if (AsMapPoint(Read(o, name), out point)) return true;
            }
            return false;
        }

        private static bool AsMapPoint(object v, out Vec2 point)
        {
            point = Vec2.Zero;
            switch (v)
            {
                case null: return false;
                case Vec2 v2: point = v2; break;
                case Vec3 v3: point = v3.AsVec2; break;
                default:
                    if (Read(v, "ToVec2") is Vec2 c) { point = c; break; }
                    if (Read(v, "AsVec2") is Vec2 a) { point = a; break; }
                    var x = ReadNumber(v, "X") ?? ReadNumber(v, "x");
                    var y = ReadNumber(v, "Y") ?? ReadNumber(v, "y");
                    if (x == null || y == null) return false;
                    point = new Vec2(x.Value, y.Value);
                    break;
            }
            // Parties not yet placed on the map sit at the origin and would look "very close" to anything there.
            return point.x != 0f || point.y != 0f;
        }

        public static string Shorten(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max - 1) + "…";
    }
}
