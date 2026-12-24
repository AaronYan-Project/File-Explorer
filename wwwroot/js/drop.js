import { joinPath } from "./format.js";

export class FolderDrop {
    constructor(api) {
        this.api = api;
    }

    async save(dataTransfer, destPath, onProgress) {
        const entries = [];
        if (dataTransfer.items) {
            for (const item of dataTransfer.items) {
                const entry = item.webkitGetAsEntry?.();
                if (entry) entries.push(entry);
            }
        }

        const hasDirectory = entries.some((entry) => entry.isDirectory);
        if (!hasDirectory) {
            const files = [...dataTransfer.files];
            if (files.length === 0) return [];
            return this.api.upload(destPath, files, onProgress);
        }

        const results = [];
        let done = 0;
        const total = await countFiles(entries);
        const report = () => onProgress?.(total === 0 ? 1 : done / total);
        for (const entry of entries)
            await this.#writeEntry(entry, destPath, results, () => { done++; report(); });
        return results;
    }

    async #writeEntry(entry, destPath, results, onFile) {
        if (entry.isFile) {
            const file = await fileFromEntry(entry);
            const saved = await this.api.upload(destPath, [file]);
            results.push(...saved);
            onFile();
            return;
        }
        if (!entry.isDirectory) return;

        try {
            await this.api.createFolder(destPath, entry.name, true);
        } catch (error) {
            results.push({ path: joinPath(destPath, entry.name), ok: false, error: error.message });
            return;
        }

        const children = await readAllEntries(entry);
        const childPath = joinPath(destPath, entry.name);
        for (const child of children)
            await this.#writeEntry(child, childPath, results, onFile);
    }
}

function fileFromEntry(entry) {
    return new Promise((resolve, reject) => entry.file(resolve, reject));
}

function readAllEntries(directory) {
    return new Promise((resolve, reject) => {
        const reader = directory.createReader();
        const all = [];
        const read = () => {
            reader.readEntries((batch) => {
                if (batch.length === 0) resolve(all);
                else {
                    all.push(...batch);
                    read();
                }
            }, reject);
        };
        read();
    });
}

async function countFiles(entries) {
    let count = 0;
    for (const entry of entries) {
        if (entry.isFile) count++;
        else if (entry.isDirectory) {
            const children = await readAllEntries(entry);
            count += await countFiles(children);
        }
    }
    return count;
}
