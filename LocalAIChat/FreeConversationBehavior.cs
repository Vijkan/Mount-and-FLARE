using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.Library;

namespace LocalAIChat
{
    // Property names are part of the save format, so they stay Role/Content whatever the class is called.
    public class RememberedLine
    {
        public string Role { get; set; }
        public string Content { get; set; }
    }

    // The chat runs in popups after the conversation closes, not inside the dialogue tree:
    // dialogue lines are fixed when the conversation opens and can't wait on a slow HTTP reply.
    public class FreeConversationBehavior : CampaignBehaviorBase
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private Dictionary<string, List<RememberedLine>> _memories = new Dictionary<string, List<RememberedLine>>();
        private string _memoriesInSave = "";
        private Hero _heroReadyToTalk;
        private bool _awaitingReply;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.ConversationEnded.AddNonSerializedListener(this, OnConversationEnded);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () => CatchUpOnHistory());
        }

        private static int CatchUpOnHistory()
        {
            try { return Chronicle.CatchUp(); }
            catch { return 0; }
        }

        // Stored as one JSON string because saving custom classes directly means registering
        // them with the save system, and a save would then fail to load once the mod is removed.
        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore.IsSaving)
                _memoriesInSave = Json.Serialize(_memories);

            dataStore.SyncData("LocalAIChat_History", ref _memoriesInSave);

            if (dataStore.IsLoading)
            {
                try
                {
                    _memories = string.IsNullOrEmpty(_memoriesInSave)
                        ? new Dictionary<string, List<RememberedLine>>()
                        : Json.Deserialize<Dictionary<string, List<RememberedLine>>>(_memoriesInSave);
                }
                catch
                {
                    _memories = new Dictionary<string, List<RememberedLine>>();
                }
            }
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            // The memory is static, so without a reset it would still hold heroes from the previous save.
            Chronicle.Forget();
            var count = CatchUpOnHistory();
            InformationManager.DisplayMessage(new InformationMessage(
                $"[Local AI Chat] Read {count} recent events from this save's history.", new Color(0.5f, 0.8f, 1f)));

            starter.AddPlayerLine(
                "localai_start", "hero_main_options", "localai_ack",
                "I'd like to speak with you freely.",
                () => Hero.OneToOneConversationHero != null
                      && Hero.OneToOneConversationHero != Hero.MainHero
                      && !_awaitingReply, // a second chat while a reply is pending would interleave the two histories
                null, 90);

            starter.AddDialogLine(
                "localai_ack_line", "localai_ack", "close_window",
                "Very well. Speak your mind.",
                null,
                () => _heroReadyToTalk = Hero.OneToOneConversationHero,
                100);
        }

        private void OnConversationEnded(IEnumerable<CharacterObject> _)
        {
            if (_heroReadyToTalk == null) return;
            var hero = _heroReadyToTalk;
            _heroReadyToTalk = null;
            // Deferred a tick: a popup opened while the conversation screen is closing gets closed with it.
            SubModule.RunOnGameThread(() => AskWhatToSay(hero));
        }

        private void AskWhatToSay(Hero hero)
        {
            InformationManager.ShowTextInquiry(new TextInquiryData(
                hero.Name.ToString(),
                "What do you say?",
                true, true, "Say", "Leave",
                text =>
                {
                    if (!string.IsNullOrWhiteSpace(text)) SpeakTo(hero, text.Trim());
                },
                null), true);
        }

        private void SpeakTo(Hero hero, string playerWords)
        {
            _awaitingReply = true;
            InformationManager.DisplayMessage(new InformationMessage(
                $"{hero.Name} is thinking…", new Color(0.7f, 0.7f, 0.7f)));

            // Campaign objects aren't thread-safe, so the persona is built here and only the HTTP call goes async.
            CatchUpOnHistory();
            var conversation = BuildConversation(hero, playerWords);

            Task.Run(async () =>
            {
                try
                {
                    var reply = await LocalModel.ReplyAsync(conversation).ConfigureAwait(false);
                    SubModule.RunOnGameThread(() => HearReply(hero, playerWords, reply));
                }
                catch (Exception e)
                {
                    SubModule.RunOnGameThread(() => HearNoReply(hero, e));
                }
            });
        }

        private void HearReply(Hero hero, string playerWords, string reply)
        {
            _awaitingReply = false;
            if (string.IsNullOrWhiteSpace(reply)) reply = "…";

            var memory = MemoryOf(hero);
            memory.Add(new RememberedLine { Role = "user", Content = playerWords });
            memory.Add(new RememberedLine { Role = "assistant", Content = reply });
            var max = Math.Max(2, ModSettings.ExchangesRemembered * 2);
            if (memory.Count > max) memory.RemoveRange(0, memory.Count - max);

            InformationManager.ShowInquiry(new InquiryData(
                hero.Name.ToString(),
                reply,
                true, true, "Reply", "Leave",
                () => AskWhatToSay(hero),
                null), true);
        }

        private void HearNoReply(Hero hero, Exception e)
        {
            _awaitingReply = false;
            // HttpClient reports a timeout as a cancellation, which would otherwise show a confusing message.
            var msg = e is TaskCanceledException ? "The request timed out." : e.GetBaseException().Message;
            InformationManager.ShowInquiry(new InquiryData(
                "Local AI Chat",
                $"Couldn't reach the AI server at {ModSettings.Endpoint}\n\n{msg}\n\nIs llama-server running?",
                true, true, "Try again", "Leave",
                () => AskWhatToSay(hero),
                null), true);
        }

        private List<RememberedLine> MemoryOf(Hero hero)
        {
            if (!_memories.TryGetValue(hero.StringId, out var memory))
            {
                memory = new List<RememberedLine>();
                _memories[hero.StringId] = memory;
            }
            return memory;
        }

        private List<Dictionary<string, string>> BuildConversation(Hero hero, string playerWords)
        {
            var list = new List<Dictionary<string, string>>
            {
                Line("system", WritePersona(hero))
            };
            foreach (var m in MemoryOf(hero))
                list.Add(Line(m.Role, m.Content));
            list.Add(Line("user", playerWords));
            return list;
        }

        private static Dictionary<string, string> Line(string role, string content) =>
            new Dictionary<string, string> { ["role"] = role, ["content"] = content };

        private static string WritePersona(Hero hero)
        {
            var player = Hero.MainHero;
            var sb = new StringBuilder();

            sb.AppendLine($"You are {hero.Name}, a character living in Calradia, the world of Mount & Blade II: Bannerlord.");
            sb.AppendLine("Stay fully in character at all times. Never mention being an AI, a model, or a game.");
            sb.AppendLine($"You are {(hero.IsFemale ? "a woman" : "a man")} of {(int)hero.Age} years, of {hero.Culture?.Name} culture.");

            if (hero.Clan != null)
                sb.AppendLine($"You belong to the {hero.Clan.Name} clan{(hero.Clan.Leader == hero ? ", which you lead" : "")}.");
            if (hero.MapFaction != null && hero.MapFaction != hero.Clan)
                sb.AppendLine($"Your clan serves the {hero.MapFaction.Name}.");
            if (hero.IsPlayerCompanion)
                sb.AppendLine($"You are a companion riding with {player.Name}.");
            if (hero.CurrentSettlement != null)
                sb.AppendLine($"You are currently in {hero.CurrentSettlement.Name}.");

            var traits = DescribeTemperament(hero);
            if (traits.Length > 0) sb.AppendLine("Your temperament: " + traits + ".");

            var bio = hero.EncyclopediaText?.ToString();
            if (!string.IsNullOrWhiteSpace(bio)) sb.AppendLine("Your background: " + bio);

            sb.AppendLine();
            sb.Append($"You are speaking with {player.Name} of the {Clan.PlayerClan?.Name} clan");
            if (player.MapFaction != null && player.MapFaction != Clan.PlayerClan)
                sb.Append($", who serves the {player.MapFaction.Name}");
            sb.AppendLine(".");

            if (hero.Spouse == player) sb.AppendLine($"{player.Name} is your spouse.");
            var relation = (int)hero.GetRelationWithPlayer();
            sb.AppendLine($"Your feelings toward them: {DescribeFeelings(relation)}.");

            if (hero.MapFaction != null && player.MapFaction != null && hero.MapFaction != player.MapFaction
                && FactionManager.IsAtWarAgainstFaction(hero.MapFaction, player.MapFaction))
                sb.AppendLine("Your factions are at war with each other — they are an enemy.");
            else if (hero.MapFaction != null && hero.MapFaction == player.MapFaction)
                sb.AppendLine("They serve the same realm as you.");

            sb.AppendLine();
            sb.AppendLine("# WHAT YOU KNOW");
            sb.AppendLine("These are true facts of your world as of today. The traveler may not know many of them.");
            sb.AppendLine();
            try
            {
                sb.Append(CharacterBriefing.Write(hero));
            }
            catch (Exception e)
            {
                // A game update breaking one detail shouldn't stop the character from talking at all.
                sb.AppendLine("(You have heard little news lately.)");
                InformationManager.DisplayMessage(new InformationMessage(
                    "[Local AI Chat] Couldn't read world state: " + e.Message, new Color(1f, 0.6f, 0.3f)));
            }

            sb.AppendLine("# HOW TO SPEAK");
            sb.AppendLine("Reply only with what you say aloud, in 1 to 4 sentences, in a grounded medieval voice. " +
                          "Brief gestures in *asterisks* are allowed.");
            sb.AppendLine("Use what you know naturally, as a person would: mention local news, worries and rumors when they fit, " +
                          "never recite lists or numbers like a report.");
            // Without a trust rule the model tells everyone everything, which makes enemies feel like allies.
            sb.AppendLine(relation < -10 || (hero.MapFaction != null && player.MapFaction != null && hero.MapFaction != player.MapFaction
                                             && FactionManager.IsAtWarAgainstFaction(hero.MapFaction, player.MapFaction))
                ? "You do not trust this person. Guard your realm's secrets, troop numbers and plans; you may mislead them."
                : relation >= 30
                    ? "You trust this person and will share what you know, even private matters, if asked."
                    : "Share ordinary news freely, but be careful with private matters, military secrets and your own grievances.");
            sb.AppendLine("Stick to the facts above about wars, places and people. If you don't know something, say so or speak of it as rumor — never invent battles, deaths or wars.");

            if (!string.IsNullOrWhiteSpace(ModSettings.ExtraInstructions))
                sb.AppendLine(ModSettings.ExtraInstructions);

            var persona = sb.ToString();
            WriteLastBriefingFile(hero, persona);
            return persona;
        }

        private static void WriteLastBriefingFile(Hero hero, string persona)
        {
            if (!ModSettings.KeepLastBriefing) return;
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(ModSettings.ModuleFolder, "last_prompt.txt"),
                    $"--- What {hero.Name} knew when you last spoke ---\r\n\r\n" + persona);
            }
            catch
            {
                // Program Files can be read-only without admin rights; the dump is only a debugging aid.
            }
        }

        private static string DescribeFeelings(int r)
        {
            if (r >= 60) return "deep trust and affection";
            if (r >= 30) return "warm and friendly";
            if (r >= 10) return "mildly positive";
            if (r > -10) return "neutral, you barely know them";
            if (r > -30) return "wary and cool";
            if (r > -60) return "hostile";
            return "bitter hatred";
        }

        private static string DescribeTemperament(Hero hero)
        {
            var parts = new List<string>();
            void Add(TraitObject t, string high, string low)
            {
                var lvl = hero.GetTraitLevel(t);
                if (lvl > 0) parts.Add(lvl > 1 ? "very " + high : high);
                else if (lvl < 0) parts.Add(lvl < -1 ? "very " + low : low);
            }
            Add(DefaultTraits.Honor, "honorable", "deceitful");
            Add(DefaultTraits.Mercy, "merciful", "cruel");
            Add(DefaultTraits.Valor, "brave", "cautious");
            Add(DefaultTraits.Generosity, "generous", "greedy");
            Add(DefaultTraits.Calculating, "calculating", "impulsive");
            return string.Join(", ", parts);
        }
    }
}
