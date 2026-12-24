using System.Text;
using Microsoft.AspNetCore.Http;
using TestProject.Models;
using TestProject.Options;
using TestProject.Services;

namespace TestProject.Tests {
    public class FileBrowserServiceTests : IDisposable {
        private readonly string _root;
        private readonly FileBrowserService _service;

        public FileBrowserServiceTests() {
            _root = Path.Combine(Path.GetTempPath(), "file-browser-service", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _service = new FileBrowserService(new FileBrowserOptions {
                RootPath = _root,
                MaxUploadBytes = 32,
                MaxSearchResults = 3,
                MaxPreviewBytes = 1024,
                MaxListEntries = 100
            }, _root);
        }

        [Fact]
        public void List_CountsFilesAndBytes_AndSortsFoldersFirst() {
            Write("b.txt", "bbbb");
            Write("a.txt", "aa");
            Directory.CreateDirectory(Path.Combine(_root, "folder"));

            var listing = _service.List(null, "name", "asc", includeHidden: false, CancellationToken.None);

            Assert.Equal(new[] { "folder", "a.txt", "b.txt" }, listing.Entries.Select(entry => entry.Name).ToArray());
            Assert.Equal(1, listing.Summary.Folders);
            Assert.Equal(2, listing.Summary.Files);
            Assert.Equal(6, listing.Summary.Bytes);
            Assert.Null(listing.Parent);
        }

        [Fact]
        public void List_HidesHiddenFilesUntilAsked() {
            var hidden = Write("secret.txt", "hide");
            File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);

            var normal = _service.List(null, "name", "asc", includeHidden: false, CancellationToken.None);
            var withHidden = _service.List(null, "name", "asc", includeHidden: true, CancellationToken.None);

            Assert.DoesNotContain(normal.Entries, entry => entry.Name == "secret.txt");
            Assert.Contains(withHidden.Entries, entry => entry.Name == "secret.txt" && entry.Hidden);
        }

        [Fact]
        public void Search_IsCaseInsensitive_Scoped_AndCapped() {
            Directory.CreateDirectory(Path.Combine(_root, "keep"));
            Directory.CreateDirectory(Path.Combine(_root, "skip"));
            Write("keep/hit-one.txt", "1");
            Write("keep/HIT-two.txt", "2");
            Write("keep/hit-three.txt", "3");
            Write("keep/hit-four.txt", "4");
            Write("skip/hit-nope.txt", "no");

            var listing = _service.Search("keep", "hit", "name", "asc", includeHidden: false, CancellationToken.None);

            Assert.Equal(3, listing.Entries.Count);
            Assert.True(listing.Summary.Truncated);
            Assert.All(listing.Entries, entry => Assert.StartsWith("keep/", entry.Path));
            Assert.Equal("hit", listing.Query);
        }

