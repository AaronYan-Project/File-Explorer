const SORTS = new Set(["name", "size", "modified", "type"]);

export class Router {
    #listeners = new Set();

    constructor() {
        window.addEventListener("popstate", () => this.#emit());
    }

    subscribe(listener) {
        this.#listeners.add(listener);
        return () => this.#listeners.delete(listener);
    }

    read() {
        const params = new URLSearchParams(location.search);
        const sort = params.get("sort") || "name";
        const order = params.get("order") === "desc" ? "desc" : "asc";
        return {
            path: (params.get("path") || "").replace(/^\/+|\/+$/g, ""),
            q: params.get("q") || "",
            in: params.get("in") === "content" ? "content" : "name",
            sort: SORTS.has(sort) ? sort : "name",
            order,
            hidden: params.get("hidden") === "1",
            preview: params.get("preview") || ""
        };
    }

    update(state, { push = false } = {}) {
        const url = this.#url(state);
        if (url === `${location.pathname}${location.search}`)
            return;
        if (push) history.pushState(null, "", url);
        else history.replaceState(null, "", url);
        this.#emit();
    }

    #url(state) {
        const params = new URLSearchParams();
        if (state.path) params.set("path", state.path);
        if (state.q) params.set("q", state.q);
        if (state.in === "content") params.set("in", "content");
        if (state.sort && state.sort !== "name") params.set("sort", state.sort);
        if (state.order && state.order !== "asc") params.set("order", state.order);
        if (state.hidden) params.set("hidden", "1");
        if (state.preview) params.set("preview", state.preview);
        const query = params.toString();
        return query ? `/?${query}` : "/";
    }

    #emit() {
        for (const listener of this.#listeners)
            listener(this.read());
    }
}
