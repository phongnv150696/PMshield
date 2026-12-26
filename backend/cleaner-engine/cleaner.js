'use strict';

// Execution phase: takes a completed analysis plan and deletes exactly what was planned.
// Ported from FluentCleaner.Core (Services/CleaningService.cs) - MIT License.

const fs = require('fs');
const fsp = fs.promises;
const path = require('path');
const {
    AbortError,
    buildFileExclusions,
    buildRegistryExclusions,
    isFileExcluded,
    isRegistryPathExcluded
} = require('./analyzer');

async function deletePlannedFile(file, fileExclusions, isProtectedPath) {
    const fp = file.path;
    if (isFileExcluded(fp, fileExclusions) || isProtectedPath(fp)) return 'other';
    try {
        const st = await fsp.lstat(fp);
        if (!st.isFile() || st.isSymbolicLink() || st.size !== file.size ||
            st.mtimeMs !== file.mtime || st.ino !== file.ino) return 'changed';
        const realPath = await fsp.realpath(fp);
        if (path.resolve(realPath).toLowerCase() !== path.resolve(fp).toLowerCase()) return 'changed';
        try {
            await fsp.unlink(fp);
        } catch (error) {
            // Only retry if the matching file is read-only and deletion was denied.
            if ((st.mode & 0o200) !== 0 || !['EPERM', 'EACCES'].includes(error.code)) throw error;
            const current = await fsp.lstat(fp);
            if (!current.isFile() || current.ino !== st.ino || current.size !== st.size ||
                current.mtimeMs !== st.mtimeMs) return 'changed';
            await fsp.chmod(fp, 0o666);
            await fsp.unlink(fp);
        }
        return null;
    } catch (error) {
        if (error.code === 'EBUSY') return 'locked';
        if (error.code === 'EPERM' || error.code === 'EACCES') return 'denied';
        return 'other';
    }
}

function pruneEmptyDirs(rootDir) {
    let st;
    try { st = fs.lstatSync(rootDir); } catch (e) { return; }
    if (st.isSymbolicLink() || !st.isDirectory()) return;
    const dirs = [];
    const walk = (dir) => {
        let entries;
        try { entries = fs.readdirSync(dir, { withFileTypes: true }); } catch (e) { return; }
        for (const d of entries) {
            if (d.isSymbolicLink() || !d.isDirectory()) continue;
            const full = path.join(dir, d.name);
            dirs.push(full);
            walk(full);
        }
    };
    try { walk(rootDir); } catch (e) {}
    dirs.sort((a, b) => b.length - a.length);
    for (const d of dirs) {
        try {
            if (fs.readdirSync(d).length === 0) fs.rmdirSync(d);
        } catch (e) {}
    }
    try {
        if (fs.readdirSync(rootDir).length === 0) fs.rmdirSync(rootDir);
    } catch (e) {}
}

/**
 * Delete files / registry items listed in a plan.
 * @param {object} plan  { entries: [{ entry, files, regs, pruneDirs }] }
 * @param {object} opts  { expander, globalExclusions, isProtectedPath, deleteRegistryItems, signal, onProgress }
 */
async function cleanPlan(plan, opts) {
    const expander = opts.expander;
    const globalExclusions = opts.globalExclusions || [];
    const isProtectedPath = opts.isProtectedPath || (() => false);
    const deleteRegistryItems = opts.deleteRegistryItems;
    const signal = opts.signal;
    const onProgress = opts.onProgress || (() => {});

    const totals = { freedBytes: 0, deletedFiles: 0, deletedRegs: 0, skippedFiles: 0 };
    const entryStats = [];
    const skipReasons = { locked: 0, changed: 0, denied: 0, other: 0 };
    const pendingRegistry = [];
    const entries = (plan.entries || []).filter(e => !e.entry.volumeCache);
    let lastReport = 0;

    for (let ei = 0; ei < entries.length; ei++) {
        const pe = entries[ei];
        const entry = pe.entry;
        const stat = { id: entry.id, bytes: 0, files: 0, regs: 0, skipped: 0 };
        const fileExclusions = buildFileExclusions(entry, globalExclusions, expander);
        const regExclusions = buildRegistryExclusions(entry, globalExclusions);

        const files = pe.files || [];
        const batchSize = 8;
        for (let offset = 0; offset < files.length; offset += batchSize) {
            if (signal && signal.aborted) throw new AbortError();
            const batch = files.slice(offset, offset + batchSize);
            const failures = await Promise.all(batch.map(file => deletePlannedFile(file, fileExclusions, isProtectedPath)));
            for (let i = 0; i < batch.length; i++) {
                const reason = failures[i];
                if (reason === null) {
                    stat.files++;
                    stat.bytes += batch[i].size;
                    totals.deletedFiles++;
                    totals.freedBytes += batch[i].size;
                } else {
                    stat.skipped++;
                    totals.skippedFiles++;
                    skipReasons[reason]++;
                }
            }
            const now = Date.now();
            if (now - lastReport > 90) {
                lastReport = now;
                onProgress({
                    phase: 'clean', index: ei + 1, total: entries.length,
                    entryId: entry.id, entryName: entry.name,
                    files: totals.deletedFiles, bytes: totals.freedBytes
                });
            }
        }

        for (const reg of pe.regs || []) {
            if (reg && reg.path && !isRegistryPathExcluded(reg.path, regExclusions)) {
                pendingRegistry.push({
                    item: { path: reg.path, value: reg.value ?? null, exclusions: regExclusions },
                    stat
                });
            }
        }

        // REMOVESELF: prune directories that are empty after cleaning.
        for (const d of (pe.pruneDirs || [])) {
            try { pruneEmptyDirs(d); } catch (e) {}
        }

        entryStats.push(stat);
        onProgress({
            phase: 'clean', index: ei + 1, total: entries.length,
            entryId: entry.id, entryName: entry.name,
            files: totals.deletedFiles, bytes: totals.freedBytes
        });
    }

    // The PowerShell helper accepts per-item exclusions, avoiding a process launch per rule.
    if (pendingRegistry.length > 0 && typeof deleteRegistryItems === 'function') {
        if (signal && signal.aborted) throw new AbortError();
        onProgress({ phase: 'clean', step: 'registry', done: 0, total: pendingRegistry.length });
        const payload = pendingRegistry.map(target => target.item);
        let flags = [];
        try {
            flags = await deleteRegistryItems(payload, [], (done, total) =>
                onProgress({ phase: 'clean', step: 'registry', done, total }));
        } catch (e) {}
        for (let i = 0; i < pendingRegistry.length; i++) {
            if (flags[i]) {
                pendingRegistry[i].stat.regs++;
                totals.deletedRegs++;
            }
        }
    }
    return Object.assign({ entryStats, skipReasons }, totals);
}

module.exports = { cleanPlan, pruneEmptyDirs };
