export function formatBytes(bytes) {
    if (bytes == null) return "—";
    const size = Number(bytes);
    if (!Number.isFinite(size)) return "—";
    if (size < 1024) return `${size} B`;
    const units = ["KB", "MB", "GB", "TB"];
    let value = size / 1024;
    let index = 0;
    while (value >= 1024 && index < units.length - 1) {
        value /= 1024;
        index++;
    }
    const digits = value >= 10 ? 0 : 1;
    return `${value.toFixed(digits)} ${units[index]}`;
}

export function formatBytesExact(bytes) {
    if (bytes == null) return "—";
    return `${formatBytes(bytes)} (${Number(bytes).toLocaleString()} bytes)`;
}

export function formatDate(iso) {
    if (!iso) return "—";
    const date = new Date(iso);
    if (Number.isNaN(date.getTime())) return "—";
    return new Intl.DateTimeFormat(undefined, {
        year: "numeric",
        month: "short",
        day: "numeric",
        hour: "numeric",
        minute: "2-digit"
    }).format(date);
}

export function parentOf(path) {
    if (!path) return "";
    const index = path.lastIndexOf("/");
    return index < 0 ? "" : path.slice(0, index);
}

export function baseName(path) {
    if (!path) return "";
    const index = path.lastIndexOf("/");
    return index < 0 ? path : path.slice(index + 1);
}

export function joinPath(directory, name) {
    return directory ? `${directory}/${name}` : name;
}

export async function copyText(text) {
    try {
        await navigator.clipboard.writeText(text);
        return;
    } catch {
        const input = document.createElement("textarea");
        input.value = text;
        input.setAttribute("readonly", "");
        input.style.position = "fixed";
        input.style.left = "-999px";
        document.body.append(input);
        input.select();
        document.execCommand("copy");
        input.remove();
    }
}
