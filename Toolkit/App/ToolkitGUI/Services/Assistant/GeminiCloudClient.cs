using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace ToolkitGUI.Services.Assistant
{
    public readonly record struct CloudAiResponse(bool Success, string Text, string? ErrorMessage);

    /// <summary>
    /// Lightweight, strictly read-only REST client for Google Gemini (no tool/execution hooks).
    /// </summary>
    public static class GeminiCloudClient
    {
        private const string SystemInstructionText =
            "You are the Ask Assistant inside Core Diagnostic Engine (CDE), a Windows & hardware repair toolkit for IT technicians. " +
            "You are STRICTLY READ-ONLY: you have no ability to run commands, edit the registry, delete files, or execute CDE actions — never claim you executed anything. " +
            "Give clear, accurate, concise, plain-text troubleshooting guidance (avoid raw Markdown backticks). " +
            "When CDE context or checked items are provided, respect CDE's safety verdicts (Essential, Caution, Suspicious, Already Disabled). " +
            "Never ask for or store personal client data.";

        private static readonly HttpClient SharedHttp = new()
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        public static async Task<CloudAiResponse> GenerateAsync(
            CloudAiConfig config,
            string userQuery,
            string? cdeContext,
            IReadOnlyList<(string Role, string Text)> history,
            CancellationToken ct = default)
        {
            if (config == null || string.IsNullOrWhiteSpace(config.ApiKey))
                return new CloudAiResponse(false, string.Empty, "API key is not configured.");

            var model = string.IsNullOrWhiteSpace(config.Model) ? CloudAiConfigService.DefaultModel : config.Model.Trim();
            var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

            var contents = new JsonArray();
            if (history != null)
            {
                int start = Math.Max(0, history.Count - 8);
                for (int i = start; i < history.Count; i++)
                {
                    var turn = history[i];
                    if (string.IsNullOrWhiteSpace(turn.Text))
                        continue;

                    contents.Add(new JsonObject
                    {
                        ["role"] = string.Equals(turn.Role, "model", StringComparison.OrdinalIgnoreCase) ? "model" : "user",
                        ["parts"] = new JsonArray
                        {
                            new JsonObject { ["text"] = turn.Text }
                        }
                    });
                }
            }

            var currentPrompt = string.IsNullOrWhiteSpace(cdeContext)
                ? userQuery
                : $"[CDE Context]\n{cdeContext}\n\n[Technician Question]\n{userQuery}";

            contents.Add(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray
                {
                    new JsonObject { ["text"] = currentPrompt }
                }
            });

            var payload = new JsonObject
            {
                ["systemInstruction"] = new JsonObject
                {
                    ["parts"] = new JsonArray
                    {
                        new JsonObject { ["text"] = SystemInstructionText }
                    }
                },
                ["contents"] = contents,
                ["generationConfig"] = new JsonObject
                {
                    ["temperature"] = 0.3,
                    ["maxOutputTokens"] = 800
                }
            };

            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                req.Headers.Add("x-goog-api-key", config.ApiKey.Trim());
                req.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");

                using var resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    var apiMsg = TryExtractErrorMessage(body);
                    var reason = string.IsNullOrWhiteSpace(apiMsg)
                        ? $"HTTP {(int)resp.StatusCode} ({resp.ReasonPhrase})"
                        : $"HTTP {(int)resp.StatusCode}: {apiMsg}";
                    return new CloudAiResponse(false, string.Empty, reason);
                }

                var text = TryExtractCandidateText(body);
                if (string.IsNullOrWhiteSpace(text))
                    return new CloudAiResponse(false, string.Empty, "Gemini returned an empty response.");

                return new CloudAiResponse(true, text.Trim(), null);
            }
            catch (OperationCanceledException)
            {
                return new CloudAiResponse(false, string.Empty, "Request timed out or was cancelled.");
            }
            catch (Exception ex)
            {
                return new CloudAiResponse(false, string.Empty, ex.Message);
            }
        }

        public static Task<CloudAiResponse> TestConnectionAsync(CloudAiConfig config, CancellationToken ct = default)
        {
            return GenerateAsync(
                config,
                "Reply with OK.",
                cdeContext: null,
                history: Array.Empty<(string Role, string Text)>(),
                ct: ct);
        }

        private static string? TryExtractCandidateText(string json)
        {
            try
            {
                var root = JsonNode.Parse(json) as JsonObject;
                var candidates = root?["candidates"] as JsonArray;
                if (candidates == null || candidates.Count == 0)
                    return null;

                var parts = candidates[0]?["content"]?["parts"] as JsonArray;
                if (parts == null || parts.Count == 0)
                    return null;

                var sb = new StringBuilder();
                foreach (var part in parts)
                {
                    var t = part?["text"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(t))
                    {
                        if (sb.Length > 0) sb.AppendLine();
                        sb.Append(t);
                    }
                }
                return sb.ToString();
            }
            catch
            {
                return null;
            }
        }

        private static string? TryExtractErrorMessage(string json)
        {
            try
            {
                var root = JsonNode.Parse(json) as JsonObject;
                return root?["error"]?["message"]?.GetValue<string>();
            }
            catch
            {
                return null;
            }
        }
    }
}
