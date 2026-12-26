'use strict';

// Cleaner service: loads Winapp2.ini rules, detects installed apps, analyzes (read-only)
// and cleans what was analyzed. Ported / inspired by FluentCleaner.Core (MIT License).

const fs = require('fs');
const path = require('path');
const os = require('os');
const { parseIni, parseExcludeKey } = require('./parser');
const { PathExpander } = require('./path-expander');
const { resolveCategory } = require('./categories');
const { analyzeEntries, AbortError, isSameOrChild } = require('./analyzer');
const { cleanPlan } = require('./cleaner');
const { detectRegistryKeys, deleteRegistryItems } = require('./registry-client');

const ANALYSIS_MAX_AGE_MS = 60_000;

function formatBytes(b) {
    b = Number(b) || 0;
    if (b >= 1073741824) return (b / 1073741824).toFixed(2) + ' GB';
    if (b >= 1048576) return (b / 1048576).toFixed(2) + ' MB';
    if (b >= 1024) return (b / 1024).toFixed(1) + ' KB';
    return b + ' B';
}

function normDir(p) {
    return String(p || '').replace(/\//g, '\\').replace(/\\+$/, '').toLowerCase();
}

// Extra safety net for non-technical users: Winapp2 marks these Default=True, but silently
// wiping them during a routine "junk" clean would surprise or hurt people. They stay
// available in Advanced mode, never pre-selected in the normal one.
const CAUTION_RULES = [
    { re: /^Windows Recycle Bin$/i, reason: 'Thùng rác: xóa vĩnh viễn mọi tệp còn trong Thùng rác (không thể khôi phục).' },
    { re: /^Microsoft Visual Studio Installation Packages$/i, reason: 'Gói cài đặt Visual Studio: xóa xong sẽ không sửa / gỡ cài đặt Visual Studio được nữa.' },
    { re: /Web Browsing History( Backups)?$/i, reason: 'Lịch sử duyệt web: xóa lịch sử duyệt web và địa chỉ đã ghé của trình duyệt.' },
    { re: /^Microsoft Visual Studio Backups$/i, reason: 'Xóa bản sao lưu dự án Visual Studio trong thư mục Documents.' },
    { re: /Incomplete Downloads$/i, reason: 'Tệp đang tải dở: xóa sẽ làm hỏng lượt tải đang thực hiện.' }
];

function cautionReasonFor(name) {
    for (const r of CAUTION_RULES) {
        if (r.re.test(String(name || '').trim())) return r.reason;
    }
    return '';
}

function createCleanerService(options) {
    const dataDir = options.dataDir;
    fs.mkdirSync(dataDir, { recursive: true });
    const iniPath = options.iniPath || path.join(__dirname, '..', 'cleaner', 'Winapp2.ini');
    const emit = typeof options.emit === 'function' ? options.emit : () => {};
    const expander = new PathExpander(process.env);
    const settingsFile = path.join(dataDir, 'settings.json');
    const historyFile = path.join(dataDir, 'history.json');

    let allEntries = null;
    let catalogLoaded = false;
    let rulesVersion = '';
    let activeAbort = null;
    let activePlan = null;
    const detectRegCache = new Map();
    const detectFileCache = new Map();
    // Per-entry analysis cache: toggling a checkbox only scans the newly selected entries.
    const analysisCache = new Map();
    let analysisExclusions;

    // ---- built-in safety net: paths we never delete -------------------------
    const env = process.env;
    const home = env.USERPROFILE || os.homedir() || '';
    const sysDrive = (env.SystemDrive || 'C:').replace(/[\\/]+$/, '');
    const winDir = env.SystemRoot || env.windir || 'C:\\Windows';
    const appDirLower = normDir(options.appDir || path.join(__dirname, '..'));
    const protectedDirs = new Set([
        normDir(home), normDir(path.join(home, 'AppData')), normDir(path.join(home, 'AppData', 'Local')),
        normDir(path.join(home, 'AppData', 'LocalLow')), normDir(path.join(home, 'AppData', 'Roaming')),
        normDir(winDir), normDir(path.join(winDir, 'System32')), normDir(path.join(winDir, 'SysWOW64')),
        normDir(env.ProgramFiles || 'C:\\Program Files'), normDir(env['ProgramFiles(x86)'] || 'C:\\Program Files (x86)'),
        normDir(env.ProgramData || 'C:\\ProgramData'), normDir(sysDrive + '\\Users'),
        normDir(sysDrive + '\\'), 'c:', 'd:', 'e:', 'f:', 'g:', 'h:'
    ].filter(Boolean));

    function isProtectedPath(p) {
        const raw = String(p || '');
        const lower = raw.replace(/\//g, '\\').toLowerCase();
        if (!/^[a-z]:\\/.test(lower)) return true; // only local absolute paths
        if (lower.includes('\\indexeddb\\chrome-extension_')) return true; // browser extension databases
        if (appDirLower && (lower === appDirLower || lower.startsWith(appDirLower + '\\'))) return true;
        const parent = normDir(path.dirname(raw));
        if (protectedDirs.has(parent)) return true;
        return false;
    }

    // ---- settings / history -------------------------------------------------
    function getSettings() {
        try {
            const parsed = JSON.parse(fs.readFileSync(settingsFile, 'utf8'));
            const arr = Array.isArray(parsed.globalExclusions) ? parsed.globalExclusions.filter(x => typeof x === 'string') : [];
            return { globalExclusions: arr };
        } catch (e) {
            return { globalExclusions: [] };
        }
    }

    function setSettings(patch) {
        const current = getSettings();
        const next = { globalExclusions: current.globalExclusions.slice() };
        if (patch && patch.globalExclusions !== undefined) {
            if (!Array.isArray(patch.globalExclusions)) return { success: false, error: 'Danh sách loại trừ không hợp lệ.' };
            const invalid = [];
            const lines = [];
            for (const raw of patch.globalExclusions) {
                const line = String(raw || '').trim();
                if (!line || line.startsWith(';') || line.startsWith('#')) continue;
                const m = /^(FILE|PATH|REG)\|/i.exec(line);
                const parsed = m ? parseExcludeKey(line) : null;
                if (!m || !parsed || !parsed.path) { invalid.push(line); continue; }
                if (line.length > 600) { invalid.push(line.slice(0, 40) + '…'); continue; }
                if (!lines.includes(line)) lines.push(line);
                if (lines.length >= 300) break;
            }
            if (invalid.length > 0) {
                return { success: false, error: 'Có dòng không đúng định dạng (cần bắt đầu bằng FILE|, PATH| hoặc REG|).', invalid };
            }
            next.globalExclusions = lines;
        }
        analysisCache.clear();
        try {
            fs.writeFileSync(settingsFile, JSON.stringify(next, null, 2), 'utf8');
            activePlan = null;
            return { success: true, settings: next };
        } catch (e) {
            return { success: false, error: e.message };
        }
    }

    function getHistory() {
        try {
            const arr = JSON.parse(fs.readFileSync(historyFile, 'utf8'));
            return Array.isArray(arr) ? arr : [];
        } catch (e) {
            return [];
        }
    }

    function saveHistory(entry) {
        try {
            const list = getHistory();
            list.unshift(entry);
            const trimmed = list.slice(0, 50);
            fs.writeFileSync(historyFile, JSON.stringify(trimmed, null, 2), 'utf8');
        } catch (e) {}
    }

    function clearHistory() {
        try { fs.writeFileSync(historyFile, '[]', 'utf8'); return { success: true }; }
        catch (e) { return { success: false, error: e.message }; }
    }

    // ---- registry helpers (cached) -----------------------------------------
    async function registryExistsMany(items) {
        const keys = items.map(it => (it.valueName !== null && it.valueName !== undefined) ? `${it.keyPath}|${it.valueName}` : it.keyPath);
        const missing = [];
        const missingSet = new Set();
        for (const k of keys) {
            const lower = k.toLowerCase();
            if (detectRegCache.has(lower)) continue;
            if (missingSet.has(lower)) continue;
            missingSet.add(lower);
            missing.push(k);
        }
        if (missing.length > 0) {
            const flags = await detectRegistryKeys(missing, (done, total) => {
                emit('cleaner-progress', { phase: 'detect', step: 'registry', done, total });
            });
            for (let i = 0; i < missing.length; i++) detectRegCache.set(missing[i].toLowerCase(), !!flags[i]);
        }
        return keys.map(k => detectRegCache.get(k.toLowerCase()) === true);
    }

    function checkDetectFile(rawPath) {
        const cacheKey = String(rawPath || '').toLowerCase();
        if (detectFileCache.has(cacheKey)) return detectFileCache.get(cacheKey);
        let found = false;
        try {
            found = expander.resolvePaths(rawPath).some(p => {
                try { return fs.existsSync(p); } catch (e) { return false; }
            });
        } catch (e) { found = false; }
        detectFileCache.set(cacheKey, found);
        return found;
    }

    const SPECIAL_DETECT = {
        DET_CHROME: '%LocalAppData%\\Google\\Chrome\\User Data',
        DET_FIREFOX: '%AppData%\\Mozilla\\Firefox',
        DET_THUNDERBIRD: '%AppData%\\Thunderbird',
        DET_OPERA: '%AppData%\\Opera Software\\Opera Stable',
        DET_EDGE: '%LocalAppData%\\Microsoft\\Edge\\User Data',
        DET_WINSTORE: '%LocalAppData%\\Packages'
    };

    // ---- catalog ------------------------------------------------------------
    function loadEntriesFromDisk() {
        if (allEntries) return allEntries;
        let content = '';
        try { content = fs.readFileSync(iniPath, 'utf8'); } catch (e) { content = ''; }
        const vm = /^;\s*Version:\s*(.+)$/mi.exec(content.slice(0, 2000));
        rulesVersion = vm ? vm[1].trim() : '';
        const parsed = parseIni(content, { source: 'Winapp2.ini' });
        parsed.forEach((e, i) => {
            e.id = 'c' + i;
            const cat = resolveCategory(e);
            e.categoryKey = cat.key;
            e.categoryLabel = cat.label;
            e.categoryOrder = cat.order;
            e.installed = false;
            e.cautionReason = cautionReasonFor(e.name);
        });
        parsed.sort((a, b) => (a.categoryOrder - b.categoryOrder) || a.categoryKey.localeCompare(b.categoryKey) || a.name.localeCompare(b.name));
        allEntries = parsed;
        return allEntries;
    }

    async function detectInstalled(entries) {
        // 1) direct file + special detection first (cheap)
        const needRegistry = new Set();
        const specialPending = [];
        for (const e of entries) {
            if (e.volumeCache) { e.installed = false; continue; }
            let decided = false;
            if (e.specialDetect) {
                const code = String(e.specialDetect).toUpperCase();
                if (SPECIAL_DETECT[code]) {
                    e.installed = checkDetectFile(SPECIAL_DETECT[code]);
                    decided = true;
                } else if (code === 'DET_IE') {
                    needRegistry.add('HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\IEXPLORE.EXE');
                    specialPending.push({ e, ie: true });
                    decided = true;
                }
            }
            if (decided) continue;
            for (const df of e.detectFiles) {
                if (checkDetectFile(df)) { e.installed = true; decided = true; break; }
            }
            if (decided) continue;
            for (const dk of e.detectKeys) needRegistry.add(dk);
        }

        // 2) registry detection in batches
        if (needRegistry.size > 0) {
            const keys = Array.from(needRegistry);
            const flags = await detectRegistryKeys(keys, (done, total) => {
                emit('cleaner-progress', { phase: 'detect', step: 'registry', done, total });
            });
            for (let i = 0; i < keys.length; i++) detectRegCache.set(keys[i].toLowerCase(), !!flags[i]);
        }
        const isRegTrue = (k) => detectRegCache.get(String(k).toLowerCase()) === true;
        for (const sp of specialPending) {
            if (sp.ie) sp.e.installed = isRegTrue('HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\IEXPLORE.EXE');
        }
        for (const e of entries) {
            if (e.installed || e.volumeCache) continue;
            for (const dk of e.detectKeys) {
                if (isRegTrue(dk)) { e.installed = true; break; }
            }
        }
    }

    function isNoviceSafe(e) {
        return !!(e.isDefault && !e.warning && !e.cautionReason);
    }

    function publicEntry(e) {
        const safe = isNoviceSafe(e);
        return {
            id: e.id,
            name: e.name,
            categoryKey: e.categoryKey,
            categoryLabel: e.categoryLabel,
            categoryOrder: e.categoryOrder,
            safe,
            isDefault: !!e.isDefault,
            warning: e.warning || '',
            cautionReason: e.cautionReason || '',
            fileRuleCount: e.fileKeys.length,
            regRuleCount: e.regKeys.length,
            rawText: (e.rawText || '').length > 4000 ? (e.rawText || '').slice(0, 4000) + '\n…' : (e.rawText || '')
        };
    }

    async function loadCatalog(includeAll, refresh) {
        const entries = loadEntriesFromDisk();
        if (refresh && catalogLoaded) {
            activePlan = null;
            catalogLoaded = false;
            detectRegCache.clear();
            detectFileCache.clear();
            analysisCache.clear();
            for (const e of entries) e.installed = false;
        }
        if (!catalogLoaded) {
            emit('cleaner-progress', { phase: 'detect', step: 'start', done: 0, total: entries.length });
            await detectInstalled(entries);
            catalogLoaded = true;
            analysisCache.clear();
            emit('cleaner-progress', { phase: 'detect', step: 'done', done: entries.length, total: entries.length });
        }
        const installed = entries.filter(e => e.installed && !e.volumeCache);
        const safeInstalled = installed.filter(isNoviceSafe);
        const selected = includeAll ? installed : safeInstalled;
        return {
            entries: selected.map(publicEntry),
            includeAll: !!includeAll,
            stats: {
                totalRules: entries.length,
                installedCount: installed.length,
                safeCount: safeInstalled.length,
                version: rulesVersion
            }
        };
    }

    async function analyze(ids) {
        if (!catalogLoaded) return { aborted: true, results: {}, totalBytes: 0, totalFiles: 0, totalRegs: 0 };
        if (activeAbort) { try { activeAbort.abort(); } catch (e) {} activeAbort = null; }
        activePlan = null;
        const ac = new AbortController();
        activeAbort = ac;
        const wanted = new Set(Array.isArray(ids) ? ids : []);
        const entries = allEntries.filter(e => wanted.has(e.id) && e.installed && !e.volumeCache);
        const globalExclusions = getSettings().globalExclusions;
        const exclusionsKey = JSON.stringify(globalExclusions);
        if (analysisExclusions !== exclusionsKey) {
            analysisCache.clear();
            analysisExclusions = exclusionsKey;
        }
        const now = Date.now();
        for (const [id, cached] of analysisCache) {
            if (now - cached.savedAt >= ANALYSIS_MAX_AGE_MS) analysisCache.delete(id);
        }
        if (entries.length === 0) {
            if (activeAbort === ac) activeAbort = null;
            return { aborted: false, token: null, results: {}, totalBytes: 0, totalFiles: 0, totalRegs: 0 };
        }
        try {
            const uncached = entries.filter(e => !analysisCache.has(e.id));
            if (uncached.length > 0) {
                const cachedCount = entries.length - uncached.length;
                const res = await analyzeEntries(uncached, {
                    expander,
                    globalExclusions,
                    isProtectedPath,
                    registryExistsMany,
                    signal: ac.signal,
                    onProgress: (p) => {
                        p.total = entries.length;
                        p.index = cachedCount + p.index;
                        emit('cleaner-progress', p);
                    }
                });
                if (ac.signal.aborted) {
                    return { aborted: true, results: {}, totalBytes: 0, totalFiles: 0, totalRegs: 0 };
                }
                const savedAt = Date.now();
                for (const result of res.results) {
                    analysisCache.set(result.entry.id, { result, savedAt });
                }
            }
            // Copy before deduplicating: a different selection may assign a shared file to another rule.
            const results = entries.map(e => ({ ...analysisCache.get(e.id).result }));
            const token = 'plan_' + Date.now() + '_' + Math.random().toString(36).slice(2, 8);
            const seenFiles = new Set();
            const seenRegs = new Set();
            for (const result of results) {
                result.files = result.files.filter(file => {
                    const key = file.path.toLowerCase();
                    if (seenFiles.has(key)) return false;
                    seenFiles.add(key);
                    return true;
                });
                result.regs = result.regs.filter(reg => {
                    const key = JSON.stringify([reg.path.toLowerCase(), reg.value?.toLowerCase() ?? null]);
                    if (seenRegs.has(key)) return false;
                    seenRegs.add(key);
                    return true;
                });
                result.bytes = result.files.reduce((sum, file) => sum + file.size, 0);
                result.fileCount = result.files.length;
                result.regCount = result.regs.length;
                // The .NET preview lists files and registry items, not directory removals.
                result.pruneDirs = [];
            }
            activePlan = { token, results };
            const out = {};
            let totalBytes = 0, totalFiles = 0, totalRegs = 0;
            for (const r of results) {
                const matched = analysisCache.get(r.entry.id).result;
                out[r.entry.id] = {
                    bytes: r.bytes,
                    fileCount: r.fileCount,
                    regCount: r.regCount,
                    // Display every rule's matches; the deletion plan still counts each target only once.
                    matched: { bytes: matched.bytes, fileCount: matched.fileCount, regCount: matched.regCount },
                    samples: r.files.slice(0, 60).map(f => f.path),
                    regSamples: r.regs.slice(0, 30).map(rg => rg.value !== null && rg.value !== undefined ? `${rg.path}  →  ${rg.value}` : rg.path)
                };
                totalBytes += r.bytes;
                totalFiles += r.fileCount;
                totalRegs += r.regCount;
            }
            return { aborted: false, token, results: out, totalBytes, totalFiles, totalRegs, formattedTotal: formatBytes(totalBytes) };
        } catch (e) {
            if (e instanceof AbortError || (e && e.code === 'ABORT_ERR')) {
                return { aborted: true, results: {}, totalBytes: 0, totalFiles: 0, totalRegs: 0 };
            }
            return { aborted: false, error: e.message || String(e), results: {}, totalBytes: 0, totalFiles: 0, totalRegs: 0 };
        } finally {
            if (activeAbort === ac) activeAbort = null;
        }
    }

    async function clean(token) {
        if (!activePlan || activePlan.token !== token) {
            return { success: false, error: 'Phiên phân tích đã hết hạn hoặc lựa chọn đã thay đổi. Hãy để ứng dụng phân tích lại rồi thử lại.' };
        }
        const plan = activePlan;
        activePlan = null;
        try {
            const res = await cleanPlan({ entries: plan.results }, {
                expander,
                globalExclusions: getSettings().globalExclusions,
                isProtectedPath,
                deleteRegistryItems,
                onProgress: (p) => emit('cleaner-progress', p)
            });
            const cleanedIds = [];
            const names = [];
            for (let i = 0; i < plan.results.length; i++) {
                const { entry } = plan.results[i];
                const st = res.entryStats[i];
                if (st.files > 0 || st.regs > 0) {
                    cleanedIds.push(entry.id);
                    if (names.length < 12) names.push(entry.name);
                }
            }
            const record = {
                time: new Date().toISOString(),
                freedBytes: res.freedBytes,
                deletedFiles: res.deletedFiles,
                deletedRegs: res.deletedRegs,
                skippedFiles: res.skippedFiles,
                skipReasons: res.skipReasons,
                entryCount: cleanedIds.length,
                entryNames: names
            };
            saveHistory(record);
            return {
                success: true,
                freedBytes: res.freedBytes,
                formattedFreed: formatBytes(res.freedBytes),
                deletedFiles: res.deletedFiles,
                deletedRegs: res.deletedRegs,
                skippedFiles: res.skippedFiles,
                skipReasons: res.skipReasons,
                entryStats: res.entryStats,
                cleanedIds,
                entryCount: cleanedIds.length
            };
        } catch (e) {
            return { success: false, error: e.message || String(e) };
        } finally {
            // Recheck planned entries and cached rules that share their files.
            const plannedIds = new Set();
            const plannedPaths = new Set();
            let hasRegistryTargets = false;
            for (const result of plan.results) {
                plannedIds.add(result.entry.id);
                for (const file of result.files) plannedPaths.add(file.path.toLowerCase());
                hasRegistryTargets ||= result.regs.length > 0;
            }
            for (const [id, cached] of analysisCache) {
                const result = cached.result;
                // Registry deletes can affect an entire subtree, including other rules.
                if (plannedIds.has(id) ||
                    (hasRegistryTargets && result.entry.regKeys.length > 0) ||
                    (plannedPaths.size > 0 && result.files.some(file => plannedPaths.has(file.path.toLowerCase())))) {
                    analysisCache.delete(id);
                }
            }
            detectRegCache.clear();
        }
    }

    function cancel() {
        if (activeAbort) { try { activeAbort.abort(); } catch (e) {} }
        activePlan = null;
        return { success: true };
    }

    return {
        loadCatalog,
        analyze,
        clean,
        cancel,
        getHistory,
        clearHistory,
        getSettings,
        setSettings,
        isProtectedPath
    };
}

module.exports = { createCleanerService, formatBytes };
