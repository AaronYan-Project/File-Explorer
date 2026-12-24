using System.Text;

namespace TestProject.Services {
    public static class FileTypes {
        private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) {
            ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg"
        };

        private static readonly HashSet<string> Text = new(StringComparer.OrdinalIgnoreCase) {
            ".txt", ".md", ".json", ".csv", ".js", ".mjs", ".css", ".html", ".htm",
            ".xml", ".cs", ".log", ".yml", ".yaml", ".ts", ".svg"
        };

        private static readonly HashSet<string> Inline = new(StringComparer.OrdinalIgnoreCase) {
            ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg", ".pdf"
        };

        private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase) {
            [".txt"] = "text/plain; charset=utf-8",
            [".md"] = "text/plain; charset=utf-8",
            [".log"] = "text/plain; charset=utf-8",
            [".csv"] = "text/csv; charset=utf-8",
            [".json"] = "application/json; charset=utf-8",
            [".js"] = "text/plain; charset=utf-8",
            [".mjs"] = "text/plain; charset=utf-8",
            [".css"] = "text/plain; charset=utf-8",
            [".html"] = "text/plain; charset=utf-8",
            [".htm"] = "text/plain; charset=utf-8",
            [".xml"] = "text/plain; charset=utf-8",
            [".cs"] = "text/plain; charset=utf-8",
            [".yml"] = "text/plain; charset=utf-8",
            [".yaml"] = "text/plain; charset=utf-8",
            [".ts"] = "text/plain; charset=utf-8",
            [".svg"] = "image/svg+xml",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".bmp"] = "image/bmp",
            [".pdf"] = "application/pdf"
        };

        public static bool IsImage(string extension) => Images.Contains(extension);

        public static bool IsText(string extension) => Text.Contains(extension);

        public static bool IsPdf(string extension) => extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase);

        public static bool AllowsInline(string extension) => Inline.Contains(extension);

        public static string ContentType(string extension) {
            return ContentTypes.TryGetValue(extension, out var type)
                ? type
                : "application/octet-stream";
        }

        /// <summary>
        /// Case-insensitive contains search. Returns a short snippet around the first match,
        /// or null when the file is binary, too large to finish, or does not contain the text.
        /// </summary>
        public static string? FindContains(string fullPath, string query, int maxBytes) {
            maxBytes = Math.Clamp(maxBytes, 1024, 8_000_000);
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length == 0 || stream.Length > maxBytes)
                return null;

            var bytes = new byte[stream.Length];
            var read = stream.Read(bytes, 0, bytes.Length);
            var encoding = DetectEncoding(bytes);
            if (encoding == Encoding.UTF8 && LooksBinary(bytes, read))
                return null;

            var text = encoding.GetString(bytes, 0, read);
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text[1..];

            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } line) {
                var index = line.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                    continue;
                return Snippet(line, index, query.Length);
            }

            return null;
        }

        public static (string Content, bool Truncated) ReadTextPreview(string fullPath, int maxBytes) {
            maxBytes = Math.Clamp(maxBytes, 1024, 2_000_000);
            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var toRead = (int)Math.Min(maxBytes, stream.Length);
            var bytes = new byte[toRead];
            var read = stream.Read(bytes, 0, toRead);
            var truncated = stream.Length > read;
            var encoding = DetectEncoding(bytes) ?? Encoding.UTF8;
            var decoder = encoding.GetDecoder();
            var chars = new char[encoding.GetMaxCharCount(read)];
            var count = decoder.GetChars(bytes, 0, read, chars, 0, flush: false);
            var content = new string(chars, 0, count);
            if (content.Length > 0 && content[0] == '\uFEFF')
                content = content[1..];

            return (content, truncated);
        }

        private static bool LooksBinary(byte[] bytes, int length) {
            var check = Math.Min(length, 8192);
            for (var i = 0; i < check; i++) {
                if (bytes[i] == 0)
                    return true;
            }
            return false;
        }

        private static string Snippet(string line, int index, int length) {
            var start = Math.Max(0, index - 36);
            var end = Math.Min(line.Length, index + length + 72);
            var snippet = line[start..end].Trim();
            if (start > 0)
                snippet = "…" + snippet;
            if (end < line.Length)
                snippet += "…";
            return snippet;
        }

        private static Encoding DetectEncoding(byte[] bytes) {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8;
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode;
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode;
            return Encoding.UTF8;
        }
    }
}
