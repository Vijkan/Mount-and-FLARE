using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace LocalAIChat
{
    // Targets the OpenAI-compatible endpoint because llama-server, KoboldCpp, LM Studio and
    // Ollama all speak it, so switching backends is a config change, not a code change.
    public static class LocalModel
    {
        // JavaScriptSerializer ships with .NET Framework, so there's no Newtonsoft DLL to bundle
        // and no version clash with other mods that load their own copy.
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        private static HttpClient _http;

        private static HttpClient Http =>
            _http ?? (_http = new HttpClient { Timeout = TimeSpan.FromSeconds(ModSettings.SecondsToWaitForReply) });

        public static async Task<string> ReplyAsync(List<Dictionary<string, string>> conversation)
        {
            var body = new Dictionary<string, object>
            {
                ["model"] = ModSettings.Model,
                ["messages"] = conversation,
                ["temperature"] = ModSettings.Temperature,
                ["max_tokens"] = ModSettings.MaxReplyTokens,
                ["stream"] = false
            };
            // Qwen3-family models reason before answering by default, which multiplies reply time
            // and can spend the whole max_tokens budget before any dialogue is written.
            if (ModSettings.SkipModelReasoning)
            {
                body["chat_template_kwargs"] = new Dictionary<string, object> { ["enable_thinking"] = false };
            }

            using (var req = new HttpRequestMessage(HttpMethod.Post, ModSettings.Endpoint))
            {
                req.Content = new StringContent(Json.Serialize(body), Encoding.UTF8, "application/json");
                if (!string.IsNullOrEmpty(ModSettings.ApiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ModSettings.ApiKey);

                using (var resp = await Http.SendAsync(req).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new Exception($"Server returned {(int)resp.StatusCode}: {Shorten(text, 200)}");

                    var root = Json.Deserialize<Dictionary<string, object>>(text);
                    var choice = ((IEnumerable)root["choices"]).Cast<object>().First() as Dictionary<string, object>;
                    var message = choice["message"] as Dictionary<string, object>;
                    var reply = message["content"] as string ?? "";

                    // Some chat templates ignore enable_thinking; the second pattern covers templates that
                    // put the opening <think> in the prompt, so only the closing tag reaches the output.
                    reply = Regex.Replace(reply, @"<think>[\s\S]*?</think>", "");
                    reply = Regex.Replace(reply, @"^[\s\S]*</think>", "");
                    return reply.Shorten();
                }
            }
        }

        private static string Shorten(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max) + "…";
    }
}
