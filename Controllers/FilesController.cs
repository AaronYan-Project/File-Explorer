using System.Net.Http.Headers;
using Microsoft.AspNetCore.Mvc;
using TestProject.Models;
using TestProject.Services;

namespace TestProject.Controllers {
    [ApiController]
    [Route("api/files")]
    public class FilesController : ControllerBase {
        private readonly FileBrowserService _files;

        public FilesController(FileBrowserService files) {
            _files = files;
        }

        [HttpGet]
        public ActionResult<ListingDto> Browse(
            [FromQuery] string? path,
            [FromQuery] string? sort,
            [FromQuery] string? order,
            [FromQuery] bool hidden = false,
            CancellationToken cancellationToken = default) {
            return _files.List(path, sort, order, hidden, cancellationToken);
        }

        [HttpGet("search")]
        public ActionResult<ListingDto> Search(
            [FromQuery] string? path,
            [FromQuery] string? q,
            [FromQuery] string? sort,
            [FromQuery] string? order,
            [FromQuery] bool hidden = false,
            [FromQuery] string? mode = null,
            CancellationToken cancellationToken = default) {
            return _files.Search(path, q, sort, order, hidden, cancellationToken, mode);
        }

        [HttpGet("download")]
        public IActionResult Download([FromQuery] string? path, [FromQuery] bool inline = false) {
            var file = _files.OpenDownload(path, inline);
            var stream = new FileStream(
                file.FullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var disposition = new ContentDispositionHeaderValue(file.Inline ? "inline" : "attachment") {
                FileNameStar = file.DownloadName
            };
            Response.Headers.ContentDisposition = disposition.ToString();
            if (file.ContentType.Contains("svg", StringComparison.OrdinalIgnoreCase))
                Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";

            return File(stream, file.ContentType, enableRangeProcessing: true);
        }

        [HttpGet("preview")]
        public ActionResult<PreviewDto> Preview([FromQuery] string? path) {
            return _files.Preview(path);
        }

        [HttpPost("upload")]
        public async Task<ActionResult<IReadOnlyList<MutationResultDto>>> Upload(
            [FromQuery] string? path,
            [FromForm] List<IFormFile> files,
            CancellationToken cancellationToken) {
            var payloads = new List<UploadPayload>(files.Count);
            foreach (var file in files)
                payloads.Add(new UploadPayload(file.FileName, file.OpenReadStream()));

            try {
                var results = await _files.SaveUploadsAsync(path, payloads, cancellationToken);
                return Ok(results);
            }
            finally {
                foreach (var payload in payloads)
                    payload.Content.Dispose();
            }
        }

        [HttpPost("folder")]
        public ActionResult<FileEntryDto> CreateFolder([FromBody] CreateFolderRequest request) {
            return _files.CreateFolder(request.Path, request.Name, request.AllowExisting);
        }

        [HttpPost("rename")]
        public ActionResult<MutationResultDto> Rename([FromBody] RenameRequest request) {
            return _files.Rename(request.Path, request.Name);
        }

        [HttpPost("copy")]
        public ActionResult<IReadOnlyList<MutationResultDto>> Copy([FromBody] TransferRequest request, CancellationToken cancellationToken) {
            return Ok(_files.Copy(request.From, request.ToDir, cancellationToken));
        }

        [HttpPost("move")]
        public ActionResult<IReadOnlyList<MutationResultDto>> Move([FromBody] TransferRequest request, CancellationToken cancellationToken) {
            return Ok(_files.Move(request.From, request.ToDir, cancellationToken));
        }

        [HttpPost("delete")]
        public ActionResult<IReadOnlyList<MutationResultDto>> Delete([FromBody] DeleteRequest request, CancellationToken cancellationToken) {
            return Ok(_files.Delete(request.Paths, cancellationToken));
        }

        [HttpPost("duplicate")]
        public ActionResult<IReadOnlyList<MutationResultDto>> Duplicate([FromBody] DuplicateRequest request, CancellationToken cancellationToken) {
            return Ok(_files.Duplicate(request.Paths, cancellationToken));
        }
    }
}
