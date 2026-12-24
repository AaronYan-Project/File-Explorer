export class VirtualList {
    #items = [];
    #rowHeight;
    #overscan;
    #renderRow;
    #container;
    #spacer;
    #window;

    constructor(container, { rowHeight = 40, overscan = 8, renderRow }) {
        this.#container = container;
        this.#rowHeight = rowHeight;
        this.#overscan = overscan;
        this.#renderRow = renderRow;
        container.replaceChildren();
        this.#spacer = document.createElement("div");
        this.#spacer.className = "v-spacer";
        this.#window = document.createElement("div");
        this.#window.className = "v-window";
        this.#spacer.append(this.#window);
        container.append(this.#spacer);
        container.addEventListener("scroll", () => this.#paint(), { passive: true });
        if (typeof ResizeObserver !== "undefined")
            new ResizeObserver(() => this.#paint()).observe(container);
    }

    get scrollElement() {
        return this.#container;
    }

    setRowHeight(height) {
        if (this.#rowHeight === height) return;
        this.#rowHeight = height;
        this.#spacer.style.height = `${this.#items.length * height}px`;
        this.#paint();
    }

    setItems(items) {
        this.#items = items;
        this.#spacer.style.height = `${items.length * this.#rowHeight}px`;
        this.#paint();
    }

    refresh() {
        this.#paint();
    }

    scrollToIndex(index) {
        const top = index * this.#rowHeight;
        const bottom = top + this.#rowHeight;
        const viewTop = this.#container.scrollTop;
        const viewBottom = viewTop + this.#container.clientHeight;
        if (top < viewTop) this.#container.scrollTop = top;
        else if (bottom > viewBottom) this.#container.scrollTop = bottom - this.#container.clientHeight;
        this.#paint();
    }

    #paint() {
        const count = this.#items.length;
        const viewHeight = this.#container.clientHeight || 1;
        const scrollTop = this.#container.scrollTop;
        let start = Math.floor(scrollTop / this.#rowHeight) - this.#overscan;
        let end = Math.ceil((scrollTop + viewHeight) / this.#rowHeight) + this.#overscan;
        if (start < 0) start = 0;
        if (end > count) end = count;
        this.#window.style.transform = `translateY(${start * this.#rowHeight}px)`;

        const fragment = document.createDocumentFragment();
        for (let index = start; index < end; index++) {
            const row = this.#renderRow(this.#items[index], index);
            row.style.height = `${this.#rowHeight}px`;
            fragment.append(row);
        }
        this.#window.replaceChildren(fragment);
    }
}
