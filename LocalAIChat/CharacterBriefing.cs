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
    // Reads the live simulation rather than what the player has discovered, so characters can know
    // things the player doesn't. Rebuilt on every message so it never contradicts the current map.
    public static class CharacterBriefing
    {
        private class NearbyPlace
        {
            public Settlement Place;
            public float Distance;
        }

        public static string Write(Hero hero)
        {
            var sb = new StringBuilder();
            var currentPlace = FindWhereabouts(hero, out var mapPoint, out var onTheMap);
            var myKingdom = hero.Clan?.Kingdom;
            var myFaction = hero.MapFaction;

            var nearby = onTheMap ? PlacesWithinReach(mapPoint) : new List<NearbyPlace>();
            if (currentPlace != null && nearby.All(n => n.Place != currentPlace))
                nearby.Insert(0, new NearbyPlace { Place = currentPlace, Distance = 0 });
            var placesNearby = new HashSet<Settlement>(nearby.Select(n => n.Place));

            // Only lord parties count: garrisons, caravans and villagers can't march to war,
            // and including them would make every kingdom look stronger than it is.
            var menUnderArms = new Dictionary<IFaction, int>();
            foreach (var p in MobileParty.All)
            {
                if (!p.IsLordParty || p.MapFaction == null) continue;
                menUnderArms.TryGetValue(p.MapFaction, out var n);
                menUnderArms[p.MapFaction] = n + p.MemberRoster.TotalManCount;
            }

            sb.AppendLine($"Today is {CampaignTime.Now}.");
            sb.AppendLine();

            sb.AppendLine("## Where you are and what you know of this area");
            sb.AppendLine(DescribeWhereabouts(hero, currentPlace, nearby));
            foreach (var n in nearby.Take(ModSettings.NearbyPlacesDescribed))
                sb.AppendLine("- " + DescribePlace(n.Place, n.Distance, hero, myFaction));
            if (onTheMap)
                foreach (var line in DescribeTheRoads(mapPoint, myFaction))
                    sb.AppendLine("- " + line);
            sb.AppendLine();

            sb.AppendLine("## Your own situation");
            foreach (var line in DescribeOwnSituation(hero, myKingdom))
                sb.AppendLine("- " + line);
            sb.AppendLine();

            if (myFaction != null)
            {
                sb.AppendLine("## Your realm");
                foreach (var line in DescribeRealm(hero, myFaction, myKingdom, menUnderArms))
                    sb.AppendLine("- " + line);
                sb.AppendLine();
            }

            var others = Kingdom.All.Where(k => !k.IsEliminated && k != myKingdom).ToList();
            if (others.Count > 0)
            {
                sb.AppendLine("## The other kingdoms of Calradia");
                foreach (var k in others)
                    sb.AppendLine("- " + DescribeKingdom(k, menUnderArms));
                sb.AppendLine();
            }

            AddNewsAndGossip(sb, hero, myFaction, placesNearby);

            return sb.ToString();
        }

        private static Settlement FindWhereabouts(Hero hero, out Vec2 mapPoint, out bool onTheMap)
        {
            mapPoint = Vec2.Zero;
            onTheMap = false;

            Settlement currentPlace = hero.CurrentSettlement;
            if (currentPlace == null && hero.IsPrisoner && hero.PartyBelongedToAsPrisoner != null)
            {
                var jailer = hero.PartyBelongedToAsPrisoner;
                if (jailer.IsSettlement) currentPlace = jailer.Settlement;
                else if (jailer.MobileParty != null)
                    onTheMap = GameData.TryGetMapPosition(jailer.MobileParty, out mapPoint);
            }

            if (currentPlace != null) onTheMap = GameData.TryGetMapPosition(currentPlace, out mapPoint);
            if (!onTheMap && hero.PartyBelongedTo != null) onTheMap = GameData.TryGetMapPosition(hero.PartyBelongedTo, out mapPoint);
            if (!onTheMap && hero.HomeSettlement != null) onTheMap = GameData.TryGetMapPosition(hero.HomeSettlement, out mapPoint);
            return currentPlace;
        }

        private static List<NearbyPlace> PlacesWithinReach(Vec2 mapPoint)
        {
            var list = new List<NearbyPlace>();
            foreach (var s in Settlement.All)
            {
                if (s.IsHideout && !GameData.ReadFlag(s.Hideout, "IsInfested")) continue;
                if (!GameData.TryGetMapPosition(s, out var placePoint)) continue;
                var d = placePoint.Distance(mapPoint);
                if (d <= ModSettings.LocalAreaRadius) list.Add(new NearbyPlace { Place = s, Distance = d });
            }
            return list.OrderBy(n => n.Distance).ToList();
        }

        private static string DescribeWhereabouts(Hero hero, Settlement currentPlace, List<NearbyPlace> nearby)
        {
            if (hero.IsPrisoner)
            {
                var jailer = hero.PartyBelongedToAsPrisoner;
                return jailer == null
                    ? "You are a prisoner."
                    : $"You are a prisoner, held by {jailer.Name}" + (jailer.IsSettlement ? " in its dungeon." : ".");
            }
            if (currentPlace != null) return $"You are in {currentPlace.Name}.";
            var closest = nearby.FirstOrDefault(n => !n.Place.IsHideout);
            return closest != null
                ? $"You are travelling, near {closest.Place.Name}."
                : "You are travelling in open country.";
        }

        private static string DescribePlace(Settlement s, float distance, Hero hero, IFaction myFaction)
        {
            var parts = new List<string>();
            var kind = s.IsTown ? "town" : s.IsCastle ? "castle" : s.IsVillage ? "village" : s.IsHideout ? "bandit hideout" : "place";
            var where = distance < 1f ? "where you are" : HowFar(distance);
            var head = $"{s.Name} ({kind}, {where}";

            if (s.IsHideout)
            {
                // Defaults to spotted so a renamed member never makes a known hideout sound secret.
                var spotted = GameData.ReadFlag(s.Hideout, "IsSpotted", true);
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

            // Only unusual conditions are mentioned: an ordinary town gives the character nothing
            // to talk about and would just cost tokens.
            if (s.IsTown || s.IsCastle)
            {
                var town = s.Town;
                var prosperity = GameData.ReadNumber(town, "Prosperity") ?? GameData.ReadNumber(s, "Prosperity");
                if (prosperity != null && s.IsTown) parts.Add(DescribeProsperity(prosperity.Value));

                var food = GameData.ReadNumber(town, "FoodStocks");
                var foodChange = GameData.ReadNumber(town, "FoodChange");
                if (food != null && foodChange != null && foodChange < 0)
                {
                    var days = (int)(food.Value / -foodChange.Value);
                    parts.Add(days <= 3 ? "its granaries are nearly empty, hunger is coming" : $"food stores will last about {days} days");
                }

                var loyalty = GameData.ReadNumber(town, "Loyalty");
                if (loyalty != null && loyalty < 25) parts.Add("the people are restless and talk of revolt");
                else if (loyalty != null && loyalty > 75) parts.Add("the people are loyal to their lord");

                var security = GameData.ReadNumber(town, "Security");
                if (security != null && security < 30) parts.Add("the streets are lawless");

                var garrison = GameData.Read(town, "GarrisonParty") as MobileParty;
                var men = garrison?.MemberRoster.TotalManCount ?? 0;
                var militia = (int)(GameData.ReadNumber(s, "Militia") ?? 0);
                if (men + militia > 0) parts.Add($"defended by about {Roughly(men)} garrison troops and {Roughly(militia)} militia");
            }

            if (s.IsVillage)
            {
                var state = GameData.Read(s.Village, "VillageState")?.ToString() ?? "";
                if (state.Contains("Raid")) parts.Add("it is being raided right now");
                else if (state.Contains("Loot")) parts.Add("it was recently looted and burned");
                var bound = GameData.Read(s.Village, "Bound") as Settlement;
                if (bound != null) parts.Add($"it supplies {bound.Name}");
            }

            if (s.IsUnderSiege)
            {
                var besieger = MobileParty.All.FirstOrDefault(p => p.BesiegedSettlement == s && p.LeaderHero != null);
                parts.Add(besieger != null
                    ? $"UNDER SIEGE by {besieger.LeaderHero.Name} of the {besieger.MapFaction?.Name}"
                    : "UNDER SIEGE");
            }

            // Who is inside is gossip that doesn't travel far, and it's the costliest part of the prompt,
            // so it's limited to the closest places.
            if (distance <= ModSettings.LocalAreaRadius * 0.5f)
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
                    var issue = GameData.ReadText(GameData.Read(n, "Issue"), "Title");
                    notables.Add(string.IsNullOrEmpty(issue)
                        ? $"{n.Name} ({Trade(n)})"
                        : $"{n.Name} ({Trade(n)}, troubled by: {issue})");
                }
                if (notables.Count > 0) parts.Add("notable folk: " + string.Join("; ", notables));
            }

            return head + ")" + (parts.Count > 0 ? ": " + string.Join("; ", parts) : "") + ".";
        }

        private static IEnumerable<string> DescribeTheRoads(Vec2 mapPoint, IFaction myFaction)
        {
            var lines = new List<string>();
            // Bandits are grouped by type because a line per band would flood the prompt.
            var bandits = new Dictionary<string, int[]>();
            var caravans = 0;
            var seenArmies = new HashSet<object>();

            foreach (var p in MobileParty.All)
            {
                if (!GameData.TryGetMapPosition(p, out var partyPoint)) continue;
                var d = partyPoint.Distance(mapPoint);
                var hostile = myFaction != null && p.MapFaction != null && p.MapFaction != myFaction
                              && FactionManager.IsAtWarAgainstFaction(p.MapFaction, myFaction);

                var army = p.Army;
                if (army != null)
                {
                    // Armies that threaten or protect the character are news from further away than anyone else's.
                    var reach = hostile || p.MapFaction == myFaction ? ModSettings.LocalAreaRadius * 2.5f : ModSettings.LocalAreaRadius;
                    if (d > reach || !seenArmies.Add(army)) continue;
                    var leader = GameData.Read(army, "LeaderParty") as MobileParty;
                    var men = GameData.ReadAll(army, "Parties").OfType<MobileParty>().Sum(x => x.MemberRoster.TotalManCount);
                    if (men == 0) men = p.MemberRoster.TotalManCount;
                    var target = GameData.ReadText(GameData.Read(army, "AiBehaviorObject"), "Name");
                    lines.Add($"{(hostile ? "An ENEMY army" : "An army")} of the {p.MapFaction?.Name} under {leader?.LeaderHero?.Name ?? p.LeaderHero?.Name}, about {Roughly(men)} strong, " +
                              $"{HowFar(d)}" + (string.IsNullOrEmpty(target) ? "" : $", moving on {target}") + ".");
                    continue;
                }

                if (d > ModSettings.LocalAreaRadius) continue;

                if (p.IsBandit)
                {
                    var name = p.Name?.ToString() ?? "bandits";
                    if (!bandits.TryGetValue(name, out var c)) bandits[name] = c = new int[2];
                    c[0]++;
                    c[1] += p.MemberRoster.TotalManCount;
                }
                else if (p.IsCaravan) caravans++;
                else if (p.IsLordParty && p.LeaderHero != null && hostile && p.CurrentSettlement == null)
                    lines.Add($"Enemy warband: {p.LeaderHero.Name} of the {p.MapFaction?.Name} with about {Roughly(p.MemberRoster.TotalManCount)} men, {HowFar(d)}.");
            }

            foreach (var kv in bandits.OrderByDescending(kv => kv.Value[1]).Take(3))
                lines.Add($"{kv.Value[0]} band(s) of {kv.Key} roam nearby, about {Roughly(kv.Value[1])} cutthroats in all.");
            if (caravans > 0) lines.Add($"{caravans} merchant caravan(s) are on the roads nearby.");
            return lines.Take(10);
        }

        private static IEnumerable<string> DescribeOwnSituation(Hero hero, Kingdom myKingdom)
        {
            var party = hero.PartyBelongedTo;
            if (!hero.IsPrisoner && party != null)
            {
                if (party.Army != null)
                {
                    var leader = GameData.Read(party.Army, "LeaderParty") as MobileParty;
                    var target = GameData.ReadText(GameData.Read(party.Army, "AiBehaviorObject"), "Name");
                    yield return leader?.LeaderHero == hero
                        ? "You command an army" + (string.IsNullOrEmpty(target) ? "." : $", moving on {target}.")
                        : $"You ride in the army of {leader?.LeaderHero?.Name}" + (string.IsNullOrEmpty(target) ? "." : $", moving on {target}.");
                }
                if (party.LeaderHero == hero)
                    yield return $"You lead a party of about {Roughly(party.MemberRoster.TotalManCount)} men.";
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

            // The player is skipped because that relation is described separately; below 20 a relation
            // is too faint to shape how someone talks.
            var rels = new List<KeyValuePair<Hero, int>>();
            foreach (var other in Hero.AllAliveHeroes)
            {
                if (other == hero || other == Hero.MainHero || !(other.IsLord || other.IsNotable)) continue;
                var r = hero.GetRelation(other);
                if (Math.Abs(r) >= 20) rels.Add(new KeyValuePair<Hero, int>(other, r));
            }
            var friends = rels.Where(r => r.Value > 0).OrderByDescending(r => r.Value).Take(3).Select(r => NameAndStanding(r.Key)).ToList();
            var rivals = rels.Where(r => r.Value < 0).OrderBy(r => r.Value).Take(3).Select(r => NameAndStanding(r.Key)).ToList();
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

        private static IEnumerable<string> DescribeRealm(Hero hero, IFaction myFaction, Kingdom myKingdom, Dictionary<IFaction, int> menUnderArms)
        {
            if (myKingdom != null)
            {
                menUnderArms.TryGetValue(myKingdom, out var men);
                yield return $"You serve the {myKingdom.Name}, ruled by {myKingdom.Leader?.Name}. It holds {FiefCount(myKingdom)} towns and castles, " +
                             $"has {myKingdom.Clans.Count(c => !c.IsEliminated)} clans and about {Roughly(men)} men in its lords' parties.";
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
                    menUnderArms.TryGetValue(e, out var theirMen);
                    var since = Chronicle.WhenWarBegan(e, myFaction);
                    var how = since != null ? $"for {HowLongAgo(now - since.Value, false)}" : "for a long while";
                    yield return $"AT WAR with the {e.Name} {how}. They hold {FiefCount(e)} fiefs and field about {Roughly(theirMen)} men.";
                }
            }

            var minorEnemies = Clan.All.Where(c => !c.IsEliminated && c.Kingdom == null && c != hero.Clan && !c.IsBanditFaction
                                                    && c.IsMinorFaction && FactionManager.IsAtWarAgainstFaction(c, myFaction))
                                       .Take(3).Select(c => c.Name.ToString()).ToList();
            if (minorEnemies.Count > 0) yield return "Also feuding with: " + string.Join(", ", minorEnemies) + ".";

            if (myKingdom != null)
            {
                foreach (var army in GameData.ReadAll(myKingdom, "Armies").Take(4))
                {
                    var leader = GameData.Read(army, "LeaderParty") as MobileParty;
                    var men = GameData.ReadAll(army, "Parties").OfType<MobileParty>().Sum(p => p.MemberRoster.TotalManCount);
                    var target = GameData.ReadText(GameData.Read(army, "AiBehaviorObject"), "Name");
                    yield return $"Your realm's army under {leader?.LeaderHero?.Name}, about {Roughly(men)} strong" +
                                 (string.IsNullOrEmpty(target) ? "." : $", is moving on {target}.");
                }

                foreach (var decision in GameData.ReadAll(myKingdom, "UnresolvedDecisions").Take(3))
                {
                    var title = GameData.ReadText(decision, "GetGeneralTitle");
                    if (string.IsNullOrEmpty(title)) title = GameData.ReadText(decision, "GetSupportTitle");
                    if (!string.IsNullOrEmpty(title)) yield return $"The council is debating: {title}.";
                }
            }
        }

        private static string DescribeKingdom(Kingdom k, Dictionary<IFaction, int> menUnderArms)
        {
            menUnderArms.TryGetValue(k, out var men);
            var wars = Kingdom.All.Where(o => o != k && !o.IsEliminated && FactionManager.IsAtWarAgainstFaction(k, o))
                                  .Select(o => o.Name.ToString()).ToList();
            return $"The {k.Name}, ruled by {k.Leader?.Name}: {FiefCount(k)} fiefs, about {Roughly(men)} men in the field; " +
                   (wars.Count > 0 ? "at war with " + string.Join(", ", wars) : "at peace") + ".";
        }

        private static void AddNewsAndGossip(StringBuilder sb, Hero hero, IFaction myFaction, HashSet<Settlement> nearby)
        {
            var now = CampaignTime.Now.ToDays;
            var kinfolk = new HashSet<Hero>(new[] { hero, hero.Spouse, hero.Father, hero.Mother }.Where(h => h != null)
                                        .Concat(hero.Children).Concat(hero.Siblings));

            var gossip = new List<ChronicleEvent>();
            var realmNews = new List<ChronicleEvent>();

            foreach (var e in Chronicle.Events)
            {
                var personal = e.People.Any(kinfolk.Contains) || (hero.Clan != null && e.Factions.Contains(hero.Clan));
                var isLocal = e.Places.Any(nearby.Contains);
                var ours = myFaction != null && (e.Factions.Contains(myFaction) || e.Places.Any(s => s.MapFaction == myFaction));

                if (personal || isLocal) gossip.Add(e);
                else if (e.IsRealmNews || ours) realmNews.Add(e);
            }

            var gossipToShare = gossip.OrderByDescending(e => e.Day).Take(ModSettings.LocalNewsItems).ToList();
            // A major event outranks a month of newer minor ones, so a war declared weeks ago isn't
            // pushed out by yesterday's skirmish.
            var realmNewsToShare = realmNews.OrderByDescending(e => (e.IsRealmNews ? 30 : 0) - (now - e.Day)).Take(ModSettings.RealmNewsItems)
                                 .OrderByDescending(e => e.Day).ToList();

            if (gossipToShare.Count > 0)
            {
                sb.AppendLine("## Recent happenings around here and in your own family (local talk, the traveler may not have heard)");
                foreach (var e in gossipToShare) sb.AppendLine($"- {HowLongAgo(now - e.Day, true)}: {e.Account}");
                sb.AppendLine();
            }
            if (realmNewsToShare.Count > 0)
            {
                sb.AppendLine("## News from across Calradia");
                foreach (var e in realmNewsToShare) sb.AppendLine($"- {HowLongAgo(now - e.Day, true)}: {e.Account}");
                sb.AppendLine();
            }
        }

        private static int FiefCount(IFaction f) =>
            GameData.ReadAll(f, "Settlements").OfType<Settlement>().Count(s => s.IsTown || s.IsCastle);

        private static string NameAndStanding(Hero h) =>
            h.Clan != null && h.IsLord ? $"{h.Name} of the {h.Clan.Name}" : $"{h.Name} ({Trade(h)})";

        private static string Trade(Hero h)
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

        // Thresholds are estimates from typical town values, not taken from the game's own bands.
        private static string DescribeProsperity(float p) =>
            p < 1500 ? "poor and struggling" :
            p < 4000 ? "of modest means" :
            p < 7000 ? "prosperous" : "rich and thriving";

        private static string HowFar(float d) =>
            d < 5 ? "very close" : d < 15 ? "close by" : d < 35 ? "a short ride away" : "a day or more away";

        private static string HowLongAgo(double days, bool suffix)
        {
            // A Calradian year is 84 days (four seasons of 21).
            var d = (int)Math.Round(days);
            if (d <= 0) return suffix ? "Today" : "a few hours";
            var s = d == 1 ? "1 day" : d < 21 ? $"{d} days" : d < 84 ? $"{d / 7} weeks" : d < 168 ? "a year" : $"{d / 84} years";
            return suffix ? s + " ago" : s;
        }

        // A character wouldn't know an exact headcount, and exact numbers invite the model to recite them.
        private static string Roughly(int n) =>
            n < 20 ? n.ToString(CultureInfo.InvariantCulture)
                   : n < 200 ? (n / 10 * 10).ToString(CultureInfo.InvariantCulture)
                   : (n / 50 * 50).ToString(CultureInfo.InvariantCulture);
    }
}
