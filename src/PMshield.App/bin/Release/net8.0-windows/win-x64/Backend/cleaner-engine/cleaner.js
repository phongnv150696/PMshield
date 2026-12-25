'use strict';

// Execution phase: takes a completed analysis plan and deletes exactly what was planned.
// Ported from FluentCleaner.Core (Services/CleaningService.cs) - MIT License.

const fs = require('fs');
const path = require('path');
const {
    AbortError,
    buildFileExclusions,
    buildRegistryExclusions,
    isFileExcluded,
    isRegistryPathExcluded
} = require('./analyzer');

function tryUnlink(filePath) {
    try {
        fs.unlinkSync(filePath);
        return true;
    } catch (e) {
        // read-only files (git objects, go module cache, ...) - clear the attribute and retry once
        try {
            const st = fs.lstatSync(filePath);
            if (st.isFile()) {
                fs.chmodSync(filePath, 0o666);
                fs.unlinkSync(filePath);
                return true;
            }
        } catch (e2) {}
        return false;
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
    const entries = (plan.entries || []).filter(e => !e.entry.volumeCache);
    let lastReport = 0;

    for (let ei = 0; ei < entries.length; ei++) {
        const pe = entries[ei];
        const entry = pe.entry;
        const stat = { id: entry.id, bytes: 0, files: 0, regs: 0, skipped: 0 };
        const fileExclusions = buildFileExclusions(entry, globalExclusions, expander);
        const regExclusions = buildRegistryExclusions(entry, globalExclusions);

        for (const f of (pe.files || [])) {
            if (signal && signal.aborted) throw new AbortError();
            const fp = f && f.path ? f.path : f;
            if (!fp) continue;
            if (isFileExcluded(fp, fileExclusions) || isProtectedPath(fp)) continue;
            let st;
            try { st = fs.lstatSync(fp); } catch (e) { stat.skipped++; totals.skippedFiles++; continue; }
            let realPath;
            try { realPath = fs.realpathSync.native(fp); } catch (e) {}
            if (!st.isFile() || st.isSymbolicLink() || !realPath ||
                path.resolve(realPath).toLowerCase() !== path.resolve(fp).toLowerCase() ||
                st.size !== f.size || st.mtimeMs !== f.mtime || st.ino !== f.ino) {
                stat.skipped++;
                totals.skippedFiles++;
                continue;
            }
            const size = st.size;
            if (tryUnlink(fp)) {
                stat.files++;
                stat.bytes += size;
                totals.deletedFiles++;
                totals.freedBytes += size;
            } else {
                stat.skipped++;
                totals.skippedFiles++;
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

        // Registry: only items that still exist and are not excluded right now.
        const regItems = (pe.regs || []).filter(r => r && r.path && !isRegistryPathExcluded(r.path, regExclusions));
        if (regItems.length > 0 && typeof deleteRegistryItems === 'function') {
            if (signal && signal.aborted) throw new AbortError();
            const payload = regItems.map(r => ({ path: r.path, value: r.value === undefined ? null : r.value }));
            let flags = [];
            try { flags = await deleteRegistryItems(payload, regExclusions); } catch (e) { flags = []; }
            for (let i = 0; i < payload.length; i++) {
                if (flags[i]) { stat.regs++; totals.deletedRegs++; }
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

    return Object.assign({ entryStats }, totals);
}

module.exports = { cleanPlan, pruneEmptyDirs };
