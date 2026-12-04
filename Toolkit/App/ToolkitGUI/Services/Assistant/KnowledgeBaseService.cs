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

        [JsonIgnore]
        public Dictionary<string, int> TermFreqs { get; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonIgnore]
        public HashSet<string> HeadingTerms { get; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonIgnore]
        public int DocLength { get; set; }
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

        private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "a", "an", "the", "is", "are", "was", "were", "be", "to", "of", "in", "on", "at",
            "for", "with", "by", "from", "as", "it", "its", "this", "that", "my", "your",
            "do", "does", "did", "can", "could", "will", "would", "should", "what", "when",
            "where", "why", "how", "which", "who", "if", "or", "and", "but", "not", "no",
            "so", "than", "then", "into", "about", "up", "out", "just", "also", "very",
            "too", "there", "here", "all", "any", "some", "i", "you", "we", "they", "me",
            "us", "them", "difference", "between", "compare", "versus", "vs"
        };

        private static readonly Regex TokenSplitRegex = new(@"[^a-zA-Z0-9]+", RegexOptions.Compiled);
        private static readonly Regex SentenceSplitRegex = new(@"(?<=[\.\!\?])\s+", RegexOptions.Compiled);
        private static readonly Regex MarkdownNoiseRegex = new(@"[`*_>#\[\]]", RegexOptions.Compiled);
        private static readonly Regex TableDividerRegex = new(@"^\|?[\s:\-]+\|[\s:\-\|]*$", RegexOptions.Compiled);
        private static readonly Regex MultiSpaceRegex = new(@"\s{2,}", RegexOptions.Compiled);

        private readonly string? _customDocsDir;
        private readonly LocalEmbeddingService _embedder;
        private List<KnowledgeArticle>? _articles;
        private Dictionary<string, float[]> _vectors = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, double> _idf = new(StringComparer.OrdinalIgnoreCase);
        private double _avgDocLength = 1.0;
        private readonly object _lock = new();

        public KnowledgeBaseService(string? customDocsDirectory = null, LocalEmbeddingService? embedder = null)
        {
            _customDocsDir = customDocsDirectory;
            _embedder = embedder ?? new LocalEmbeddingService();
        }

        public bool IsSemanticSearchActive
        {
            get
            {
                EnsureLoaded();
                return _vectors.Count > 0 && _embedder.IsAvailable;
            }
        }

        public static string GetArticleKey(KnowledgeArticle article)
            => $"{article.Chapter}|{article.Heading}";

        public IReadOnlyList<AssistantResponseCard> Search(string query, string? activeToolId = null, int maxResults = 3)
        {
            if (string.IsNullOrWhiteSpace(query))
                return Array.Empty<AssistantResponseCard>();

            EnsureLoaded();
            if (_articles == null || _articles.Count == 0)
                return Array.Empty<AssistantResponseCard>();

            var weightedTerms = BuildWeightedQueryTerms(query);
            var highlightTerms = new HashSet<string>(
                weightedTerms.Select(t => t.Term),
                StringComparer.OrdinalIgnoreCase);

            ToolBoostTerms.TryGetValue(activeToolId ?? string.Empty, out var boostTerms);
            var trimmedQuery = query.Trim();

            var bm25ByArticle = new Dictionary<KnowledgeArticle, double>();
            if (weightedTerms.Count > 0)
            {
                foreach (var article in _articles)
                {
                    double score = ScoreArticle(article, query, weightedTerms, boostTerms);
                    if (score > 0.0)
                        bm25ByArticle[article] = score;
                }
            }

            float[]? queryVec = _vectors.Count > 0 && _embedder.IsAvailable
                ? _embedder.Embed(query, isQuery: true)
                : null;

            if (queryVec != null)
            {
                var semByArticle = new Dictionary<KnowledgeArticle, double>();
                foreach (var article in _articles)
                {
                    if (_vectors.TryGetValue(GetArticleKey(article), out var docVec))
                        semByArticle[article] = LocalEmbeddingService.CosineSimilarity(queryVec, docVec);
                }

                var bm25Ranks = bm25ByArticle
                    .OrderByDescending(kv => kv.Value)
                    .Select((kv, idx) => (kv.Key, Rank: idx + 1))
                    .ToDictionary(x => x.Key, x => x.Rank);

                var semRanks = semByArticle
                    .Where(kv => kv.Value > 0.0)
                    .OrderByDescending(kv => kv.Value)
                    .Select((kv, idx) => (kv.Key, Rank: idx + 1))
                    .ToDictionary(x => x.Key, x => x.Rank);

                var candidates = new List<(KnowledgeArticle Article, double FusedScore, double SemScore)>();
                foreach (var article in _articles)
                {
                    bm25ByArticle.TryGetValue(article, out double bm25Score);
                    semByArticle.TryGetValue(article, out double semScore);

                    if (bm25Score <= 0.0 && semScore < 0.45)
                        continue;

                    bool strongExactOrBm25 = bm25Score >= 12.0
                        || article.Heading.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase);
                    if (semScore < 0.45 && !strongExactOrBm25)
                        continue;

                    bm25Ranks.TryGetValue(article, out int bRank);
                    semRanks.TryGetValue(article, out int sRank);

                    double rrf = (bRank > 0 ? 1.0 / (60.0 + bRank) : 0.0)
                               + (sRank > 0 ? 1.5 / (60.0 + sRank) : 0.0);

                    if (article.Heading.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
                        rrf += 0.008;
                    else if (article.Body.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
                        rrf += 0.003;

                    if (boostTerms != null)
                    {
                        foreach (var boost in boostTerms)
                        {
                            if (article.Heading.Contains(boost, StringComparison.OrdinalIgnoreCase)
                                || article.Keywords.Contains(boost))
                            {
                                rrf += 0.002;
                                break;
                            }
                        }
                    }

                    candidates.Add((article, rrf, semScore));
                }

                if (candidates.Count == 0)
                    return Array.Empty<AssistantResponseCard>();

                var ordered = candidates.OrderByDescending(c => c.FusedScore).ToList();
                double topScore = ordered[0].FusedScore;
                double topSemScore = ordered[0].SemScore;

                var filtered = new List<KnowledgeArticle> { ordered[0].Article };
                for (int i = 1; i < ordered.Count && filtered.Count < maxResults; i++)
                {
                    var cand = ordered[i];
                    if (cand.FusedScore < 0.65 * topScore)
                        continue;
                    if (topSemScore >= 0.68 && cand.SemScore < 0.52)
                        continue;
                    filtered.Add(cand.Article);
                }

                return filtered.Select(a => ToCard(a, highlightTerms)).ToList();
            }

            if (bm25ByArticle.Count == 0)
                return Array.Empty<AssistantResponseCard>();

            var bm25Ordered = bm25ByArticle
                .OrderByDescending(kv => kv.Value)
                .ToList();
            double topBm25 = bm25Ordered[0].Value;

            return bm25Ordered
                .Where((kv, idx) => idx == 0 || kv.Value >= 0.50 * topBm25)
                .Take(maxResults)
                .Select(kv => ToCard(kv.Key, highlightTerms))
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

                BuildIndex(loaded);
                if (string.IsNullOrWhiteSpace(_customDocsDir))
                {
                    var vecPath = Path.Combine(AppContext.BaseDirectory, "Data", "Assistant", "cde_kb_vectors.bin");
                    _vectors = LocalEmbeddingService.LoadVectorIndex(vecPath);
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

        private void BuildIndex(List<KnowledgeArticle> articles)
        {
            var docFreq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            long totalLength = 0;

            foreach (var article in articles)
            {
                article.TermFreqs.Clear();
                article.HeadingTerms.Clear();

                var headingTokens = Tokenize(article.Heading + " " + article.Chapter)
                    .Where(t => !StopWords.Contains(t))
                    .ToList();
                foreach (var tok in headingTokens)
                {
                    article.HeadingTerms.Add(tok);
                    article.HeadingTerms.Add(Stem(tok));
                }

                var allTokens = Tokenize(article.Heading + " " + article.Chapter + " " + article.Body)
                    .Where(t => !StopWords.Contains(t))
                    .ToList();

                int docLen = 0;
                var seenInDoc = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var tok in allTokens)
                {
                    docLen++;
                    article.Keywords.Add(tok);
                    article.TermFreqs[tok] = article.TermFreqs.TryGetValue(tok, out var c) ? c + 1 : 1;
                    seenInDoc.Add(tok);

                    var stem = Stem(tok);
                    if (!stem.Equals(tok, StringComparison.OrdinalIgnoreCase))
                    {
                        article.Keywords.Add(stem);
                        article.TermFreqs[stem] = article.TermFreqs.TryGetValue(stem, out var sc) ? sc + 1 : 1;
                        seenInDoc.Add(stem);
                    }
                }

                article.DocLength = Math.Max(1, docLen);
                totalLength += article.DocLength;

                foreach (var term in seenInDoc)
                    docFreq[term] = docFreq.TryGetValue(term, out var df) ? df + 1 : 1;
            }

            _avgDocLength = articles.Count > 0 ? Math.Max(1.0, (double)totalLength / articles.Count) : 1.0;

            var idf = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            int n = articles.Count;
            foreach (var kv in docFreq)
            {
                idf[kv.Key] = Math.Log(1.0 + (n - kv.Value + 0.5) / (kv.Value + 0.5));
            }
            _idf = idf;
        }

        private static List<(string Term, double Weight, bool IsOriginal)> BuildWeightedQueryTerms(string query)
        {
            var rawTokens = Tokenize(query).ToList();
            var filtered = rawTokens.Where(t => !StopWords.Contains(t)).ToList();
            if (filtered.Count == 0)
                filtered = rawTokens;

            var bestByTerm = new Dictionary<string, (double Weight, bool IsOriginal)>(StringComparer.OrdinalIgnoreCase);

            void AddTerm(string term, double weight, bool isOriginal)
            {
                if (string.IsNullOrWhiteSpace(term))
                    return;

                if (bestByTerm.TryGetValue(term, out var existing))
                {
                    bestByTerm[term] = (Math.Max(existing.Weight, weight), existing.IsOriginal || isOriginal);
                }
                else
                {
                    bestByTerm[term] = (weight, isOriginal);
                }
            }

            foreach (var tok in filtered)
            {
                AddTerm(tok, 1.0, true);
                var stem = Stem(tok);
                if (!stem.Equals(tok, StringComparison.OrdinalIgnoreCase))
                    AddTerm(stem, 0.9, true);

                if (Synonyms.TryGetValue(tok, out var syns))
                {
                    foreach (var syn in syns)
                    {
                        AddTerm(syn, 0.55, false);
                        var synStem = Stem(syn);
                        if (!synStem.Equals(syn, StringComparison.OrdinalIgnoreCase))
                            AddTerm(synStem, 0.50, false);
                    }
                }
            }

            return bestByTerm.Select(kv => (kv.Key, kv.Value.Weight, kv.Value.IsOriginal)).ToList();
        }

        private static IEnumerable<string> Tokenize(string text)
        {
            return TokenSplitRegex.Split(text)
                .Where(t => t.Length >= 2)
                .Select(t => t.ToLowerInvariant());
        }

        private static string Stem(string token)
        {
            if (string.IsNullOrEmpty(token) || token.Length <= 3)
                return token;

            if (token.EndsWith("ies", StringComparison.OrdinalIgnoreCase) && token.Length > 4)
                return token.Substring(0, token.Length - 3) + "y";

            if (token.EndsWith("ing", StringComparison.OrdinalIgnoreCase) && token.Length > 5)
                token = token.Substring(0, token.Length - 3);
            else if (token.EndsWith("ed", StringComparison.OrdinalIgnoreCase) && token.Length > 4)
                token = token.Substring(0, token.Length - 2);
            else if (token.EndsWith("es", StringComparison.OrdinalIgnoreCase) && token.Length > 4)
                token = token.Substring(0, token.Length - 2);
            else if (token.EndsWith("s", StringComparison.OrdinalIgnoreCase)
                && token.Length > 3
                && !token.EndsWith("ss", StringComparison.OrdinalIgnoreCase)
                && !token.EndsWith("us", StringComparison.OrdinalIgnoreCase)
                && !token.EndsWith("is", StringComparison.OrdinalIgnoreCase))
            {
                token = token.Substring(0, token.Length - 1);
            }

            if (token.EndsWith("e", StringComparison.OrdinalIgnoreCase) && token.Length > 4)
                token = token.Substring(0, token.Length - 1);

            return token;
        }

        private double ScoreArticle(
            KnowledgeArticle article,
            string rawQuery,
            List<(string Term, double Weight, bool IsOriginal)> weightedTerms,
            string[]? boostTerms)
        {
            double score = 0.0;
            var trimmedQuery = rawQuery.Trim();

            if (article.Heading.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
                score += 25.0;
            else if (article.Body.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
                score += 8.0;

            foreach (var (term, weight, isOriginal) in weightedTerms)
            {
                if (article.TermFreqs.TryGetValue(term, out var tf))
                {
                    score += ScoreMatchedTerm(article, term, tf, weight);
                }
                else if (isOriginal && term.Length >= 5)
                {
                    int maxDist = term.Length >= 8 ? 2 : 1;
                    string? bestFuzzy = null;
                    int bestDist = int.MaxValue;

                    foreach (var candidate in article.HeadingTerms.Concat(article.Keywords))
                    {
                        if (candidate.Length < 4 || char.ToLowerInvariant(candidate[0]) != char.ToLowerInvariant(term[0]))
                            continue;
                        if (Math.Abs(candidate.Length - term.Length) > maxDist)
                            continue;

                        int dist = LevenshteinDistance(term, candidate);
                        if (dist <= maxDist && dist < bestDist)
                        {
                            bestDist = dist;
                            bestFuzzy = candidate;
                        }
                    }

                    if (bestFuzzy != null && article.TermFreqs.TryGetValue(bestFuzzy, out var fuzzyTf))
                        score += 0.7 * ScoreMatchedTerm(article, bestFuzzy, fuzzyTf, weight);
                }
            }

            if (score > 0.0 && boostTerms != null)
            {
                foreach (var boost in boostTerms)
                {
                    if (article.Heading.Contains(boost, StringComparison.OrdinalIgnoreCase)
                        || article.Keywords.Contains(boost))
                    {
                        score += 2.5;
                        break;
                    }
                }
            }

            return score;
        }

        private double ScoreMatchedTerm(KnowledgeArticle article, string term, int tf, double weight)
        {
            double idf = _idf.TryGetValue(term, out var val) ? val : 1.0;
            double bm25 = idf * ((tf * 2.2) / (tf + 1.2 * (0.25 + 0.75 * (article.DocLength / _avgDocLength))));
            double termScore = bm25 * weight;

            if (article.HeadingTerms.Contains(term))
                termScore += 3.5 * idf * weight;

            return termScore;
        }

        private static int LevenshteinDistance(string a, string b)
        {
            int n = a.Length;
            int m = b.Length;
            var prev = new int[m + 1];
            var curr = new int[m + 1];

            for (int j = 0; j <= m; j++)
                prev[j] = j;

            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                char ca = char.ToLowerInvariant(a[i - 1]);
                for (int j = 1; j <= m; j++)
                {
                    int cost = ca == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                    curr[j] = Math.Min(
                        Math.Min(curr[j - 1] + 1, prev[j] + 1),
                        prev[j - 1] + cost);
                }
                (prev, curr) = (curr, prev);
            }

            return prev[m];
        }

        private static AssistantResponseCard ToCard(KnowledgeArticle article, HashSet<string> queryTerms)
        {
            var snippet = ExtractBestSnippet(article.Body, queryTerms);

            return new AssistantResponseCard
            {
                Title = article.Heading,
                Verdict = AssistantVerdict.None,
                Summary = snippet,
                SourceReference = $"User Guide — {article.Chapter}"
            };
        }

        private static string ExtractBestSnippet(string body, HashSet<string> queryTerms)
        {
            if (body.Length <= 340)
                return body;

            var sentences = SentenceSplitRegex.Split(body)
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToArray();

            if (sentences.Length > 1 && queryTerms.Count > 0)
            {
                int bestIdx = -1;
                int bestScore = 0;

                for (int i = 0; i < sentences.Length; i++)
                {
                    int hits = 0;
                    foreach (var tok in Tokenize(sentences[i]))
                    {
                        if (queryTerms.Contains(tok) || queryTerms.Contains(Stem(tok)))
                            hits++;
                    }

                    if (hits > bestScore)
                    {
                        bestScore = hits;
                        bestIdx = i;
                    }
                }

                if (bestScore > 0 && bestIdx >= 0)
                {
                    var selected = sentences[bestIdx].Trim();
                    if (bestIdx + 1 < sentences.Length && selected.Length + 1 + sentences[bestIdx + 1].Trim().Length <= 360)
                        selected = selected + " " + sentences[bestIdx + 1].Trim();

                    if (selected.Length > 360)
                        selected = selected.Substring(0, 357).TrimEnd() + "...";

                    return bestIdx > 0 ? "..." + selected : selected;
                }
            }

            return body.Substring(0, 337).TrimEnd() + "...";
        }
    }
}
