const NS = "http://www.w3.org/2000/svg";

const FOLDER = "M3 6.5A1.5 1.5 0 0 1 4.5 5H9l2 2h8.5A1.5 1.5 0 0 1 21 8.5v9A1.5 1.5 0 0 1 19.5 19h-15A1.5 1.5 0 0 1 3 17.5v-11Z";
const FILE = "M7 3.5h6.1L19 9.3V20.5H7v-17Zm6 .8V9h4.4";

export function createIcon(kind) {
    const svg = document.createElementNS(NS, "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("class", kind === "directory" ? "icon dir" : "icon file");
    svg.setAttribute("aria-hidden", "true");
    const path = document.createElementNS(NS, "path");
    path.setAttribute("d", kind === "directory" ? FOLDER : FILE);
    if (kind === "directory") {
        path.setAttribute("fill", "#c9922a");
    } else {
        path.setAttribute("fill", "none");
        path.setAttribute("stroke", "#5c564e");
        path.setAttribute("stroke-width", "1.6");
        path.setAttribute("stroke-linejoin", "round");
    }
    svg.append(path);
    return svg;
}
