import { ApiError } from "./api.js?v=7";
import { FolderDrop } from "./drop.js";
import { baseName, copyText, formatBytes, formatBytesExact, formatDate, parentOf } from "./format.js";
import { createIcon } from "./icons.js";
import { VirtualList } from "./virtual-list.js";

const SORTS = [
    { key: "name", label: "Name" },
    { key: "type", label: "Type" },
    { key: "size", label: "Size" },
    { key: "modified", label: "Modified" }
];

export class FileBrowser {
    #state;
    #listing = null;
    #selection = new Set();
    #active = -1;
    #anchor = -1;
    #loadToken = 0;
    #listAbort = null;
    #previewAbort = null;
    #focusList = false;
    #searchTimer = 0;
    #lastClickPath = "";
    #lastClickAt = 0;

    constructor({ router, api, dialog, root }) {
        this.router = router;
        this.api = api;
        this.dialog = dialog;
        this.drop = new FolderDrop(api);
        this.els = {
            root,
            brandHome: root.querySelector("#brand-home"),
            searchForm: root.querySelector("#search-form"),
            search: root.querySelector("#search"),
            searchMode: root.querySelector("#search-mode"),
            hidden: root.querySelector("#show-hidden"),
            breadcrumb: root.querySelector("#breadcrumb"),
            notice: root.querySelector("#notice"),
            workspace: root.querySelector("#workspace"),
            columns: root.querySelector("#columns"),
            selectAll: root.querySelector("#select-all"),
            list: root.querySelector("#list"),
            empty: root.querySelector("#empty"),
            preview: root.querySelector("#preview"),
            status: root.querySelector("#status"),
            toasts: document.querySelector("#toasts"),
            drop: document.querySelector("#drop-overlay"),
            upload: root.querySelector("#btn-upload"),
            newFolder: root.querySelector("#btn-new-folder"),
            rename: root.querySelector("#btn-rename"),
            duplicate: root.querySelector("#btn-duplicate"),
            copy: root.querySelector("#btn-copy"),
            move: root.querySelector("#btn-move"),
            delete: root.querySelector("#btn-delete"),
            refresh: root.querySelector("#btn-refresh"),
            link: root.querySelector("#btn-link")
        };

        this.virtual = new VirtualList(this.els.list, {
            rowHeight: 40,
            renderRow: (entry, index) => this.#renderRow(entry, index)
        });
        this.els.list.setAttribute("role", "listbox");
        this.els.list.setAttribute("aria-multiselectable", "true");
        this.els.list.setAttribute("aria-label", "Folder contents");
        this.els.list.tabIndex = 0;
        this.els.list.append(this.els.empty);

        this.#bind();
    }

    onRoute() {
        const next = this.router.read();
        const prev = this.#state;
        const sameListing = prev
            && prev.path === next.path
            && prev.q === next.q
            && prev.in === next.in
            && prev.sort === next.sort
            && prev.order === next.order
            && prev.hidden === next.hidden;
        this.#state = next;
        this.#syncChrome();
        if (sameListing) {
            this.#syncPreview();
            return;
        }
        this.#load();
    }

    #bind() {
        this.els.searchForm.addEventListener("submit", (event) => {
            event.preventDefault();
            this.#applySearch(true);
        });

        let composing = false;
        this.els.search.addEventListener("compositionstart", () => { composing = true; });
        this.els.search.addEventListener("compositionend", () => {
            composing = false;
            this.#scheduleSearch();
        });
        this.els.search.addEventListener("input", () => {
            if (!composing) this.#scheduleSearch();
        });
        this.els.searchMode.addEventListener("change", () => {
            const state = this.router.read();
            this.router.update({ ...state, in: this.els.searchMode.value, preview: "" });
        });

        this.els.hidden.addEventListener("change", () => {
            this.router.update({ ...this.router.read(), hidden: this.els.hidden.checked, preview: "" });
        });

        this.els.columns.addEventListener("click", (event) => {
            const button = event.target.closest("[data-sort]");
            if (!button) return;
            const sort = button.dataset.sort;
            const state = this.router.read();
            const order = state.sort === sort && state.order === "asc" ? "desc" : "asc";
            this.router.update({ ...state, sort, order });
        });

