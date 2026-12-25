'use strict';

// Parser for Winapp2.ini-style rule files.
// Ported from FluentCleaner.Core (Services/Winapp2Parser.cs, Models/*.cs) - MIT License.
// Format: [Section Name *] followed by numbered keys:
//   FileKeyN=<path>|<pattern(s)>[|RECURSE|REMOVESELF]
//   RegKeyN=<hive\key>[|ValueName]
//   ExcludeKeyN=FILE|PATH|REG|<path>[|<pattern>]
//   Detect / DetectN, DetectFile / DetectFileN, SpecialDetect, LangSecRef, Section, Warning, Default, VolumeCache

const RX_FILE_KEY = /^FileKey\d+$/i;
const RX_REG_KEY = /^RegKey\d+$/i;
const RX_EXCLUDE_KEY = /^ExcludeKey\d+$/i;
const RX_DETECT = /^Detect\d*$/i;
const RX_DETECT_FILE = /^DetectFile\d*$/i;

function parseFileKey(value) {
    const parts = String(value).split('|');
    const entry = { path: parts[0].trim(), pattern: '*.*', flag: 'NONE' };
    if (parts.length === 2) {
        const second = parts[1].trim();
        const up = second.toUpperCase();
        if (up === 'RECURSE' || up === 'REMOVESELF') entry.flag = up;
        else entry.pattern = second;
    } else if (parts.length > 2) {
        entry.pattern = parts[1].trim();
        const up = parts[2].trim().toUpperCase();
        entry.flag = (up === 'RECURSE' || up === 'REMOVESELF') ? up : 'NONE';
    }
    if (!entry.pattern) entry.pattern = '*.*';
    return entry;
}

function parseRegKey(value) {
    const s = String(value);
    const idx = s.indexOf('|');
    if (idx >= 0) {
        return { keyPath: s.slice(0, idx).trim(), valueName: s.slice(idx + 1).trim() };
    }
    return { keyPath: s.trim(), valueName: null };
}

function parseExcludeKey(value) {
    const parts = String(value).split('|');
    let type = 'FILE';
    if (parts.length > 0) {
        const t = parts[0].trim().toUpperCase();
        if (t === 'FILE' || t === 'PATH' || t === 'REG') type = t;
    }
    return {
        type,
        path: parts.length > 1 ? parts[1].trim() : '',
        pattern: parts.length > 2 ? parts[2].trim() : null
    };
}

/**
 * Parse an INI rule file into CleanerEntry-like objects.
 * @param {string} content
 * @param {{ source?: string, forceDefaultFalse?: boolean }} [opts]
 */
function parseIni(content, opts = {}) {
    const entries = [];
    let current = null;
    let rawLines = [];

    const pushCurrent = () => {
        if (!current) return;
        const hasDetect = current.detectKeys.length > 0 || current.detectFiles.length > 0 || current.specialDetect !== null;
        const hasAction = current.fileKeys.length > 0 || current.regKeys.length > 0 || current.volumeCache !== null;
        if (hasDetect && hasAction) {
            current.rawText = rawLines.join('\n').trimEnd();
            entries.push(current);
        }
    };

    const lines = String(content || '').split(/\r\n|\r|\n/);
    for (const rawLine of lines) {
        const line = rawLine.trim();
        if (!line || line[0] === ';' || line[0] === '#') continue;

        if (line[0] === '[' && line[line.length - 1] === ']') {
            pushCurrent();
            current = null;
            rawLines = [line];
            const name = line.slice(1, -1).trim();
            if (/^Winapp2/i.test(name) || /^version/i.test(name)) continue;
            current = {
                name: name.replace(/\*+$/, '').trim(),
                section: null,
                langSecRef: null,
                detectKeys: [],
                detectFiles: [],
                specialDetect: null,
                fileKeys: [],
                regKeys: [],
                excludeKeys: [],
                warning: null,
                isDefault: true,
                volumeCache: null,
                rawText: '',
                source: opts.source || '',
                idx: entries.length
            };
            continue;
        }

        if (!current) continue;
        rawLines.push(line);
        const eq = line.indexOf('=');
        if (eq < 0) continue;
        const key = line.slice(0, eq).trim();
        const value = line.slice(eq + 1).trim();
        if (!value) continue;

        if (/^LangSecRef$/i.test(key)) {
            const n = parseInt(value, 10);
            if (Number.isFinite(n)) current.langSecRef = n;
        } else if (/^Section$/i.test(key)) {
            current.section = value;
        } else if (/^SpecialDetect$/i.test(key)) {
            current.specialDetect = value;
        } else if (/^Warning$/i.test(key)) {
            current.warning = value;
        } else if (/^Default$/i.test(key)) {
            current.isDefault = value.toLowerCase() === 'true';
        } else if (/^VolumeCache$/i.test(key)) {
            current.volumeCache = value;
        } else if (RX_DETECT.test(key)) {
            current.detectKeys.push(value);
        } else if (RX_DETECT_FILE.test(key)) {
            current.detectFiles.push(value);
        } else if (RX_FILE_KEY.test(key)) {
            current.fileKeys.push(parseFileKey(value));
        } else if (RX_REG_KEY.test(key)) {
            current.regKeys.push(parseRegKey(value));
        } else if (RX_EXCLUDE_KEY.test(key)) {
            current.excludeKeys.push(parseExcludeKey(value));
        }
    }
    pushCurrent();

    if (opts.forceDefaultFalse || /^winapp3\.ini$/i.test(opts.source || '')) {
        for (const e of entries) e.isDefault = false;
    }
    entries.forEach((e, i) => { e.idx = i; });
    return entries;
}

module.exports = { parseIni, parseFileKey, parseRegKey, parseExcludeKey };