        [Fact]
        public void Search_Contents_FindsContainedText_AndIgnoresNameOnlyMatches() {
            Directory.CreateDirectory(Path.Combine(_root, "keep"));
            Directory.CreateDirectory(Path.Combine(_root, "skip"));
            Write("keep/alpha.txt", "The secret word is Lantern.");
            Write("keep/beta.txt", "nothing here");
            Write("keep/lantern-name.txt", "no match inside");
            Write("keep/notes.md", "another lantern sighting");
            Write("skip/other.txt", "lantern");
            File.WriteAllBytes(Path.Combine(_root, "keep", "photo.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01 });

            var contents = _service.Search("keep", "lantern", "name", "asc", includeHidden: false, CancellationToken.None, "content");
            var names = _service.Search("keep", "lantern", "name", "asc", includeHidden: false, CancellationToken.None);

            Assert.Equal(new[] { "alpha.txt", "notes.md" }, contents.Entries.Select(entry => entry.Name).ToArray());
            Assert.All(contents.Entries, entry => {
                Assert.Equal("content", entry.Match);
                Assert.Contains("lantern", entry.Snippet, StringComparison.OrdinalIgnoreCase);
            });
            Assert.Equal(new[] { "lantern-name.txt" }, names.Entries.Select(entry => entry.Name).ToArray());
        }

        [Fact]
        public void CreateRenameCopyMoveDelete_RoundTrip() {
            var created = _service.CreateFolder(null, "docs", allowExisting: false);
            Assert.Equal("docs", created.Path);
            Write("docs/note.txt", "hello");

            var renamed = _service.Rename("docs/note.txt", "letter.txt");
            Assert.True(renamed.Ok);
            Assert.Equal("docs/letter.txt", renamed.NewPath);

            var copied = _service.Copy(new[] { "docs/letter.txt" }, null, CancellationToken.None);
            Assert.True(copied[0].Ok);
            Assert.True(File.Exists(Path.Combine(_root, "letter.txt")));
            Assert.True(File.Exists(Path.Combine(_root, "docs", "letter.txt")));

            _service.CreateFolder(null, "archive", allowExisting: false);
            var moved = _service.Move(new[] { "letter.txt" }, "archive", CancellationToken.None);
            Assert.True(moved[0].Ok);
            Assert.False(File.Exists(Path.Combine(_root, "letter.txt")));
            Assert.Equal("hello", File.ReadAllText(Path.Combine(_root, "archive", "letter.txt")));

            var deleted = _service.Delete(new[] { "archive/letter.txt" }, CancellationToken.None);
            Assert.True(deleted[0].Ok);
            Assert.False(File.Exists(Path.Combine(_root, "archive", "letter.txt")));
        }

        [Fact]
        public void Move_RejectsFolderIntoItself() {
            Directory.CreateDirectory(Path.Combine(_root, "box", "inner"));
            var results = _service.Move(new[] { "box" }, "box/inner", CancellationToken.None);
            Assert.False(results[0].Ok);
            Assert.True(Directory.Exists(Path.Combine(_root, "box", "inner")));
        }

        [Fact]
        public void Delete_CannotRemoveHome() {
            var results = _service.Delete(new[] { "" }, CancellationToken.None);
            Assert.False(results[0].Ok);
            Assert.True(Directory.Exists(_root));
        }

        [Fact]
        public void Duplicate_AddsCopySuffix() {
            Write("readme.txt", "words");
            var results = _service.Duplicate(new[] { "readme.txt" }, CancellationToken.None);
            Assert.True(results[0].Ok);
            Assert.Equal("readme copy.txt", results[0].NewPath);
            Assert.Equal("words", File.ReadAllText(Path.Combine(_root, "readme copy.txt")));
        }

        [Fact]
        public void Rename_RejectsCollision() {
            Write("one.txt", "1");
            Write("two.txt", "2");
            var error = Assert.Throws<FileBrowserException>(() => _service.Rename("one.txt", "two.txt"));
            Assert.Equal(StatusCodes.Status409Conflict, error.StatusCode);
        }

        [Fact]
        public async Task Upload_WritesInsideHome_AndStripsTraversal() {
            await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("inside"));
            var results = await _service.SaveUploadsAsync(null, new[] {
                new UploadPayload(@"..\..\outside.txt", stream)
            }, CancellationToken.None);

            Assert.True(results[0].Ok);
            Assert.Equal("outside.txt", results[0].NewPath);
            Assert.True(File.Exists(Path.Combine(_root, "outside.txt")));
            Assert.False(File.Exists(Path.Combine(Directory.GetParent(_root)!.FullName, "outside.txt")));
        }

        [Fact]
        public async Task Upload_RejectsOversizedFile_WithoutLeavingTemp() {
            await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 64)));
            var results = await _service.SaveUploadsAsync(null, new[] {
                new UploadPayload("big.txt", stream)
            }, CancellationToken.None);

            Assert.False(results[0].Ok);
            Assert.False(File.Exists(Path.Combine(_root, "big.txt")));
            Assert.Empty(Directory.GetFiles(_root, ".upload-*"));
        }

        [Fact]
        public void Preview_TruncatesLongText() {
            File.WriteAllText(Path.Combine(_root, "long.txt"), new string('a', 5000));

            var preview = _service.Preview("long.txt");

            Assert.Equal("text", preview.Kind);
            Assert.True(preview.Truncated);
            Assert.InRange(preview.Content!.Length, 1, 1024);
        }

        [Fact]
        public void List_MissingFolder_IsNotFound() {
            var error = Assert.Throws<FileBrowserException>(() =>
                _service.List("missing", "name", "asc", false, CancellationToken.None));
            Assert.Equal(StatusCodes.Status404NotFound, error.StatusCode);
        }

        public void Dispose() {
            try {
                if (Directory.Exists(_root))
                    Directory.Delete(_root, recursive: true);
            }
            catch (IOException) { }
        }

        private string Write(string relative, string contents) {
            var full = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, contents);
            return full;
        }
    }
}
