using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using ToolkitGUI.Models.Assistant;

namespace ToolkitGUI.Services.Assistant
{
    public sealed class KnowledgeArticle
    {
        public string Chapter { get; set; } = string.Empty;
        public string Heading { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public HashSet<string> Keywords { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Offline full-text + synonym search over Docs\UserGuide markdown chapters.
    /// </summary>
    public sealed class KnowledgeBaseService
    {
        private static readonly Dictionary<string, string[]> Synonyms = new(StringComparer.OrdinalIgnoreCase)
        {
            ["bsod"] = new[] { "crash", "dump", "minidump", "bugcheck", "blue screen" },
            ["boot"] = new[] { "bcd", "efi", "bootloader", "uefi", "winpe", "startup" },
            ["virus"] = new[] { "malware", "cst", "defender", "hijack", "scam", "quarantine" },
            ["malware"] = new[] { "virus", "cst", "defender", "hijack", "cleanup", "scan" },
            ["slow"] = new[] { "startup", "temp", "cleanup", "performance", "services", "boot" },
            ["startup"] = new[] { "autorun", "boot", "logon", "services", "scheduled", "tasks" },
            ["disk"] = new[] { "smart", "storage", "partition", "chkdsk", "ssd", "nvme" },
            ["repair"] = new[] { "sfc", "dism", "os", "bootloader", "hijack", "fix" },
            ["report"] = new[] { "pdf", "log", "work order", "export", "summary" },
            ["lsp"] = new[] { "winsock", "hooks", "vpn", "firewall", "netsh" },
            ["recycle"] = new[] { "bin", "deleted", "sid", "stub", "filemanager" },
            ["guid"] = new[] { "empty", "temp", "folders", "staging" },
            ["vbr"] = new[] { "ntfs", "boot", "sector", "mft", "gpt", "mbr" },
            ["robocopy"] = new[] { "mirror", "mir", "dry", "backup", "copy" },
            ["chu"] = new[] { "preboot", "pre-boot", "uefi", "cdedata", "ram" },
            ["quarantine"] = new[] { "manifest", "restore", "cst", "false positive" },
            ["proxy"] = new[] { "winhttp", "internet", "hijack", "post-op" }
        };

        private static readonly Dictionary<string, string[]> ToolBoostTerms = new(StringComparer.OrdinalIgnoreCase)
        {
            ["StartupManager"] = new[] { "startup", "autorun", "service", "scheduled", "driver", "extension" },
            ["ProcessAnalyzer"] = new[] { "process", "cpu", "memory", "cst", "tree" },
            ["UninstallManager"] = new[] { "uninstall", "bloatware", "pup", "program", "app" },
            ["SmartAnalyzer"] = new[] { "smart", "nvme", "sector", "reallocated", "pending", "ssd" },
            ["SystemHealth"] = new[] { "health", "sfc", "dism", "event", "crash", "reliability" },
            ["HijackRepair"] = new[] { "hijack", "scam", "browser", "proxy", "hosts", "ifeo" },
            ["MalwareCleanup"] = new[] { "malware", "cst", "defender", "scan", "quarantine" },
            ["BootloaderRepair"] = new[] { "boot", "bcd", "efi", "uefi", "mbr", "gpt" },
            ["OSRepair"] = new[] { "sfc", "dism", "component", "windows", "repair" },
            ["FastFixes"] = new[] { "winsock", "lsp", "ipv6", "bits", "wuauserv", "fast", "fixes" },
            ["BackupAndImaging"] = new[] { "robocopy", "mirror", "dry", "backup", "imaging" },
            ["PostOp"] = new[] { "post-op", "hosts", "proxy", "winhttp", "explorer", "dns", "services" },
            ["DiagAndRepair"] = new[] { "diag", "profile", "quick", "extended", "chu", "hardware" },
            ["ToolsLibrary"] = new[] { "tools", "library", "winpe", "offline", "firefox", "chu" },
            ["TempFileCleaner"] = new[] { "temp", "cleaner", "cache", "softwaredistribution", "protected" },
            ["ChuResults"] = new[] { "chu", "pre-boot", "cdedata", "pass", "warn", "fail" },
            ["StorageRecovery"] = new[] { "gpt", "mbr", "vbr", "mft", "snapshot", "bitlocker", "raw" },
            ["FileManager"] = new[] { "recycle", "guid", "system volume information", "windows.old", "split" }
        };

        private static readonly Regex TokenSplitRegex = new(@"[^a-zA-Z0-9]+", RegexOptions.Compiled);
        private static readonly Regex MarkdownNoiseRegex = new(@"[`*_>#\[\]]", RegexOptions.Compiled);
        private static readonly Regex TableDividerRegex = new(@"^\|?[\s:\-]+\|[\s:\-\|]*$", RegexOptions.Compiled);
        private static readonly Regex MultiSpaceRegex = new(@"\s{2,}", RegexOptions.Compiled);

        private readonly string? _customDocsDir;
        private List<KnowledgeArticle>? _articles;
        private readonly object _lock = new();

        public KnowledgeBaseService(string? customDocsDirectory = null)
        {
            _customDocsDir = customDocsDirectory;
        }

        public IReadOnlyList<AssistantResponseCard> Search(string query, string? activeToolId = null, int maxResults = 3)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Array.Empty<AssistantResponseCard>();

            EnsureLoaded();
            if (_articles == null || _articles.Count == 0)
                return Array.Empty<AssistantResponseCard>();

            var queryTokens = ExpandTokens(query);
            if (queryTokens.Count == 0)
                return Array.Empty<AssistantResponseCard>();

            ToolBoostTerms.TryGetValue(activeToolId ?? string.Empty, out var boostTerms);

            var scored = new List<(KnowledgeArticle Article, int Score)>();
            foreach (var article in _articles)
            {
                int score = ScoreArticle(article, query, queryTokens, boostTerms);
                if (score > 0)
                    scored.Add((article, score));
            }

            return scored
                .OrderByDescending(s => s.Score)
                .Take(maxResults)
                .Select(s => ToCard(s.Article))
                .ToList();
        }

        public IReadOnlyList<string> GetTopicSuggestions(string partialQuery, int maxResults = 5)
        {
            EnsureLoaded();
            if (_articles == null || _articles.Count == 0 || string.IsNullOrWhiteSpace(partialQuery))
                return Array.Empty<string>();

            var trimmed = partialQuery.Trim();
            return _articles
                .Where(a => a.Heading.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                         || a.Keywords.Any(k => k.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)))
                .Select(a => a.Heading)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(maxResults)
                .ToList();
        }

        private void EnsureLoaded()
        {
            if (_articles != null)
                return;

            lock (_lock)
            {
                if (_articles != null)
                    return;

                var loaded = new List<KnowledgeArticle>();
                if (string.IsNullOrWhiteSpace(_customDocsDir))
                {
                    var prebuiltPath = Path.Combine(AppContext.BaseDirectory, "Data", "Assistant", "cde_kb.json");
                    if (File.Exists(prebuiltPath))
                    {
                        try
                        {
                            var json = File.ReadAllText(prebuiltPath);
                            var parsed = JsonConvert.DeserializeObject<List<KnowledgeArticle>>(json);
                            if (parsed != null && parsed.Count > 0)
                            {
                                foreach (var article in parsed)
                                {
                                    article.Keywords = new HashSet<string>(
                                        Tokenize(article.Heading + " " + article.Chapter + " " + article.Body),
                                        StringComparer.OrdinalIgnoreCase);
                                }
                                loaded.AddRange(parsed);
                            }
                        }
                        catch
                        {
                            // Fall back to live Markdown parsing below.
                        }
                    }
                }

                if (loaded.Count == 0)
                {
                    var docsDir = ResolveDocsDirectory();
                    if (!string.IsNullOrEmpty(docsDir) && Directory.Exists(docsDir))
                    {
                        foreach (var file in Directory.GetFiles(docsDir, "*.md").OrderBy(f => f))
                        {
                            var fileName = Path.GetFileName(file);
                            if (fileName.Equals("00_Cover.md", StringComparison.OrdinalIgnoreCase))
                                continue;

                            ParseMarkdownFile(file, loaded);
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(_customDocsDir))
                {
                    var existingHeadings = new HashSet<string>(
                        loaded.Select(a => a.Heading),
                        StringComparer.OrdinalIgnoreCase);

                    foreach (var faq in TechnicianFaqCatalog.GetBuiltInFaqs())
                    {
                        if (!existingHeadings.Add(faq.Heading))
                            continue;

                        foreach (var tok in Tokenize(faq.Heading + " " + faq.Chapter + " " + faq.Body))
                            faq.Keywords.Add(tok);

                        loaded.Add(faq);
                    }
                }

                _articles = loaded;
            }
        }

        private string? ResolveDocsDirectory()
        {
            if (!string.IsNullOrWhiteSpace(_customDocsDir))
                return _customDocsDir;

            var fromToolkit = Path.Combine(ToolkitPaths.GetToolkitRoot(), "Docs", "UserGuide");
            if (Directory.Exists(fromToolkit))
                return fromToolkit;

            var fromBase = Path.Combine(AppContext.BaseDirectory, "Docs", "UserGuide");
            return Directory.Exists(fromBase) ? fromBase : null;
        }

        private static void ParseMarkdownFile(string filePath, List<KnowledgeArticle> target)
        {
            var chapter = FormatChapterName(Path.GetFileNameWithoutExtension(filePath));
            var lines = File.ReadAllLines(filePath);

            string currentHeading = chapter;
            var bodyLines = new List<string>();

            void FlushSection()
            {
                var cleanedLines = bodyLines
                    .Where(l => !TableDividerRegex.IsMatch(l.Trim()))
                    .Select(CleanMarkdownLine)
                    .Where(l => !string.IsNullOrWhiteSpace(l));

                var body = MultiSpaceRegex.Replace(string.Join(" ", cleanedLines), " ").Trim();

                if (!string.IsNullOrWhiteSpace(body) && body.Length >= 25)
                {
                    var keywords = new HashSet<string>(
                        Tokenize(currentHeading + " " + chapter + " " + body),
                        StringComparer.OrdinalIgnoreCase);

                    target.Add(new KnowledgeArticle
                    {
                        Chapter = chapter,
                        Heading = currentHeading,
                        Body = body,
                        Keywords = keywords
                    });
                }
                bodyLines.Clear();
            }

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.StartsWith("#"))
                {
                    FlushSection();
                    currentHeading = line.TrimStart('#').Trim();
                    if (string.IsNullOrWhiteSpace(currentHeading))
                        currentHeading = chapter;
                }
                else
                {
                    bodyLines.Add(line);
                }
            }

            FlushSection();
        }

        private static string CleanMarkdownLine(string line)
        {
            var cleaned = MarkdownNoiseRegex.Replace(line, " ").Trim();
            if (cleaned.Contains('|'))
            {
                var cells = cleaned.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                cleaned = string.Join(" — ", cells);
            }
            return cleaned;
        }

        private static string FormatChapterName(string fileStem)
        {
            // e.g. "07_Maintenance_Utilities" -> "Maintenance Utilities"
            var parts = fileStem.Split('_', 2);
            var clean = parts.Length == 2 && int.TryParse(parts[0], out _) ? parts[1] : fileStem;
            return clean.Replace('_', ' ');
        }

        private static HashSet<string> ExpandTokens(string query)
        {
            var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var token in Tokenize(query))
            {
                tokens.Add(token);
                if (Synonyms.TryGetValue(token, out var syns))
                {
                    foreach (var s in syns)
                        tokens.Add(s);
                }
            }
            return tokens;
        }

