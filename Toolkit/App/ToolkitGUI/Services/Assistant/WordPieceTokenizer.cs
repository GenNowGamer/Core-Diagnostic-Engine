using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ToolkitGUI.Services.Assistant
{
    /// <summary>
    /// Minimal WordPiece tokenizer compatible with BERT / BGE vocab.txt files.
    /// </summary>
    public sealed class WordPieceTokenizer
    {
        private readonly Dictionary<string, int> _vocab;
        private readonly int _clsId;
        private readonly int _sepId;
        private readonly int _unkId;

        public WordPieceTokenizer(string vocabPath)
        {
            if (string.IsNullOrWhiteSpace(vocabPath) || !File.Exists(vocabPath))
                throw new FileNotFoundException("Vocabulary file not found.", vocabPath);

            _vocab = new Dictionary<string, int>(StringComparer.Ordinal);
            int idx = 0;
            foreach (var rawLine in File.ReadLines(vocabPath, Encoding.UTF8))
            {
                var token = rawLine.TrimEnd('\r', '\n');
                if (!_vocab.ContainsKey(token))
                    _vocab[token] = idx;
                idx++;
            }

            _clsId = _vocab.TryGetValue("[CLS]", out var cls) ? cls : 101;
            _sepId = _vocab.TryGetValue("[SEP]", out var sep) ? sep : 102;
            _unkId = _vocab.TryGetValue("[UNK]", out var unk) ? unk : 100;
        }

        public (long[] InputIds, long[] AttentionMask, long[] TokenTypeIds) Encode(string text, int maxLength = 256)
        {
            var tokenIds = new List<int>(Math.Min(maxLength, 128)) { _clsId };

            if (!string.IsNullOrWhiteSpace(text))
            {
                foreach (var basicToken in BasicTokenize(text))
                {
                    if (tokenIds.Count >= maxLength - 1)
                        break;

                    foreach (var subId in WordPieceTokenize(basicToken))
                    {
                        if (tokenIds.Count >= maxLength - 1)
                            break;
                        tokenIds.Add(subId);
                    }
                }
            }

            tokenIds.Add(_sepId);

            int len = tokenIds.Count;
            var inputIds = new long[len];
            var attentionMask = new long[len];
            var tokenTypeIds = new long[len];

            for (int i = 0; i < len; i++)
            {
                inputIds[i] = tokenIds[i];
                attentionMask[i] = 1L;
                tokenTypeIds[i] = 0L;
            }

            return (inputIds, attentionMask, tokenTypeIds);
        }

        private static IEnumerable<string> BasicTokenize(string text)
        {
            var sb = new StringBuilder();
            foreach (char raw in text)
            {
                char c = char.ToLowerInvariant(raw);
                if (char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0)
                    {
                        yield return sb.ToString();
                        sb.Clear();
                    }
                }
                else if (IsPunctuation(c))
                {
                    if (sb.Length > 0)
                    {
                        yield return sb.ToString();
                        sb.Clear();
                    }
                    yield return c.ToString();
                }
                else
                {
                    sb.Append(c);
                }
            }

            if (sb.Length > 0)
                yield return sb.ToString();
        }

        private static bool IsPunctuation(char c)
        {
            int code = c;
            if ((code >= 33 && code <= 47)
                || (code >= 58 && code <= 64)
                || (code >= 91 && code <= 96)
                || (code >= 123 && code <= 126))
                return true;

            return char.IsPunctuation(c) || char.IsSymbol(c);
        }

        private IEnumerable<int> WordPieceTokenize(string word)
        {
            if (word.Length > 100)
            {
                yield return _unkId;
                yield break;
            }

            var subTokens = new List<int>();
            int start = 0;
            bool bad = false;

            while (start < word.Length)
            {
                int end = word.Length;
                int matchedId = -1;

                while (start < end)
                {
                    string substr = word.Substring(start, end - start);
                    if (start > 0)
                        substr = "##" + substr;

                    if (_vocab.TryGetValue(substr, out var id))
                    {
                        matchedId = id;
                        break;
                    }
                    end--;
                }

                if (matchedId < 0)
                {
                    bad = true;
                    break;
                }

                subTokens.Add(matchedId);
                start = end;
            }

            if (bad)
            {
                yield return _unkId;
            }
            else
            {
                foreach (var id in subTokens)
                    yield return id;
            }
        }
    }
}
