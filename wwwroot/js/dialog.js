/**
 * Modal dialog. The whole card — title, body, error, and actions — lives in the
 * <dialog> element. Toolbar buttons are the triggers that call open().
 */
export class Dialog {
    #options = null;
    #error = null;

    constructor(element) {
        this.el = element;
        this.el.addEventListener("cancel", (event) => {
            event.preventDefault();
            this.close();
        });
    }

    get isOpen() {
        return this.el.open;
    }

    open(options) {
        this.#options = options;
        this.#render();
        if (!this.el.open)
            this.el.showModal();
        const field = this.el.querySelector("input, select, textarea");
        (field || this.el.querySelector(".confirm"))?.focus();
        if (field instanceof HTMLInputElement && field.type === "text")
            field.select();
    }

    close() {
        if (this.el.open)
            this.el.close();
    }

    showError(message) {
        if (!this.#error) return;
        this.#error.hidden = !message;
        this.#error.textContent = message || "";
    }

    #render() {
        const options = this.#options;
        this.el.replaceChildren();
        const form = document.createElement("form");
        form.className = "dialog-card";

        const title = document.createElement("h2");
        title.id = "dialog-title";
        title.textContent = options.title;
        this.el.setAttribute("aria-labelledby", "dialog-title");

        const error = document.createElement("p");
        error.className = "dialog-error";
        error.hidden = true;
        this.#error = error;

        const body = document.createElement("div");
        body.className = "dialog-body";
        body.append(options.body);

        const actions = document.createElement("div");
        actions.className = "dialog-actions";
        const cancel = document.createElement("button");
        cancel.type = "button";
        cancel.className = "btn";
        cancel.textContent = options.cancelLabel || "Cancel";
        cancel.addEventListener("click", () => this.close());

        const confirm = document.createElement("button");
        confirm.type = "submit";
        confirm.className = options.danger ? "btn danger confirm" : "btn primary confirm";
        confirm.textContent = options.confirmLabel || "OK";

        actions.append(cancel, confirm);
        form.append(title, error, body, actions);
        form.addEventListener("submit", async (event) => {
            event.preventDefault();
            this.showError("");
            if (!options.onConfirm) {
                this.close();
                return;
            }
            confirm.disabled = true;
            cancel.disabled = true;
            try {
                const keepOpen = await options.onConfirm() === false;
                if (keepOpen) {
                    confirm.disabled = false;
                    cancel.disabled = false;
                    return;
                }
                this.close();
            } catch (err) {
                confirm.disabled = false;
                cancel.disabled = false;
                this.showError(err.message || "Something went wrong.");
            }
        });
        this.el.append(form);
    }
}
