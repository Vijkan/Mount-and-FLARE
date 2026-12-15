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
    public class ChronicleEvent
    {
        public double Day;
        public string Kind;
        public string Account;
        public bool IsRealmNews;
        public readonly HashSet<Hero> People = new HashSet<Hero>();
        public readonly HashSet<Settlement> Places = new HashSet<Settlement>();
        public readonly HashSet<IFaction> Factions = new HashSet<IFaction>();
    }

    // Reads the game's own history log instead of listening to CampaignEvents: the log is already
    // in every save, so events from before the mod was installed are included, and event
    // signatures change between game versions while the log's shape does not.
    public static class Chronicle
    {
        private static readonly List<ChronicleEvent> _events = new List<ChronicleEvent>();
        // Tracked by reference, not position, because the game prunes old entries from the front of the log.
        private static readonly HashSet<object> _alreadyRead = new HashSet<object>();
        private static readonly Dictionary<Type, List<MemberInfo>> _whoAndWhereFieldsByType = new Dictionary<Type, List<MemberInfo>>();

        // Matched as substrings of the entry's type name, which survives minor renames between versions.
        private static readonly string[] RealmShakingKinds =
        {
            "DeclareWar", "MakePeace", "KingdomDestroyed", "Rebellion", "KingdomDecision",
            "ChangeKingdom", "ClanChangeKingdom", "EndCaptivity", "ChangeRuler", "KingdomCreated",
            "BesiegeSettlement", "ChangeSettlementOwner", "ArmyCreation", "ArmyDispersion"
        };

        public static IReadOnlyList<ChronicleEvent> Events => _events;

        public static void Forget()
        {
            _events.Clear();
            _alreadyRead.Clear();
        }

        public static int CatchUp()
        {
            var history = GameData.Read(Campaign.Current, "LogEntryHistory");
            var gameLog = GameData.Read(history, "GameActionLogs") as IEnumerable;
            if (gameLog == null) return 0;

            var now = CampaignTime.Now.ToDays;
            var memorySpan = Math.Max(1, ModSettings.NewsForgottenAfterDays);
            var added = 0;

            foreach (var entry in gameLog)
            {
                if (entry == null || !_alreadyRead.Add(entry)) continue;
                try
                {
                    var ev = ToEvent(entry, now, memorySpan);
                    if (ev == null) continue;
                    _events.Add(ev);
                    added++;
                }
                catch
                {
                    // One odd entry shouldn't stop the rest.
                }
            }

            _events.RemoveAll(e => now - e.Day > memorySpan);
            return added;
        }

        private static ChronicleEvent ToEvent(object entry, double now, int memorySpan)
        {
            var time = GameData.Read(entry, "GameTime");
            if (!(time is CampaignTime ct)) return null;
            if (now - ct.ToDays > memorySpan) return null;

            var text = TheGamesWording(entry);
            if (string.IsNullOrWhiteSpace(text)) return null;

            var kind = entry.GetType().Name.Replace("LogEntry", "");
            // Capped because a few entry types produce paragraph-long text that would crowd out other news.
            var ev = new ChronicleEvent { Day = ct.ToDays, Kind = kind, Account = GameData.Shorten(text, 240) };

            foreach (var member in WhoAndWhereFields(entry.GetType()))
            {
                object value = null;
                try
                {
                    value = member is FieldInfo f ? f.GetValue(entry) : ((PropertyInfo)member).GetValue(entry, null);
                }
                catch { }
                NoteWhoAndWhere(ev, value);
            }

            // Towns and rulers matter realm-wide; villages and minor lords are only local news.
            ev.IsRealmNews = RealmShakingKinds.Any(k => kind.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                       || ev.Places.Any(s => s.IsTown)
                       || ev.People.Any(h => h.Clan != null && h.Clan.Kingdom != null && h.Clan.Kingdom.Leader == h);
            return ev;
        }

        // ToString is the last resort because many entry types don't override it and return their type name.
        private static string TheGamesWording(object entry)
        {
            foreach (var method in new[] { "GetEncyclopediaText", "GetNotificationText" })
            {
                var t = GameData.PlainText(GameData.Read(entry, method));
                if (!string.IsNullOrWhiteSpace(t)) return t;
            }
            var s = GameData.PlainText(entry);
            return s == entry.GetType().FullName || s == entry.GetType().Name ? "" : s;
        }

        private static void NoteWhoAndWhere(ChronicleEvent ev, object value)
        {
            switch (value)
            {
                case null: return;
                case Hero h: ev.People.Add(h); if (h.Clan != null) ev.Factions.Add(h.Clan); break;
                case CharacterObject c when c.IsHero && c.HeroObject != null: NoteWhoAndWhere(ev, c.HeroObject); break;
                case Settlement s: ev.Places.Add(s); break;
                case Town t when t.Settlement != null: ev.Places.Add(t.Settlement); break;
                case Village v when v.Settlement != null: ev.Places.Add(v.Settlement); break;
                case IFaction f: ev.Factions.Add(f); break;
                case MobileParty p:
                    if (p.LeaderHero != null) NoteWhoAndWhere(ev, p.LeaderHero);
                    if (p.MapFaction != null) ev.Factions.Add(p.MapFaction);
                    break;
                case PartyBase pb:
                    if (pb.IsSettlement && pb.Settlement != null) ev.Places.Add(pb.Settlement);
                    else if (pb.MobileParty != null) NoteWhoAndWhere(ev, pb.MobileParty);
                    break;
            }
        }

        // Log entries are dozens of unrelated types with no shared way to ask who or where they involve.
        // Reading any member of a hero, place or faction type works for all of them, including types
        // added in later game versions.
        private static List<MemberInfo> WhoAndWhereFields(Type type)
        {
            if (_whoAndWhereFieldsByType.TryGetValue(type, out var list)) return list;

            list = new List<MemberInfo>();
            var whoAndWhereTypes = new[]
            {
                typeof(Hero), typeof(CharacterObject), typeof(Settlement), typeof(Town), typeof(Village),
                typeof(IFaction), typeof(MobileParty), typeof(PartyBase)
            };
            bool IsWhoOrWhere(Type t) => whoAndWhereTypes.Any(w => w.IsAssignableFrom(t));

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                // Backing fields are skipped because their property is already listed.
                foreach (var f in t.GetFields(flags | BindingFlags.DeclaredOnly))
                    if (IsWhoOrWhere(f.FieldType) && !f.Name.Contains("k__BackingField")) list.Add(f);
                foreach (var p in t.GetProperties(flags | BindingFlags.DeclaredOnly))
                    if (IsWhoOrWhere(p.PropertyType) && p.CanRead && p.GetIndexParameters().Length == 0) list.Add(p);
            }
            _whoAndWhereFieldsByType[type] = list;
            return list;
        }

        // Taken from the log because war start dates aren't exposed the same way across game versions.
        public static double? WhenWarBegan(IFaction a, IFaction b)
        {
            for (var i = _events.Count - 1; i >= 0; i--)
            {
                var e = _events[i];
                if (e.Kind.IndexOf("DeclareWar", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (Involves(e, a) && Involves(e, b)) return e.Day;
            }
            return null;
        }

        private static bool Involves(ChronicleEvent e, IFaction f) =>
            e.Factions.Contains(f) || e.People.Any(h => h.MapFaction == f);
    }
}
