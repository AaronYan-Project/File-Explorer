using Microsoft.AspNetCore.Http;
using TestProject.Services;

namespace TestProject.Tests {
    public class SafePathTests : IDisposable {
        private readonly string _temp = Path.Combine(Path.GetTempPath(), "file-browser-paths", Guid.NewGuid().ToString("N"));

        public SafePathTests() {
            Directory.CreateDirectory(Path.Combine(_temp, "data", "reports"));
            Directory.CreateDirectory(Path.Combine(_temp, "data-other"));
        }

        [Fact]
        public void Resolve_AcceptsNestedRelativePath() {
            var root = Path.Combine(_temp, "data");
            var path = SafePath.Resolve(root, "reports");
            Assert.Equal("reports", path.RelativePath);
            Assert.EndsWith($"{Path.DirectorySeparatorChar}reports", path.FullPath, SafePath.Comparison);
        }

        [Fact]
        public void Resolve_AcceptsMixedSlashes() {
            var root = Path.Combine(_temp, "data");
            var path = SafePath.Resolve(root, @"reports\2024");
            Assert.Equal("reports/2024", path.RelativePath);
        }

        [Fact]
        public void Resolve_EmptyPathIsRoot() {
            var root = Path.Combine(_temp, "data");
            var path = SafePath.Resolve(root, "  ");
            Assert.True(path.IsRoot);
            Assert.Equal("", path.RelativePath);
        }

        [Theory]
        [InlineData("..")]
        [InlineData("reports/../../data-other")]
        [InlineData("/etc/passwd")]
        [InlineData("reports/../..")]
        public void Resolve_RejectsEscape(string relative) {
            var root = Path.Combine(_temp, "data");
            var error = Assert.Throws<FileBrowserException>(() => SafePath.Resolve(root, relative));
            Assert.Equal(StatusCodes.Status400BadRequest, error.StatusCode);
        }

        [Fact]
        public void IsUnderRoot_DoesNotMatchSiblingPrefix() {
            var root = Path.Combine(_temp, "data");
            var sibling = Path.Combine(_temp, "data-other", "secret.txt");
            Assert.False(SafePath.IsUnderRoot(root, sibling));
            Assert.True(SafePath.IsUnderRoot(root, Path.Combine(root, "reports")));
            Assert.True(SafePath.IsUnderRoot(root, root));
        }

        [Theory]
        [InlineData("CON")]
        [InlineData("nul.txt")]
        [InlineData("com1.log")]
        [InlineData("..")]
        [InlineData("a/b")]
        [InlineData("trailing.")]
        [InlineData(".upload-temp")]
        public void RequireFileName_RejectsUnsafeNames(string name) {
            Assert.Throws<FileBrowserException>(() => SafePath.RequireFileName(name));
        }

        [Fact]
        public void RequireFileName_KeepsOrdinaryNames() {
            Assert.Equal("Q1 Report.txt", SafePath.RequireFileName("  Q1 Report.txt  "));
        }

        public void Dispose() {
            if (Directory.Exists(_temp))
                Directory.Delete(_temp, recursive: true);
        }
    }
}
