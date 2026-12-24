namespace TestProject.Options {
    public class FileBrowserOptions {
        public const string SectionName = "FileBrowser";

        /// <summary>
        /// Home directory for the browser. Relative paths are resolved from the content root.
        /// The process keeps this root for its lifetime.
        /// </summary>
        public string RootPath { get; set; } = "sample-root";

        public long MaxUploadBytes { get; set; } = 52_428_800;

        public int MaxSearchResults { get; set; } = 200;

        public int MaxListEntries { get; set; } = 10_000;

        public int MaxPreviewBytes { get; set; } = 262_144;

        public int MaxContentSearchBytes { get; set; } = 1_048_576;

        public int MaxContentSearchFiles { get; set; } = 4_000;

        public static string ResolveRoot(string contentRoot, string? configured) {
            if (string.IsNullOrWhiteSpace(configured))
                configured = "sample-root";

            return Path.IsPathRooted(configured)
                ? Path.GetFullPath(configured)
                : Path.GetFullPath(Path.Combine(contentRoot, configured));
        }
    }
}
