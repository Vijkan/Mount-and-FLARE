using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;

namespace LocalAIChat
{
    /// <summary>One thing that happened in Calradia, taken from the game's own history log.</summary>
    public class WorldEvent
    {
        public double Day;          // CampaignTime in days
        public string Kind;         // e.g. "DeclareWar", "CharacterKilled"
        public string Text;         // the game's own sentence for it
        public bool Major;          // wars, peace, fallen kingdoms, captured towns, dead rulers...
        public readonly HashSet<Hero> Heroes = new HashSet<Hero>();
        public readonly HashSet<Settlement> Settlements = new HashSet<Settlement>();
        public readonly HashSet<IFaction> Factions = new HashSet<IFaction>();
    }

    /// <summary>
    /// Reads Campaign.LogEntryHistory – the history Bannerlord keeps inside every save
    /// (wars, peace, battles, sieges, captured fiefs, deaths, raids, marriages, defections,
    /// kingdom decisions...). It is read once when the save loads, then topped up each
    /// in-game day with anything new.
    /// </summary>
    public static class WorldEventLog
    {
        private static readonly List<WorldEvent> Events = new List<WorldEvent>();
        private static readonly HashSet<object> Seen = new HashSet<object>();
        private static readonly Dictionary<Type, List<MemberInfo>> EntityMembers = new Dictionary<Type, List<MemberInfo>>();

        private static readonly string[] MajorKinds =
        {
            "DeclareWar", "MakePeace", "KingdomDestroyed", "Rebellion", "KingdomDecision",
            "ChangeKingdom", "ClanChangeKingdom", "EndCaptivity", "ChangeRuler", "KingdomCreated",
            "BesiegeSettlement", "ChangeSettlementOwner", "ArmyCreation", "ArmyDispersion"
        };

        public static IReadOnlyList<WorldEvent> All => Events;

        public static void Reset()
        {
            Events.Clear();
            Seen.Clear();
        }

        /// <summary>Adds any log entries not indexed yet. Returns how many were added.</summary>
        public static int Refresh()
        {
            var history = R.Get(Campaign.Current, "LogEntryHistory");
            var logs = R.Get(history, "GameActionLogs") as IEnumerable;
            if (logs == null) return 0;

            var now = CampaignTime.Now.ToDays;
            var maxAge = Math.Max(1, ModConfig.EventMaxAgeDays);
            var added = 0;

            foreach (var entry in logs)
            {
                if (entry == null || !Seen.Add(entry)) continue;
                try
                {
                    var ev = Parse(entry, now, maxAge);
                    if (ev == null) continue;
                    Events.Add(ev);
                    added++;
                }
                catch
                {
                    // One odd entry shouldn't stop the rest.
                }
            }

            // Forget events that have aged out.
            Events.RemoveAll(e => now - e.Day > maxAge);
            return added;
        }

        private static WorldEvent Parse(object entry, double now, int maxAge)
        {
            var time = R.Get(entry, "GameTime");
            if (!(time is CampaignTime ct)) return null;
            if (now - ct.ToDays > maxAge) return null;

            var text = EntryText(entry);
            if (string.IsNullOrWhiteSpace(text)) return null;

            var kind = entry.GetType().Name.Replace("LogEntry", "");
            var ev = new WorldEvent { Day = ct.ToDays, Kind = kind, Text = R.Cap(text, 240) };

            foreach (var member in MembersOf(entry.GetType()))
            {
                object value = null;
                try
                {
                    value = member is FieldInfo f ? f.GetValue(entry) : ((PropertyInfo)member).GetValue(entry, null);
                }
                catch { }
                AddEntity(ev, value);
            }

            ev.Major = MajorKinds.Any(k => kind.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                       || ev.Settlements.Any(s => s.IsTown)
                       || ev.Heroes.Any(h => h.Clan != null && h.Clan.Kingdom != null && h.Clan.Kingdom.Leader == h);
            return ev;
        }

        private static string EntryText(object entry)
        {
            foreach (var method in new[] { "GetEncyclopediaText", "GetNotificationText" })
            {
                var t = R.Clean(R.Get(entry, method));
                if (!string.IsNullOrWhiteSpace(t)) return t;
            }
            var s = R.Clean(entry);
            return s == entry.GetType().FullName || s == entry.GetType().Name ? "" : s;
        }

        private static void AddEntity(WorldEvent ev, object value)
        {
            switch (value)
            {
                case null: return;
                case Hero h: ev.Heroes.Add(h); if (h.Clan != null) ev.Factions.Add(h.Clan); break;
                case CharacterObject c when c.IsHero && c.HeroObject != null: AddEntity(ev, c.HeroObject); break;
                case Settlement s: ev.Settlements.Add(s); break;
                case Town t when t.Settlement != null: ev.Settlements.Add(t.Settlement); break;
                case Village v when v.Settlement != null: ev.Settlements.Add(v.Settlement); break;
                case IFaction f: ev.Factions.Add(f); break;
                case MobileParty p:
                    if (p.LeaderHero != null) AddEntity(ev, p.LeaderHero);
                    if (p.MapFaction != null) ev.Factions.Add(p.MapFaction);
                    break;
                case PartyBase pb:
                    if (pb.IsSettlement && pb.Settlement != null) ev.Settlements.Add(pb.Settlement);
                    else if (pb.MobileParty != null) AddEntity(ev, pb.MobileParty);
                    break;
            }
        }

        /// <summary>Fields/properties on a log entry type that point at heroes, places or factions.</summary>
        private static List<MemberInfo> MembersOf(Type type)
        {
            if (EntityMembers.TryGetValue(type, out var list)) return list;

            list = new List<MemberInfo>();
            var wanted = new[]
            {
                typeof(Hero), typeof(CharacterObject), typeof(Settlement), typeof(Town), typeof(Village),
                typeof(IFaction), typeof(MobileParty), typeof(PartyBase)
            };
            bool Wanted(Type t) => wanted.Any(w => w.IsAssignableFrom(t));

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (var f in t.GetFields(flags | BindingFlags.DeclaredOnly))
                    if (Wanted(f.FieldType) && !f.Name.Contains("k__BackingField")) list.Add(f);
                foreach (var p in t.GetProperties(flags | BindingFlags.DeclaredOnly))
                    if (Wanted(p.PropertyType) && p.CanRead && p.GetIndexParameters().Length == 0) list.Add(p);
            }
            EntityMembers[type] = list;
            return list;
        }

        /// <summary>When the most recent war between two factions was declared, if the log still has it.</summary>
        public static double? WarDeclaredDay(IFaction a, IFaction b)
        {
            for (var i = Events.Count - 1; i >= 0; i--)
            {
                var e = Events[i];
                if (e.Kind.IndexOf("DeclareWar", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (Involves(e, a) && Involves(e, b)) return e.Day;
            }
            return null;
        }

        private static bool Involves(WorldEvent e, IFaction f) =>
            e.Factions.Contains(f) || e.Heroes.Any(h => h.MapFaction == f);
    }
}
