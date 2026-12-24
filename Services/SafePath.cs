namespace TestProject.Services {
    /// <summary>
    /// A path that has been checked to live inside the configured home directory.
    /// File operations take this type so a traversal check cannot be skipped.
    /// </summary>
    public sealed class SafePath {
        private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase) {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private SafePath(string fullPath, string relativePath) {
            FullPath = fullPath;
            RelativePath = relativePath;
        }

        public string FullPath { get; }

        /// <summary>Path relative to the home directory, using '/' separators. Empty at the root.</summary>
        public string RelativePath { get; }

        public bool IsRoot => RelativePath.Length == 0;

        public static StringComparison Comparison =>
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        public static SafePath Resolve(string rootFull, string? relative) {
            if (string.IsNullOrWhiteSpace(rootFull))
                throw new FileBrowserException("The home directory is not configured.", StatusCodes.Status500InternalServerError);

            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFull));
            var segments = SplitRelative(relative);
            var combined = root;
            foreach (var segment in segments)
                combined = Path.Combine(combined, segment);

            combined = Path.GetFullPath(combined);
            if (!IsUnderRoot(root, combined))
                throw new FileBrowserException("That path is outside the home directory.", StatusCodes.Status400BadRequest);

            return new SafePath(combined, string.Join('/', segments));
        }

        /// <summary>
        /// True when <paramref name="candidate"/> is the root or a path inside it.
        /// The root is compared with a trailing separator so "...\data" does not accept "...\data-other".
        /// </summary>
        public static bool IsUnderRoot(string rootFull, string candidate) {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFull));
            var full = Path.GetFullPath(candidate);
            if (string.Equals(full, root, Comparison))
                return true;

            var prefix = root + Path.DirectorySeparatorChar;
            return full.StartsWith(prefix, Comparison);
        }

        public static string RequireFileName(string? name) {
            if (string.IsNullOrWhiteSpace(name))
                throw new FileBrowserException("A name is required.", StatusCodes.Status400BadRequest);

            name = name.Trim();
            if (name is "." or "..")
                throw new FileBrowserException("A name cannot be '.' or '..'.", StatusCodes.Status400BadRequest);
            if (name.Contains('/') || name.Contains('\\') || name.Contains('\0'))
                throw new FileBrowserException("A name cannot include a path separator.", StatusCodes.Status400BadRequest);
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new FileBrowserException("That name contains characters this system does not allow.", StatusCodes.Status400BadRequest);
            if (name.EndsWith('.') || name.EndsWith(' '))
                throw new FileBrowserException("A name cannot end with a dot or a space.", StatusCodes.Status400BadRequest);
            if (name.StartsWith(".upload-", StringComparison.OrdinalIgnoreCase))
                throw new FileBrowserException("That name is reserved.", StatusCodes.Status400BadRequest);

            var stem = Path.GetFileNameWithoutExtension(name);
            if (ReservedNames.Contains(name) || ReservedNames.Contains(stem))
                throw new FileBrowserException("That name is reserved by the operating system.", StatusCodes.Status400BadRequest);

            return name;
        }

        private static string[] SplitRelative(string? relative) {
            relative ??= "";
            relative = relative.Replace('\\', '/').Trim();
            if (relative.Contains('\0'))
                throw new FileBrowserException("That path is not valid.", StatusCodes.Status400BadRequest);
            if (relative.StartsWith('/'))
                throw new FileBrowserException("Path must be relative to the home directory.", StatusCodes.Status400BadRequest);

            if (relative.Length == 0)
                return Array.Empty<string>();

            var segments = relative.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var segment in segments)
                RequireFileName(segment);

            return segments;
        }
    }
}
