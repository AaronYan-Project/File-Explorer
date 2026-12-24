using System.Diagnostics;
using Microsoft.Extensions.Options;
using TestProject.Models;
using TestProject.Options;

namespace TestProject.Services {
    public sealed class FileBrowserService {
        private readonly FileBrowserOptions _options;
        private readonly string _rootFull;
        private readonly ILogger<FileBrowserService>? _logger;

        public FileBrowserService(IOptions<FileBrowserOptions> options, IHostEnvironment environment, ILogger<FileBrowserService> logger)
            : this(options.Value, FileBrowserOptions.ResolveRoot(environment.ContentRootPath, options.Value.RootPath), logger) {
        }

        public FileBrowserService(FileBrowserOptions options, string rootFullPath, ILogger<FileBrowserService>? logger = null) {
            _options = options;
            _logger = logger;
            _rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFullPath));
            Directory.CreateDirectory(_rootFull);
        }

        public string RootFullPath => _rootFull;

        public string RootName => new DirectoryInfo(_rootFull).Name;

        public ListingDto List(string? relative, string? sort, string? order, bool includeHidden, CancellationToken cancellationToken) {
            var started = Stopwatch.StartNew();
            var directory = RequireDirectory(relative);
            var entries = new List<FileEntryDto>();
            var truncated = false;
            var cap = Cap(_options.MaxListEntries, 10_000);

            foreach (var info in Enumerate(directory.FullPath, includeHidden, recurse: false)) {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsUploadTemp(info.Name))
                    continue;
                if (entries.Count >= cap) {
                    truncated = true;
                    break;
                }
                entries.Add(ToDto(info));
            }

            SortEntries(entries, sort, order);
            return Finish(directory, entries, started, truncated, query: null);
        }

        public ListingDto Search(string? relative, string? query, string? sort, string? order, bool includeHidden, CancellationToken cancellationToken, string? mode = null) {
            query = query?.Trim() ?? "";
            if (query.Length == 0)
                return List(relative, sort, order, includeHidden, cancellationToken);
            if (query.Length > 200)
                throw new FileBrowserException("Search text is too long.", StatusCodes.Status400BadRequest);

            var content = string.Equals(mode, "content", StringComparison.OrdinalIgnoreCase);
            var started = Stopwatch.StartNew();
            var directory = RequireDirectory(relative);
            var entries = new List<FileEntryDto>();
            var truncated = false;
            var cap = Cap(_options.MaxSearchResults, 200);
            var scanned = 0;
            var scanCap = Cap(_options.MaxContentSearchFiles, 4_000);
            var maxBytes = Cap(_options.MaxContentSearchBytes, 1_048_576);

            foreach (var info in Enumerate(directory.FullPath, includeHidden, recurse: true)) {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsUploadTemp(info.Name))
                    continue;

                if (!content) {
                    if (!info.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                        continue;
                } else {
                    if (info is not FileInfo file || IsReparsePoint(file) || !FileTypes.IsText(file.Extension))
                        continue;
                    if (++scanned > scanCap) {
                        truncated = true;
                        break;
                    }

                    string? snippet;
                    try {
                        EnsureNoEscapingLink(file.FullName);
                        snippet = FileTypes.FindContains(file.FullName, query, maxBytes);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileBrowserException) {
                        continue;
                    }
                    if (snippet == null)
                        continue;
                    if (entries.Count >= cap) {
                        truncated = true;
                        break;
                    }
                    entries.Add(ToDto(file, "content", snippet));
                    continue;
                }

                if (entries.Count >= cap) {
                    truncated = true;
                    break;
                }
                entries.Add(ToDto(info, "name"));
            }

            SortEntries(entries, sort, order);
            return Finish(directory, entries, started, truncated, query);
        }

        public DownloadFile OpenDownload(string? relative, bool inline) {
            var file = RequireFile(relative);
            var extension = Path.GetExtension(file.FullPath);
            var allowInline = inline && FileTypes.AllowsInline(extension);
            return new DownloadFile(
                file.FullPath,
                Path.GetFileName(file.FullPath),
                FileTypes.ContentType(extension),
                allowInline);
        }

        public PreviewDto Preview(string? relative) {
            var file = RequireFile(relative);
            var info = new FileInfo(file.FullPath);
            var extension = info.Extension;
            var kind = FileTypes.IsImage(extension) ? "image"
                : FileTypes.IsPdf(extension) ? "pdf"
                : FileTypes.IsText(extension) ? "text"
                : "other";

            string? content = null;
            var truncated = false;
            if (kind == "text")
                (content, truncated) = FileTypes.ReadTextPreview(file.FullPath, _options.MaxPreviewBytes);

            return new PreviewDto {
                Kind = kind,
                Name = info.Name,
                Path = file.RelativePath,
                Size = info.Length,
                ModifiedUtc = info.LastWriteTimeUtc,
                ContentType = FileTypes.ContentType(extension),
                Content = content,
                Truncated = truncated
            };
        }

        public async Task<IReadOnlyList<MutationResultDto>> SaveUploadsAsync(
            string? directory,
            IReadOnlyList<UploadPayload> files,
            CancellationToken cancellationToken) {

            if (files.Count == 0)
                throw new FileBrowserException("Choose a file to upload.", StatusCodes.Status400BadRequest);
            if (files.Count > 100)
                throw new FileBrowserException("Upload at most 100 files at a time.", StatusCodes.Status400BadRequest);

            var dest = RequireDirectory(directory);
            var maxBytes = _options.MaxUploadBytes > 0 ? _options.MaxUploadBytes : 52_428_800;
            var results = new List<MutationResultDto>(files.Count);

            foreach (var file in files) {
                cancellationToken.ThrowIfCancellationRequested();
                results.Add(await SaveOneAsync(dest, file, maxBytes, cancellationToken));
            }

            return results;
        }

        public FileEntryDto CreateFolder(string? parent, string? name, bool allowExisting) {
            var directory = RequireDirectory(parent);
            var safeName = SafePath.RequireFileName(name);
            var full = Path.GetFullPath(Path.Combine(directory.FullPath, safeName));
            EnsureContained(full);

            if (Directory.Exists(full)) {
                if (allowExisting)
                    return ToDto(new DirectoryInfo(full));
                throw new FileBrowserException($"\"{safeName}\" already exists.", StatusCodes.Status409Conflict);
            }
            if (File.Exists(full))
                throw new FileBrowserException($"\"{safeName}\" already exists.", StatusCodes.Status409Conflict);

            var created = Directory.CreateDirectory(full);
            _logger?.LogInformation("Created folder {Path}", ToRelative(full));
            return ToDto(created);
        }

        public MutationResultDto Rename(string? path, string? newName) {
            var source = RequireExisting(path);
            if (source.IsRoot)
                throw new FileBrowserException("The home directory cannot be renamed.", StatusCodes.Status400BadRequest);

            var safeName = SafePath.RequireFileName(newName);
            var parent = Path.GetDirectoryName(source.FullPath) ?? _rootFull;
            var target = Path.GetFullPath(Path.Combine(parent, safeName));
            EnsureContained(target);

            if (PathsEqual(source.FullPath, target))
                return Ok(source.RelativePath, source.RelativePath);

            if (File.Exists(target) || Directory.Exists(target))
                throw new FileBrowserException($"\"{safeName}\" already exists.", StatusCodes.Status409Conflict);

            MoveItem(source.FullPath, target);
            return Ok(source.RelativePath, ToRelative(target));
        }

        public IReadOnlyList<MutationResultDto> Copy(IReadOnlyList<string>? from, string? toDir, CancellationToken cancellationToken) {
            return Transfer(from, toDir, move: false, cancellationToken);
        }

        public IReadOnlyList<MutationResultDto> Move(IReadOnlyList<string>? from, string? toDir, CancellationToken cancellationToken) {
            return Transfer(from, toDir, move: true, cancellationToken);
        }

        public IReadOnlyList<MutationResultDto> Delete(IReadOnlyList<string>? paths, CancellationToken cancellationToken) {
            var items = RequireItems(paths);
            var results = new List<MutationResultDto>(items.Count);
            foreach (var relative in items) {
                cancellationToken.ThrowIfCancellationRequested();
                results.Add(TryMutate(relative, () => {
                    var source = RequireExisting(relative);
                    if (source.IsRoot)
                        throw new FileBrowserException("The home directory cannot be deleted.", StatusCodes.Status400BadRequest);

                    if (Directory.Exists(source.FullPath))
                        Directory.Delete(source.FullPath, recursive: true);
                    else
                        File.Delete(source.FullPath);

                    return Ok(relative, null);
                }));
            }
            return results;
        }

        public IReadOnlyList<MutationResultDto> Duplicate(IReadOnlyList<string>? paths, CancellationToken cancellationToken) {
            var items = RequireItems(paths);
            var results = new List<MutationResultDto>(items.Count);
            foreach (var relative in items) {
                cancellationToken.ThrowIfCancellationRequested();
                results.Add(TryMutate(relative, () => {
                    var source = RequireExisting(relative);
                    if (source.IsRoot)
                        throw new FileBrowserException("The home directory cannot be duplicated.", StatusCodes.Status400BadRequest);

                    var parent = Path.GetDirectoryName(source.FullPath) ?? _rootFull;
                    var name = UniqueCopyName(parent, Path.GetFileName(source.FullPath));
                    var target = Path.GetFullPath(Path.Combine(parent, name));
                    EnsureContained(target);

                    if (Directory.Exists(source.FullPath))
                        CopyDirectory(source.FullPath, target);
                    else
                        File.Copy(source.FullPath, target);

                    return Ok(relative, ToRelative(target));
                }));
            }
            return results;
        }

        private async Task<MutationResultDto> SaveOneAsync(SafePath dest, UploadPayload file, long maxBytes, CancellationToken cancellationToken) {
            string? temp = null;
            var label = string.IsNullOrWhiteSpace(file.FileName) ? "upload" : Path.GetFileName(file.FileName);
            try {
                var name = SafePath.RequireFileName(Path.GetFileName(file.FileName));
                var target = Path.GetFullPath(Path.Combine(dest.FullPath, name));
                EnsureContained(target);
                if (File.Exists(target) || Directory.Exists(target))
                    throw new FileBrowserException($"\"{name}\" already exists.", StatusCodes.Status409Conflict);

                temp = Path.Combine(dest.FullPath, ".upload-" + Guid.NewGuid().ToString("N"));
                long total = 0;
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan)) {
                    var buffer = new byte[81920];
                    while (true) {
                        var read = await file.Content.ReadAsync(buffer, cancellationToken);
                        if (read == 0)
                            break;
                        total += read;
                        if (total > maxBytes)
                            throw new FileBrowserException($"\"{name}\" exceeds the upload limit of {maxBytes} bytes.", StatusCodes.Status413PayloadTooLarge);
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    }
                }

                File.Move(temp, target);
                temp = null;
                var relative = ToRelative(target);
                return Ok(relative, relative);
            }
            catch (FileBrowserException ex) {
                return Fail(label, ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return Fail(label, "The file could not be saved.");
            }
            finally {
                if (temp != null && File.Exists(temp)) {
                    try { File.Delete(temp); } catch (IOException) { }
                }
            }
        }

        private IReadOnlyList<MutationResultDto> Transfer(IReadOnlyList<string>? from, string? toDir, bool move, CancellationToken cancellationToken) {
            var items = RequireItems(from);
            var dest = RequireDirectory(toDir);
            var results = new List<MutationResultDto>(items.Count);

            foreach (var relative in items) {
                cancellationToken.ThrowIfCancellationRequested();
                results.Add(TryMutate(relative, () => TransferOne(relative, dest, move)));
            }

            return results;
        }

        private MutationResultDto TransferOne(string relative, SafePath dest, bool move) {
            var source = RequireExisting(relative);
            if (source.IsRoot)
                throw new FileBrowserException("The home directory cannot be moved or copied.", StatusCodes.Status400BadRequest);

            var isDirectory = Directory.Exists(source.FullPath);
            if (isDirectory && SafePath.IsUnderRoot(source.FullPath, dest.FullPath))
                throw new FileBrowserException("A folder cannot be placed inside itself.", StatusCodes.Status400BadRequest);

            var name = Path.GetFileName(source.FullPath);
            var target = Path.GetFullPath(Path.Combine(dest.FullPath, name));
            EnsureContained(target);

            if (PathsEqual(source.FullPath, target))
                throw new FileBrowserException($"\"{name}\" is already in that folder.", StatusCodes.Status409Conflict);
            if (File.Exists(target) || Directory.Exists(target))
                throw new FileBrowserException($"\"{name}\" already exists in the destination.", StatusCodes.Status409Conflict);

            var created = false;
            try {
                if (move) {
                    MoveItem(source.FullPath, target);
                }
                else if (isDirectory) {
                    created = true;
                    CopyDirectory(source.FullPath, target);
                }
                else {
                    created = true;
                    File.Copy(source.FullPath, target);
                }
            }
            catch {
                if (created)
                    DeleteQuiet(target);
                throw;
            }

            return Ok(relative, ToRelative(target));
        }

        private void CopyDirectory(string source, string dest) {
            EnsureContained(dest);
            Directory.CreateDirectory(dest);
            var info = new DirectoryInfo(source);
            if (IsReparsePoint(info))
                throw new FileBrowserException($"\"{info.Name}\" is a link and was not copied.", StatusCodes.Status400BadRequest);

            foreach (var file in info.EnumerateFiles()) {
                if (IsReparsePoint(file))
                    throw new FileBrowserException($"\"{file.Name}\" is a link and was not copied.", StatusCodes.Status400BadRequest);
                var target = Path.Combine(dest, file.Name);
                EnsureContained(target);
                file.CopyTo(target);
            }

            foreach (var child in info.EnumerateDirectories()) {
                if (IsReparsePoint(child))
                    throw new FileBrowserException($"\"{child.Name}\" is a link and was not copied.", StatusCodes.Status400BadRequest);
                CopyDirectory(child.FullName, Path.Combine(dest, child.Name));
            }
        }

        private static void MoveItem(string source, string target) {
            if (Directory.Exists(source))
                Directory.Move(source, target);
            else
                File.Move(source, target);
        }

        private static void DeleteQuiet(string fullPath) {
            try {
                if (Directory.Exists(fullPath))
                    Directory.Delete(fullPath, recursive: true);
                else if (File.Exists(fullPath))
                    File.Delete(fullPath);
            }
            catch (IOException) { }
        }

        private string UniqueCopyName(string directory, string fileName) {
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var extension = Path.GetExtension(fileName);
            for (var n = 1; n < 1000; n++) {
                var suffix = n == 1 ? " copy" : $" copy {n}";
                var candidate = SafePath.RequireFileName(stem + suffix + extension);
                var full = Path.Combine(directory, candidate);
                if (!File.Exists(full) && !Directory.Exists(full))
                    return candidate;
            }
            throw new FileBrowserException("Could not find a free name for the copy.", StatusCodes.Status409Conflict);
        }

        private SafePath RequireDirectory(string? relative) {
            var path = Parse(relative);
            if (File.Exists(path.FullPath))
                throw new FileBrowserException("That path is a file, not a folder.", StatusCodes.Status400BadRequest);
            if (!Directory.Exists(path.FullPath))
                throw new FileBrowserException("Folder not found.", StatusCodes.Status404NotFound);
            EnsureNoEscapingLink(path.FullPath);
            return path;
        }

        private SafePath RequireFile(string? relative) {
            var path = Parse(relative);
            if (Directory.Exists(path.FullPath) || !File.Exists(path.FullPath))
                throw new FileBrowserException("File not found.", StatusCodes.Status404NotFound);
            EnsureNoEscapingLink(path.FullPath);
            return path;
        }

        private SafePath RequireExisting(string? relative) {
            var path = Parse(relative);
            if (!File.Exists(path.FullPath) && !Directory.Exists(path.FullPath))
                throw new FileBrowserException("Item not found.", StatusCodes.Status404NotFound);
            EnsureNoEscapingLink(path.FullPath);
            return path;
        }

        private SafePath Parse(string? relative) {
            var path = SafePath.Resolve(_rootFull, relative);
            var walkFrom = File.Exists(path.FullPath) || Directory.Exists(path.FullPath)
                ? path.FullPath
                : Path.GetDirectoryName(path.FullPath);
            if (!string.IsNullOrEmpty(walkFrom))
                EnsureNoEscapingLink(walkFrom);
            return path;
        }

        private void EnsureContained(string fullPath) {
            if (!SafePath.IsUnderRoot(_rootFull, fullPath))
                throw new FileBrowserException("That path is outside the home directory.", StatusCodes.Status400BadRequest);
        }

        private void EnsureNoEscapingLink(string fullPath) {
            EnsureContained(fullPath);
            var current = Path.GetFullPath(fullPath);
            while (!string.IsNullOrEmpty(current) && SafePath.IsUnderRoot(_rootFull, current)) {
                FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (info.Exists && IsReparsePoint(info)) {
                    var target = info.ResolveLinkTarget(returnFinalTarget: true);
                    if (target != null && !SafePath.IsUnderRoot(_rootFull, target.FullName))
                        throw new FileBrowserException("A link points outside the home directory.", StatusCodes.Status400BadRequest);
                }

                if (PathsEqual(current, _rootFull))
                    break;

                var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(current));
                if (string.IsNullOrEmpty(parent) || PathsEqual(parent, current))
                    break;
                current = parent;
            }
        }

        private FileEntryDto ToDto(FileSystemInfo info, string? match = null, string? snippet = null) {
            var isDirectory = info is DirectoryInfo || info.Attributes.HasFlag(FileAttributes.Directory);
            return new FileEntryDto {
                Name = info.Name,
                Path = ToRelative(info.FullName),
                Kind = isDirectory ? "directory" : "file",
                Size = isDirectory ? null : ((FileInfo)info).Length,
                ModifiedUtc = info.LastWriteTimeUtc,
                Extension = isDirectory ? "" : info.Extension,
                Hidden = info.Attributes.HasFlag(FileAttributes.Hidden),
                Match = match,
                Snippet = snippet
            };
        }

        private string ToRelative(string fullPath) {
            var relative = Path.GetRelativePath(_rootFull, Path.GetFullPath(fullPath));
            if (relative == ".")
                return "";
            return relative.Replace('\\', '/');
        }

        private ListingDto Finish(SafePath directory, List<FileEntryDto> entries, Stopwatch started, bool truncated, string? query) {
            long bytes = 0;
            var files = 0;
            var folders = 0;
            foreach (var entry in entries) {
                if (entry.Kind == "directory")
                    folders++;
                else {
                    files++;
                    bytes += entry.Size ?? 0;
                }
            }

            started.Stop();
            _logger?.LogInformation(
                "Listed {Path} query {Query} ({Count} entries, {Elapsed} ms)",
                directory.RelativePath,
                query,
                entries.Count,
                started.ElapsedMilliseconds);

            return new ListingDto {
                Path = directory.RelativePath,
                Parent = directory.IsRoot ? null : ParentOf(directory.RelativePath),
                RootName = RootName,
                Query = query,
                Entries = entries,
                Summary = new ListingSummaryDto {
                    Folders = folders,
                    Files = files,
                    Bytes = bytes,
                    Truncated = truncated,
                    ElapsedMs = started.ElapsedMilliseconds
                }
            };
        }

        private IEnumerable<FileSystemInfo> Enumerate(string fullPath, bool includeHidden, bool recurse) {
            var options = new EnumerationOptions {
                RecurseSubdirectories = recurse,
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false,
                AttributesToSkip = includeHidden ? 0 : FileAttributes.Hidden | FileAttributes.System
            };
            return new DirectoryInfo(fullPath).EnumerateFileSystemInfos("*", options);
        }

        private static MutationResultDto TryMutate(string path, Func<MutationResultDto> action) {
            try {
                return action();
            }
            catch (FileBrowserException ex) {
                return Fail(path, ex.Message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return Fail(path, "The item could not be changed. It may be in use or protected.");
            }
        }

        private static List<string> RequireItems(IReadOnlyList<string>? paths) {
            if (paths == null || paths.Count == 0)
                throw new FileBrowserException("Choose at least one item.", StatusCodes.Status400BadRequest);
            if (paths.Count > 500)
                throw new FileBrowserException("Too many items in one request.", StatusCodes.Status400BadRequest);
            return paths.ToList();
        }

        internal static void SortEntries(List<FileEntryDto> entries, string? sort, string? order) {
            var key = (sort ?? "name").ToLowerInvariant();
            if (key is not ("name" or "size" or "modified" or "type"))
                key = "name";
            var descending = string.Equals(order, "desc", StringComparison.OrdinalIgnoreCase);

            entries.Sort((a, b) => {
                var rank = Rank(a).CompareTo(Rank(b));
                if (rank != 0)
                    return rank;

                var compared = key switch {
                    "size" => Nullable.Compare(a.Size, b.Size),
                    "modified" => a.ModifiedUtc.CompareTo(b.ModifiedUtc),
                    "type" => string.Compare(a.Extension, b.Extension, StringComparison.OrdinalIgnoreCase),
                    _ => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
                };
                if (compared == 0)
                    compared = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return descending ? -compared : compared;
            });
        }

        private static int Rank(FileEntryDto entry) => entry.Kind == "directory" ? 0 : 1;

        private static string ParentOf(string relative) {
            var slash = relative.LastIndexOf('/');
            return slash < 0 ? "" : relative[..slash];
        }

        private static bool IsUploadTemp(string name) =>
            name.StartsWith(".upload-", StringComparison.OrdinalIgnoreCase);

        private static bool IsReparsePoint(FileSystemInfo info) =>
            info.Attributes.HasFlag(FileAttributes.ReparsePoint);

        private static bool PathsEqual(string left, string right) =>
            string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), SafePath.Comparison);

        private static int Cap(int configured, int fallback) => configured > 0 ? configured : fallback;

        private static MutationResultDto Ok(string path, string? newPath) =>
            new() { Path = path, Ok = true, NewPath = newPath };

        private static MutationResultDto Fail(string path, string error) =>
            new() { Path = path, Ok = false, Error = error };
    }
}
