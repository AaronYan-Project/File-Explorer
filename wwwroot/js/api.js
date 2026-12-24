export class ApiError extends Error {
    constructor(message, status) {
        super(message);
        this.name = "ApiError";
        this.status = status;
    }
}

export class FileApi {
    constructor(base = "/api/files") {
        this.base = base;
    }

    list(state, signal) {
        const params = new URLSearchParams();
        if (state.path) params.set("path", state.path);
        if (state.sort) params.set("sort", state.sort);
        if (state.order) params.set("order", state.order);
        if (state.hidden) params.set("hidden", "true");
        const path = state.q ? `${this.base}/search` : this.base;
        if (state.q) params.set("q", state.q);
        if (state.q && state.in === "content") params.set("mode", "content");
        return this.#json(`${path}?${params}`, { signal });
    }

    preview(path, signal) {
        const params = new URLSearchParams({ path });
        return this.#json(`${this.base}/preview?${params}`, { signal });
    }

    downloadUrl(path, inline = false) {
        const params = new URLSearchParams({ path });
        if (inline) params.set("inline", "true");
        return `${this.base}/download?${params}`;
    }

    createFolder(path, name, allowExisting = false, signal) {
        return this.#json(`${this.base}/folder`, {
            method: "POST",
            body: { path, name, allowExisting },
            signal
        });
    }

    rename(path, name, signal) {
        return this.#json(`${this.base}/rename`, {
            method: "POST",
            body: { path, name },
            signal
        });
    }

    transfer(action, from, toDir, signal) {
        return this.#json(`${this.base}/${action}`, {
            method: "POST",
            body: { from, toDir },
            signal
        });
    }

    remove(paths, signal) {
        return this.#json(`${this.base}/delete`, {
            method: "POST",
            body: { paths },
            signal
        });
    }

    duplicate(paths, signal) {
        return this.#json(`${this.base}/duplicate`, {
            method: "POST",
            body: { paths },
            signal
        });
    }

    upload(dirPath, files, onProgress, signal) {
        const body = new FormData();
        for (const file of files)
            body.append("files", file, file.name);

        const params = new URLSearchParams();
        if (dirPath) params.set("path", dirPath);

        return new Promise((resolve, reject) => {
            const xhr = new XMLHttpRequest();
            xhr.open("POST", `${this.base}/upload?${params}`);
            const onAbort = () => xhr.abort();
            signal?.addEventListener("abort", onAbort, { once: true });
            xhr.upload.onprogress = (event) => {
                if (event.lengthComputable && onProgress)
                    onProgress(event.loaded / event.total);
            };
            xhr.onload = () => {
                signal?.removeEventListener("abort", onAbort);
                const payload = parseJson(xhr.responseText);
                if (xhr.status >= 200 && xhr.status < 300)
                    resolve(payload ?? []);
                else
                    reject(new ApiError(payload?.error || `Upload failed (${xhr.status})`, xhr.status));
            };
            xhr.onerror = () => reject(new ApiError("Upload failed.", 0));
            xhr.onabort = () => reject(abortError());
            xhr.send(body);
        });
    }

    async #json(url, { method = "GET", body, signal } = {}) {
        const response = await fetch(url, {
            method,
            cache: "no-store",
            signal,
            headers: body ? { "Content-Type": "application/json" } : undefined,
            body: body ? JSON.stringify(body) : undefined
        });
        const payload = parseJson(await response.text());
        if (!response.ok)
            throw new ApiError(payload?.error || response.statusText || "Request failed", response.status);
        return payload;
    }
}

function parseJson(text) {
    if (!text) return null;
    try {
        return JSON.parse(text);
    } catch {
        return null;
    }
}

function abortError() {
    const error = new Error("Aborted");
    error.name = "AbortError";
    return error;
}
