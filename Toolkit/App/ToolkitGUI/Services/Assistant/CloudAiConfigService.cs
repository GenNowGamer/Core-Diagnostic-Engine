using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ToolkitGUI.Services.Assistant
{
    public sealed class CloudAiConfig
    {
        public bool Enabled { get; set; }
        public string Provider { get; set; } = "Gemini";
        public string Model { get; set; } = CloudAiConfigService.DefaultModel;
        public string ApiKey { get; set; } = string.Empty;

        public bool IsConfigured => Enabled && !string.IsNullOrWhiteSpace(ApiKey);
    }

    /// <summary>
    /// Stores and loads optional Cloud AI (Gemini) settings in a USB-portable, git-ignored config file.
    /// </summary>
    public static class CloudAiConfigService
    {
        public const string DefaultModel = "gemini-flash-latest";

        public static readonly IReadOnlyList<string> AvailableModels = new[]
        {
            "gemini-flash-latest",
            "gemini-2.5-flash-lite"
        };

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private static readonly object _lock = new();
        private static CloudAiConfig? _cached;

        public static event EventHandler? ConfigChanged;

        public static string GetConfigPath()
        {
            try
            {
                var root = ToolkitPaths.GetToolkitRoot();
                if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root))
                    return Path.Combine(root, "Config", "assistant_cloud.json");
            }
            catch
            {
                // Fall back to base directory if ToolkitPaths cannot resolve
            }

            return Path.Combine(AppContext.BaseDirectory, "Config", "assistant_cloud.json");
        }

        public static CloudAiConfig Load(string? customPath = null)
        {
            lock (_lock)
            {
                if (customPath == null && _cached != null)
                    return Clone(_cached);

                var path = customPath ?? GetConfigPath();
                try
                {
                    if (File.Exists(path))
                    {
                        var json = File.ReadAllText(path);
                        var parsed = JsonSerializer.Deserialize<CloudAiConfig>(json, JsonOptions);
                        if (parsed != null)
                        {
                            Normalize(parsed);
                            if (customPath == null)
                                _cached = Clone(parsed);
                            return parsed;
                        }
                    }
                }
                catch
                {
                    // Return safe default (Cloud AI off) if unreadable/corrupt
                }

                var fallback = new CloudAiConfig();
                if (customPath == null)
                    _cached = Clone(fallback);
                return fallback;
            }
        }

        public static bool Save(CloudAiConfig config, string? customPath = null)
        {
            if (config == null)
                return false;

            var normalized = Clone(config);
            Normalize(normalized);

            var path = customPath ?? GetConfigPath();
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);

                File.WriteAllText(path, JsonSerializer.Serialize(normalized, JsonOptions));

                lock (_lock)
                {
                    if (customPath == null)
                        _cached = Clone(normalized);
                }

                ConfigChanged?.Invoke(null, EventArgs.Empty);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void InvalidateCache()
        {
            lock (_lock)
            {
                _cached = null;
            }
        }

        private static void Normalize(CloudAiConfig cfg)
        {
            cfg.Provider = string.IsNullOrWhiteSpace(cfg.Provider) ? "Gemini" : cfg.Provider.Trim();
            var model = (cfg.Model ?? string.Empty).Trim();
            string? allowed = null;
            foreach (var candidate in AvailableModels)
            {
                if (string.Equals(candidate, model, StringComparison.OrdinalIgnoreCase))
                {
                    allowed = candidate;
                    break;
                }
            }
            cfg.Model = allowed ?? DefaultModel;
            cfg.ApiKey = (cfg.ApiKey ?? string.Empty).Trim();
        }

        private static CloudAiConfig Clone(CloudAiConfig src) => new()
        {
            Enabled = src.Enabled,
            Provider = src.Provider,
            Model = src.Model,
            ApiKey = src.ApiKey
        };
    }
}
