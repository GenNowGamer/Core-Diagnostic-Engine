using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using ToolkitGUI.Services.Assistant;

namespace ToolkitGUI.Services.Assistant
{
    public sealed class KnowledgeArticle
    {
        public string Chapter { get; set; } = string.Empty;
        public string Heading { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public HashSet<string> Keywords { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

namespace CdeKbIndexer
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string toolkitRoot = args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])
                ? Path.GetFullPath(args[0])
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

            string assistantDataDir = Path.Combine(toolkitRoot, "App", "ToolkitGUI", "Data", "Assistant");
            string kbJsonPath = Path.Combine(assistantDataDir, "cde_kb.json");
            string modelPath = Path.Combine(assistantDataDir, "Embeddings", "model_quantized.onnx");
            string vocabPath = Path.Combine(assistantDataDir, "Embeddings", "vocab.txt");
            string outputVecPath = Path.Combine(assistantDataDir, "cde_kb_vectors.bin");

            if (!File.Exists(kbJsonPath))
            {
                Console.Error.WriteLine($"cde_kb.json not found: {kbJsonPath}");
                return 1;
            }

            if (!File.Exists(modelPath) || !File.Exists(vocabPath))
            {
                Console.WriteLine("ONNX model or vocab.txt not found; skipping semantic vector generation.");
                return 0;
            }

            var articles = JsonConvert.DeserializeObject<List<KnowledgeArticle>>(File.ReadAllText(kbJsonPath))
                ?? new List<KnowledgeArticle>();

            var existingHeadings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in articles)
                existingHeadings.Add(a.Heading);

            foreach (var faq in TechnicianFaqCatalog.GetBuiltInFaqs())
            {
                if (existingHeadings.Add(faq.Heading))
                    articles.Add(faq);
            }

            using var embedder = new LocalEmbeddingService(modelPath, vocabPath);
            if (!embedder.IsAvailable)
            {
                Console.Error.WriteLine("LocalEmbeddingService failed to initialize.");
                return 2;
            }

            var vectors = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var article in articles)
            {
                string key = $"{article.Chapter}|{article.Heading}";
                if (vectors.ContainsKey(key))
                    continue;

                string text = $"{article.Chapter}: {article.Heading}. {article.Body}";
                var vec = embedder.Embed(text, isQuery: false);
                if (vec != null)
                    vectors[key] = vec;
            }

            LocalEmbeddingService.SaveVectorIndex(outputVecPath, vectors);
            Console.WriteLine($"Built Assistant semantic index: {vectors.Count} vectors -> {outputVecPath}");
            return 0;
        }
    }
}
