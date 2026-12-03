using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ToolkitGUI.Services.Assistant
{
    /// <summary>
    /// Lazy-loaded local ONNX sentence embedding service (bge-small-en-v1.5, CPU-only).
    /// Silently degrades to IsAvailable == false if model files or runtime are unavailable.
    /// </summary>
    public sealed class LocalEmbeddingService : IDisposable
    {
        public const int EmbeddingDimension = 384;
        private const string BgeQueryPrefix = "Represent this sentence for searching relevant passages: ";
        private const string VectorMagic = "CDEK";
        private const int VectorFormatVersion = 1;

        private readonly string _modelPath;
        private readonly string _vocabPath;
        private readonly object _initLock = new();

        private bool _initialized;
        private InferenceSession? _session;
        private WordPieceTokenizer? _tokenizer;
        private string _outputName = "last_hidden_state";
        private bool _hasTokenTypeIds = true;

        public LocalEmbeddingService(string? modelPath = null, string? vocabPath = null)
        {
            var embDir = Path.Combine(AppContext.BaseDirectory, "Data", "Assistant", "Embeddings");
            _modelPath = string.IsNullOrWhiteSpace(modelPath)
                ? Path.Combine(embDir, "model_quantized.onnx")
                : modelPath;
            _vocabPath = string.IsNullOrWhiteSpace(vocabPath)
                ? Path.Combine(embDir, "vocab.txt")
                : vocabPath;
        }

        public bool IsAvailable
        {
            get
            {
                EnsureInitialized();
                return _session != null && _tokenizer != null;
            }
        }

        public float[]? Embed(string text, bool isQuery = false)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            EnsureInitialized();
            if (_session == null || _tokenizer == null)
                return null;

            try
            {
                var inputText = isQuery ? BgeQueryPrefix + text.Trim() : text.Trim();
                var (inputIds, attentionMask, tokenTypeIds) = _tokenizer.Encode(inputText, maxLength: 256);
                int seqLen = inputIds.Length;
                var dims = new[] { 1, seqLen };

                var inputs = new List<NamedOnnxValue>
                {
                    NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(inputIds, dims)),
                    NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(attentionMask, dims))
                };

                if (_hasTokenTypeIds)
                {
                    inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(tokenTypeIds, dims)));
                }

                using var results = _session.Run(inputs);
                var outputTensor = results.Count > 0 ? results[0].AsTensor<float>() : null;
                if (outputTensor == null)
                    return null;

                var vec = new float[EmbeddingDimension];
                double normSq = 0.0;

                if (outputTensor.Dimensions.Length == 3)
                {
                    int hidden = Math.Min(EmbeddingDimension, outputTensor.Dimensions[2]);
                    for (int i = 0; i < hidden; i++)
                    {
                        float v = outputTensor[0, 0, i];
                        vec[i] = v;
                        normSq += (double)v * v;
                    }
                }
                else if (outputTensor.Dimensions.Length == 2)
                {
                    int hidden = Math.Min(EmbeddingDimension, outputTensor.Dimensions[1]);
                    for (int i = 0; i < hidden; i++)
                    {
                        float v = outputTensor[0, i];
                        vec[i] = v;
                        normSq += (double)v * v;
                    }
                }
                else
                {
                    return null;
                }

                if (normSq <= 1e-12)
                    return null;

                float invNorm = (float)(1.0 / Math.Sqrt(normSq));
                for (int i = 0; i < EmbeddingDimension; i++)
                    vec[i] *= invNorm;

                return vec;
            }
            catch
            {
                return null;
            }
        }

        public static double CosineSimilarity(float[] a, float[] b)
        {
            if (a.Length != b.Length)
                return 0.0;

            double dot = 0.0;
            for (int i = 0; i < a.Length; i++)
                dot += (double)a[i] * b[i];
            return dot;
        }

        public static void SaveVectorIndex(string path, IReadOnlyDictionary<string, float[]> vectors)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            using var fs = File.Create(path);
            using var bw = new BinaryWriter(fs, Encoding.UTF8);

            bw.Write(Encoding.ASCII.GetBytes(VectorMagic));
            bw.Write(VectorFormatVersion);
            bw.Write(EmbeddingDimension);
            bw.Write(vectors.Count);

            foreach (var kv in vectors)
            {
                var keyBytes = Encoding.UTF8.GetBytes(kv.Key);
                bw.Write(keyBytes.Length);
                bw.Write(keyBytes);

                var vec = kv.Value;
                for (int i = 0; i < EmbeddingDimension; i++)
                    bw.Write(i < vec.Length ? vec[i] : 0f);
            }
        }

        public static Dictionary<string, float[]> LoadVectorIndex(string path)
        {
            var result = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return result;

            try
            {
                using var fs = File.OpenRead(path);
                using var br = new BinaryReader(fs, Encoding.UTF8);

                var magic = Encoding.ASCII.GetString(br.ReadBytes(4));
                if (!string.Equals(magic, VectorMagic, StringComparison.Ordinal))
                    return result;

                int version = br.ReadInt32();
                int dim = br.ReadInt32();
                int count = br.ReadInt32();
                if (version != VectorFormatVersion || dim <= 0 || dim > 4096 || count < 0)
                    return result;

                for (int i = 0; i < count; i++)
                {
                    int keyLen = br.ReadInt32();
                    if (keyLen <= 0 || keyLen > 65536)
                        break;

                    string key = Encoding.UTF8.GetString(br.ReadBytes(keyLen));
                    var vec = new float[dim];
                    for (int j = 0; j < dim; j++)
                        vec[j] = br.ReadSingle();

                    result[key] = vec;
                }
            }
            catch
            {
                result.Clear();
            }

            return result;
        }

        private void EnsureInitialized()
        {
            if (_initialized)
                return;

            lock (_initLock)
            {
                if (_initialized)
                    return;

                _initialized = true;
                try
                {
                    if (!File.Exists(_modelPath) || !File.Exists(_vocabPath))
                        return;

                    _tokenizer = new WordPieceTokenizer(_vocabPath);

                    var opts = new SessionOptions
                    {
                        GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                        IntraOpNumThreads = Math.Max(1, Math.Min(4, Environment.ProcessorCount))
                    };
                    _session = new InferenceSession(_modelPath, opts);
                    _hasTokenTypeIds = _session.InputMetadata.ContainsKey("token_type_ids");

                    foreach (var name in _session.OutputMetadata.Keys)
                    {
                        _outputName = name;
                        break;
                    }
                }
                catch
                {
                    _session?.Dispose();
                    _session = null;
                    _tokenizer = null;
                }
            }
        }

        public void Dispose()
        {
            _session?.Dispose();
            _session = null;
        }
    }
}
