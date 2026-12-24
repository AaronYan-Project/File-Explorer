# File Browser

A file browser for a single home folder. The browser is a vanilla JavaScript page. The ASP.NET Core server is the only part that reads or writes files, and it answers with JSON.

## Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Run

From the project folder:

```powershell
dotnet run --project TestProject.csproj
```

Then open [http://localhost:5120](http://localhost:5120).

Visual Studio can also start the `TestProject` profile. That profile listens on `http://localhost:5120` and `https://localhost:7146`.

If a browser warns about the localhost certificate, you can continue on the HTTP address.

## Use the app

- Double-click a folder to open it, or select it and press Enter.
- Click a file to preview it. Text, images, and PDFs can be previewed. Other files can be downloaded.
- The address bar stores the current folder, search, sort, and preview. Refreshing or sharing the link restores that view. Back and Forward work.
- **Names** search matches file and folder names under the current folder.
- **Contents** search looks inside text files and shows a snippet of the matching line. The match ignores case.
- Upload with the Upload button, or drop files or a folder onto the list.
- Use the toolbar to create a folder, rename, duplicate, copy, move, or delete.
- **Copy link** copies the current address.
- **Hidden** shows hidden files.

Keyboard shortcuts, when the file list is focused:

| Key | Action |
| --- | --- |
| Up / Down | Move the selection |
| Shift + Up / Down | Extend the selection |
| Enter | Open the selected folder or file |
| Space | Toggle selection |
| Backspace or Alt+Up | Go to the parent folder |
| Delete | Delete the selection |
| F2 | Rename |
| F5 | Refresh |
| Ctrl+A | Select all |
| / | Focus search |

## Configuration

Settings live in `appsettings.json` under `FileBrowser`.

| Setting | Default | Meaning |
| --- | --- | --- |
| `RootPath` | `sample-root` | Home folder. A relative path is resolved from the project folder. |
| `MaxUploadBytes` | `52428800` | Largest upload, 50 MB. |
| `MaxSearchResults` | `200` | Maximum search matches returned. |
| `MaxListEntries` | `10000` | Maximum items returned for one folder. |
| `MaxPreviewBytes` | `262144` | How much of a text file the preview reads. |
| `MaxContentSearchBytes` | `1048576` | Largest text file that content search will open. |
| `MaxContentSearchFiles` | `4000` | Maximum text files content search will scan. |

To browse a different folder, set `RootPath` to that folder and restart the app. The server keeps that root for its lifetime.

`sample-root` is the included home folder. Files you upload or change in the app are written there.

## How it is built

The client and server are separate.

**Server** (`Program.cs`, `Controllers`, `Services`, `Filters`, `Models`, `Options`)

- Serves the page from `wwwroot`.
- Exposes `/api/files`.
- Checks every path so it stays inside the home folder.
- Lists folders, searches, previews, downloads, uploads, and changes files.

**Client** (`wwwroot`)

- Draws the page.
- Keeps the current view in the URL.
- Calls the JSON API.
- Does not read the disk itself.

Request flow:

1. The page reads `path`, `q`, `in`, `sort`, `order`, `hidden`, and `preview` from the URL.
2. It calls `/api/files` or `/api/files/search`.
3. The server resolves the path, does the file work, and returns JSON.
4. The page renders the list. Only the visible rows are created in the page.

## API

All routes are under `/api/files`. Paths are relative to the home folder. An empty path is the home folder.

| Method | Route | Purpose |
| --- | --- | --- |
| GET | `/api/files?path=` | List one folder |
| GET | `/api/files/search?path=&q=&mode=` | Search names, or contents when `mode=content` |
| GET | `/api/files/preview?path=` | Preview metadata and text |
| GET | `/api/files/download?path=` | Download a file. `inline=true` is used for preview. |
| POST | `/api/files/upload?path=` | Upload files as multipart form data |
| POST | `/api/files/folder` | Create a folder |
| POST | `/api/files/rename` | Rename a file or folder |
| POST | `/api/files/copy` | Copy items into a folder |
| POST | `/api/files/move` | Move items into a folder |
| POST | `/api/files/duplicate` | Duplicate items in place |
| POST | `/api/files/delete` | Delete items |

Errors return JSON in this shape:

```json
{ "error": "That path is outside the home directory." }
```

## Safety

- Paths must be relative. `..`, absolute paths, and reserved Windows names are rejected.
- A resolved path must stay inside the home folder.
- The home folder itself cannot be deleted, renamed, copied, or moved.
- A folder cannot be copied or moved into itself.
- Uploads are limited by size and to 100 files at a time.
- An upload is written to a temporary file first, then moved into place.

## Tests

```powershell
dotnet test tests\TestProject.Tests\TestProject.Tests.csproj
```

The tests cover path checks, folder listing, name search, content search, preview limits, and create, rename, copy, move, and delete.

## Project layout

```text
Program.cs                         Starts the server
appsettings.json                   Home folder and limits
Controllers/FilesController.cs     API endpoints
Services/SafePath.cs               Path checks
Services/FileBrowserService.cs     File operations
Services/FileTypes.cs              Preview types and content search
wwwroot/                           Page, styles, and JavaScript
sample-root/                       Default home folder
tests/TestProject.Tests/           Unit tests
```
