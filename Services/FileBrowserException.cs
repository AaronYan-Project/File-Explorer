namespace TestProject.Services {
    public sealed class FileBrowserException : Exception {
        public FileBrowserException(string message, int statusCode) : base(message) {
            StatusCode = statusCode;
        }

        public int StatusCode { get; }
    }
}
