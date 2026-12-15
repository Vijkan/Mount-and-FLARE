using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace LocalAIChat
{
    public static class ModSettings
    {
        public static string Endpoint = "http://127.0.0.1:8080/v1/chat/completions";
        public static string Model = "local";
        public static string ApiKey = "";
        public static double Temperature = 0.8;
        public static int MaxReplyTokens = 300;
        public static int ExchangesRemembered = 20;
        public static int SecondsToWaitForReply = 120;
        public static bool SkipModelReasoning = true;
        public static string ExtraInstructions = "";

        // A starting guess, not measured against the map; tune it using last_prompt.txt.
        public static float LocalAreaRadius = 45f;
        public static int NearbyPlacesDescribed = 6;
        public static int LocalNewsItems = 10;
        public static int RealmNewsItems = 10;
        // Two Calradian years: older news rarely comes up in conversation and only costs tokens.
        public static int NewsForgottenAfterDays = 168;
        // On by default because it's the only way to see what a character was actually told.
        public static bool KeepLastBriefing = true;

        // Resolved from the DLL's location because the game's working directory is its own bin folder.
        public static string ModuleFolder =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(ModSettings).Assembly.Location), "..", ".."));

        // The JSON keys keep their original names because the build never overwrites an existing
        // config.json; renaming them would silently reset every installed copy to defaults.
        public static void Load()
        {
            try
            {
                var path = Path.Combine(ModuleFolder, "config.json");
                if (!File.Exists(path)) return;

                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                if (d == null) return;

                Endpoint = TextSetting(d, "Endpoint", Endpoint);
                Model = TextSetting(d, "Model", Model);
                ApiKey = TextSetting(d, "ApiKey", ApiKey);
                ExtraInstructions = TextSetting(d, "ExtraSystemPrompt", ExtraInstructions);
                Temperature = NumberSetting(d, "Temperature", Temperature);
                MaxReplyTokens = (int)NumberSetting(d, "MaxTokens", MaxReplyTokens);
                ExchangesRemembered = (int)NumberSetting(d, "HistoryTurns", ExchangesRemembered);
                SecondsToWaitForReply = (int)NumberSetting(d, "TimeoutSeconds", SecondsToWaitForReply);
                if (d.TryGetValue("DisableThinking", out var t) && t is bool b) SkipModelReasoning = b;

                LocalAreaRadius = (float)NumberSetting(d, "LocalRadius", LocalAreaRadius);
                NearbyPlacesDescribed = (int)NumberSetting(d, "MaxNearbySettlements", NearbyPlacesDescribed);
                LocalNewsItems = (int)NumberSetting(d, "MaxLocalEvents", LocalNewsItems);
                RealmNewsItems = (int)NumberSetting(d, "MaxRealmEvents", RealmNewsItems);
                NewsForgottenAfterDays = (int)NumberSetting(d, "EventMaxAgeDays", NewsForgottenAfterDays);
                if (d.TryGetValue("DumpPromptToFile", out var dp) && dp is bool dpb) KeepLastBriefing = dpb;
            }
            catch
            {
                // A typo in config.json shouldn't crash the game; the defaults still work.
            }
        }

        private static string TextSetting(Dictionary<string, object> d, string key, string fallback) =>
            d.TryGetValue(key, out var v) && v != null ? v.ToString() : fallback;

        private static double NumberSetting(Dictionary<string, object> d, string key, double fallback) =>
            d.TryGetValue(key, out var v) && v != null
                ? Convert.ToDouble(v, CultureInfo.InvariantCulture)
                : fallback;
    }
}
