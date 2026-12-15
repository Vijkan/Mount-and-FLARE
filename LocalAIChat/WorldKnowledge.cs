using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace LocalAIChat
{
    /// <summary>
    /// Builds what a character knows about the world at the moment you talk to them,
    /// read live from the loaded campaign:
    ///   - where they are and what is going on around them (garrisons, food, unrest,
    ///     sieges, raids, hidden bandit hideouts, notables and their troubles, prisoners,
    ///     lords in town, armies and warbands on the roads)
    ///   - their own situation (party, army, captivity, family, friends and rivals,
    ///     how they feel about their ruler)
    ///   - their realm (wars and how long they've run, armies, council votes, strength)
    ///   - the other kingdoms
    ///   - recent history from the save's log, split into local/personal news and
    ///     news from across Calradia.
    /// Much of this is never shown to the player, so characters can tell you things you didn't know.
    /// </summary>
    public static class WorldKnowledge
    {
        private class Near
        {
            public Settlement S;
            public float Dist;
        }

        public static string Build(Hero hero)
        {
            var sb = new StringBuilder();
            var here = Locate(hero, out var pos, out var hasPos);
            var myKingdom = hero.Clan?.Kingdom;
            var myFaction = hero.MapFaction;

            var nearby = hasPos ? NearbySettlements(pos) : new List<Near>();
            if (here != null && nearby.All(n => n.S != here))
                nearby.Insert(0, new Near { S = here, Dist = 0 });
            var nearbySet = new HashSet<Settlement>(nearby.Select(n => n.S));

            // Men under arms per faction, from all lord parties on the map.
            var strength = new Dictionary<IFaction, int>();
            foreach (var p in MobileParty.All)
            {
                if (!p.IsLordParty || p.MapFaction == null) continue;
                strength.TryGetValue(p.MapFaction, out var n);
                strength[p.MapFaction] = n + p.MemberRoster.TotalManCount;
            }

            sb.AppendLine($"Today is {CampaignTime.Now}.");
            sb.AppendLine();

            // ---------- Where you are ----------
            sb.AppendLine("## Where you are and what you know of this area");
            sb.AppendLine(DescribeWhereabouts(hero, here, nearby));
            foreach (var n in nearby.Take(ModConfig.MaxNearbySettlements))
                sb.AppendLine("- " + DescribeSettlement(n.S, n.Dist, hero, myFaction));
            if (hasPos)
                foreach (var line in DescribeRoads(pos, myFaction))
                    sb.AppendLine("- " + line);
            sb.AppendLine();

            // ---------- Your own situation ----------
            sb.AppendLine("## Your own situation");
            foreach (var line in DescribeSelf(hero, myKingdom))
                sb.AppendLine("- " + line);
            sb.AppendLine();

            // ---------- Your realm ----------
            if (myFaction != null)
            {
                sb.AppendLine("## Your realm");
                foreach (var line in DescribeRealm(hero, myFaction, myKingdom, strength))
                    sb.AppendLine("- " + line);
                sb.AppendLine();
            }

            // ---------- The other kingdoms ----------
            var others = Kingdom.All.Where(k => !k.IsEliminated && k != myKingdom).ToList();
            if (others.Count > 0)
            {
                sb.AppendLine("## The other kingdoms of Calradia");
                foreach (var k in others)
                    sb.AppendLine("- " + DescribeKingdom(k, strength));
                sb.AppendLine();
            }

            // ---------- History from the save ----------
            AppendNews(sb, hero, myFaction, nearbySet);

            return sb.ToString();
        }

        // ================= Location =================

        private static Settlement Locate(Hero hero, out Vec2 pos, out bool hasPos)
        {
            pos = Vec2.Zero;
            hasPos = false;

            Settlement here = hero.CurrentSettlement;
            if (here == null && hero.IsPrisoner && hero.PartyBelongedToAsPrisoner != null)
            {
                var jailer = hero.PartyBelongedToAsPrisoner;
                if (jailer.IsSettlement) here = jailer.Settlement;
                else if (jailer.MobileParty != null)
                    hasPos = R.TryPos(jailer.MobileParty, out pos);
            }

            if (here != null) hasPos = R.TryPos(here, out pos);
            if (!hasPos && hero.PartyBelongedTo != null) hasPos = R.TryPos(hero.PartyBelongedTo, out pos);
            if (!hasPos && hero.HomeSettlement != null) hasPos = R.TryPos(hero.HomeSettlement, out pos);
            return here;
        }

        private static List<Near> NearbySettlements(Vec2 pos)
        {
            var list = new List<Near>();
            foreach (var s in Settlement.All)
            {
                if (s.IsHideout && !R.Bool(s.Hideout, "IsInfested")) continue;
                if (!R.TryPos(s, out var sp)) continue;
                var d = sp.Distance(pos);
                if (d <= ModConfig.LocalRadius) list.Add(new Near { S = s, Dist = d });
            }
            return list.OrderBy(n => n.Dist).ToList();
        }

        private static string DescribeWhereabouts(Hero hero, Settlement here, List<Near> nearby)
        {
            if (hero.IsPrisoner)
            {
                var jailer = hero.PartyBelongedToAsPrisoner;
                return jailer == null
                    ? "You are a prisoner."
                    : $"You are a prisoner, held by {jailer.Name}" + (jailer.IsSettlement ? " in its dungeon." : ".");
            }
            if (here != null) return $"You are in {here.Name}.";
            var closest = nearby.FirstOrDefault(n => !n.S.IsHideout);
            return closest != null
                ? $"You are travelling, near {closest.S.Name}."
                : "You are travelling in open country.";
        }

        private static string DescribeSettlement(Settlement s, float dist, Hero hero, IFaction myFaction)
        {
            var parts = new List<string>();
            var kind = s.IsTown ? "town" : s.IsCastle ? "castle" : s.IsVillage ? "village" : s.IsHideout ? "bandit hideout" : "place";
            var where = dist < 1f ? "where you are" : Distance(dist);
            var head = $"{s.Name} ({kind}, {where}";

            if (s.IsHideout)
            {
                var spotted = R.Bool(s.Hideout, "IsSpotted", true);
                var culture = s.Culture?.Name?.ToString();
                return head + $"): a nest of {(string.IsNullOrEmpty(culture) ? "bandits" : culture)}" +
                       (spotted ? "" : " — few people know it is there") + ".";
            }

            if (s.MapFaction != null)
            {
                var owner = s.OwnerClan != null ? $"held by the {s.OwnerClan.Name} clan of the {s.MapFaction.Name}" : $"of the {s.MapFaction.Name}";
                if (myFaction != null && s.MapFaction != myFaction && FactionManager.IsAtWarAgainstFaction(s.MapFaction, myFaction))
                    owner += ", an enemy";
                parts.Add(owner);
            }

            if (s.IsTown || s.IsCastle)
            {
                var town = s.Town;
                var prosperity = R.Num(town, "Prosperity") ?? R.Num(s, "Prosperity");
                if (prosperity != null && s.IsTown) parts.Add(Prosperity(prosperity.Value));

                var food = R.Num(town, "FoodStocks");
                var foodChange = R.Num(town, "FoodChange");
                if (food != null && foodChange != null && foodChange < 0)
                {
                    var days = (int)(food.Value / -foodChange.Value);
                    parts.Add(days <= 3 ? "its granaries are nearly empty, hunger is coming" : $"food stores will last about {days} days");
                }

                var loyalty = R.Num(town, "Loyalty");
                if (loyalty != null && loyalty < 25) parts.Add("the people are restless and talk of revolt");
                else if (loyalty != null && loyalty > 75) parts.Add("the people are loyal to their lord");

                var security = R.Num(town, "Security");
                if (security != null && security < 30) parts.Add("the streets are lawless");

                var garrison = R.Get(town, "GarrisonParty") as MobileParty;
                var men = garrison?.MemberRoster.TotalManCount ?? 0;
                var militia = (int)(R.Num(s, "Militia") ?? 0);
                if (men + militia > 0) parts.Add($"defended by about {Round(men)} garrison troops and {Round(militia)} militia");
            }

            if (s.IsVillage)
            {
                var state = R.Get(s.Village, "VillageState")?.ToString() ?? "";
                if (state.Contains("Raid")) parts.Add("it is being raided right now");
                else if (state.Contains("Loot")) parts.Add("it was recently looted and burned");
                var bound = R.Get(s.Village, "Bound") as Settlement;
                if (bound != null) parts.Add($"it supplies {bound.Name}");
            }

            if (s.IsUnderSiege)
            {
                var besieger = MobileParty.All.FirstOrDefault(p => p.BesiegedSettlement == s && p.LeaderHero != null);
                parts.Add(besieger != null
                    ? $"UNDER SIEGE by {besieger.LeaderHero.Name} of the {besieger.MapFaction?.Name}"
                    : "UNDER SIEGE");
            }

            // Who is inside (only for places close enough to have heard).
            if (dist <= ModConfig.LocalRadius * 0.5f)
            {
                var lords = s.Parties.Where(p => p.LeaderHero != null && p.IsLordParty && p.LeaderHero != hero)
                    .Select(p => p.LeaderHero)
                    .Concat(s.HeroesWithoutParty.Where(h => h.IsLord && h != hero))
                    .Distinct().Take(5).Select(h => h.Name.ToString()).ToList();
                if (lords.Count > 0) parts.Add("lords staying there: " + string.Join(", ", lords));

                var prisoners = new List<string>();
                if (s.Party?.PrisonRoster != null)
                    foreach (var el in s.Party.PrisonRoster.GetTroopRoster())
                        if (el.Character != null && el.Character.IsHero && el.Character.HeroObject != null)
                            prisoners.Add(el.Character.HeroObject.Name.ToString());
                if (prisoners.Count > 0) parts.Add("held in its dungeon: " + string.Join(", ", prisoners.Take(5)));

                var notables = new List<string>();
                foreach (var n in s.Notables.Where(n => n.IsAlive).Take(4))
                {
                    var issue = R.Text(R.Get(n, "Issue"), "Title");
                    notables.Add(string.IsNullOrEmpty(issue)
                        ? $"{n.Name} ({Occupation(n)})"
                        : $"{n.Name} ({Occupation(n)}, troubled by: {issue})");
                }
                if (notables.Count > 0) parts.Add("notable folk: " + string.Join("; ", notables));
            }

            return head + ")" + (parts.Count > 0 ? ": " + string.Join("; ", parts) : "") + ".";
        }

        /// <summary>Armies, warbands, bandits and caravans on the roads nearby, plus enemy armies further off.</summary>
        private static IEnumerable<string> DescribeRoads(Vec2 pos, IFaction myFaction)
        {
            var lines = new List<string>();
            var bandits = new Dictionary<string, int[]>();
            var caravans = 0;
            var seenArmies = new HashSet<object>();

            foreach (var p in MobileParty.All)
            {
                if (!R.TryPos(p, out var pp)) continue;
                var d = pp.Distance(pos);
                var hostile = myFaction != null && p.MapFaction != null && p.MapFaction != myFaction
                              && FactionManager.IsAtWarAgainstFaction(p.MapFaction, myFaction);

                var army = p.Army;
                if (army != null)
                {
                    // Your own realm's armies and enemy armies are talked about from further away.
                    var reach = hostile || p.MapFaction == myFaction ? ModConfig.LocalRadius * 2.5f : ModConfig.LocalRadius;
                    if (d > reach || !seenArmies.Add(army)) continue;
                    var leader = R.Get(army, "LeaderParty") as MobileParty;
                    var men = R.List(army, "Parties").OfType<MobileParty>().Sum(x => x.MemberRoster.TotalManCount);
                    if (men == 0) men = p.MemberRoster.TotalManCount;
                    var target = R.Text(R.Get(army, "AiBehaviorObject"), "Name");
                    lines.Add($"{(hostile ? "An ENEMY army" : "An army")} of the {p.MapFaction?.Name} under {leader?.LeaderHero?.Name ?? p.LeaderHero?.Name}, about {Round(men)} strong, " +
                              $"{Distance(d)}" + (string.IsNullOrEmpty(target) ? "" : $", moving on {target}") + ".");
                    continue;
                }

                if (d > ModConfig.LocalRadius) continue;

                if (p.IsBandit)
                {
                    var name = p.Name?.ToString() ?? "bandits";
                    if (!bandits.TryGetValue(name, out var c)) bandits[name] = c = new int[2];
                    c[0]++;
                    c[1] += p.MemberRoster.TotalManCount;
                }
                else if (p.IsCaravan) caravans++;
                else if (p.IsLordParty && p.LeaderHero != null && hostile && p.CurrentSettlement == null)
                    lines.Add($"Enemy warband: {p.LeaderHero.Name} of the {p.MapFaction?.Name} with about {Round(p.MemberRoster.TotalManCount)} men, {Distance(d)}.");
            }

            foreach (var kv in bandits.OrderByDescending(kv => kv.Value[1]).Take(3))
                lines.Add($"{kv.Value[0]} band(s) of {kv.Key} roam nearby, about {Round(kv.Value[1])} cutthroats in all.");
            if (caravans > 0) lines.Add($"{caravans} merchant caravan(s) are on the roads nearby.");
            return lines.Take(10);
        }

        // ================= The character =================

        private static IEnumerable<string> DescribeSelf(Hero hero, Kingdom myKingdom)
        {
            var party = hero.PartyBelongedTo;
            if (!hero.IsPrisoner && party != null)
            {
                if (party.Army != null)
                {
                    var leader = R.Get(party.Army, "LeaderParty") as MobileParty;
                    var target = R.Text(R.Get(party.Army, "AiBehaviorObject"), "Name");
                    yield return leader?.LeaderHero == hero
                        ? "You command an army" + (string.IsNullOrEmpty(target) ? "." : $", moving on {target}.")
                        : $"You ride in the army of {leader?.LeaderHero?.Name}" + (string.IsNullOrEmpty(target) ? "." : $", moving on {target}.");
                }
                if (party.LeaderHero == hero)
                    yield return $"You lead a party of about {Round(party.MemberRoster.TotalManCount)} men.";
                else if (party.LeaderHero != null && party.LeaderHero != hero)
                    yield return $"You travel with {party.LeaderHero.Name}'s party.";
            }

            if (hero.Clan != null)
            {
                var fiefs = hero.Clan.Settlements.Where(s => s.IsTown || s.IsCastle).Select(s => s.Name.ToString()).ToList();
                if (fiefs.Count > 0) yield return $"Your clan holds: {string.Join(", ", fiefs)}.";
                else if (hero.Clan.Kingdom != null && hero.IsLord) yield return "Your clan holds no castles or towns of its own.";
            }

            if (hero.IsLord)
            {
                if (hero.Gold < 3000) yield return "Your purse is nearly empty.";
                else if (hero.Gold > 100000) yield return "You are very wealthy.";
            }

            var family = new List<string>();
            if (hero.Spouse != null) family.Add($"spouse {hero.Spouse.Name}{(hero.Spouse.IsDead ? " (dead)" : "")}");
            if (hero.Father != null) family.Add($"father {hero.Father.Name}{(hero.Father.IsDead ? " (dead)" : "")}");
            if (hero.Mother != null) family.Add($"mother {hero.Mother.Name}{(hero.Mother.IsDead ? " (dead)" : "")}");
            foreach (var c in hero.Children.Take(5)) family.Add($"{(c.IsFemale ? "daughter" : "son")} {c.Name}{(c.IsDead ? " (dead)" : "")}");
            foreach (var s in hero.Siblings.Take(4)) family.Add($"{(s.IsFemale ? "sister" : "brother")} {s.Name}{(s.IsDead ? " (dead)" : "")}");
            if (family.Count > 0)
                yield return "Family: " + string.Join(", ", family.Take(8)) + ".";

            // Friends and rivals among the nobility.
            var rels = new List<KeyValuePair<Hero, int>>();
            foreach (var other in Hero.AllAliveHeroes)
            {
                if (other == hero || other == Hero.MainHero || !(other.IsLord || other.IsNotable)) continue;
                var r = hero.GetRelation(other);
                if (Math.Abs(r) >= 20) rels.Add(new KeyValuePair<Hero, int>(other, r));
            }
            var friends = rels.Where(r => r.Value > 0).OrderByDescending(r => r.Value).Take(3).Select(r => Who(r.Key)).ToList();
            var rivals = rels.Where(r => r.Value < 0).OrderBy(r => r.Value).Take(3).Select(r => Who(r.Key)).ToList();
            if (friends.Count > 0) yield return "You count as friends: " + string.Join(", ", friends) + ".";
            if (rivals.Count > 0) yield return "You dislike or hate: " + string.Join(", ", rivals) + ".";

            if (myKingdom?.Leader != null && myKingdom.Leader != hero && hero.IsLord)
            {
                var r = hero.GetRelation(myKingdom.Leader);
                if (r <= -20) yield return $"Privately you resent your ruler {myKingdom.Leader.Name} and have wondered about serving another crown. You would not say this openly to just anyone.";
                else if (r <= -5) yield return $"You have grievances with your ruler {myKingdom.Leader.Name}.";
                else if (r >= 30) yield return $"You are devoted to your ruler {myKingdom.Leader.Name}.";
            }
            if (myKingdom?.Leader == hero) yield return $"You are the ruler of the {myKingdom.Name}.";
        }

        // ================= Politics =================

        private static IEnumerable<string> DescribeRealm(Hero hero, IFaction myFaction, Kingdom myKingdom, Dictionary<IFaction, int> strength)
        {
            if (myKingdom != null)
            {
                strength.TryGetValue(myKingdom, out var men);
                yield return $"You serve the {myKingdom.Name}, ruled by {myKingdom.Leader?.Name}. It holds {Fiefs(myKingdom)} towns and castles, " +
                             $"has {myKingdom.Clans.Count(c => !c.IsEliminated)} clans and about {Round(men)} men in its lords' parties.";
            }
            else if (hero.Clan != null)
            {
                yield return $"Your clan, the {hero.Clan.Name}, answers to no king.";
            }

            var now = CampaignTime.Now.ToDays;
            var enemies = Kingdom.All.Where(k => !k.IsEliminated && k != myFaction && FactionManager.IsAtWarAgainstFaction(k, myFaction)).ToList();
            if (enemies.Count == 0)
            {
                yield return "Your realm is at peace with all other kingdoms.";
            }
            else
            {
                foreach (var e in enemies)
                {
                    strength.TryGetValue(e, out var theirMen);
                    var since = WorldEventLog.WarDeclaredDay(e, myFaction);
                    var how = since != null ? $"for {Ago(now - since.Value, false)}" : "for a long while";
                    yield return $"AT WAR with the {e.Name} {how}. They hold {Fiefs(e)} fiefs and field about {Round(theirMen)} men.";
                }
            }

            var minorEnemies = Clan.All.Where(c => !c.IsEliminated && c.Kingdom == null && c != hero.Clan && !c.IsBanditFaction
                                                    && c.IsMinorFaction && FactionManager.IsAtWarAgainstFaction(c, myFaction))
                                       .Take(3).Select(c => c.Name.ToString()).ToList();
            if (minorEnemies.Count > 0) yield return "Also feuding with: " + string.Join(", ", minorEnemies) + ".";

            if (myKingdom != null)
            {
                foreach (var army in R.List(myKingdom, "Armies").Take(4))
                {
                    var leader = R.Get(army, "LeaderParty") as MobileParty;
                    var men = R.List(army, "Parties").OfType<MobileParty>().Sum(p => p.MemberRoster.TotalManCount);
                    var target = R.Text(R.Get(army, "AiBehaviorObject"), "Name");
                    yield return $"Your realm's army under {leader?.LeaderHero?.Name}, about {Round(men)} strong" +
                                 (string.IsNullOrEmpty(target) ? "." : $", is moving on {target}.");
                }

                foreach (var decision in R.List(myKingdom, "UnresolvedDecisions").Take(3))
                {
                    var title = R.Text(decision, "GetGeneralTitle");
                    if (string.IsNullOrEmpty(title)) title = R.Text(decision, "GetSupportTitle");
                    if (!string.IsNullOrEmpty(title)) yield return $"The council is debating: {title}.";
                }
            }
        }

        private static string DescribeKingdom(Kingdom k, Dictionary<IFaction, int> strength)
        {
            strength.TryGetValue(k, out var men);
            var wars = Kingdom.All.Where(o => o != k && !o.IsEliminated && FactionManager.IsAtWarAgainstFaction(k, o))
                                  .Select(o => o.Name.ToString()).ToList();
            return $"The {k.Name}, ruled by {k.Leader?.Name}: {Fiefs(k)} fiefs, about {Round(men)} men in the field; " +
                   (wars.Count > 0 ? "at war with " + string.Join(", ", wars) : "at peace") + ".";
        }

        // ================= History =================

        private static void AppendNews(StringBuilder sb, Hero hero, IFaction myFaction, HashSet<Settlement> nearby)
        {
            var now = CampaignTime.Now.ToDays;
            var kin = new HashSet<Hero>(new[] { hero, hero.Spouse, hero.Father, hero.Mother }.Where(h => h != null)
                                        .Concat(hero.Children).Concat(hero.Siblings));

            var local = new List<WorldEvent>();
            var realm = new List<WorldEvent>();

            foreach (var e in WorldEventLog.All)
            {
                var personal = e.Heroes.Any(kin.Contains) || (hero.Clan != null && e.Factions.Contains(hero.Clan));
                var isLocal = e.Settlements.Any(nearby.Contains);
                var ours = myFaction != null && (e.Factions.Contains(myFaction) || e.Settlements.Any(s => s.MapFaction == myFaction));

                if (personal || isLocal) local.Add(e);
                else if (e.Major || ours) realm.Add(e);
            }

            var localPick = local.OrderByDescending(e => e.Day).Take(ModConfig.MaxLocalEvents).ToList();
            var realmPick = realm.OrderByDescending(e => (e.Major ? 30 : 0) - (now - e.Day)).Take(ModConfig.MaxRealmEvents)
                                 .OrderByDescending(e => e.Day).ToList();

            if (localPick.Count > 0)
            {
                sb.AppendLine("## Recent happenings around here and in your own family (local talk, the traveler may not have heard)");
                foreach (var e in localPick) sb.AppendLine($"- {Ago(now - e.Day, true)}: {e.Text}");
                sb.AppendLine();
            }
            if (realmPick.Count > 0)
            {
                sb.AppendLine("## News from across Calradia");
                foreach (var e in realmPick) sb.AppendLine($"- {Ago(now - e.Day, true)}: {e.Text}");
                sb.AppendLine();
            }
        }

        // ================= Wording helpers =================

        private static int Fiefs(IFaction f) =>
            R.List(f, "Settlements").OfType<Settlement>().Count(s => s.IsTown || s.IsCastle);

        private static string Who(Hero h) =>
            h.Clan != null && h.IsLord ? $"{h.Name} of the {h.Clan.Name}" : $"{h.Name} ({Occupation(h)})";

        private static string Occupation(Hero h)
        {
            var o = h.Occupation.ToString();
            switch (o)
            {
                case "GangLeader": return "gang leader";
                case "RuralNotable": return "village headman";
                case "Headman": return "village headman";
                default: return o.ToLowerInvariant();
            }
        }

        private static string Prosperity(float p) =>
            p < 1500 ? "poor and struggling" :
            p < 4000 ? "of modest means" :
            p < 7000 ? "prosperous" : "rich and thriving";

        private static string Distance(float d) =>
            d < 5 ? "very close" : d < 15 ? "close by" : d < 35 ? "a short ride away" : "a day or more away";

        private static string Ago(double days, bool suffix)
        {
            // A Calradian year is 84 days (four seasons of 21).
            var d = (int)Math.Round(days);
            if (d <= 0) return suffix ? "Today" : "a few hours";
            var s = d == 1 ? "1 day" : d < 21 ? $"{d} days" : d < 84 ? $"{d / 7} weeks" : d < 168 ? "a year" : $"{d / 84} years";
            return suffix ? s + " ago" : s;
        }

        private static string Round(int n) =>
            n < 20 ? n.ToString(CultureInfo.InvariantCulture)
                   : n < 200 ? (n / 10 * 10).ToString(CultureInfo.InvariantCulture)
                   : (n / 50 * 50).ToString(CultureInfo.InvariantCulture);
    }
}