        private static IEnumerable<string> Tokenize(string text)
        {
            return TokenSplitRegex.Split(text)
                .Where(t => t.Length >= 2)
                .Select(t => t.ToLowerInvariant());
        }

        private static int ScoreArticle(
            KnowledgeArticle article,
            string rawQuery,
            HashSet<string> queryTokens,
            string[]? boostTerms)
        {
            int score = 0;

            if (article.Heading.Contains(rawQuery.Trim(), StringComparison.OrdinalIgnoreCase))
                score += 20;

            foreach (var token in queryTokens)
            {
                if (article.Heading.Contains(token, StringComparison.OrdinalIgnoreCase))
                    score += 6;
                else if (article.Keywords.Contains(token))
                    score += 2;
            }

            if (score > 0 && boostTerms != null)
            {
                foreach (var boost in boostTerms)
                {
                    if (article.Heading.Contains(boost, StringComparison.OrdinalIgnoreCase)
                        || article.Keywords.Contains(boost))
                    {
                        score += 2;
                        break;
                    }
                }
            }

            return score;
        }

        private static AssistantResponseCard ToCard(KnowledgeArticle article)
        {
            var snippet = article.Body.Length > 340
                ? article.Body.Substring(0, 337).TrimEnd() + "..."
                : article.Body;

            return new AssistantResponseCard
            {
                Title = article.Heading,
                Verdict = AssistantVerdict.None,
                Summary = snippet,
                SourceReference = $"User Guide — {article.Chapter}"
            };
        }
    }
}