        this.els.selectAll.addEventListener("click", (event) => {
            event.preventDefault();
            const entries = this.#listing?.entries ?? [];
            const all = entries.length > 0 && entries.every((entry) => this.#selection.has(entry.path));
            this.#selection.clear();
            if (!all) {
                for (const entry of entries) this.#selection.add(entry.path);
            }
            this.#commitSelection();
        });

        this.els.list.addEventListener("click", (event) => {
            const row = event.target.closest(".row");
            if (!row) return;
            const index = Number(row.dataset.index);
            const entry = this.#listing?.entries[index];
            if (!entry) return;
            this.#onRowClick(entry, index, event);
            this.#openOnSecondClick(entry, event);
        });

        this.els.list.addEventListener("keydown", (event) => this.#onKey(event));

        window.addEventListener("keydown", (event) => {
            if (event.key !== "/" || event.ctrlKey || event.metaKey || event.altKey) return;
            if (this.dialog.isOpen) return;
            const tag = document.activeElement?.tagName;
            if (tag === "INPUT" || tag === "TEXTAREA") return;
            event.preventDefault();
            this.els.search.focus();
            this.els.search.select();
        });

        this.els.upload.addEventListener("click", () => this.#openUpload());
        this.els.newFolder.addEventListener("click", () => this.#openNewFolder());
        this.els.rename.addEventListener("click", () => this.#openRename());
        this.els.duplicate.addEventListener("click", () => this.#duplicate());
        this.els.copy.addEventListener("click", () => this.#openTransfer("copy"));
        this.els.move.addEventListener("click", () => this.#openTransfer("move"));
        this.els.delete.addEventListener("click", () => this.#confirmDelete());
        this.els.refresh.addEventListener("click", () => this.#load({ preserveSelection: true }));
        this.els.link.addEventListener("click", () => this.#copyLink());

        this.#bindDrop();
        this.#renderColumns();
        if (typeof ResizeObserver !== "undefined")
            new ResizeObserver(() => this.#syncGutter()).observe(this.els.list);
    }

    #scheduleSearch() {
        clearTimeout(this.#searchTimer);
        this.#searchTimer = setTimeout(() => this.#applySearch(false), 250);
    }

    #applySearch(push) {
        const q = this.els.search.value.trim();
        const state = this.router.read();
        if (q === state.q) return;
        this.router.update({ ...state, q, preview: "" }, { push });
    }

    async #load({ preserveSelection = false } = {}) {
        const token = ++this.#loadToken;
        this.#listAbort?.abort();
        this.#listAbort = new AbortController();
        const state = this.router.read();
        this.#state = state;
        this.#syncChrome();
        this.els.list.setAttribute("aria-busy", "true");
        this.els.status.textContent = "Loading…";
        const previous = preserveSelection ? new Set(this.#selection) : null;

        try {
            const listing = await this.api.list(state, this.#listAbort.signal);
            if (token !== this.#loadToken) return;
            this.#listing = listing;
            this.#selection = new Set(
                (previous ? listing.entries.filter((entry) => previous.has(entry.path)) : []).map((entry) => entry.path)
            );
            this.#active = listing.entries.length ? 0 : -1;
            this.#anchor = this.#active;
            this.#paint();
            this.#syncPreview();
            if (this.#focusList) {
                this.#focusList = false;
                this.els.list.focus();
            }
        } catch (error) {
            if (token !== this.#loadToken || error.name === "AbortError") return;
            if (error instanceof ApiError && error.status === 404 && state.path) {
                this.#toast("That folder is no longer there.", { error: true });
                this.#navigate(parentOf(state.path));
                return;
            }
            this.#listing = null;
            this.virtual.setItems([]);
            this.els.empty.hidden = false;
            this.els.empty.classList.add("error");
            this.els.empty.textContent = error.message;
            this.els.status.textContent = error.message;
            this.#toast(error.message, { error: true });
        } finally {
            if (token === this.#loadToken) this.els.list.removeAttribute("aria-busy");
        }
    }

    #paint() {
        const listing = this.#listing;
        const entries = listing?.entries ?? [];
        this.#renderCrumbs();
        this.#syncSortIndicators();
        this.#syncGutter();
        const searching = Boolean(this.#state.q);
        const contents = searching && this.#state.in === "content";
        this.virtual.setRowHeight(contents ? 64 : searching ? 52 : 40);
        this.els.empty.classList.remove("error");
        this.els.empty.hidden = entries.length !== 0;
        if (entries.length === 0) {
            this.els.empty.textContent = contents
                ? `No files contain “${this.#state.q}”.`
                : searching
                    ? `No matches for “${this.#state.q}”.`
                    : "This folder is empty.";
        }
        this.virtual.setItems(entries);
        if (listing?.summary.truncated) {
            this.els.notice.hidden = false;
            const noun = searching ? "matches" : "items";
            this.els.notice.textContent = `Showing the first ${entries.length} ${noun}. Narrow the folder or the search to see the rest.`;
        } else {
            this.els.notice.hidden = true;
        }
        this.#renderStatus();
        this.#syncToolbar();
        if (listing) {
            const where = listing.path || listing.rootName || "Home";
            document.title = `${where} · Files`;
            this.els.brandHome.textContent = listing.rootName || "Home";
        }
    }

    #renderColumns() {
        this.els.columns.replaceChildren();
        const box = document.createElement("span");
        box.append(this.els.selectAll);
        const spacer = document.createElement("span");
        this.els.columns.append(box, spacer);
        for (const sort of SORTS) {
            const button = document.createElement("button");
            button.type = "button";
            button.className = `col-btn col-${sort.key}`;
            button.dataset.sort = sort.key;
            button.textContent = sort.label;
            this.els.columns.append(button);
        }
        this.#syncSortIndicators();
    }

    #syncSortIndicators() {
        const state = this.#state ?? this.router.read();
        for (const button of this.els.columns.querySelectorAll("[data-sort]")) {
            if (button.dataset.sort === state.sort)
                button.setAttribute("aria-sort", state.order === "desc" ? "descending" : "ascending");
            else
                button.removeAttribute("aria-sort");
        }
    }

    #syncGutter() {
        const gutter = this.els.list.offsetWidth - this.els.list.clientWidth;
        this.els.columns.style.paddingRight = `${12 + gutter}px`;
    }

    #renderCrumbs() {
        const listing = this.#listing;
        const nav = this.els.breadcrumb;
        nav.replaceChildren();
        if (!listing) return;
        nav.append(this.#crumb(listing.rootName || "Home", "", listing.path === ""));
        if (!listing.path) return;
        let built = "";
        const parts = listing.path.split("/");
        parts.forEach((part, index) => {
            built = built ? `${built}/${part}` : part;
            nav.append(this.#sep(), this.#crumb(part, built, index === parts.length - 1));
        });
    }

    #crumb(label, path, current) {
        if (current) {
            const span = document.createElement("span");
            span.className = "crumb";
            span.setAttribute("aria-current", "page");
            span.textContent = label;
            return span;
        }
        const button = document.createElement("button");
        button.type = "button";
        button.className = "crumb";
        button.textContent = label;
        button.addEventListener("click", () => this.#navigate(path));
        return button;
    }

    #sep() {
        const span = document.createElement("span");
        span.className = "sep";
        span.textContent = "/";
        return span;
    }

    #renderRow(entry, index) {
        const row = document.createElement("div");
        row.className = "row";
        row.id = `entry-${index}`;
        row.dataset.index = String(index);
        row.setAttribute("role", "option");
        const selected = this.#selection.has(entry.path);
        row.setAttribute("aria-selected", selected ? "true" : "false");
        if (selected) row.classList.add("selected");
        const showCursor = this.#selection.size > 0 || document.activeElement === this.els.list;
        if (index === this.#active && showCursor) row.classList.add("active");
        if (entry.hidden) row.classList.add("hidden-entry");

        const check = document.createElement("input");
        check.type = "checkbox";
        check.tabIndex = -1;
        check.checked = selected;
        check.setAttribute("aria-label", `Select ${entry.name}`);
        check.addEventListener("click", (event) => {
            event.preventDefault();
            event.stopPropagation();
            this.#onRowClick(entry, index, event);
        });

        const nameCell = document.createElement("span");
        nameCell.className = "cell-name";
        const name = document.createElement("span");
        name.className = "name";
        name.textContent = entry.name;
        nameCell.append(name);
        if (this.#state.q) {
            const where = document.createElement("span");
            where.className = "where";
            where.textContent = parentOf(entry.path) || this.#listing?.rootName || "Home";
            nameCell.append(where);
        }
        if (entry.snippet) {
            const snippet = document.createElement("span");
            snippet.className = "snippet";
            snippet.textContent = entry.snippet;
            nameCell.append(snippet);
        }

        const type = document.createElement("span");
        type.className = "type";
        type.textContent = entry.kind === "directory"
            ? "Folder"
            : (entry.extension || "").replace(/^\./, "").toUpperCase() || "File";

        const size = document.createElement("span");
        size.className = "size";
        size.textContent = entry.kind === "directory" ? "—" : formatBytes(entry.size);

        const modified = document.createElement("span");
        modified.className = "modified";
        modified.textContent = formatDate(entry.modifiedUtc);

        row.append(check, createIcon(entry.kind), nameCell, type, size, modified);
        return row;
    }

    #onRowClick(entry, index, event) {
        const fromCheck = event.target instanceof HTMLInputElement;
        if (event.shiftKey && this.#anchor >= 0) {
            const start = Math.min(this.#anchor, index);
            const end = Math.max(this.#anchor, index);
            if (!fromCheck && !event.ctrlKey && !event.metaKey)
                this.#selection.clear();
            for (let i = start; i <= end; i++)
                this.#selection.add(this.#listing.entries[i].path);
        } else if (fromCheck || event.ctrlKey || event.metaKey) {
            if (this.#selection.has(entry.path)) this.#selection.delete(entry.path);
            else this.#selection.add(entry.path);
            this.#anchor = index;
        } else {
            this.#selection.clear();
            this.#selection.add(entry.path);
            this.#anchor = index;
        }
        this.#active = index;
        this.#commitSelection();
    }

    #commitSelection() {
        this.virtual.refresh();
        this.#syncToolbar();
        this.#renderStatus();
        const selected = this.#selectedEntries();
        if (selected.length === 1 && selected[0].kind === "file")
            this.#setPreview(selected[0].path);
        else if (this.router.read().preview)
            this.#clearPreview();
        if (this.#active >= 0)
            this.els.list.setAttribute("aria-activedescendant", `entry-${this.#active}`);
    }

    #renderStatus() {
        const summary = this.#listing?.summary;
        if (!summary) return;
        const parts = [
            `${summary.folders} folder${summary.folders === 1 ? "" : "s"}`,
            `${summary.files} file${summary.files === 1 ? "" : "s"}`,
            formatBytes(summary.bytes)
        ];
        if (this.#state.q) parts.unshift(this.#state.in === "content" ? "Contents" : "Search");
        if (this.#selection.size) parts.push(`${this.#selection.size} selected`);
        parts.push(summary.elapsedMs < 1 ? "<1 ms" : `${summary.elapsedMs} ms`);
        this.els.status.textContent = parts.join("  ·  ");
    }

    #syncChrome() {
        const state = this.#state ?? this.router.read();
        if (this.els.search.value !== state.q)
            this.els.search.value = state.q;
        this.els.searchMode.value = state.in === "content" ? "content" : "name";
        const contents = state.in === "content";
        this.els.search.placeholder = contents ? "Search file contents in this folder" : "Search names in this folder";
        this.els.search.setAttribute("aria-label", this.els.search.placeholder);
        this.els.hidden.checked = state.hidden;
        this.#syncSortIndicators();
    }

    #syncToolbar() {
        const count = this.#selection.size;
        this.els.rename.disabled = count !== 1;
        this.els.duplicate.disabled = count === 0;
        this.els.copy.disabled = count === 0;
        this.els.move.disabled = count === 0;
        this.els.delete.disabled = count === 0;
        const entries = this.#listing?.entries ?? [];
        const all = entries.length > 0 && entries.every((entry) => this.#selection.has(entry.path));
        this.els.selectAll.checked = all;
        this.els.selectAll.indeterminate = count > 0 && !all;
    }

    #navigate(path) {
        this.#focusList = true;
        this.#selection.clear();
        const state = this.router.read();
        this.router.update({ ...state, path, q: "", preview: "" }, { push: true });
    }

    #setPreview(path) {
        const state = this.router.read();
        if (state.preview === path) return;
        this.router.update({ ...state, preview: path });
    }

    #clearPreview() {
        const state = this.router.read();
        if (!state.preview) {
            this.#syncPreview();
            return;
        }
        this.router.update({ ...state, preview: "" });
    }

    #clearPreviewIfRemoved(paths) {
        const preview = this.router.read().preview;
        if (!preview) return;
        const removed = paths.some((path) => preview === path || preview.startsWith(`${path}/`));
        if (removed) this.#clearPreview();
    }

    async #syncPreview() {
        const path = this.router.read().preview;
        this.#previewAbort?.abort();
        if (!path) {
            this.els.preview.hidden = true;
            this.els.preview.replaceChildren();
            this.els.workspace.classList.add("preview-closed");
            return;
        }

        this.#previewAbort = new AbortController();
        this.els.preview.hidden = false;
        this.els.workspace.classList.remove("preview-closed");
        this.els.preview.replaceChildren();
        const loading = document.createElement("p");
        loading.className = "muted";
        loading.textContent = "Loading preview…";
        this.els.preview.append(loading);

        try {
            const data = await this.api.preview(path, this.#previewAbort.signal);
            if (this.router.read().preview !== path) return;
            this.#renderPreview(data);
        } catch (error) {
            if (error.name === "AbortError") return;
            this.els.preview.replaceChildren();
            const message = document.createElement("p");
            message.className = "dialog-error";
            message.textContent = error.message;
            this.els.preview.append(message);
        }
    }

    #renderPreview(data) {
        const pane = this.els.preview;
        pane.replaceChildren();

        const head = document.createElement("div");
        head.className = "preview-head";
        const title = document.createElement("h2");
        title.textContent = data.name;
        const close = document.createElement("button");
        close.type = "button";
        close.className = "icon-btn";
        close.textContent = "Close";
        close.addEventListener("click", () => this.#clearPreview());
        head.append(title, close);

        const meta = document.createElement("p");
        meta.className = "meta";
        meta.textContent = `${data.path}\n${formatBytesExact(data.size)}\n${formatDate(data.modifiedUtc)}`;

        const actions = document.createElement("div");
        actions.className = "preview-actions";
        const download = document.createElement("a");
        download.className = "btn primary";
        download.href = this.api.downloadUrl(data.path, false);
        download.textContent = "Download";
        const copyPath = document.createElement("button");
        copyPath.type = "button";
        copyPath.className = "btn";
        copyPath.textContent = "Copy path";
        copyPath.addEventListener("click", async () => {
            await copyText(data.path);
            this.#toast("Path copied.");
        });
        const show = document.createElement("button");
        show.type = "button";
        show.className = "btn";
        show.textContent = "Show in folder";
        show.addEventListener("click", () => {
            this.#selection.clear();
            this.router.update({
                ...this.router.read(),
                path: parentOf(data.path),
                q: "",
                preview: data.path
            }, { push: true });
        });
        actions.append(download, copyPath, show);

        pane.append(head, meta, actions);

        if (data.kind === "image") {
            const image = document.createElement("img");
            image.alt = data.name;
            image.src = `${this.api.downloadUrl(data.path, true)}&v=${encodeURIComponent(data.modifiedUtc)}`;
            pane.append(image);
        } else if (data.kind === "pdf") {
            const frame = document.createElement("iframe");
            frame.title = data.name;
            frame.src = this.api.downloadUrl(data.path, true);
            pane.append(frame);
        } else if (data.kind === "text") {
            const pre = document.createElement("pre");
            this.#fillPreviewText(pre, data.content || "");
            pane.append(pre);
            if (data.truncated) {
                const note = document.createElement("p");
                note.className = "muted";
                note.textContent = "Preview stopped at the size limit. Download the file for the rest.";
                pane.append(note);
            }
        } else {
            const note = document.createElement("p");
            note.className = "muted";
            note.textContent = "No preview for this file type.";
            pane.append(note);
        }
    }

    #fillPreviewText(pre, text) {
        const query = this.#state?.in === "content" ? this.#state.q : "";
        if (!query) {
            pre.textContent = text;
            return;
        }
        const lower = text.toLowerCase();
        const needle = query.toLowerCase();
        let cursor = 0;
        while (cursor < text.length) {
            const index = lower.indexOf(needle, cursor);
            if (index < 0) {
                pre.append(text.slice(cursor));
                break;
            }
            if (index > cursor) pre.append(text.slice(cursor, index));
            const mark = document.createElement("mark");
            mark.textContent = text.slice(index, index + query.length);
            pre.append(mark);
            cursor = index + query.length;
        }
    }

    #openOnSecondClick(entry, event) {
        const fromCheck = event.target instanceof HTMLInputElement;
        const modified = event.shiftKey || event.ctrlKey || event.metaKey || event.altKey;
        const now = performance.now();
        const repeat = !fromCheck && !modified && entry.path === this.#lastClickPath && now - this.#lastClickAt < 500;
        this.#lastClickPath = fromCheck || modified ? "" : entry.path;
        this.#lastClickAt = now;
        if (repeat) this.#openEntry(entry);
    }

    #openEntry(entry) {
        if (entry.kind === "directory") {
            this.#navigate(entry.path);
            return;
        }
        if (this.#state.q) {
            this.#selection.clear();
            this.router.update({
                ...this.router.read(),
                path: parentOf(entry.path),
                q: "",
                preview: entry.path
            }, { push: true });
            return;
        }
        window.location.assign(this.api.downloadUrl(entry.path, false));
    }

    #onKey(event) {
        const entries = this.#listing?.entries ?? [];
        if ((event.key === "ArrowUp" && event.altKey) || event.key === "Backspace") {
            event.preventDefault();
            const parent = this.#listing?.parent;
            if (parent !== null && parent !== undefined) this.#navigate(parent);
        } else if (event.key === "ArrowDown") {
            event.preventDefault();
            this.#moveActive(1, event.shiftKey);
        } else if (event.key === "ArrowUp") {
            event.preventDefault();
            this.#moveActive(-1, event.shiftKey);
        } else if (event.key === "Home") {
            event.preventDefault();
            this.#setActive(0, event.shiftKey);
        } else if (event.key === "End") {
            event.preventDefault();
            this.#setActive(entries.length - 1, event.shiftKey);
        } else if (event.key === "Enter" && this.#active >= 0) {
            event.preventDefault();
            this.#openEntry(entries[this.#active]);
        } else if (event.key === " " && this.#active >= 0) {
            event.preventDefault();
            const entry = entries[this.#active];
            if (this.#selection.has(entry.path)) this.#selection.delete(entry.path);
            else this.#selection.add(entry.path);
            this.#anchor = this.#active;
            this.#commitSelection();
        } else if (event.key === "Delete") {
            event.preventDefault();
            this.#confirmDelete();
        } else if (event.key === "F2") {
            event.preventDefault();
            this.#openRename();
        } else if (event.key === "F5") {
            event.preventDefault();
            this.#load({ preserveSelection: true });
        } else if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "a") {
            event.preventDefault();
            this.#selection.clear();
            for (const entry of entries) this.#selection.add(entry.path);
            this.#commitSelection();
        }
    }

    #moveActive(delta, extend) {
        const entries = this.#listing?.entries ?? [];
        if (entries.length === 0) return;
        let next;
        if (this.#selection.size === 0 && !extend)
            next = delta < 0 ? entries.length - 1 : 0;
        else
            next = Math.min(entries.length - 1, Math.max(0, this.#active + delta));
        this.#setActive(next, extend);
    }

    #setActive(index, extend) {
        const entries = this.#listing?.entries ?? [];
        if (entries.length === 0 || index < 0) return;
        this.#active = index;
        if (extend) {
            const start = Math.min(this.#anchor < 0 ? index : this.#anchor, index);
            const end = Math.max(this.#anchor < 0 ? index : this.#anchor, index);
            this.#selection.clear();
            for (let i = start; i <= end; i++) this.#selection.add(entries[i].path);
        } else {
            this.#anchor = index;
            this.#selection.clear();
            this.#selection.add(entries[index].path);
        }
        this.virtual.scrollToIndex(index);
        this.#commitSelection();
    }

    #openUpload() {
        const body = document.createElement("div");
        const where = document.createElement("p");
        where.className = "muted";
        where.textContent = this.#state.path ? `Save into ${this.#state.path}` : "Save into the home folder";
        const input = document.createElement("input");
        input.type = "file";
        input.multiple = true;
        input.className = "field";
        const chosen = document.createElement("p");
        chosen.className = "muted";
        chosen.textContent = "You can also drop files or a folder onto the list.";
        const bar = document.createElement("div");
        bar.className = "progress";
        const fill = document.createElement("div");
        fill.className = "progress-fill";
        bar.append(fill);
        input.addEventListener("change", () => {
            const count = input.files?.length ?? 0;
            chosen.textContent = count ? `${count} file${count === 1 ? "" : "s"} selected` : "No files chosen";
        });
        body.append(where, input, chosen, bar);

        this.dialog.open({
            title: "Upload",
            confirmLabel: "Upload",
            body,
            onConfirm: async () => {
                const files = [...(input.files ?? [])];
                if (files.length === 0) throw new Error("Choose a file first.");
                const results = await this.api.upload(this.#state.path, files, (ratio) => {
                    fill.style.width = `${Math.round(ratio * 100)}%`;
                });
                this.#report(results, "Uploaded");
                await this.#load({ preserveSelection: true });
            }
        });
    }

    #openNewFolder() {
        const input = document.createElement("input");
        input.type = "text";
        input.className = "field";
        input.placeholder = "Folder name";
        input.spellcheck = false;
        input.setAttribute("aria-label", "Folder name");
        const body = document.createElement("div");
        body.append(input);
        this.dialog.open({
            title: "New folder",
            confirmLabel: "Create",
            body,
            onConfirm: async () => {
                const name = input.value.trim();
                if (!name) throw new Error("Enter a folder name.");
                await this.api.createFolder(this.#state.path, name);
                this.#toast(`Created ${name}.`);
                await this.#load({ preserveSelection: true });
            }
        });
    }

    #openRename() {
        const selected = this.#selectedEntries();
        if (selected.length !== 1) return;
        const entry = selected[0];
        const input = document.createElement("input");
        input.type = "text";
        input.className = "field";
        input.value = entry.name;
        input.spellcheck = false;
        input.setAttribute("aria-label", "New name");
        const body = document.createElement("div");
        body.append(input);
        this.dialog.open({
            title: "Rename",
            confirmLabel: "Rename",
            body,
            onConfirm: async () => {
                const name = input.value.trim();
                if (!name) throw new Error("Enter a name.");
                if (name === entry.name) return;
                const result = await this.api.rename(entry.path, name);
                this.#toast(`Renamed to ${name}.`);
                this.#selection.clear();
                if (result.newPath) this.#selection.add(result.newPath);
                await this.#load({ preserveSelection: true });
            }
        });
    }

    async #openTransfer(action) {
        const selected = [...this.#selection];
        if (selected.length === 0) return;
        let dest = this.#state.path;
        const body = document.createElement("div");
        const hint = document.createElement("p");
        hint.className = "muted";
        const listing = document.createElement("div");
        listing.className = "dest-list";
        body.append(hint, listing);

        let ticket = 0;
        const renderDest = async () => {
            const mine = ++ticket;
            const data = await this.api.list({ path: dest, sort: "name", order: "asc", hidden: false, q: "" });
            if (mine !== ticket) return;
            hint.textContent = dest
                ? `${selected.length} item${selected.length === 1 ? "" : "s"} → ${dest}`
                : `${selected.length} item${selected.length === 1 ? "" : "s"} → ${data.rootName}`;
            listing.replaceChildren();
            if (data.parent !== null && data.parent !== undefined) {
                const up = document.createElement("button");
                up.type = "button";
                up.className = "btn dest-up";
                up.textContent = "Up one folder";
                up.addEventListener("click", () => {
                    dest = data.parent;
                    renderDest().catch((error) => this.dialog.showError(error.message));
                });
                listing.append(up);
            }
            const folders = data.entries.filter((entry) => entry.kind === "directory");
            for (const folder of folders) {
                const button = document.createElement("button");
                button.type = "button";
                button.className = "btn dest-folder";
                button.textContent = folder.name;
                button.addEventListener("click", () => {
                    dest = folder.path;
                    renderDest().catch((error) => this.dialog.showError(error.message));
                });
                listing.append(button);
            }
            if (folders.length === 0) {
                const empty = document.createElement("p");
                empty.className = "muted";
                empty.textContent = "No subfolders";
                listing.append(empty);
            }
        };

        try {
            await renderDest();
        } catch (error) {
            this.#toast(error.message, { error: true });
            return;
        }

        this.dialog.open({
            title: action === "move" ? "Move to" : "Copy to",
            confirmLabel: action === "move" ? "Move here" : "Copy here",
            body,
            onConfirm: async () => {
                const results = await this.api.transfer(action, selected, dest);
                this.#report(results, action === "move" ? "Moved" : "Copied");
                if (action === "move")
                    this.#clearPreviewIfRemoved(results.filter((result) => result.ok).map((result) => result.path));
                const movedAway = action === "move" && selected.some((path) => path === this.#state.path || this.#state.path.startsWith(`${path}/`));
                if (movedAway) this.#navigate(dest);
                else await this.#load();
            }
        });
    }

    #confirmDelete() {
        const selected = [...this.#selection];
        if (selected.length === 0) return;
        const body = document.createElement("div");
        const intro = document.createElement("p");
        intro.className = "muted";
        intro.textContent = selected.length === 1
            ? "This cannot be undone."
            : `Delete ${selected.length} items? This cannot be undone.`;
        const list = document.createElement("ul");
        list.className = "confirm-list";
        for (const path of selected.slice(0, 8)) {
            const item = document.createElement("li");
            item.textContent = baseName(path);
            list.append(item);
        }
        if (selected.length > 8) {
            const item = document.createElement("li");
            item.textContent = `and ${selected.length - 8} more`;
            list.append(item);
        }
        body.append(intro, list);
        this.dialog.open({
            title: "Delete",
            confirmLabel: "Delete",
            danger: true,
            body,
            onConfirm: async () => {
                const results = await this.api.remove(selected);
                this.#report(results, "Deleted");
                this.#clearPreviewIfRemoved(results.filter((result) => result.ok).map((result) => result.path));
                this.#selection.clear();
                await this.#load();
            }
        });
    }

    async #duplicate() {
        const selected = [...this.#selection];
        if (selected.length === 0) return;
        try {
            const results = await this.api.duplicate(selected);
            this.#report(results, "Duplicated");
            this.#selection.clear();
            for (const result of results) {
                if (result.ok && result.newPath) this.#selection.add(result.newPath);
            }
            await this.#load({ preserveSelection: true });
        } catch (error) {
            this.#toast(error.message, { error: true });
        }
    }

    async #copyLink() {
        await copyText(location.href);
        this.#toast("Link copied.");
    }

    #bindDrop() {
        let depth = 0;
        const hasFiles = (event) => [...(event.dataTransfer?.types ?? [])].includes("Files");
        window.addEventListener("dragenter", (event) => {
            if (!hasFiles(event) || this.dialog.isOpen) return;
            event.preventDefault();
            depth++;
            if (this.els.drop) this.els.drop.hidden = false;
        });
        window.addEventListener("dragover", (event) => {
            if (!hasFiles(event)) return;
            event.preventDefault();
            if (event.dataTransfer) event.dataTransfer.dropEffect = "copy";
        });
        window.addEventListener("dragleave", () => {
            depth = Math.max(0, depth - 1);
            if (depth === 0 && this.els.drop) this.els.drop.hidden = true;
        });
        window.addEventListener("drop", (event) => {
            if (!hasFiles(event)) return;
            event.preventDefault();
            depth = 0;
            if (this.els.drop) this.els.drop.hidden = true;
            if (this.dialog.isOpen) return;
            this.#ingestDrop(event.dataTransfer);
        });
    }

    async #ingestDrop(dataTransfer) {
        this.els.status.textContent = "Uploading…";
        try {
            const results = await this.drop.save(dataTransfer, this.#state.path, (ratio) => {
                this.els.status.textContent = `Uploading… ${Math.round(ratio * 100)}%`;
            });
            this.#report(results, "Uploaded");
            await this.#load({ preserveSelection: true });
        } catch (error) {
            if (error.name === "AbortError") return;
            this.#toast(error.message, { error: true });
            await this.#load({ preserveSelection: true });
        }
    }

    #report(results, verb) {
        const failed = results.filter((result) => !result.ok);
        const ok = results.length - failed.length;
        if (failed.length === 0) {
            this.#toast(`${verb} ${ok} item${ok === 1 ? "" : "s"}.`);
            return;
        }
        const detail = failed.slice(0, 2).map((result) => result.error).filter(Boolean).join(" ");
        if (ok === 0) this.#toast(detail || "Nothing was changed.", { error: true });
        else this.#toast(`${ok} succeeded, ${failed.length} failed. ${detail}`, { error: true });
    }

    #selectedEntries() {
        const entries = this.#listing?.entries ?? [];
        return entries.filter((entry) => this.#selection.has(entry.path));
    }

    #toast(message, { error = false } = {}) {
        const host = this.#toastHost();
        const toast = document.createElement("div");
        toast.className = error ? "toast error" : "toast";
        toast.textContent = message;
        host.append(toast);
        setTimeout(() => toast.remove(), 4200);
    }

    #toastHost() {
        if (this.els.toasts?.isConnected) return this.els.toasts;
        let host = document.querySelector("#toasts");
        if (!host) {
            host = document.createElement("div");
            host.id = "toasts";
            host.className = "toasts";
            host.setAttribute("aria-live", "polite");
            document.body.append(host);
        }
        this.els.toasts = host;
        return host;
    }
}
