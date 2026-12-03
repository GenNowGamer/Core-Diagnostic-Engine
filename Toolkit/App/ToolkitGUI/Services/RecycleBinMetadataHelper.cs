using System;
using System.IO;
using System.Text;

namespace ToolkitGUI.Services
{
    public sealed record RecycleBinMetadata(
        string OriginalPath,
        string OriginalName,
        string OriginalDirectory,
        long OriginalSize,
        DateTime? DeletedUtc);

    public static class RecycleBinMetadataHelper
    {
        public static bool IsRecycleBinUserFolder(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return false;

            var normalized = path.Replace('/', '\\');
            return normalized.Contains(@"\$RECYCLE.BIN\", StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryParseIndexFile(string indexFilePath, out RecycleBinMetadata? metadata)
        {
            metadata = null;
            if (string.IsNullOrWhiteSpace(indexFilePath) || !File.Exists(indexFilePath))
                return false;

            try
            {
                using var fs = new FileStream(indexFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                int len = (int)Math.Min(fs.Length, 4096);
                if (len < 26)
                    return false;

                var bytes = new byte[len];
                int read = fs.Read(bytes, 0, len);
                if (read < 26)
                    return false;

                if (read < len)
                    Array.Resize(ref bytes, read);

                return TryParseIndexBytes(bytes, out metadata);
            }
            catch
            {
                return false;
            }
        }

        public static bool TryParseIndexBytes(byte[] bytes, out RecycleBinMetadata? metadata)
        {
            metadata = null;
            if (bytes == null || bytes.Length < 26)
                return false;

            long version = BitConverter.ToInt64(bytes, 0);
            long origSize = BitConverter.ToInt64(bytes, 8);
            long fileTime = BitConverter.ToInt64(bytes, 16);

            DateTime? deletedUtc = null;
            try
            {
                if (fileTime > 0)
                    deletedUtc = DateTime.FromFileTimeUtc(fileTime);
            }
            catch
            {
                // Ignore invalid FILETIME values.
            }

            string origPath;
            if (version == 2 && bytes.Length >= 28)
            {
                int charCount = BitConverter.ToInt32(bytes, 24);
                if (charCount <= 0)
                    return false;

                int byteLen = Math.Min(charCount * 2, bytes.Length - 28);
                if (byteLen <= 0)
                    return false;

                origPath = Encoding.Unicode.GetString(bytes, 28, byteLen).TrimEnd('\0').Trim();
            }
            else if (version == 1)
            {
                var raw = Encoding.Unicode.GetString(bytes, 24, bytes.Length - 24);
                int nullIdx = raw.IndexOf('\0');
                origPath = (nullIdx >= 0 ? raw.Substring(0, nullIdx) : raw).Trim();
            }
            else
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(origPath))
                return false;

            string origName = Path.GetFileName(origPath.TrimEnd('\\'));
            if (string.IsNullOrWhiteSpace(origName))
                origName = origPath;

            string origDir = Path.GetDirectoryName(origPath.TrimEnd('\\')) ?? string.Empty;

            metadata = new RecycleBinMetadata(origPath, origName, origDir, origSize, deletedUtc);
            return true;
        }
    }
}
