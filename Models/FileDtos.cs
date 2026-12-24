namespace TestProject.Models {
    public sealed class FileEntryDto {
        public string Name { get; init; } = "";
        public string Path { get; init; } = "";
        public string Kind { get; init; } = "file";
        public long? Size { get; init; }
        public DateTime ModifiedUtc { get; init; }
        public string Extension { get; init; } = "";
        public bool Hidden { get; init; }
        public string? Match { get; init; }
        public string? Snippet { get; init; }
    }

    public sealed class ListingSummaryDto {
        public int Folders { get; init; }
        public int Files { get; init; }
        public long Bytes { get; init; }
        public bool Truncated { get; init; }
        public long ElapsedMs { get; init; }
    }

    public sealed class ListingDto {
        public string Path { get; init; } = "";
        public string? Parent { get; init; }
        public string RootName { get; init; } = "";
        public string? Query { get; init; }
        public IReadOnlyList<FileEntryDto> Entries { get; init; } = Array.Empty<FileEntryDto>();
        public ListingSummaryDto Summary { get; init; } = new();
    }

    public sealed class PreviewDto {
        public string Kind { get; init; } = "other";
        public string Name { get; init; } = "";
        public string Path { get; init; } = "";
        public long Size { get; init; }
        public DateTime ModifiedUtc { get; init; }
        public string ContentType { get; init; } = "application/octet-stream";
        public string? Content { get; init; }
        public bool Truncated { get; init; }
    }

    public sealed class MutationResultDto {
        public required string Path { get; init; }
        public bool Ok { get; init; }
        public string? Error { get; init; }
        public string? NewPath { get; init; }
    }

    public sealed class TransferRequest {
        public List<string> From { get; set; } = new();
        public string? ToDir { get; set; }
    }

    public sealed class DeleteRequest {
        public List<string> Paths { get; set; } = new();
    }

    public sealed class DuplicateRequest {
        public List<string> Paths { get; set; } = new();
    }

    public sealed class RenameRequest {
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public sealed class CreateFolderRequest {
        public string? Path { get; set; }
        public string Name { get; set; } = "";
        public bool AllowExisting { get; set; }
    }

    public sealed record DownloadFile(string FullPath, string DownloadName, string ContentType, bool Inline);

    public sealed record UploadPayload(string FileName, Stream Content);

    public sealed record ErrorResponse(string Error);
}
