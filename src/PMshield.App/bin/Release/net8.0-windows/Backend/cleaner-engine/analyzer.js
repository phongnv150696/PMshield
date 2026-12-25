'use strict';

// Read-only analysis phase: walks FileKeys / RegKeys and builds a deletion plan without
// touching anything on disk or in the registry.
// Ported from FluentCleaner.Core (Services/CleaningService.cs) - MIT License.

const fs = require('fs');
const fsp = fs.promises;
const path = require('path');
const { wildcardMatch } = require('./path-expander');
const { parseExcludeKey } = require('./parser');

class AbortError extends Error {
    constructor() {
        super('Analysis cancelled');
        this.name = 'AbortError';
        this.code = 'ABORT_ERR';
    }
}

function normLower(p) {
    return String(p || '').replace(/\//g, '\\').replace(/\\+$/, '').toLowerCase();
}

function splitHiveSubKey(p) {
    const s = String(p || '').trim();
    const idx = s.indexOf('\\');
    if (idx < 0) return { hive: s.toUpperCase(), subKey: '' };
    return { hive: s.slice(0, idx).toUpperCase(), subKey: s.slice(idx + 1) };
}

const HIVE_ALIASES = {
    HKEY_CURRENT_USER: 'HKCU',
    HKEY_LOCAL_MACHINE: 'HKLM',
    HKEY_USERS: 'HKU',
    HKEY_CURRENT_CONFIG: 'HKCC',
    HKEY_CLASSES_ROOT: 'HKCR'
};

function normalizeRegPath(p) {
    const { hive, subKey } = splitHiveSubKey(String(p || '').trim());
    const h = HIVE_ALIASES[hive] || hive;
    if (!subKey) return h;
    const cleanSub = subKey.split('\\').filter(Boolean).join('\\');
    return cleanSub ? h + '\\' + cleanSub : h;
}

function isSameOrChild(child, parent) {
    const c = String(child || '').toLowerCase();
    const p = String(parent || '').toLowerCase();
    if (!p) return false;
    return c === p || c.startsWith(p + '\\');
}

function isRegistryPathExcluded(keyPath, exclusionList) {
    const normalized = normalizeRegPath(keyPath);
    return (exclusionList || []).some(ex => isSameOrChild(normalized, ex));
}

function buildFileExclusions(entry, globalExclusions, expander) {
    const rules = [];
    const all = (entry.excludeKeys || []).concat((globalExclusions || []).map(parseExcludeKey));
    for (const ex of all) {
        if (!ex || ex.type === 'REG' || !ex.path) continue;
        let resolved = [];
        try { resolved = expander.resolvePaths(ex.path); } catch (e) { resolved = []; }
        for (const p of resolved) {
            const clean = String(p).replace(/[\\/]+$/, '');
            rules.push({
                dirPrefix: clean + '\\',
                dirPrefixLower: (clean + '\\').toLowerCase(),
                pattern: (ex.pattern === null || ex.pattern === undefined || ex.pattern === '') ? null : ex.pattern
            });
        }
    }
    return rules;
}

function buildRegistryExclusions(entry, globalExclusions) {
    const out = [];
    const seen = new Set();
    const all = (entry.excludeKeys || []).concat((globalExclusions || []).map(parseExcludeKey));
    for (const ex of all) {
        if (!ex || ex.type !== 'REG' || !ex.path) continue;
        const n = normalizeRegPath(ex.path);
        if (!n) continue;
        const k = n.toLowerCase();
        if (seen.has(k)) continue;
        seen.add(k);
        out.push(n);
    }
    return out;
}

function isFileExcluded(filePath, rules) {
    const lower = String(filePath).toLowerCase();
    for (const rule of rules) {
        if (!lower.startsWith(rule.dirPrefixLower)) continue;
        if (rule.pattern === null) return true;
        if (/[*?]/.test(rule.pattern)) {
            if (wildcardMatch(rule.pattern, path.basename(filePath))) return true;
        } else {
            const rel = filePath.slice(rule.dirPrefix.length);
            if (rel.toLowerCase() === rule.pattern.toLowerCase()) return true;
        }
    }
    return false;
}

function matchesAnyPattern(patterns, name) {
    for (const p of patterns) {
        if (wildcardMatch(p, name)) return true;
    }
    return false;
}

function createTicker(signal) {
    let lastYield = Date.now();
    let ops = 0;
    return async function tick(force) {
        if (signal && signal.aborted) throw new AbortError();
        ops++;
        if (force || ops >= 25 || Date.now() - lastYield >= 12) {
            ops = 0;
            lastYield = Date.now();
            await new Promise(r => setImmediate(r));
            if (signal && signal.aborted) throw new AbortError();
        }
    };
}

async function enumerateFilesSafe(root, patterns, exclusions, recurse, tick, out) {
    const scanRootLower = (root.replace(/[\\/]+$/, '') + '\\').toLowerCase();
    for (const rule of exclusions) {
        if (rule.pattern === null && scanRootLower.startsWith(rule.dirPrefixLower)) return;
    }
    async function walk(dir) {
        await tick();
        let dirents;
        try { dirents = await fsp.readdir(dir, { withFileTypes: true }); } catch (e) { return; }
        const subdirs = [];
        for (const d of dirents) {
            if (d.isSymbolicLink()) continue; // never follow junctions / symlinks
            if (d.isFile()) {
                if (matchesAnyPattern(patterns, d.name)) out.push(path.join(dir, d.name));
            } else if (d.isDirectory() && recurse) {
                subdirs.push(path.join(dir, d.name));
            }
        }
        for (const sd of subdirs) {
            await walk(sd);
        }
    }
    await walk(root);
}

function parsePatterns(fileKey) {
    const raw = String(fileKey.pattern || '*.*');
    const arr = raw.split(';').map(s => s.trim()).filter(Boolean);
    return arr.length ? arr : ['*.*'];
}

/**
 * Analyze a list of entries (read-only).
 * @param {Array} entries
 * @param {object} opts
 */
async function analyzeEntries(entries, opts) {
    const expander = opts.expander;
    const globalExclusions = opts.globalExclusions || [];
    const isProtectedPath = opts.isProtectedPath || (() => false);
    const registryExistsMany = opts.registryExistsMany;
    const signal = opts.signal;
    const onProgress = opts.onProgress || (() => {});
    const tick = createTicker(signal);

    // Next registry key that could exist - resolved in ONE batched call at the end.
    const candidates = [];
    const candidateIndex = new Map();
    const results = [];
    let processedBytes = 0;

    const addCandidate = (pushTarget, keyPath, valueName) => {
        const id = keyPath.toLowerCase() + '|' + (valueName === null || valueName === undefined ? '' : valueName.toLowerCase());
        let idx = candidateIndex.get(id);
        if (idx === undefined) {
            idx = candidates.length;
            candidateIndex.set(id, idx);
            candidates.push({ keyPath, valueName: valueName === undefined ? null : valueName });
        }
        pushTarget.push({ idx, keyPath, valueName: valueName === undefined ? null : valueName });
    };

    for (let ei = 0; ei < entries.length; ei++) {
        if (signal && signal.aborted) throw new AbortError();
        const entry = entries[ei];
        const pendingRegs = [];
        const res = {
            entry,
            files: [],
            regs: [],
            pruneDirs: [],
            bytes: 0,
            fileCount: 0,
            regCount: 0,
            regExclusions: buildRegistryExclusions(entry, globalExclusions)
        };
        const fileExclusions = buildFileExclusions(entry, globalExclusions, expander);
        const seenFiles = new Set();
        const lastReport = { t: 0 };

        for (const fk of entry.fileKeys) {
            let resolvedDirs = [];
            try { resolvedDirs = expander.resolvePaths(fk.path); } catch (e) { resolvedDirs = []; }
            const recurse = fk.flag === 'RECURSE' || fk.flag === 'REMOVESELF';
            if (fk.flag === 'REMOVESELF') {
                for (const d of resolvedDirs) {
                    try {
                        const st = fs.lstatSync(d);
                        if (st.isDirectory() && !st.isSymbolicLink()) res.pruneDirs.push(d);
                    } catch (e) {}
                }
            }
            const patterns = parsePatterns(fk);
            for (const dir of resolvedDirs) {
                let st;
                try { st = await fsp.lstat(dir); } catch (e) { continue; }
                if (st.isSymbolicLink() || !st.isDirectory()) continue;
                const found = [];
                try {
                    await enumerateFilesSafe(dir, patterns, fileExclusions, recurse, tick, found);
                } catch (e) {
                    if (e instanceof AbortError) throw e;
                    continue;
                }
                for (const fp of found) {
                    const lower = fp.toLowerCase();
                    if (seenFiles.has(lower)) continue;
                    if (isFileExcluded(fp, fileExclusions)) continue;
                    if (isProtectedPath(fp)) continue;
                    let fst;
                    try { fst = await fsp.lstat(fp); } catch (e) { continue; }
                    if (!fst.isFile() || fst.isSymbolicLink()) continue;
                    seenFiles.add(lower);
                    res.files.push({ path: fp, size: fst.size, mtime: fst.mtimeMs, ino: fst.ino });
                    res.bytes += fst.size;
                    res.fileCount++;
                    processedBytes += fst.size;
                    const now = Date.now();
                    if (now - lastReport.t > 90) {
                        lastReport.t = now;
                        onProgress({
                            phase: 'analyze', index: ei + 1, total: entries.length,
                            entryId: entryId(entry), entryName: entry.name,
                            files: res.fileCount, bytes: res.bytes, totalBytes: processedBytes, currentPath: dir
                        });
                    }
                }
            }
        }

        for (const rk of entry.regKeys) {
            const keyPath = String(rk.keyPath || '').trim();
            if (!keyPath) continue;
            if (isRegistryPathExcluded(keyPath, res.regExclusions)) continue;
            addCandidate(pendingRegs, keyPath, rk.valueName === undefined ? null : rk.valueName);
        }
        res._pendingRegs = pendingRegs;
        results.push(res);
        onProgress({
            phase: 'analyze', index: ei + 1, total: entries.length,
            entryId: entryId(entry), entryName: entry.name,
            files: res.fileCount, bytes: res.bytes, totalBytes: processedBytes
        });
    }

    // Resolve every candidate registry key/value with one batched check.
    let existsFlags = [];
    if (candidates.length > 0 && typeof registryExistsMany === 'function') {
        try { existsFlags = await registryExistsMany(candidates); } catch (e) { existsFlags = []; }
    }
    for (const res of results) {
        for (const cand of (res._pendingRegs || [])) {
            if (existsFlags[cand.idx]) {
                res.regs.push({ path: cand.keyPath, value: cand.valueName === null ? null : cand.valueName });
                res.regCount++;
            }
        }
        delete res._pendingRegs;
    }

    return { results, candidatesChecked: candidates.length };
}

// Stable-ish id helper: entry.id is assigned by the service before analysis.
function entryId(entry) {
    return entry.id || ('c' + entry.idx);
}

module.exports = {
    analyzeEntries,
    AbortError,
    buildFileExclusions,
    buildRegistryExclusions,
    isFileExcluded,
    isRegistryPathExcluded,
    normalizeRegPath,
    isSameOrChild,
    normLower
};
